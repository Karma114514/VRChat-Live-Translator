# VRC翻译

VRC翻译是一款面向 VRChat 聊天场景的 Windows 日语翻译助手。它将文字、录音或截图转成日语，并同时显示可分别复制的日文和罗马字。

- 支持中文、日文和日语罗马字输入。可以按本次对话的前提调整语气。
- 支持保存固定译名和翻译规则。
- 支持录音识别、截图识字和日文朗读。
- 翻译结果由用户自行复制和发送。

VRC翻译是独立项目，与 VRChat 官方无关联。源代码采用 MIT 许可证。

## 使用说明

1. 从 GitHub 的 **Releases** 下载 Windows x64 ZIP，解压后运行 `VRChatTranslator.exe`。
2. 在 **设置 → 文字翻译** 填写兼容服务的完整接口地址、模型名称和所需密钥，保存后即可使用文字翻译。无需鉴权的本机接口可以留空密钥。
3. 如需录音翻译、截图识字或日文朗读，再分别设置对应接口。日文朗读还需要填写该模型支持的音色。

| 功能 | 兼容接口 |
| --- | --- |
| 文字翻译 | `/v1/chat/completions`，模型须能返回提示词指定的 JSON |
| 语音识别 | `/v1/audio/transcriptions`，接收 WAV 上传，返回识别文字 |
| 截图识字 | `/v1/chat/completions`，模型须支持 PNG 图片输入 |
| 日文朗读 | `/v1/audio/speech`，返回 WAV 音频 |

点击小喇叭时，程序才会把当前日文发往已配置的朗读接口。接口地址允许 HTTPS，也允许本机回环地址使用 HTTP。兼容性取决于服务商对以上请求和响应格式的支持。

## 构建

Windows x64、.NET Framework 4.8。`build.ps1` 将程序编译到 `dist/`，`-Test` 可运行不需要账户或网络的接口测试。

---

# VRC Translate

VRC Translate is a Windows app for Japanese conversations in VRChat. It translates typed text, recordings, and screenshots into Japanese and displays Japanese and romaji in separately copyable fields.

- Accepts Chinese, Japanese, and Japanese romaji. A conversation premise can guide the tone.
- Saves glossary entries and translation rules.
- Supports speech recognition, screenshot OCR, and Japanese playback.
- Users copy and send translations themselves.

VRC Translate is an independent project and is not affiliated with VRChat. The source code is licensed under the MIT License.

## Getting started

1. Download the Windows x64 ZIP from GitHub **Releases**, extract it, and run `VRChatTranslator.exe`.
2. In **Settings (设置) → Text translation (文字翻译)**, enter your compatible provider's full endpoint URL, model name, and API key if required. A local endpoint that does not require authentication can use a blank key.
3. Configure speech recognition, screenshot OCR, and Japanese playback separately as needed. For playback, also enter a voice supported by your speech model.

| Feature | Compatible endpoint |
| --- | --- |
| Text translation | `/v1/chat/completions`, with a model that can return the JSON requested in the prompt |
| Speech recognition | `/v1/audio/transcriptions`, with WAV upload and a text response |
| Screenshot OCR | `/v1/chat/completions`, with PNG image input support |
| Japanese playback | `/v1/audio/speech`, with a WAV audio response |

The app sends the current Japanese text to the configured speech endpoint when you click the speaker. Use HTTPS for remote endpoints. HTTP is allowed for local loopback addresses. Compatibility depends on how the provider implements the request and response formats above.

## Build

Windows x64 and .NET Framework 4.8 are required. `build.ps1` builds the app into `dist/`. The `-Test` switch runs protocol tests without an account or network connection.
