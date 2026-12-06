import base64
import queue
import threading
import tkinter as tk
import uuid
from pathlib import Path
from tkinter import filedialog, messagebox, ttk

from engine import Cancelled, Engine, ROOT
from storage import Storage
from turn import stream_turn


DEFAULTS = {
    "model": "", "projector": "", "context": 8192, "device": "auto",
    "temperature": 0.6, "max_tokens": 2048, "system": "", "thinking": "auto",
}


def valid_message(message):
    if not isinstance(message, dict) or message.get("role") not in ("user", "assistant"):
        return False
    content = message.get("content")
    if isinstance(content, str):
        return True
    if message["role"] != "user" or not isinstance(content, list):
        return False
    for part in content:
        if not isinstance(part, dict):
            return False
        if part.get("type") == "text" and isinstance(part.get("text"), str):
            continue
        image = part.get("image_url")
        url = image.get("url") if isinstance(image, dict) else None
        if part.get("type") != "image_url" or not isinstance(url, str) or not url.startswith(
            ("data:image/png;base64,", "data:image/jpeg;base64,", "data:image/webp;base64,")
        ):
            return False
    return True


class LocalAI:
    def __init__(self, root):
        self.root = root
        self.engine = Engine()
        self.storage = Storage(ROOT)
        self.events = queue.Queue()
        self.cancel = None
        self.turbo = None
        self.worker = None
        self.closing = False
        self.messages = []
        self.attachment = None
        self.chat_file = self.new_chat_file()
        self.settings = DEFAULTS | self.storage.load(ROOT / "config.json", {})
        for path in sorted((ROOT / "chats").glob("*.json")):
            if not path.is_symlink():
                self.storage.migrate(path)
        models = sorted(
            (p for p in (ROOT / "models").glob("*.gguf") if not p.name.lower().startswith("mmproj")),
            key=lambda p: p.stat().st_size,
        )
        if not self.settings["model"] and models:
            self.settings["model"] = str(models[0])

        root.title("LocalAI Agent")
        root.geometry("920x680")
        root.minsize(580, 420)
        root.protocol("WM_DELETE_WINDOW", self.close)
        body = ttk.Frame(root, padding=16)
        body.pack(fill="both", expand=True)
        toolbar = ttk.Frame(body)
        toolbar.pack(fill="x", pady=(0, 10))
        ttk.Button(toolbar, text="Новый чат", command=self.new_chat).pack(side="left")
        ttk.Button(toolbar, text="Открыть чат…", command=self.open_chat).pack(side="left", padx=6)
        ttk.Button(toolbar, text="Настройки", command=self.show_settings).pack(side="right")
        ttk.Button(toolbar, text="Справочник", command=self.show_guide).pack(side="right", padx=6)
        self.turbo_button = ttk.Button(toolbar, text="Включить Turbo…", command=self.toggle_turbo)
        self.turbo_button.pack(side="right", padx=6)
        self.transcript = tk.Text(body, wrap="word", state="disabled", padx=10, pady=10)
        self.transcript.tag_configure("role", font=("TkDefaultFont", 12, "bold"), spacing1=10)
        self.transcript.tag_configure("reasoning", foreground="#64748b")
        self.transcript.pack(fill="both", expand=True)
        self.input = tk.Text(body, height=4, wrap="word", padx=8, pady=6)
        self.input.pack(fill="x", pady=(10, 6))
        self.input.bind("<Command-Return>", lambda event: self.send())
        actions = ttk.Frame(body)
        actions.pack(fill="x")
        self.status = tk.StringVar(value="Выберите GGUF в настройках." if not self.settings["model"] else Path(self.settings["model"]).name)
        ttk.Label(actions, textvariable=self.status).pack(side="left", fill="x", expand=True)
        ttk.Button(actions, text="Изображение…", command=self.attach).pack(side="right", padx=6)
        self.send_button = ttk.Button(actions, text="Отправить", command=self.send_or_stop)
        self.send_button.pack(side="right")
        self.root.after(25, self.read_events)

    @staticmethod
    def new_chat_file():
        return ROOT / "chats" / (uuid.uuid4().hex + ".json")

    def write(self, text, tag=None):
        self.transcript.configure(state="normal")
        self.transcript.insert("end", text, tag)
        self.transcript.see("end")
        self.transcript.configure(state="disabled")

    def render(self):
        self.transcript.configure(state="normal")
        self.transcript.delete("1.0", "end")
        self.transcript.configure(state="disabled")
        for item in self.messages:
            self.write(("Вы" if item["role"] == "user" else "LocalAI") + "\n", "role")
            content = item["content"]
            if isinstance(content, list):
                content = "\n".join(p.get("text", "[Изображение]") for p in content)
            self.write(content + "\n")

    def new_chat(self):
        if self.cancel is not None:
            return
        self.chat_file = self.new_chat_file()
        self.messages = []
        self.attachment = None
        self.render()
        self.status.set("Новый чат")

    def open_chat(self):
        if self.cancel is not None:
            return
        directory = ROOT / "chats"
        directory.mkdir(exist_ok=True)
        filename = filedialog.askopenfilename(initialdir=directory, filetypes=[("Чат LocalAI", "*.json")])
        if not filename:
            return
        target = Path(filename).resolve()
        if target.parent != directory.resolve():
            messagebox.showwarning("Открыть чат", "Выберите файл из папки chats.")
            return
        try:
            messages = self.storage.load(target, None)
        except (OSError, ValueError) as error:
            messagebox.showerror("Хранилище LocalAI", str(error))
            return
        if not isinstance(messages, list) or not all(map(valid_message, messages)):
            messagebox.showerror("Открыть чат", "Формат файла не поддерживается.")
            return
        self.chat_file, self.messages = target, messages
        self.render()

    def attach(self):
        if self.cancel is not None:
            return
        if not self.settings["projector"]:
            messagebox.showinfo("Изображение", "Сначала укажите совместимый mmproj в настройках.")
            return
        name = filedialog.askopenfilename(filetypes=[("Изображения", "*.png *.jpg *.jpeg *.webp")])
        if not name:
            return
        path = Path(name)
        mime = {".png": "image/png", ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".webp": "image/webp"}
        try:
            with path.open("rb") as stream:
                data = stream.read(8 * 1024 * 1024 + 1)
            if len(data) > 8 * 1024 * 1024 or path.suffix.lower() not in mime:
                raise ValueError("Поддерживаются PNG, JPEG и WebP до 8 МиБ.")
        except (OSError, ValueError) as error:
            messagebox.showerror("Изображение", str(error))
            return
        self.attachment = f"data:{mime[path.suffix.lower()]};base64," + base64.b64encode(data).decode("ascii")
        self.status.set(f"Добавлено: {path.name}")

    def send_or_stop(self):
        if self.cancel is None:
            self.send()
        else:
            self.cancel.set()
            self.send_button.configure(state="disabled")
            self.status.set("Останавливаю движок…")
            threading.Thread(target=self.engine.stop, daemon=True).start()

    def toggle_turbo(self):
        if self.turbo is not None:
            self.turbo.clear()
            self.turbo = None
            self.turbo_button.configure(text="Включить Turbo…")
            if self.cancel is not None and not self.cancel.is_set():
                self.send_or_stop()
            else:
                self.status.set("Доступ Turbo отозван.")
            return
        if self.cancel is not None:
            return
        granted = messagebox.askyesno(
            "Включить Turbo на этот сеанс?",
            "LocalAI сможет читать и менять локальные файлы, запускать команды и приложения, "
            "делать снимки экрана, нажимать кнопки и вводить текст в рамках разрешений macOS.\n\n"
            "Включайте Turbo только в чате, которому доверяете. Доступ можно отозвать кнопкой Turbo.",
            default="no", parent=self.root,
        )
        if granted:
            self.turbo = threading.Event()
            self.turbo.set()
            self.turbo_button.configure(text="Отозвать Turbo")
            self.status.set("Turbo активен до выхода из приложения или отзыва.")

    def send(self):
        if self.closing or self.cancel is not None:
            return "break"
        text = self.input.get("1.0", "end-1c").strip()
        if not text and not self.attachment:
            return "break"
        settings = self.settings.copy()
        if not settings["model"]:
            self.show_settings()
            return "break"
        turn = {"role": "user", "content": text}
        if self.attachment:
            turn["content"] = [
                {"type": "text", "text": text or "Опиши изображение."},
                {"type": "image_url", "image_url": {"url": self.attachment}},
            ]
        next_messages = self.messages + [turn]
        if not settings["projector"] and any(isinstance(m["content"], list) for m in next_messages):
            messagebox.showerror("Изображение", "В истории этого чата есть вложения. Укажите совместимый mmproj.")
            return "break"
        try:
            self.storage.save(self.chat_file, next_messages)
        except (OSError, ValueError) as error:
            messagebox.showerror("Сохранение чата", str(error))
            return "break"
        self.messages = next_messages
        self.input.delete("1.0", "end")
        self.attachment = None
        self.render()
        self.write("LocalAI\n", "role")
        self.answer = []
        self.reasoning_started = False
        self.answer_started = False
        self.cancel = threading.Event()
        self.send_button.configure(text="Стоп")
        self.status.set("Подготовка модели…")
        self.worker = threading.Thread(target=self.generate, args=(settings, list(self.messages), self.cancel, self.turbo), daemon=True)
        self.worker.start()
        return "break"

    def generate(self, settings, messages, cancel, grant):
        error = ""
        try:
            if not stream_turn(self.engine, settings, messages, cancel, grant, self.events.put):
                error = "Модель не вернула текст ответа. Проверьте лимит ответа и режим рассуждений."
        except Cancelled:
            pass
        except Exception as exc:
            if not cancel.is_set():
                error = str(exc)
        finally:
            if cancel.is_set():
                self.engine.stop()
            self.events.put(("done", "Остановлено" if cancel.is_set() else error))

    def read_events(self):
        for _ in range(100):
            try:
                kind, value = self.events.get_nowait()
            except queue.Empty:
                break
            if kind == "status":
                self.status.set(value)
            elif kind == "reasoning":
                if not self.reasoning_started:
                    self.write("Рассуждение\n", "reasoning")
                    self.reasoning_started = True
                self.write(value, "reasoning")
            elif kind == "content":
                if self.reasoning_started and not self.answer_started:
                    self.write("\n\n")
                self.answer_started = True
                self.answer.append(value)
                self.write(value)
            elif kind == "done":
                self.cancel = None
                self.send_button.configure(text="Отправить", state="normal")
                self.status.set(value or "Готово")
                if self.answer:
                    self.messages.append({"role": "assistant", "content": "".join(self.answer)})
                    try:
                        self.storage.save(self.chat_file, self.messages)
                    except (OSError, ValueError) as error:
                        self.status.set(str(error))
                elif value:
                    self.write("\n" + value + "\n")
        self.root.after(25, self.read_events)

    def show_settings(self):
        if self.cancel is not None:
            return
        dialog = tk.Toplevel(self.root)
        dialog.title("Настройки LocalAI")
        dialog.transient(self.root)
        dialog.grab_set()
        form = ttk.Frame(dialog, padding=16)
        form.pack(fill="both", expand=True)
        form.columnconfigure(1, weight=1)
        fields = {}
        labels = {
            "model": "Модель GGUF", "projector": "Проектор mmproj",
            "device": "Устройство", "context": "Контекст", "temperature": "Температура",
            "max_tokens": "Лимит ответа", "thinking": "Рассуждения", "system": "Системный промпт",
        }
        for row, (key, label) in enumerate(labels.items()):
            variable = fields[key] = tk.StringVar(value=str(self.settings[key]))
            ttk.Label(form, text=label).grid(row=row, column=0, sticky="w", padx=(0, 10), pady=4)
            if key == "device":
                control = ttk.Combobox(form, textvariable=variable, values=("auto", "metal", "cpu"), state="readonly")
            elif key == "thinking":
                control = ttk.Combobox(form, textvariable=variable, values=("auto", "off"), state="readonly")
            else:
                control = ttk.Entry(form, textvariable=variable, width=48)
            control.grid(row=row, column=1, sticky="ew", pady=4)
            if key in ("model", "projector"):
                def select_file(field=variable):
                    name = filedialog.askopenfilename(parent=dialog, filetypes=[("GGUF", "*.gguf")])
                    if name:
                        field.set(name)
                ttk.Button(form, text="Выбрать…", command=select_file).grid(row=row, column=2, padx=(8, 0))

        def apply_settings():
            values = {key: field.get().strip() for key, field in fields.items()}
            try:
                values["context"] = int(values["context"])
                values["max_tokens"] = int(values["max_tokens"])
                values["temperature"] = float(values["temperature"].replace(",", "."))
                if not 512 <= values["context"] <= 262144:
                    raise ValueError("Контекст должен быть от 512 до 262144 токенов.")
                if not 1 <= values["max_tokens"] < values["context"]:
                    raise ValueError("Лимит ответа должен быть положительным и меньше контекста.")
                if not 0 <= values["temperature"] <= 2:
                    raise ValueError("Температура должна быть от 0 до 2.")
                for key in ("model", "projector"):
                    if values[key]:
                        path = Path(values[key]).expanduser().resolve()
                        if path.suffix.lower() != ".gguf" or not path.is_file():
                            raise ValueError(f"{labels[key]}: выберите существующий файл GGUF.")
                        values[key] = str(path)
                self.storage.save(ROOT / "config.json", values)
            except (OSError, ValueError) as error:
                messagebox.showerror("Настройки", str(error), parent=dialog)
                return
            self.settings = values
            if not values["projector"]:
                self.attachment = None
            self.status.set("Настройки применятся при следующем запросе.")
            dialog.destroy()

        ttk.Button(form, text="Сохранить", command=apply_settings).grid(row=len(labels), column=1, sticky="e", pady=(12, 0))
        ttk.Button(form, text="Справочник", command=self.show_guide).grid(row=len(labels), column=0, pady=(12, 0))

    def show_guide(self):
        dialog = tk.Toplevel(self.root)
        dialog.title("Справочник настроек")
        dialog.geometry("660x520")
        text = tk.Text(dialog, wrap="word", padx=18, pady=16)
        text.pack(fill="both", expand=True)
        text.insert("1.0", (ROOT / "SETTINGS.md").read_text(encoding="utf-8"))
        text.configure(state="disabled")

    def close(self):
        if self.closing:
            return
        self.closing = True
        if self.turbo is not None:
            self.turbo.clear()
        if self.cancel is not None:
            self.cancel.set()
        self.engine.stop()
        self.finish_close()

    def finish_close(self):
        if self.worker is not None and self.worker.is_alive():
            self.status.set("Останавливаю текущую операцию…")
            self.root.after(50, self.finish_close)
        else:
            self.root.destroy()


if __name__ == "__main__":
    root = tk.Tk()
    try:
        LocalAI(root)
    except (OSError, ValueError, TypeError) as error:
        messagebox.showerror("Хранилище LocalAI", str(error), parent=root)
        root.destroy()
    else:
        root.mainloop()
