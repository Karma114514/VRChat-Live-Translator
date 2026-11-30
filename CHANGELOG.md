# 更新记录 · Changelog

本页按主要功能记录项目演变。历史预览来自当时保留的 Windows 构建，GitHub 归档使用实际上架日期。当前下载以最新版本为准。

These milestones summarize the project’s development. Historical previews come from retained Windows builds. GitHub records the actual dates on which archives are published. Use the latest release for normal use.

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
