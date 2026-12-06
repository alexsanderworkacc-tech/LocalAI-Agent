import json

from engine import Cancelled
from local_tools import TOOLS, execute


def stream_turn(engine, settings, messages, cancel, grant, notify):
    opts = {key: settings[key] for key in ("model", "projector", "context", "device")}
    if settings["system"].strip():
        messages = [{"role": "system", "content": settings["system"]}, *messages]
    executed = 0
    for _ in range(7):
        if cancel.is_set() or (grant is not None and not grant.is_set()):
            raise Cancelled()
        calls = {}
        visible, thoughts = [], []
        argument_bytes = 0
        enabled = grant is not None and executed < 6
        for kind, value in engine.complete(
            opts, messages, settings["temperature"], settings["max_tokens"], cancel,
            lambda: notify(("status", "Обрабатываю запрос…")), settings["thinking"],
            TOOLS if enabled else None,
        ):
            if kind == "tool_calls":
                if not enabled:
                    raise RuntimeError("Для локальных инструментов требуется активный Turbo.")
                for part in value:
                    index = part["index"]
                    if type(index) is not int or not 0 <= index < 6:
                        raise RuntimeError("Модель предложила слишком много локальных действий.")
                    call = calls.setdefault(index, {"id": "", "type": "function", "function": {"name": "", "arguments": ""}})
                    call["id"] += part.get("id") or ""
                    function = part.get("function") or {}
                    for field in ("name", "arguments"):
                        fragment = function.get(field) or ""
                        argument_bytes += len(fragment)
                        if argument_bytes > 1024 * 1024:
                            raise RuntimeError("Аргументы инструментов слишком велики.")
                        call["function"][field] += fragment
            else:
                (visible if kind == "content" else thoughts).append(value)
                notify((kind, value))
        if not calls:
            return bool(visible)
        if executed + len(calls) > 6:
            raise RuntimeError("Достигнут лимит локальных действий в одном запросе.")
        ordered = [calls[index] for index in sorted(calls)]
        if any(not call["id"] or not call["function"]["name"] for call in ordered) or len({call["id"] for call in ordered}) != len(ordered):
            raise RuntimeError("Движок вернул неполный вызов инструмента.")
        assistant = {"role": "assistant", "content": "".join(visible), "tool_calls": ordered}
        if thoughts:
            assistant["reasoning_content"] = "".join(thoughts)
        messages.append(assistant)
        screenshot = None
        for call in ordered:
            if cancel.is_set() or not grant.is_set():
                raise Cancelled()
            function = call["function"]
            name = function["name"]
            notify(("status", "Локальное действие: " + name))
            image = None
            try:
                output, image = execute(name, json.loads(function["arguments"]), cancel, grant, bool(opts["projector"]))
            except (OSError, ValueError, RuntimeError) as error:
                output = f"Ошибка: {error}"
            messages.append({"role": "tool", "tool_call_id": call["id"], "name": name, "content": output})
            executed += 1
            if image:
                screenshot = image
        if screenshot:
            messages.append({"role": "user", "content": [
                {"type": "text", "text": "Снимок основного дисплея из локального инструмента."},
                {"type": "image_url", "image_url": {"url": screenshot}},
            ]})
    raise RuntimeError("Модель не завершила ответ после локальных действий.")
