# VRChat Live Translator

Read translated conversations on a **SteamVR wrist panel**, reply through **VRChat Chatbox or synthesized speech**, and **translate signs and menus** without leaving VR.

**[Download for Windows](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)** · [Setup](#get-started) · [日本語](#日本語) · [简体中文](#简体中文) · [Contributors](#contributors)

> **One DeepSeek API key. A few minutes to set up.**
> Translation requires a working API. With a DeepSeek key and some credit, paste the key and click **Test**. The app fills in the rest. The same key covers text translation, speech recognition, screenshot OCR, and Stella playback in supported languages.

![VRChat Live Translator SteamVR wrist panel with a sample English–Japanese conversation and bilingual captions](docs/vrchat-live-translator.png)

## What you can do

1. **Translate text both ways.** Pick two languages and type or paste on either side. You can let the app detect the language on one side, swap directions, or turn on automatic translation and copying.
2. **Translate what you say.** Record from the desktop or with a controller shortcut. Check the transcript and translation before sharing it.
3. **Follow conversations.** Listen to VRChat, another program, or an audio device. Read the original and translation together. A local audio check helps you tell whether the app is picking up sound. Speaker labels help when people take turns.
4. **Translate screenshots.** On desktop, select a region of the screen. In VR, capture the full view after a three-second countdown or hold the trigger to select an area and release it to capture. See translated text over the original image, switch between images, or read the full result as text. You can save the images or display the translation directly in your VR view.
5. **Choose how things are translated.** Edit the VRChat glossary, review AI-suggested terms, save rules for different languages, set a temporary tone, or ask for a single line to sound more polite.
6. **Read, listen, or send.** Show Japanese readings and copy romaji separately. Play supported languages with Stella, copy a result, send it to the VRChat Chatbox, or send synthesized speech through a virtual microphone, with optional automatic sending.
7. **Use the wrist panel and history.** The app has its own SteamVR wrist panel. You can record, capture, copy, and review earlier results in VR, and also browse history on desktop and customize supported shortcuts.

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
| Speech recognition | **$0.116 per hour** of submitted audio. **$0.058** at the current limited-time rate. |
| Voice playback or sending | **$0.045 per 1,000 billable characters**. About **$0.023** at the current limited-time rate. |

Prices checked November 29, 2026. The weekly example uses the November 27 exchange rate. [DeepSeek prices](https://api-docs.deepseek.com/quick_start/pricing/) · [Exchange rates](https://www.chinamoney.com.cn/english/bmkcpr/index.html?tab=2)

## Get started

1. Download the Windows x64 ZIP from the **[latest release](https://github.com/Karma114514/VRChat-Live-Translator/releases/latest)**. Extract the folder and run **VRChatTranslator.exe**.
2. Choose your language. Get a key from the [DeepSeek Platform](https://platform.deepseek.com/api_keys), paste it on the API page, and click **Test**.
3. Choose two translation languages and try a short sentence. Pick a microphone or listening source when you need one.

**For VR**, start SteamVR and enable **VR Overlay**. Follow the in-headset calibration the first time you use VR screenshots. Enable OSC in VRChat for Chatbox sending, or set up a dedicated virtual cable for voice sending.

**Windows and privacy.** The app needs Windows x64 and .NET Framework 4.8. On older Windows builds, listening uses a playback device and may pick up other apps on the same device. The app keeps your key locally and sends the text, audio, or image being processed to your configured provider. Custom APIs are under **Settings → Custom APIs**. [Windows audio capture](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) · [VB-CABLE by VB-Audio](https://www.vb-cable.com/)

Independent project, MIT license. [Changelog](CHANGELOG.md) · [Third-party notices](THIRD-PARTY-NOTICES.txt)

---

# 日本語

SteamVR の手首パネルで VRChat の会話を字幕で読み、チャットボックスや合成音声で返事ができます。VR に入ったまま看板やメニューも翻訳できます。

[English](#vrchat-live-translator) · **日本語** · [简体中文](#简体中文) · [開発協力](#contributors)

> **DeepSeek API キーは1つ。設定は数分。**
> 翻訳には API の設定が必要です。DeepSeek API キーと利用可能な残高があれば、キーを貼り付けて接続をテストするだけです。同じキーでテキスト翻訳、音声認識、画像の文字認識、対応言語の Stella 読み上げを使えます。

## できること

1. **テキスト翻訳。** 2つの言語を選び、どちら側にも入力や貼り付けができます。片側の言語を自動検出したり、翻訳方向を入れ替えたり、自動翻訳や訳文の自動コピーを設定したりできます。
2. **自分の声を翻訳。** デスクトップやコントローラーから録音し、認識された文と訳文を確認してから共有できます。
3. **相手の会話を翻訳。** VRChat、ほかのアプリ、または再生デバイスの音声を聞き取り、原文と訳文を並べて表示します。音量チェックと話者ラベルも使えます。
4. **スクリーンショット翻訳。** デスクトップでは画面の一部を選びます。VR では3秒後に全画面を撮るか、トリガーで範囲を囲んで離すと撮影できます。元の画像に訳文を重ねて表示し、原画像と翻訳画像を切り替えたり、結果をテキストで読んだりできます。画像の保存や、VR の視界内への表示もできます。
5. **訳し方を調整。** VRChat 用語集を編集したり、AI が提案した用語を確認したりできます。言語別のルールを保存したり、その場で口調を指定したり、訳した一文を丁寧に言い換えたりできます。
6. **ふりがな、読み上げ、送信。** 日本語のふりがなを表示し、ローマ字だけをコピーできます。Stella で読み上げたり、VRChat のチャットボックスや仮想マイクに訳文を送ったりできます。音声の自動送信も選べます。
7. **手首パネルと履歴。** 内蔵の SteamVR パネルから録音、撮影、コピーができ、VR とデスクトップの両方で履歴を確認でき、対応するショートカットも変更できます。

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
2. 表示言語を選び、[DeepSeek Platform](https://platform.deepseek.com/api_keys) で発行したキーを API の画面に貼り付けてテストします。
3. 2つの言語を選び、短い文を翻訳してみます。マイクや聞き取りの音源は必要に応じて設定できます。

**VR で使う場合**は、SteamVR の起動中に VR オーバーレイを有効にします。VR のスクリーンショットは初回にヘッドセット内で調整します。チャットボックス送信には VRChat の OSC、音声送信には専用の仮想オーディオケーブルが必要です。

**動作環境とプライバシー。** Windows x64 と .NET Framework 4.8 が必要です。古い Windows では再生デバイス経由で聞き取るため、同じデバイスを使うほかのアプリの音が入る場合があります。キーは端末に保存され、処理する文章・音声・画像は設定したサービスに送信されます。設定から別の互換 API も使えます。[Windows の音声キャプチャ](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) · [VB-Audio の VB-CABLE](https://www.vb-cable.com/)

独立プロジェクト、MIT ライセンス。[更新履歴](CHANGELOG.md) · [サードパーティーの表記](THIRD-PARTY-NOTICES.txt)

---

# 简体中文

在 SteamVR 手腕面板上看 VRChat 对话的双语字幕，可以用游戏聊天框或合成语音回复。看到看不懂的路牌、菜单，也可以直接在 VR 里截图翻译。

[English](#vrchat-live-translator) · [日本語](#日本語) · **简体中文** · [贡献者](#contributors)

> **一把 DeepSeek API 密钥，几分钟配好。**
> 翻译必须配置可用的 API。手上有 DeepSeek 密钥和可用余额时，粘贴密钥、点「测试」就行。文字翻译、语音识别、截图识字和支持语言的 Stella 朗读都用这把密钥。

## 能做什么

1. **双向文字翻译。** 选好两种语言，两边都能输入或粘贴。也可以让一侧自动识别语言、交换翻译方向，或开启自动翻译和自动复制。
2. **翻译自己说的话。** 用桌面按钮、键盘或手柄开始录音。先看识别出的原话和译文，再决定怎么发。
3. **听译其他玩家。** 可以只听 VRChat、指定程序或某个播放设备。原文和译文一起显示，可检查有没有声音，也能看说话人标签。
4. **截图翻译。** 桌面上可以框选屏幕。VR 里可以倒计时 3 秒后截全屏，也可以按住扳机框选、松手截图，识字后翻译。译文会显示在原图对应区域。可以切换原图和译图、查看文字版、保存图片，或在 VR 视野内显示译图。
5. **指定怎么翻。** 可以编辑 VRChat 术语库、查看 AI 建议、保存不同语言的翻译习惯、临时调整口气，或者把刚翻好的一句改得更礼貌。
6. **朗读和发送。** 日语可看假名、单独复制罗马字。支持的语言可以点喇叭朗读。译文可复制粘贴、发送到游戏聊天框，也能通过虚拟麦克风发送合成语音，可选自动发送。
7. **手腕面板和历史。** 通过内置 SteamVR 面板录音、截图和复制。桌面和 VR 都可以查看之前的结果，也支持更改快捷键。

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
2. 选好界面语言，在 API 页粘贴从 [DeepSeek 开放平台](https://platform.deepseek.com/api_keys) 申请的密钥，点「测试」。
3. 选两种语言，先翻一句短句。麦克风和听译来源可以用到时再设置。

**在 VR 里用**要先开 SteamVR，再启用「VR 覆盖层」。第一次在头显里截图翻译时，跟着面板校准。在游戏里开启 OSC 才能直接发到聊天框。要把译文当作语音发送，还需配置专用虚拟声卡。

**系统和隐私。** 需要 Windows x64 和 .NET Framework 4.8。较旧的 Windows 版本可按播放设备听译，同一个设备上的其他应用声音也可能被采集。密钥保存在本机，需要翻译的文字、音频或截图会发给你配置的服务。其他兼容 API 可在「设置 → 自定义接口」中配置。[Windows 音频捕获](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) · [VB-Audio 的 VB-CABLE](https://www.vb-cable.com/)

独立项目，使用 MIT 许可证。[更新记录](CHANGELOG.md) · [第三方声明](THIRD-PARTY-NOTICES.txt)

---

## Contributors

| Contributor | Role |
| --- | --- |
| [Karma114514](https://github.com/Karma114514) | Project owner, product design, headset testing · プロジェクト管理、設計、実機テスト · 项目维护、功能设计、头显实测 |
| [GPT (OpenAI Codex)](https://github.com/codex) | AI-assisted development, testing, and documentation · 開発、テスト、文書作成を支援 · 协助开发、测试和文档编写 |
