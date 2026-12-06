# LocalAI Agent

[English](README.md) · [Русский](README.ru.md) · [简体中文](README.zh-CN.md)

LocalAI Agent is a desktop client for running GGUF models locally with llama.cpp. Windows and macOS have separate clients. The installer downloads the inference runtime and verifies its SHA-256 checksum. Bring your own GGUF model.

| Platform | Client | Acceleration |
|---|---|---|
| Windows 10/11 x64 | WPF chat, desktop tools, vision and optional MCP | CUDA, Vulkan or CPU |
| macOS, Apple Silicon or Intel | Desktop chat, vision and local desktop tools | Metal on Apple Silicon, CPU by default on Intel |

## Install

Download the repository with **Code → Download ZIP** and extract it to a writable folder.

### Windows

1. Install .NET Framework 4.8 or later if it is missing, then run `windows/setup.bat`. The installer tries the appropriate runtime for your hardware and falls back to CPU when needed.
2. Put your GGUF file in `windows/models/`. Keep all parts of a split model in the same folder and select the first part. The Windows client is designed for Qwen and ChatML-compatible models.
3. Run `windows/LocalAI.exe`. To select a backend manually, close the app and run `setup.bat -Backend cpu`, `setup.bat -Backend vulkan`, or `setup.bat -Backend cuda` from the `windows` folder.

### macOS

1. Install [Python 3.10+ with Tkinter](https://www.python.org/downloads/macos/) and open Terminal in the `macos` folder. On Apple Silicon, use native Terminal and Python without Rosetta.
2. Run `bash setup.command`, then put a GGUF in `models/` or select one in the app.
3. Run `bash start.command`. The app starts its own llama.cpp server on the loopback interface and uses a temporary API key.

## Configure

- **Model and context.** Start with automatic hardware settings. For a memory-constrained device, choose a GGUF that fits available memory and start with a smaller context such as 8K. Longer conversations need more context and memory. In Windows, use **Save and reload model** for inference settings that require a reload. On macOS, changes apply to the next request.
- **Images.** Use a multimodal model and its matching `mmproj`. In Windows, put the projector beside the model. In macOS, explicitly select the projector in Settings.
- **Tools and Turbo.** Windows confirms tool actions by default and offers one-time permission for paths outside a project. Turbo grants built-in local tools access for the current session after explicit approval. macOS Turbo requires a model that supports function calling. macOS may also ask for Accessibility and Screen Recording permissions. Windows MCP is connected manually and each call requires confirmation.
- **Local data.** Windows protects chat history, attachments, summaries and MCP settings with user-scoped DPAPI. macOS encrypts chats, attachments and settings using AES-256 with HMAC-SHA256. Its key is stored in Keychain.

See the platform guides for individual settings and controls. [Windows guide](windows/SETTINGS.md) · [macOS guide](macos/SETTINGS.md)

## Compatibility and status

The Windows build, installation and inference were tested on Windows. The macOS client's interface, response streaming and tool flow were tested on Windows. Native macOS permissions, Keychain and desktop input still need on-device verification.

The platform folders contain source code and setup scripts. Models, runtime binaries and personal files are kept outside version control.

## Support the project

If you enjoy using LocalAI Agent, you can support its development. [Donate via DonationAlerts](https://www.donationalerts.com/r/alexanderworky)
