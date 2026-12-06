# LocalAI Agent

[English](README.md) · [Русский](README.ru.md) · [简体中文](README.zh-CN.md)

LocalAI Agent 是一款基于 llama.cpp 的桌面客户端，用于在本机运行 GGUF 模型。Windows 和 macOS 各有独立的客户端。安装程序会下载推理引擎并校验 SHA-256。请自行添加 GGUF 模型。

| 平台 | 功能 | 加速方式 |
|---|---|---|
| Windows 10/11 x64 | WPF 聊天、桌面操作、图像理解和可选的 MCP | CUDA、Vulkan 或 CPU |
| macOS（Apple 芯片或 Intel） | 桌面聊天、图像理解和本机工具 | Apple 芯片使用 Metal；Intel 默认使用 CPU |

## 安装

在 GitHub 上选择 **Code → Download ZIP**，然后解压到可写入的文件夹。

### Windows

1. 如有需要，先安装 .NET Framework 4.8 或更高版本。运行 `windows/setup.bat`。安装程序会为当前硬件选择推理后端，必要时使用 CPU。
2. 将 GGUF 文件放入 `windows/models/`。如果模型分成多个文件，请将所有分片放在同一个文件夹，并选择第一片。Windows 客户端适用于 Qwen 和兼容 ChatML 模板的模型。
3. 运行 `windows/LocalAI.exe`。如需手动选择推理后端，请关闭应用，在 `windows` 文件夹中运行 `setup.bat -Backend cpu`、`setup.bat -Backend vulkan` 或 `setup.bat -Backend cuda`。

### macOS

1. 安装[带 Tkinter 的 Python 3.10 或更高版本](https://www.python.org/downloads/macos/)，然后在终端进入 `macos` 文件夹。在 Apple 芯片的 Mac 上，请使用原生终端和 Python。
2. 运行 `bash setup.command`。将 GGUF 放入 `models/`，或者在应用设置中选择文件。
3. 运行 `bash start.command`。客户端会在本机回环接口上启动 llama.cpp 服务，并使用临时 API 密钥。

## 设置

- **模型与上下文。** 建议先使用自动硬件设置。内存不足时，请选用大小合适的 GGUF，并从较小的上下文开始，例如 8K。较长的对话历史需要更多上下文和内存。在 Windows 上，修改推理设置后请选择保存并重新加载模型。在 macOS 上，设置将在下一次请求时生效。
- **图像。** 请使用多模态模型及其对应的 `mmproj`。Windows 上请将投影文件和模型放在一起。macOS 上请在设置中选择投影文件。
- **权限与 Turbo。** Windows 默认要求用户确认工具操作，也允许对项目外的指定路径授予一次性权限。Turbo 需要明确授权，仅在本次会话中启用内置的本机工具。macOS 上需要支持函数调用的模型，系统还可能要求开启辅助功能和屏幕录制权限。Windows MCP 需要手动连接，每次调用都要确认。
- **本地数据。** Windows 使用当前用户的 DPAPI 保护聊天记录、附件、摘要和 MCP 设置。macOS 使用 AES-256 加密聊天记录、附件和设置，并通过 HMAC-SHA256 验证完整性。密钥保存在钥匙串中。

[Windows 设置参考（俄语）](windows/SETTINGS.md) · [macOS 设置参考（俄语）](macos/SETTINGS.md)

## 验证状态

Windows 版本已在 Windows 上验证构建、安装和模型推理。macOS 客户端的界面、流式响应和工具调用流程也在 Windows 上进行了验证。原生 macOS 的系统权限、钥匙串和桌面输入仍需在 Mac 上验证。

仓库包含源代码、安装脚本和文档。模型、下载的运行时及个人数据不纳入版本控制。

## 支持项目

如果你喜欢 LocalAI Agent，欢迎支持项目的持续开发。[通过 DonationAlerts 捐赠](https://www.donationalerts.com/r/alexanderworky)
