# VRChat Live Translator

**Follow VRChat conversations in your headset and reply in your own language.** Read bilingual subtitles in your field of view, check a reply before sending it, or turn on hands-free Chatbox replies. A built-in SteamVR wrist panel keeps recent conversations and screenshot translation within reach.

**[Download for Windows](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)** · [Setup](#get-started) · [日本語](#日本語) · [简体中文](#简体中文) · [Contributors](#contributors)

> **One DeepSeek API key. A few minutes to set up.**
> Translation requires a working API. With a DeepSeek key and some credit, paste the key and click **Try a translation**. The app fills in the rest. The same key covers text translation, speech recognition, screenshot OCR, and Stella playback in supported languages.

![Cinematic VR subtitles with a Japanese reply awaiting confirmation above the incoming bilingual conversation](docs/vrchat-live-translator.png)

*v0.4.87 UI preview with an example conversation. Your reply sits above the incoming subtitles.*

<details>
<summary>Desktop workspace and SteamVR wrist panel</summary>

![Desktop translation workspace in the Ivory theme with English and Japanese side by side](docs/desktop-workspace.png)

![SteamVR wrist panel showing bilingual listening history with the Chinese interface](docs/steamvr-wrist-panel.png)

</details>

[**New in v0.4.92**](https://github.com/Karma114514/VRChat-Live-Translator/releases/tag/v0.4.92) · Send speech as recorded text, use square VR framing and keep subtitles active while browsing settings.

## What you can do

1. **Cinematic subtitles and wrist history.** Follow incoming speech from VRChat, another program, or a playback device. Choose bilingual subtitles, original text, or translation, and calibrate their position, size, and opacity in the headset. The subtitles face you as you move them. Use the wrist panel to reread incoming conversation and open separate reply and screenshot histories.
2. **Controller replies and hands-free conversation.** Record and preview the translated reply in VR. Use customizable controller shortcuts to confirm, speak again, cancel, or revise a pending reply by voice. Enable **Conversation mode** to send translated Chatbox replies after each spoken turn, with optional synthesized voice output through a virtual audio cable.
3. **Screenshot translation.** Select an area on desktop or capture a full view or region in VR. Switch between the original and the image with translated text over it, read longer results as text, or save the images. You can also show the translated image in your VR view.
4. **Two-way translation on desktop.** Pick two languages and type or paste on either side. The focused pane expands, and history opens next to the window. Use optional automatic language detection, automatic copying, Japanese readings with copyable romaji, Stella playback, glossaries, and custom translation rules.

## Supported languages

| Languages | Text | Listen | Stella playback |
| --- | :---: | :---: | :---: |
| English, Japanese, Korean, Simplified Chinese, Traditional Chinese | ✓ | ✓ | ✓ |
| Spanish, Brazilian Portuguese, Russian, German, French | ✓ | ✓ | — |
| Cantonese, Italian, Arabic, Hindi, Indonesian, Vietnamese, Thai, Turkish, Malay, Filipino, Polish, Hungarian | — | ✓ | — |

The first two rows are the ten choices for text translation and listening output. You can listen to a language in the last row and translate it into any of those ten. A dash means the default setup doesn’t offer that feature. [DeepSeek speech recognition languages](https://api-docs.deepseek.com/guides/asr/)

## How much does it cost?

**DeepSeek charges by use, and even a busy week can cost very little.** I used the app heavily for a week and spent only a few yuan. For scale, CN¥3–5 is about **US$0.45–$0.75**. Your total depends on how much you use it.

| What you use | DeepSeek price in USD |
| --- | --- |
| Text translation with Flash | **$0.15–$0.30** per million uncached input tokens. **$0.60–$1.20** per million output tokens. |
| Screenshot OCR | About **$0.023 per 100 images**, if each counts as one page. Translation is billed separately. |
| Speech recognition | **$0.116 per hour** of submitted audio. **$0.058** at the limited-time rate when checked. |
| Voice playback or sending | **$0.045 per 1,000 billable characters**. About **$0.023** at the limited-time rate when checked. |

Prices checked November 29, 2026. The weekly example uses the November 27 exchange rate. [DeepSeek prices](https://api-docs.deepseek.com/quick_start/pricing/) · [Exchange rates](https://www.chinamoney.com.cn/english/bmkcpr/index.html?tab=2)

## Get started

1. Download the Windows x64 ZIP from the **[latest release](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)**. Extract the folder and run **VRChatTranslator.exe**.
2. Choose your language. Get a key from the [DeepSeek Platform](https://platform.deepseek.com/api_keys), paste it on the API page, and click **Try a translation**.
3. The trial uses your API balance. Set up your microphone and listening source, or skip them and configure them later.

**For VR**, start SteamVR and enable **VR Overlay**. The in-headset setup has separate calibration for subtitles and the screenshot viewfinder. Enable OSC in VRChat to send to Chatbox. For synthesized voice output, configure a dedicated virtual audio cable. Close any older copy of the app before opening this version.

In **VR Settings → General**, choose the language you speak and the language your replies should be translated into. If the app cannot confirm your spoken language, it asks you to try again. The recognition language under **Listening** applies only to incoming audio.

**Windows and privacy.** The app needs Windows x64 and .NET Framework 4.8. On older Windows builds, listening uses a playback device and may pick up other apps on the same device. The app keeps your key locally and sends the text, audio, or image being processed to your configured provider. Custom APIs are under **Settings → Custom APIs**. [Windows audio capture](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) · [VB-CABLE by VB-Audio](https://www.vb-cable.com/)

Independent project, MIT license. [Changelog](CHANGELOG.md) · [Third-party notices](THIRD-PARTY-NOTICES.txt)

---

# 日本語

**VRChat の会話を視界内の字幕で読み、自分の言葉で返事を。** 訳文を確認してから送信する方法と、話すたびに送信する会話モードを選べます。SteamVR の手首パネルから、聞き取った会話の履歴やスクリーンショット翻訳を開けます。

[English](#vrchat-live-translator) · **日本語** · [简体中文](#简体中文) · [開発協力](#contributors)

> **DeepSeek API キーは1つ。設定は数分。**
> 翻訳には API の設定が必要です。DeepSeek API キーと利用可能な残高があれば、キーを貼り付けて「試しに翻訳」を押すだけです。同じキーでテキスト翻訳、音声認識、画像の文字認識、対応言語の Stella 読み上げを使えます。

[**v0.4.92 の変更点**](https://github.com/Karma114514/VRChat-Live-Translator/releases/tag/v0.4.92) · 認識した原文の送信、正方形の自動撮影範囲、設定中の字幕表示に対応しました。

## できること

1. **視界内字幕と手首パネル。** VRChat、ほかのアプリ、または再生デバイスから会話を聞き取ります。原文と訳文、原文のみ、訳文のみを選べます。字幕の位置・大きさ・不透明度はヘッドセット内で調整でき、位置を変えると字幕がこちらを向きます。聞き取った会話、自分の返事、撮影結果は手首パネルから見返せます。
2. **コントローラーで返信。** 録音して訳文を確認し、設定したショートカットで送信、言い直し、取り消し、音声での修正ができます。会話モードをオンにすると、発話ごとに訳文をチャットボックスへ送信します。仮想オーディオケーブルを設定すれば合成音声も送れます。
3. **スクリーンショット翻訳。** デスクトップの範囲撮影に加え、VR の全画面・範囲撮影にも対応します。原画像と訳文を重ねた画像の切り替え、テキスト表示、画像保存、VR の視界内への表示ができます。
4. **デスクトップの双方向翻訳。** どちらの欄にも入力や貼り付けができ、使っている欄が広がります。履歴はウィンドウの横に開きます。自動言語検出、訳文の自動コピー、ふりがな、ローマ字のコピー、Stella 読み上げ、用語集と翻訳ルールも使えます。

## 対応言語

| 言語 | テキスト翻訳 | 聞き取り | Stella 読み上げ |
| --- | :---: | :---: | :---: |
| 英語、日本語、韓国語、簡体字中国語、繁体字中国語 | ✓ | ✓ | ✓ |
| スペイン語、ブラジルポルトガル語、ロシア語、ドイツ語、フランス語 | ✓ | ✓ | — |
| 広東語、イタリア語、アラビア語、ヒンディー語、インドネシア語、ベトナム語、タイ語、トルコ語、マレー語、フィリピノ語、ポーランド語、ハンガリー語 | — | ✓ | — |

聞き取った内容は上2行の10言語に翻訳できます。「—」は既定の設定で使えない機能です。[DeepSeek 音声認識の対応言語](https://api-docs.deepseek.com/guides/asr/)

## 料金の目安

**使った分だけの料金なので、よく使う週でも少額で済むことがあります。** 私は1週間かなり使いましたが、かかったのは数元でした。3〜5元なら、日本円で **約70〜120円**です。

| 用途 | 日本円の目安 |
| --- | --- |
| テキスト翻訳（Flash） | 100万トークンあたり、キャッシュなしの入力 **約24〜48円**、出力 **約95〜190円**。 |
| 画像の文字認識 | 画像1枚を1ページとした場合、**100枚で約4円**。翻訳は別料金です。 |
| 音声認識 | 送信した音声1時間で **約19円**。確認時点の割引料金は **約9円**。 |
| 読み上げ・音声送信 | 課金対象1,000文字で **約7円**。確認時点の割引料金は **約4円**。 |

2026年11月29日に確認した DeepSeek の人民元価格と、11月27日の参考レートで計算しました。実際の請求額は利用量とアカウントの料金に応じて変わります。[DeepSeek 料金表](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/) · [参考為替レート](https://www.chinamoney.com.cn/english/bmkcpr/index.html?tab=2)

## 使い始める

1. **[最新リリース](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)**から Windows x64 版の ZIP をダウンロードし、フォルダーごと展開して **VRChatTranslator.exe** を起動します。
2. 表示言語を選び、[DeepSeek Platform](https://platform.deepseek.com/api_keys) で発行したキーを API の画面に貼り付けて「試しに翻訳」を押します。
3. お試し翻訳も利用量に含まれます。マイクや聞き取りの音源は必要に応じて設定できます。

**VR で使う場合**は、SteamVR の起動中に VR オーバーレイを有効にします。ヘッドセット内で字幕と撮影範囲を個別に調整できます。チャットボックスへの送信には VRChat の OSC、音声送信には専用の仮想オーディオケーブルが必要です。更新時は旧版を終了してから新版を起動します。

**VR 設定の「一般」**で、自分が話す言語と返信の翻訳先を選びます。話した言語を確認できなかった場合は、もう一度話してください。「聞き取り」の認識言語は相手の音声にだけ適用されます。

**動作環境とプライバシー。** Windows x64 と .NET Framework 4.8 が必要です。古い Windows では再生デバイス経由で聞き取るため、同じデバイスを使うほかのアプリの音が入る場合があります。キーは端末に保存され、処理する文章・音声・画像は設定したサービスに送信されます。設定から別の互換 API も使えます。[Windows の音声キャプチャ](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) · [VB-Audio の VB-CABLE](https://www.vb-cable.com/)

独立プロジェクト、MIT ライセンス。[更新履歴](CHANGELOG.md) · [サードパーティーの表記](THIRD-PARTY-NOTICES.txt)

---

# 简体中文

**戴着头显就能看懂 VRChat 对话，也能用自己的语言回复。** 双语字幕直接出现在视野里，回复可以看完再发，也可以开启对话模式，说完一句就自动发送。手腕面板随时可以翻看刚才的聊天、回复或截图结果。

[English](#vrchat-live-translator) · [日本語](#日本語) · **简体中文** · [贡献者](#contributors)

> **一把 DeepSeek API 密钥，几分钟配好。**
> 翻译必须配置可用的 API。手上有 DeepSeek 密钥和可用余额时，粘贴密钥、点「试译」就行。文字翻译、语音识别、截图识字和支持语言的 Stella 朗读都用这把密钥。

[**v0.4.92 更新说明**](https://github.com/Karma114514/VRChat-Live-Translator/releases/tag/v0.4.92) · 麦克风旁可选原话发送，VR 全屏自动取景改为正方形，浏览设置时可继续听译和查看字幕。

## 能做什么

1. **视野内字幕和手腕记录。** 可以听译 VRChat、指定程序或某个播放设备。字幕可选双语、原文或译文，位置、大小和不透明度都能在头显内校准，移动后会转向你。手腕面板可回看听译，并分别查看自己的回复和截图记录。
2. **手柄回复和对话模式。** 用手柄录音，在视野内看译文。确认发送、重说、取消，以及用语音修改当前译文，都能绑定快捷键。开启对话模式后，说完一句就自动发到 VRChat 聊天框。配置虚拟声卡后，也可以选用合成语音发送。
3. **截图翻译。** 桌面可以框选，VR 可以截全屏或按住扳机框选。可以查看叠在原图上的译文、切换原图和译图、看完整文字、保存图片，或在 VR 视野内显示译图。
4. **桌面双向翻译。** 两侧都能输入或粘贴，聚焦的一侧会展开，历史从窗口旁边打开。支持自动识别语言、自动复制、日语假名和罗马字、Stella 朗读、术语库和自定义翻译条件。

## 支持哪些语言

| 语言 | 文字翻译 | 听译该语言 | 内置 Stella 朗读 |
| --- | :---: | :---: | :---: |
| 英语、日语、韩语、简体中文、繁体中文 | ✓ | ✓ | ✓ |
| 西班牙语、巴西葡萄牙语、俄语、德语、法语 | ✓ | ✓ | — |
| 粤语、意大利语、阿拉伯语、印地语、印度尼西亚语、越南语、泰语、土耳其语、马来语、菲律宾语、波兰语、匈牙利语 | — | ✓ | — |

最后一行也能听译，译文可选前两行中的任意一种语言。「—」表示默认配置下暂无该功能。[DeepSeek 语音识别语言列表](https://api-docs.deepseek.com/zh-cn/guides/asr/)

## 大概要花多少钱？

**DeepSeek 按用量收费，经常用也可以只花一点钱。** 我连续高强度用了一周，DeepSeek API 只花了 **几块钱人民币**。每个人的用量不同，以自己的账单为准。

| 用途 | 人民币价格 |
| --- | --- |
| 文字翻译（Flash） | 每百万 token，未缓存的输入 **1–2 元**，输出 **4–8 元**。 |
| 截图识字 | 每张算一页时，**100 张约 0.15 元**。翻译费用另计。 |
| 语音识别 | 实际送去识别的音频每小时 **0.78 元**，核对时限时价 **0.39 元**。 |
| 朗读或语音发送 | 每 1,000 个计费字符 **0.30 元**，核对时限时价 **0.15 元**。 |

价格于 2026 年 11 月 29 日核对。[DeepSeek 官方价格](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/)

## 怎么开始

1. 从 **[最新版本](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)** 下载 Windows x64 ZIP，完整解压，打开 **VRChatTranslator.exe**。
2. 选好界面语言，在 API 页粘贴从 [DeepSeek 开放平台](https://platform.deepseek.com/api_keys) 申请的密钥，点「试译」。
3. 试译会计入 API 用量。麦克风和听译来源可以现在配置，也可以跳过，之后配好再用。

**在 VR 里用**要先开 SteamVR，再启用「VR 覆盖层」。字幕和截图取景框在头显内分别校准。直接发到聊天框需要在 VRChat 开启 OSC，发送合成语音需要配置专用虚拟声卡。升级时先退出旧版，再打开新版。

在 **VR 设置 → 通用** 里选好你说的语言和回复要翻译成的语言。如果未能确认你说的是主语言，软件会提示重说。「听译」里的识别语言只用于对方的声音。

**系统和隐私。** 需要 Windows x64 和 .NET Framework 4.8。较旧的 Windows 版本可按播放设备听译，同一个设备上的其他应用声音也可能被采集。密钥保存在本机，需要翻译的文字、音频或截图会发给你配置的服务。其他兼容 API 可在「设置 → 自定义接口」中配置。[Windows 音频捕获](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) · [VB-Audio 的 VB-CABLE](https://www.vb-cable.com/)

独立项目，使用 MIT 许可证。[更新记录](CHANGELOG.md) · [第三方声明](THIRD-PARTY-NOTICES.txt)

---

## Contributors

| Contributor | Role |
| --- | --- |
| [Karma114514](https://github.com/Karma114514) | Project owner, product design, headset testing · プロジェクト管理、設計、実機テスト · 项目维护、功能设计、头显实测 |
| [GPT (OpenAI Codex)](https://github.com/codex) | AI-assisted development, testing, and documentation · 開発、テスト、文書作成を支援 · 协助开发、测试和文档编写 |
