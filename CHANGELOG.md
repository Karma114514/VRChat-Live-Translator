# 更新记录 · Changelog

本页按主要功能记录项目演变。历史预览来自当时保留的 Windows 构建，GitHub 归档使用实际上架日期。当前下载以最新版本为准。

These milestones summarize the project’s development. Historical previews come from retained Windows builds. GitHub records the actual dates on which archives are published. Use the latest release for normal use.

## v0.4.98 · 安装向导与多人听译 / Windows installer and live conversation

### 简体中文

- **新增 Windows 安装向导。** 打开 `install.exe` 后先选择语言，默认选中简体中文。支持 10 种界面语言，可选安装目录、桌面和开始菜单快捷方式。每位用户独立安装，升级和卸载保留配置。免安装 ZIP 同步提供。
- **听译和字幕。** 多人持续同时说话时，混声片段不再用于更新某一个人的声音特征。减少说话人识别的音频复制。听译中切换目标语言，无需中断采集，正在处理的句子保留原方向。迟到的旧句仍只补回记录。
- **翻译条件和术语。** 新增五条可编辑的日常聊天条件，用户条件优先。听译按当前语言方向使用术语，减少无关词条干扰。
- **设置和快捷键。** 桌面设置在主窗口内打开。多个服务配置一起保存，减少听译重连。桌面和腕上面板都能按操作阶段分配手柄快捷键，录音与确认发送可以共用手势。
- **截图和手腕交互。** 改善截图工具栏的边缘显示。腕上面板在视线移开、淡出时减少拦截游戏输入。

### English

The Windows installer starts with a choice of ten languages. A portable ZIP is also available. This version reduces temporary audio allocations, keeps sustained overlapping voices out of individual speaker profiles and applies language changes to new speech. It also adds five editable chat preferences, direction-aware glossary matching, in-window settings, grouped service updates and stage-aware controller shortcuts.

### 日本語

インストーラーの最初の画面で 10 言語から選べます。ZIP 版も引き続き配布します。複数人の声が重なった区間を個人の声の特徴に反映しにくくし、音声処理時の一時メモリを削減しました。聞き取りを続けながら翻訳先を切り替えられます。会話向けの翻訳条件、言語の組み合わせに応じた用語の照合、メイン画面内の設定、操作段階ごとのボタン割り当てにも対応しました。

## v0.4.92 · VR 截图与原话发送 / VR capture and original speech

### 简体中文

- **VR 框选更流畅。** 拖动时只重绘变化的边框。全屏自动取景改为正方形，保留手动指定的宽高。原位工具栏移到画面上方，减少图片拦截点击的情况。
- **截图结果直接操作。** 桌面截图前立即隐藏主窗口。切换原图或译图后，可复制或发送对应文字。识字位置不完整时仍在选区内显示译文。发送时若排版换行导致超限，会尝试合并换行，仍超过 144 个字符则提示，不会截断。
- **录音可选原话发送。** 在麦克风旁展开录音模式，可在两种已选语言间自动检测或锁定一种。默认仍为翻译后发送。改善日语短句、姓名及语种标记冲突的处理。
- **调整设置时继续对话。** 普通 VR 设置页面保留听译、字幕和手柄快捷键。编辑按键时暂停快捷键触发，校准时优先显示预览。

下载 **VRCTranslate-v0.4.92-win-x64.zip**，完整解压后运行 **VRChatTranslator.exe**。升级时先退出旧版。发送文字需在 VRChat 开启 OSC。

### English

- **VR capture.** Dragging a selection redraws only its borders. Automatic full-view framing is now square. Explicit width and height settings are preserved. The toolbar sits above the image to reduce pointer conflicts.
- **Screenshot actions.** The desktop window hides before capture. Switch images to copy or send the original or translated text. Unplaced translations stay in the selection. Extra OCR line breaks are folded when necessary. Messages over 144 characters are blocked without truncation.
- **Send as spoken.** Open the microphone menu to send the transcript in either selected language or lock one language. Sending a translation remains the default. Improved checks for Japanese names, short replies and conflicting language tags.
- **Keep talking in settings.** Listening, subtitles and shortcuts remain available while browsing ordinary VR settings. Key assignment and calibration retain their input safeguards.

Extract the entire **VRCTranslate-v0.4.92-win-x64.zip** archive and run **VRChatTranslator.exe**. Exit the previous version before upgrading. Enable OSC in VRChat to send text.

### 日本語

- VR の範囲選択では枠線だけを描き直します。全画面の自動撮影範囲は正方形になり、幅と高さを両方指定した設定は維持されます。操作ボタンは画像の上に移動しました。
- デスクトップ撮影の前にメイン画面を隠します。原画像と翻訳画像を切り替えて、表示中の文章をコピーまたは送信できます。
- マイク横のメニューから、認識した原文をそのまま送信できます。選択した二言語の自動判定と一言語への固定に対応します。初期設定では引き続き訳文を送信します。
- 通常の VR 設定画面でも、聞き取り、字幕、コントローラーのショートカットを利用できます。

**確認状況 / Verification / 验证范围** — 1,097 automated checks passed, including local OSC loopback. Headset interaction and intermittent selection tilt still need in-game confirmation. 已通过 1,097 项自动化检查，含本机 OSC 回环。头显交互及偶发取景倾斜仍待游戏内确认。

## v0.4.87 · 首次试译、VR 回复与稳定性 / Setup, VR replies and stability

### English

Download **VRCTranslate-v0.4.87-win-x64.zip**, extract the entire folder and run **VRChatTranslator.exe**. Translation requires a working API. Your first test translation counts toward usage.

- Try a sentence during setup. If a request fails, keep your text and retry. Skipped audio features stay unavailable until configured.
- Recover a failed VR reply without sending an already submitted Chatbox message twice.
- Reduce idle CPU use and memory retained after screenshot OCR. Keep scrolling, selection and Japanese readings responsive.
- Reconnect briefly interrupted listening sources without switching devices. Cancel stalled speech and glossary requests without waiting for network cleanup on the UI thread.

### 日本語

Windows x64 用の ZIP を展開し、フォルダー内の **VRChatTranslator.exe** を起動してください。翻訳には API が必要です。初回のお試し翻訳も利用量に含まれます。

- 初期設定で短い文を試せます。失敗しても入力した文を残したまま再試行できます。音声機能は設定後に使えます。
- VR で返信をやり直す際、送信済みのチャットを二重に送らないようにしました。
- 待機中の CPU 使用率と、スクリーンショットの文字認識後に残るメモリを削減しました。
- 聞き取りが一時的に途切れたときは同じ音源に再接続します。読み上げや用語検索のキャンセル時に画面が固まる問題も改善しました。

### 简体中文

下载 Windows x64 压缩包，完整解压后运行 **VRChatTranslator.exe**。翻译需要可用的 API，首次试译也会计入用量。

- 初次设置时可以直接试译，失败后保留输入并支持重试。跳过的音频功能可稍后配置。
- VR 回复失败后可继续处理，避免重复发送已经提交的聊天文字。
- 降低主窗口待机 CPU 占用和截图识字后的内存占用，保留滚动、选字和日语注音。
- 听译短暂断开时重连原来源。取消卡住的朗读或术语检索时，界面无需等网络清理结束。

## v0.4.83 · 多人实时听译 / Live listening in group conversations

- 听译会复核可能把同一句话切开的换人判断，减少句中停顿或语气变化造成的断句。明确停顿和证据不足的接话仍按原有方式处理。继续使用现有的听译 API 配置。
- 实时字幕优先显示新发言。迟到的旧翻译只补到听译历史的原位置，读到一半的当前字幕不会被它顶掉。
- 改善首次配置和跳过时的提示。桌面和 VR 都会说明被跳过的功能需要完成哪些设置。
- 日语罗马字复制使用小写英文字母和空格，方便直接粘贴到聊天框。

- Live listening checks uncertain speaker changes against the surrounding audio to reduce cuts within an utterance. Clear pauses and uncertain cases retain the existing behavior. Your current listening API setup still works.
- Live captions prioritize newer speech. A late translation fills its original place in listening history while the current caption stays on screen.
- Setup and disabled features show what still needs to be configured on desktop and in VR.
- Copied Japanese romaji uses lowercase Latin letters and spaces for easy pasting into Chatbox.

## v0.4.73 · 输入焦点与 VR 语音语言 / Typing focus and VR speech languages

- 自动译文出现时保留当前输入框的焦点、光标和选区。
- VR 麦克风使用「主语言」，回复使用「翻译语言」。听译的语种设置仅用于传入的音频。语种不符或无法确认时，软件会提示重说。
- 修复交换桌面语言栏后，VR 设置显示主语言和翻译语言对调的问题。

- Automatic results preserve the active editor, its caret, and its text selection.
- VR microphone replies use the selected primary language and translate only into the selected target. The listening language applies to incoming audio. If the spoken language cannot be confirmed, the app asks you to try again.
- Fixed swapped primary and target labels in VR settings after swapping the desktop panes.

## v0.4.72 · 视野内字幕与手柄回复 / Cinematic subtitles and controller replies

本次公开版包含 v0.4.64 之后的本地更新。This release includes the changes made since the public v0.4.64 release.

- **视野内字幕。** 来话显示在下方，待确认的回复显示在上方。双语、原文和译文的选择与手腕面板同步。字幕可以整组调整位置、大小和不透明度，移动后会转向头显。
- **手柄回复。** 新增确认发送、重说、取消和可选的语音修改译文快捷键。同一个键可以分别绑定单击和双击。开启对话模式后可自动发聊天框，或同时发送合成语音。每次发言单独截取，并减少听译回漏误触发录音的情况。
- **手腕面板与设置。** 来话、自身回复和截图结果分别回看。语言、麦克风等多选项控件使用带图标翻页的抽屉。字幕和截图取景框有各自的校准步骤。
- **桌面工作区。** 聚焦的一侧展开，结果出来后自动聚焦译文。进程从主屏幕中心放大打开。修复了桌面手柄快捷键弹窗报错、聚焦切换时残留色块，以及头显里的字幕朝向问题。

- **Cinematic subtitles.** Incoming speech appears below the pending reply. Bilingual, original, and translated views stay in sync with the wrist panel. Adjust the subtitle group’s position, size, and opacity. The panels face the headset as they move.
- **Controller replies.** Customize confirmation, repeat, cancel, and optional voice revision shortcuts. A button can handle both single and double presses. Conversation mode can automatically send Chatbox replies and optionally send synthesized voice. Individual utterances are captured separately to reduce carryover and false triggers from playback.
- **Wrist workspace and setup.** Find incoming conversations, your own replies, and screenshots in separate views. Language and microphone choices use drawers with icon paging. Subtitles and the screenshot viewfinder have separate calibration steps.
- **Desktop workspace.** The focused pane expands, and new results move focus to the translation. The window opens with a centered zoom on the primary display. Fixed the controller shortcut dialog, leftover paint during focus changes, and VR subtitle orientation.

## v0.4.64 · 截图翻译与多语言界面 / Screenshot translation and localization

- VR 全屏和局部截图保留原图，在文字区域内显示译文，支持原图与译图切换、转文本、保存和继续截图。
- 视野内显示适用于全屏和局部截图。移动或转向时关闭视野内结果，手腕面板和历史仍可查看。
- 修复桌面全屏应用中的框选操作，改进截图语言识别，以及桌面和 VR 的多语言布局。
- 改进固定听译语言过滤与本地语音增强，修复有读音标注时正文无法编辑的问题。

- Full-view and region screenshots preserve the original and render translated text inside detected regions. Switch images, read the text, save results, or take the next capture.
- In-view results support both capture modes and dismiss on movement or turning while preserving the wrist result and history.
- Improved desktop region capture over full-screen apps, screenshot language detection, and localized layouts on desktop and in VR.
- Improved fixed-source listening filters and added local speech enhancement. Fixed text editing with pronunciation guides visible.

## v0.4.52 · 桌面与听译更新 / Desktop and Listen update

- 听译移到双框下方，识别语言、音量指示、开关和设置集中在一行。修复部分指定程序有声音却无法听译的问题。
- 日语假名、罗马字和其他语言的读音可选中和复制。点击正文时保留读音及位置，修复部分汉字缺少拼音的问题。
- 术语检索按主题整理候选词，支持全选导入和逐条删除。改进翻译条件的应用和校验。
- 优化窗口缩放、启动和弹窗过渡，修复覆盖层有时阻碍 SteamVR 退出的问题。
- Listen now sits below the translation panes, with source language, audio level, toggle, and settings in one row. Fixed audio capture for some selected apps.
- Kana, romaji, and other pronunciation guides can be selected and copied. They stay visible and in place when editing. Fixed missing pinyin for some characters.
- Glossary search groups suggestions by topic and supports bulk import and individual deletion. Improved how translation rules are applied and checked.
- Smoothed resizing, startup, and dialogs. Fixed an issue that could keep SteamVR from closing while the overlay was active.

## v0.4.44 · 正式版首发 / First stable release

- 听译加入独立的本地音量检查，并区分等待程序、已连接无声、检测到声音和 API 失败。
- 优化语言下拉、翻译选项抽屉和历史滚动的键盘焦点及缩放表现。
- 完成说话人回放对照。根据误拆和耗时结果，保留现用模型。
- 主窗口和「设置 → 常规」显示版本号，设置标签页去掉了外框。
- Listen adds a local audio check and distinct messages for a missing program, silence, detected audio, and API failures.
- Improved keyboard focus and scaling for language menus, translation options, and history.
- Speaker replay comparisons favored retaining the existing model.
- The main window and General settings show the version number, and the settings tabs use a borderless layout.

## v0.4.43 · 发布前收尾 / Pre-release hardening

- 精简首次配置，保留英语默认和 API 测试。四项服务可分别自检、超时取消和重试。
- 配置损坏时可从可读备份恢复。验证了升级、重启、回退及配置保留。
- 语音译文使用专用虚拟声卡的独占访问，明确提示听译的音频采集范围。
- Streamlined onboarding and added individual checks for all four services, with cancellation and retry.
- Added settings recovery with upgrade, restart, and rollback checks.
- Reserved a dedicated cable for voice output and surfaced the listening capture scope.

## v0.4.38 · 社交场景与头显截图校准 / Conversation tools and headset calibration

- 增加可编辑 VRChat 术语库、候选术语检索和说话人标签。
- 增加可选的语音译文发送、自动发送和虚拟声卡配置。
- VR 全屏与局部截图增加头显校准和实际抓取预览，支持中文、日文识别分流。
- Added an editable VRChat glossary, glossary suggestions, and speaker labels.
- Added optional synthesized voice output with automatic sending and virtual cable setup.
- Added headset calibration and a captured-image preview, with separate handling for Chinese and Japanese OCR.

## v0.4.24 · VR 对话和截图工作流 / VR conversation and screenshot workflows

- 加入 VRChat 聊天框发送、翻译历史和单句修改。支持通用及语言专用翻译条件。
- 增加全屏及区域截图翻译，形成可浏览的原文、译文结果页。
- Added VRChat Chatbox sending, translation history, single-reply revision, and general or language-specific rules.
- Added full-view and region screenshot workflows with browsable source and translation results.

## v0.4.16 · 持续听译 / Continuous listening

- 从指定程序或音频输出捕获声音，分句后显示原文和译文。
- 加入听译会话、暂停判断和请求积压处理，桌面与手腕面板均可读译文。
- Added continuous speech capture from a selected program or playback device.
- Added utterance boundaries and request backlog handling, with results on desktop and in VR.

## v0.4.7 · 原生 VR 覆盖层 / Native VR overlay

- 加入内置 SteamVR 手腕面板，支持手柄指向、交互和腕部定位。
- 改善覆盖层连接、画面提交和握持拖动，减少对第三方覆盖层的依赖。
- Added a built-in SteamVR wrist panel with controller pointing, interactions, and wrist placement.
- Improved runtime connection, texture submission, and grip-based positioning.

## v0.3.0 · 桌面界面改版 / Desktop redesign

- 重新组织双框翻译界面和操作入口，提供三套可切换配色。
- Redesigned the two-pane desktop workflow with three selectable themes.

## v0.2.5 · 多语言双向翻译 / Bidirectional multilingual translation

- 从日语聊天助手扩展为多语言双向输入，加入界面语言与服务预设。
- Expanded the Japanese chat workflow into bidirectional multilingual input with localized UI and service presets.

## v0.1.0 · 首次公开预览 / Initial public preview

- 公开 Windows 日语翻译预览。支持文字、录音、截图、罗马字和独立接口配置。
- First public Windows preview with Japanese translation, voice input, screenshot OCR, romaji, and independent API settings.
