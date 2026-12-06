import base64
import ctypes as c
import json
import os
import platform
import selectors
import signal
import subprocess
import tempfile
import time
from pathlib import Path

from engine import Cancelled


def definition(name, description, required, **properties):
    return {"type": "function", "function": {
        "name": name, "description": description,
        "parameters": {"type": "object", "properties": properties, "required": required, "additionalProperties": False},
    }}


STRING = {"type": "string"}
TOOLS = [
    definition("read_file", "Read a local UTF-8 text file.", ["path"], path=STRING),
    definition("write_file", "Create or replace a local UTF-8 text file. The parent folder must exist.", ["path", "text"], path=STRING, text=STRING),
    definition("list_dir", "List a local directory.", ["path"], path=STRING),
    definition("run_command", "Run a local zsh command under the current user. Timeout: 60 seconds.", ["command"], command=STRING),
    definition("open_local", "Open a local file, folder or app bundle by its path.", ["path"], path=STRING),
    definition("screen_capture", "Capture the primary Mac display for vision. Click coordinates are normalized to 0–1.", []),
    definition("click", "Left-click on the primary display at normalized coordinates from 0 to 1.", ["x", "y"],
               x={"type": "number", "minimum": 0, "maximum": 1}, y={"type": "number", "minimum": 0, "maximum": 1}),
    definition("type_text", "Type Unicode text into the currently focused Mac app.", ["text"], text=STRING),
]
INPUT_TOOLS = {"click", "type_text"}
SCHEMAS = {item["function"]["name"]: item["function"]["parameters"] for item in TOOLS}


def validate(name, args):
    schema = SCHEMAS.get(name)
    if schema is None or not isinstance(args, dict):
        raise ValueError("Неизвестный локальный инструмент.")
    if set(args) != set(schema["required"]):
        raise ValueError("Неверные аргументы инструмента.")
    for key, value in args.items():
        spec = schema["properties"][key]
        if spec["type"] == "string" and (not isinstance(value, str) or "\0" in value):
            raise ValueError("Аргумент должен быть строкой.")
        if spec["type"] == "number" and (type(value) not in (int, float) or not 0 <= value <= 1):
            raise ValueError("Координата должна быть от 0 до 1.")


def local_path(value):
    if not value.strip():
        raise ValueError("Укажите локальный путь.")
    return (Path.home() / Path(value).expanduser()).resolve()


def process_output(args, cancel, timeout=60):
    with subprocess.Popen(args, cwd=Path.home(), stdin=subprocess.DEVNULL,
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          start_new_session=True) as process, selectors.DefaultSelector() as selector:
        selector.register(process.stdout, selectors.EVENT_READ)
        deadline = time.monotonic() + timeout
        data = bytearray()
        truncated = False
        try:
            while selector.get_map() or process.poll() is None:
                if cancel.is_set():
                    raise Cancelled()
                if time.monotonic() >= deadline:
                    raise TimeoutError("Превышено время выполнения команды.")
                if not selector.get_map():
                    cancel.wait(0.1)
                    continue
                for key, _ in selector.select(0.1):
                    chunk = os.read(key.fd, 4096)
                    if not chunk:
                        selector.unregister(key.fileobj)
                        continue
                    remaining = 16000 - len(data)
                    data.extend(chunk[:remaining])
                    truncated |= len(chunk) > remaining
        except BaseException:
            try:
                os.killpg(process.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
            raise
        output = data.decode("utf-8", errors="replace")
        if truncated:
            output += "\n[Вывод сокращён]"
        return process.returncode, output


class Point(c.Structure):
    _fields_ = [("x", c.c_double), ("y", c.c_double)]


class Rect(c.Structure):
    _fields_ = [("origin", Point), ("width", c.c_double), ("height", c.c_double)]


def mac_input(action, args, cancel):
    app_services = c.CDLL("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")
    cg = c.CDLL("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")
    core = c.CDLL("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")
    app_services.AXIsProcessTrusted.argtypes = []
    app_services.AXIsProcessTrusted.restype = c.c_bool
    if not app_services.AXIsProcessTrusted():
        raise PermissionError("Разрешите управление в macOS → Конфиденциальность и безопасность → Универсальный доступ.")
    cg.CGEventPost.argtypes = [c.c_uint32, c.c_void_p]
    cg.CGEventPost.restype = None
    core.CFRelease.argtypes = [c.c_void_p]
    core.CFRelease.restype = None

    def post_pair(down, up):
        try:
            if not down or not up:
                raise RuntimeError("macOS не создала событие ввода.")
            if cancel.is_set():
                raise Cancelled()
            cg.CGEventPost(0, down)
            cg.CGEventPost(0, up)
        finally:
            for event in (down, up):
                if event:
                    core.CFRelease(event)

    if action == "click":
        cg.CGMainDisplayID.argtypes = []
        cg.CGMainDisplayID.restype = c.c_uint32
        cg.CGDisplayBounds.argtypes = [c.c_uint32]
        cg.CGDisplayBounds.restype = Rect
        cg.CGEventCreateMouseEvent.argtypes = [c.c_void_p, c.c_uint32, Point, c.c_uint32]
        cg.CGEventCreateMouseEvent.restype = c.c_void_p
        display = cg.CGDisplayBounds(cg.CGMainDisplayID())
        position = Point(display.origin.x + min(display.width - 1, args["x"] * display.width),
                         display.origin.y + min(display.height - 1, args["y"] * display.height))
        post_pair(cg.CGEventCreateMouseEvent(None, 1, position, 0), cg.CGEventCreateMouseEvent(None, 2, position, 0))
    else:
        cg.CGEventCreateKeyboardEvent.argtypes = [c.c_void_p, c.c_uint16, c.c_bool]
        cg.CGEventCreateKeyboardEvent.restype = c.c_void_p
        cg.CGEventKeyboardSetUnicodeString.argtypes = [c.c_void_p, c.c_size_t, c.POINTER(c.c_uint16)]
        cg.CGEventKeyboardSetUnicodeString.restype = None
        for offset in range(0, len(args["text"]), 32):
            raw = args["text"][offset:offset + 32].encode("utf-16-le")
            chars = (c.c_uint16 * (len(raw) // 2)).from_buffer_copy(raw)
            down, up = cg.CGEventCreateKeyboardEvent(None, 0, True), cg.CGEventCreateKeyboardEvent(None, 0, False)
            if down:
                cg.CGEventKeyboardSetUnicodeString(down, len(chars), chars)
            post_pair(down, up)


def execute(name, args, cancel, enabled, vision):
    if cancel.is_set() or not enabled.is_set():
        raise Cancelled()
    validate(name, args)
    if name in {"read_file", "write_file", "list_dir", "open_local"}:
        path = local_path(args["path"])
        if name == "read_file":
            if not path.is_file():
                raise ValueError("Нужен обычный текстовый файл.")
            with path.open(encoding="utf-8") as stream:
                result = stream.read(16001)
            return result[:16000] + ("\n[Текст сокращён]" if len(result) > 16000 else ""), None
        if name == "list_dir":
            from itertools import islice
            parts = (item.name for item in islice(path.iterdir(), 201))
            names = list(parts)
            return json.dumps(names[:200], ensure_ascii=False) + ("\n[Список сокращён]" if len(names) > 200 else ""), None
        if name == "write_file":
            if path.exists() and not path.is_file():
                raise ValueError("Место назначения должно быть обычным файлом.")
            with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False) as handle:
                temporary = Path(handle.name)
                try:
                    handle.write(args["text"])
                except BaseException:
                    handle.close()
                    temporary.unlink(missing_ok=True)
                    raise
            try:
                if cancel.is_set() or not enabled.is_set():
                    raise Cancelled()
                temporary.replace(path)
            finally:
                temporary.unlink(missing_ok=True)
            return f"Файл записан: {path}", None
    if platform.system() != "Darwin":
        raise RuntimeError("Этот инструмент доступен на macOS.")
    if name == "open_local":
        code, output = process_output(["/usr/bin/open", str(path)], cancel, 15)
    elif name == "run_command":
        code, output = process_output(["/bin/zsh", "-f", "-c", args["command"]], cancel)
    elif name == "screen_capture":
        if not vision:
            raise RuntimeError("Для передачи снимка модели нужен совместимый mmproj.")
        with tempfile.TemporaryDirectory() as directory:
            image = Path(directory) / "screen.jpg"
            code, output = process_output(["/usr/sbin/screencapture", "-x", "-m", "-t", "jpg", str(image)], cancel, 15)
            if code or not image.is_file():
                raise RuntimeError("Снимок недоступен. Проверьте разрешение на запись экрана в macOS. " + output)
            code, output = process_output(["/usr/bin/sips", "-Z", "1600", str(image)], cancel, 15)
            if code or image.stat().st_size > 8 * 1024 * 1024:
                raise RuntimeError("Не удалось подготовить снимок экрана.")
            return "Снимок основного дисплея подготовлен.", "data:image/jpeg;base64," + base64.b64encode(image.read_bytes()).decode("ascii")
    elif name in INPUT_TOOLS:
        mac_input(name, args, cancel)
        return "Ввод отправлен.", None
    return f"Код завершения: {code}\n{output}", None
