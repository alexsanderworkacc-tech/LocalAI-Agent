import ctypes as c
import hmac
import json
import os
import secrets
import tempfile
from functools import cached_property


HEADER = b"LocalAI-MAC-v1\x00"


def keychain_key(create):
    service = b"org.localai.agent.storage.v1"
    account = b"local-data"
    security = c.CDLL("/System/Library/Frameworks/Security.framework/Security")
    find = security.SecKeychainFindGenericPassword
    find.argtypes = [c.c_void_p, c.c_uint32, c.c_char_p, c.c_uint32, c.c_char_p,
                     c.POINTER(c.c_uint32), c.POINTER(c.c_void_p), c.c_void_p]
    find.restype = c.c_int32
    free = security.SecKeychainItemFreeContent
    free.argtypes = [c.c_void_p, c.c_void_p]
    free.restype = c.c_int32
    length, data = c.c_uint32(), c.c_void_p()
    result = find(None, len(service), service, len(account), account, c.byref(length), c.byref(data), None)
    if result == 0:
        try:
            if length.value != 64:
                raise ValueError("Ключ LocalAI в Keychain имеет неверный размер.")
            return c.string_at(data, length.value)
        finally:
            free(None, data)
    if result != -25300 or not create:  # errSecItemNotFound
        raise ValueError(f"Ключ LocalAI недоступен в Keychain ({result}).")
    add = security.SecKeychainAddGenericPassword
    add.argtypes = [c.c_void_p, c.c_uint32, c.c_char_p, c.c_uint32, c.c_char_p,
                    c.c_uint32, c.c_void_p, c.c_void_p]
    add.restype = c.c_int32
    key = secrets.token_bytes(64)
    result = add(None, len(service), service, len(account), account, len(key), c.c_char_p(key), None)
    if result == -25299:  # errSecDuplicateItem
        return keychain_key(False)
    if result != 0:
        raise ValueError(f"Не удалось сохранить ключ LocalAI в Keychain ({result}).")
    return key


def aes_cbc(data, key, iv, decrypt):
    crypt = c.CDLL("/usr/lib/libSystem.B.dylib").CCCrypt
    crypt.argtypes = [c.c_uint32, c.c_uint32, c.c_uint32, c.c_void_p, c.c_size_t, c.c_void_p,
                      c.c_void_p, c.c_size_t, c.c_void_p, c.c_size_t, c.POINTER(c.c_size_t)]
    crypt.restype = c.c_int32
    output = c.create_string_buffer(len(data) + 16)
    used = c.c_size_t()
    # kCCEncrypt/kCCDecrypt, kCCAlgorithmAES, kCCOptionPKCS7Padding (CBC mode).
    result = crypt(int(decrypt), 0, 1, c.c_char_p(key), len(key), c.c_char_p(iv),
                   c.c_char_p(data), len(data), output, len(output), c.byref(used))
    if result != 0:
        raise ValueError(f"CommonCrypto отклонил операцию ({result}).")
    return output.raw[:used.value]


class Storage:
    def __init__(self, root, key_provider=keychain_key, cipher=aes_cbc):
        self.root = root
        self.key_provider = key_provider
        self.cipher = cipher

    @cached_property
    def key(self):
        candidates = [self.root / "config.json", *(self.root / "chats").glob("*.json")]
        for path in candidates:
            if path.is_file():
                with path.open("rb") as stream:
                    if stream.read(len(HEADER)) == HEADER:
                        return self.key_provider(False)
        return self.key_provider(True)

    def load(self, path, default):
        try:
            data = path.read_bytes()
        except FileNotFoundError:
            return default
        encrypted = data.startswith(HEADER)
        if encrypted:
            if len(data) < len(HEADER) + 16 + 16 + 32:
                raise ValueError("Зашифрованный файл LocalAI повреждён.")
            body, tag = data[:-32], data[-32:]
            if not hmac.compare_digest(tag, hmac.digest(self.key[32:], body, "sha256")):
                raise ValueError("Файл LocalAI изменён или ключ не совпадает.")
            start = len(HEADER)
            data = self.cipher(body[start + 16:], self.key[:32], body[start:start + 16], True)
        value = json.loads(data.decode("utf-8-sig"))
        if not encrypted:
            self.save(path, value)
        return value

    def migrate(self, path):
        with path.open("rb") as stream:
            encrypted = stream.read(len(HEADER)) == HEADER
        if not encrypted:
            self.load(path, None)

    def save(self, path, value):
        path.parent.mkdir(parents=True, exist_ok=True)
        iv = secrets.token_bytes(16)
        data = json.dumps(value, ensure_ascii=False).encode("utf-8")
        # Encrypt-then-MAC with independent encryption and authentication keys.
        body = HEADER + iv + self.cipher(data, self.key[:32], iv, False)
        payload = body + hmac.digest(self.key[32:], body, "sha256")
        temporary = None
        try:
            with tempfile.NamedTemporaryFile(dir=path.parent, prefix=".localai-", delete=False) as handle:
                temporary = handle.name
                handle.write(payload)
                handle.flush()
                os.fsync(handle.fileno())
            os.replace(temporary, path)
        finally:
            if temporary is not None and os.path.exists(temporary):
                os.unlink(temporary)
