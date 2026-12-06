import json
import os
import platform
import secrets
import socket
import subprocess
import threading
import time
import urllib.error
import urllib.request
from pathlib import Path


TAG = "b13007"
ROOT = Path(__file__).resolve().parent


class Cancelled(Exception):
    pass


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def executable():
    arch = "arm64" if platform.machine() == "arm64" else "x64"
    return ROOT / "runtime" / f"{TAG}-{arch}" / "llama-server"


class Engine:
    def __init__(self, server=None):
        self.server = Path(server) if server else executable()
        self.process = None
        self.options = None
        self.lock = threading.Lock()
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())

    def request(self, path, payload=None, timeout=180):
        data = json.dumps(payload).encode("utf-8") if payload is not None else None
        request = urllib.request.Request(
            self.url + path, data=data,
            headers={"Authorization": "Bearer " + self.key, "Content-Type": "application/json"},
        )
        return self.opener.open(request, timeout=timeout)

    def stop(self):
        with self.lock:
            p = self.process
            self.process = None
            self.options = None
            if p is not None and p.poll() is None:
                p.terminate()
                try:
                    p.wait(timeout=2)
                except subprocess.TimeoutExpired:
                    p.kill()
                    p.wait()

    def ensure(self, opts, cancel):
        if cancel.is_set():
            raise Cancelled()
        if opts == self.options and self.process and self.process.poll() is None:
            return
        self.stop()
        if not self.server.is_file():
            raise RuntimeError("Движок не установлен. Запустите setup.command.")
        if not Path(opts["model"]).is_file():
            raise RuntimeError("Выберите существующий файл модели GGUF.")
        if opts["projector"] and not Path(opts["projector"]).is_file():
            raise RuntimeError("Указанный файл mmproj отсутствует.")
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
        self.url = f"http://127.0.0.1:{port}"
        self.key = secrets.token_urlsafe(24)
        args = [
            str(self.server), "--host", "127.0.0.1", "--port", str(port),
            "--no-ui", "--no-slots", "--cors-origins", "localhost", "--no-cors-credentials",
            "--jinja", "--alias", "local", "-m", opts["model"],
            "-c", str(opts["context"]), "-np", "1",
        ]
        if opts["device"] == "cpu" or (opts["device"] == "auto" and platform.machine() != "arm64"):
            args += ["-ngl", "0"]
        else:
            args += ["-ngl", "auto", "--fit", "on", "--fit-target", "1024"]
        if opts["projector"]:
            args += ["--mmproj", opts["projector"]]
        log_path = ROOT / "runtime.log"
        environment = {key: value for key, value in os.environ.items() if not key.startswith("LLAMA_")}
        environment["LLAMA_API_KEY"] = self.key
        with self.lock:
            if cancel.is_set():
                raise Cancelled()
            with log_path.open("wb") as log:
                p = subprocess.Popen(args, cwd=self.server.parent, stdout=log, stderr=subprocess.STDOUT, env=environment)
            self.process = p
        try:
            deadline = time.monotonic() + 180
            while time.monotonic() < deadline and not cancel.is_set():
                if p.poll() is not None:
                    raise RuntimeError(f"Движок завершился с кодом {p.returncode}. См. runtime.log.")
                try:
                    with self.request("/health", timeout=1) as response:
                        if json.load(response).get("status") == "ok":
                            self.options = opts
                            return
                except (OSError, ValueError):
                    pass
                cancel.wait(0.5)
            if cancel.is_set():
                raise Cancelled()
            raise RuntimeError("Модель не загрузилась за 180 секунд. См. runtime.log.")
        except Exception:
            self.stop()
            raise

    def complete(self, opts, messages, temperature, limit, cancel, on_ready, thinking="auto", tools=None):
        self.ensure(opts, cancel)
        if cancel.is_set():
            raise Cancelled()
        on_ready()
        payload = {
            "model": "local", "messages": messages, "stream": True,
            "temperature": temperature, "max_tokens": limit, "cache_prompt": True,
        }
        if thinking == "off":
            payload.update(reasoning_effort="none", chat_template_kwargs={"enable_thinking": False})
        if tools:
            payload.update(tools=tools, tool_choice="auto", parallel_tool_calls=False)
        try:
            with self.request("/v1/chat/completions", payload) as response:
                for line in response:
                    if cancel.is_set():
                        raise Cancelled()
                    if not line.startswith(b"data:"):
                        continue
                    body = line[5:].strip()
                    if body == b"[DONE]":
                        return
                    data = json.loads(body)
                    if data.get("error"):
                        raise RuntimeError(str(data["error"]))
                    for choice in data.get("choices", []):
                        delta = choice.get("delta") or {}
                        reasoning = delta.get("reasoning_content") or delta.get("reasoning")
                        if reasoning:
                            yield "reasoning", reasoning
                        if delta.get("content"):
                            yield "content", delta["content"]
                        if delta.get("tool_calls"):
                            yield "tool_calls", delta["tool_calls"]
                raise RuntimeError("Движок прервал поток ответа. См. runtime.log.")
        except urllib.error.HTTPError as error:
            detail = error.read(2048).decode("utf-8", errors="replace")
            raise RuntimeError(f"Движок вернул HTTP {error.code}. {detail}") from error
