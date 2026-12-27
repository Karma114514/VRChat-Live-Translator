# VRChat Live Translator

**简体中文** · [English](#english) · [日本語](#日本語) · [更新记录](CHANGELOG.md)

**在 VRChat 里看懂对方说的话，用自己的语言接着聊。** 对方的双语字幕显示在视野下方，你准备发送的回复留在上方。想回看刚才那句话时，抬手就能找到记录。在桌面上也能直接翻译文字、语音和截图。

**[下载 Windows 安装程序 · install.exe](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest/download/install.exe)**　|　[免安装 ZIP 版](https://github.com/Karma114514/VRChat-Live-Translator/releases/download/v0.4.98/VRCTranslate-v0.4.98-win-x64.zip)　|　[版本说明和 SHA-256 校验文件](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)

Windows x64 · .NET Framework 4.8 · 桌面可独立使用 · 头显内功能需要 SteamVR

![电影式双语字幕，下方是对方刚说的话，上方是等待你确认的回复](docs/vrchat-live-translator.png)

*示例对话，取自 v0.4.87 的界面预览。*

<details>
<summary>查看桌面翻译窗口与 SteamVR 腕上面板</summary>

![桌面双向翻译，原文和译文并排显示](docs/desktop-workspace.png)

![腕上面板中的双语听译记录](docs/steamvr-wrist-panel.png)

</details>

## 第一次使用

1. **安装。** 打开 `install.exe`，先选安装语言，再选安装位置和快捷方式。也可将 ZIP 完整解压，双击 `VRChatTranslator.exe`，保留旁边的 `speaker` 文件夹。两种方式任选一种。
2. **试译一句。** 确认界面语言，填入你自己的 [DeepSeek API 密钥](https://platform.deepseek.com/api_keys)，点击「试译」。使用默认服务只需一把可用且有余额的密钥。也可以在「设置 → 翻译服务」配置兼容接口。
3. **选择声音来源。** 录音选自己的麦克风，听译选 VRChat、指定程序或播放设备。现在跳过的功能，可在需要时补齐。按播放设备听译时，同一设备上其他程序的声音也可能被识别。
4. **进入 VR。** 启动 SteamVR，戴上头显，按腕上面板提示分别校准字幕和截图取景框。要把文字发到聊天框，请先在 VRChat 中打开 OSC。要把合成语音送入游戏，还需单独配置[虚拟声卡](https://www.vb-cable.com/)。

**升级**　请先退出旧版。安装版在原安装位置更新，ZIP 版建议解压到新目录。两种正式版共用当前 Windows 账户的本地设置。卸载程序保留这些设置。

## 聊天时怎么用

| 想做什么 | 操作 |
| --- | --- |
| 听懂对话 | 开启听译，选择双语、原文或译文。可以切换显示语言，回看历史。多人同时讲话时可能显示混声或未知说话人。 |
| 用手柄回复 | 按录音快捷键说话，看上方的待发送内容，确认、重说或取消。不同操作阶段可以复用同一手势。需要连续自动发送时，再主动打开对话模式。 |
| 直接说外语 | 在麦克风旁展开录音模式，选择「原话发送」。可选两种语言间自动识别或锁定其中一种。识别仍可能出错，建议发送前核对。 |
| 看懂告示和菜单 | 桌面框选或在 VR 中全屏、局部截图。对照原图和译图，复制或发送当前显示的文字。 |
| 调整译文风格 | 在「工具」管理翻译条件和术语库。内置的五条日常聊天条件可以单独修改或停用，自定义条件优先。 |

[**v0.4.98 有哪些变化**](https://github.com/Karma114514/VRChat-Live-Translator/releases/tag/v0.4.98)　桌面设置可以在主窗口内完成。听译遇到持续重叠的声音时，会减少把两个人的声音记成同一个人的情况。切换译文语言后，已经在处理的句子保留原来的目标语言。

## 语言和费用

| 支持的语言 | 文字翻译 | 听译输入 | 默认 Stella 朗读 |
| --- | :---: | :---: | :---: |
| 简体中文、繁体中文、日语、英语、韩语 | ✓ | ✓ | ✓ |
| 西班牙语、巴西葡萄牙语、俄语、德语、法语 | ✓ | ✓ | — |
| 粤语、意大利语、阿拉伯语、印地语、印度尼西亚语、越南语、泰语、土耳其语、马来语、菲律宾语、波兰语、匈牙利语 | — | ✓ | — |

最后一行支持作为听译来源，目标语言从前两行中选择。实际可用范围还取决于[识别服务](https://api-docs.deepseek.com/zh-cn/guides/asr/)和语音服务。

软件开源，外部 API 按用量计费，试译和服务测试也可能产生费用。以下为 2026 年 12 月 27 日查阅的 [DeepSeek 官方价格](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/)，折扣和时段可能变化。

| 用途 | 人民币参考费用 |
| --- | --- |
| Flash 文字翻译 | 每百万 token，未命中缓存的输入 1–2 元，输出 4–8 元 |
| 听译或录音识别 | 每个计费音频小时 0.39 元（限时价）或 0.78 元（刊例价），文字翻译另计 |
| 截图识字 | 按每张一页计算，100 张约 0.15 元，文字翻译另计 |
| 合成语音 | 每 1,000 个计费字符 0.15 元（限时价）或 0.30 元（刊例价） |

## 默认设置和隐私

- 安装包和 ZIP 都不含个人密钥、聊天记录或使用者的设置。密钥由 Windows 当前用户保护。启用功能后，相应的文字、音频或截图会交给你配置的服务处理。
- 桌面翻译、听译、说话人区分、截图、SteamVR 覆盖层和电影式字幕均保留。首次使用需要自行配置相应服务、设备和校准。
- 实验性本地截图识字、自动复制、自动发送和视野内自动展示截图默认关闭。安装程序不会安装音频驱动或改变系统默认设备。
- 此版本未做发布者数字签名。请从[官方仓库的 Releases](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest) 下载。用 PowerShell 运行 `Get-FileHash .\install.exe -Algorithm SHA256`，结果应与同页 `install.exe.sha256` 一致。

---

## English

[简体中文](#vrchat-live-translator) · **English** · [日本語](#日本語) · [Release notes](https://github.com/Karma114514/VRChat-Live-Translator/releases/tag/v0.4.98)

**Follow conversations in VRChat and reply in your own language.** Incoming subtitles sit below your pending reply. Check recent lines on your wrist, record with a controller, or use the desktop app without a headset.

**[Windows x64 installer](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest/download/install.exe)** · [Portable ZIP](https://github.com/Karma114514/VRChat-Live-Translator/releases/download/v0.4.98/VRCTranslate-v0.4.98-win-x64.zip) · [Checksums](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)

1. Run `install.exe` and pick your language in the first dialog. Choose the destination and shortcuts. For the portable version, extract the entire ZIP and run `VRChatTranslator.exe`. Both versions require .NET Framework 4.8.
2. Confirm your app language, enter your own [DeepSeek API key](https://platform.deepseek.com/api_keys) and select **Try a translation**. One funded key covers the default services. Compatible endpoints can be set under **Settings → Translation services**.
3. Choose the microphone for your replies and the audio source for listening. You can skip either step and finish it later. Capturing an output device may include other apps playing on that device.
4. For VR, start SteamVR and calibrate subtitles and the screenshot viewfinder separately. Enable OSC in VRChat for Chatbox delivery. Sending synthesized speech requires a separately configured [virtual audio cable](https://www.vb-cable.com/).

**Chat and screenshots.** Confirm, retry or cancel a reply with your controller. Gestures can be reused across distinct stages. Hands-free sending and original speech are optional. Review a screenshot in place, switch between the original and translation, then copy or send the displayed text. Five built-in chat preferences are editable and your own instructions take priority.

**Languages.** Text and listening support Simplified and Traditional Chinese, English, Japanese, Korean, Spanish, Brazilian Portuguese, Russian, German and French. The first five support Stella playback. Listening also accepts Cantonese, Italian, Arabic, Hindi, Indonesian, Vietnamese, Thai, Turkish, Malay, Filipino, Polish and Hungarian.

**Privacy and costs.** Supply your own credentials. Windows protects saved keys for the current user. Selected services receive the text, audio or images needed for the feature. Test requests can incur charges. See [DeepSeek pricing](https://api-docs.deepseek.com/quick_start/pricing/) and [process audio capture requirements](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/).

**Upgrades.** Close the previous version before updating. The installer keeps your settings, including after uninstall. It does not install audio drivers. Experimental local OCR and automatic sending start off. This release is unsigned. Check the SHA-256 file on the release page.

---

## 日本語

[简体中文](#vrchat-live-translator) · [English](#english) · **日本語** · [更新内容](https://github.com/Karma114514/VRChat-Live-Translator/releases/tag/v0.4.98)

**VRChat で相手の話を字幕で読み、自分の言葉で返事ができます。** 視界の下には相手の発言、その上には確認中の返信が表示されます。聞き逃した一言は手首のパネルで確認できます。デスクトップだけでも利用できます。

**[Windows x64 インストーラー](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest/download/install.exe)** · [ZIP 版](https://github.com/Karma114514/VRChat-Live-Translator/releases/download/v0.4.98/VRCTranslate-v0.4.98-win-x64.zip) · [チェックサム](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)

1. `install.exe` を起動し、最初の画面で「日本語」を選びます。インストール先とショートカットを確認してください。ZIP 版はフォルダーごと展開し、`VRChatTranslator.exe` を開きます。どちらも .NET Framework 4.8 が必要です。
2. 表示言語を確認し、ご自身の [DeepSeek API キー](https://platform.deepseek.com/api_keys)を入力して「試しに翻訳」を押します。標準の各機能には残高のあるキーを共用できます。互換サービスは設定で変更できます。
3. 返信に使うマイクと、聞き取りに使う音声ソースを選びます。スキップした機能は後から設定できます。再生デバイス全体を選ぶと、他のアプリの音声も入る場合があります。
4. VR では SteamVR を起動し、字幕と撮影枠をそれぞれ調整します。チャットボックスに送信する場合は VRChat の OSC を有効にしてください。合成音声を送るには別途[仮想オーディオケーブル](https://www.vb-cable.com/)の設定が必要です。

**返信と画像翻訳**　コントローラーから送信の確認、言い直し、キャンセルができます。操作の段階が違えば、同じボタン操作を割り当てられます。自動送信と原文送信は任意です。画像翻訳では原図と翻訳結果を切り替え、表示中の文章をコピーしたり送信したりできます。翻訳条件は標準の 5 項目を編集でき、自分で追加した条件が優先されます。

**対応言語**　中国語（簡体字・繁体字）、英語、日本語、韓国語、スペイン語、ポルトガル語（ブラジル）、ロシア語、ドイツ語、フランス語に対応しています。中国語、英語、日本語、韓国語は Stella で読み上げられます。聞き取りには広東語など上の表にある 12 言語も指定できます。

**料金とプライバシー**　API キーは Windows のユーザーごとに保護され、利用する機能に応じてテキスト、音声、画像が設定したサービスに送信されます。接続テストや試訳にも料金がかかる場合があります。[DeepSeek 公式料金表](https://api-docs.deepseek.com/quick_start/pricing/)をご確認ください。

**更新**　旧版を終了してから更新してください。アンインストール後も設定は残ります。音声ドライバーは自動でインストールされません。実験的なローカル OCR と自動送信は初期状態でオフです。このリリースは未署名です。配布ページの SHA-256 と照合してください。

---

## 从源码构建 / Build from source

在 Windows x64 上使用 PowerShell 和 .NET Framework 4.8。生成安装程序还需要 [NSIS 3.13 Unicode](https://nsis.sourceforge.io/Download)。发布脚本会运行测试，仅打包列表中的正式版运行文件。输出目录需为空。

```powershell
.\build.ps1 -Test
.\package.ps1 -MakeNSIS "C:\Program Files (x86)\NSIS\makensis.exe" -OutputDirectory .\dist\release
```

[MIT 许可证](LICENSE) · [第三方声明 / Third-party notices](THIRD-PARTY-NOTICES.txt) · [更新记录 / Changelog](CHANGELOG.md)

## 贡献者 / Contributors

| 贡献者 | 分工 |
| --- | --- |
| [Karma114514](https://github.com/Karma114514) | 项目维护、功能设计、头显实测 · Project owner, design and headset testing · 管理、設計、実機テスト |
| [GPT (OpenAI Codex)](https://github.com/codex) | 协助开发、测试和文档编写 · AI-assisted development, testing and documentation · 開発、テスト、文書作成の支援 |
