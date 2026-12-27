; NSIS 3 Unicode. Build with package.ps1 from the repository root.
Unicode true
!include MUI2.nsh
!include x64.nsh
!include LogicLib.nsh
!include Sections.nsh
!include FileFunc.nsh

!define PRODUCT "VRChat Live Translator"
!define APP "VRChatTranslator.exe"
!define /ifndef REGKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\VRChatLiveTranslator"
!define /ifndef DESK "$DESKTOP"
!define /ifndef MENU "$SMPROGRAMS"
!define DESKLINK "${DESK}\VRChatTranslator.lnk"
!define MENULINK "${MENU}\${PRODUCT}.lnk"

Name "${PRODUCT}"
OutFile "${DEST}\install.exe"
InstallDir "$LOCALAPPDATA\Programs\${PRODUCT}"
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID lzma
SetCompressorDictSize 16
BrandingText "${PRODUCT}  v${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${PRODUCT}"
VIAddVersionKey "CompanyName" "Karma114514"
VIAddVersionKey "FileDescription" "${PRODUCT} Setup"
VIAddVersionKey "LegalCopyright" "VRChat Live Translator contributors"
VIAddVersionKey "FileVersion" "${VERSION}.0"
VIAddVersionKey "ProductVersion" "${VERSION}"

!define MUI_ICON "..\src\app.ico"
!define MUI_UNICON "..\src\app.ico"
!define MUI_ABORTWARNING
!define MUI_LANGDLL_ALLLANGUAGES
!define MUI_LANGDLL_ALWAYSSHOW
!define MUI_LANGDLL_WINDOWTITLE "安装语言 / Setup Language"
!define MUI_LANGDLL_INFO "请选择安装语言。Please select a language."
!define MUI_COMPONENTSPAGE_NODESC
!insertmacro MUI_PAGE_WELCOME
!define MUI_PAGE_CUSTOMFUNCTION_PRE DirectoryPre
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE DirectoryLeave
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP}"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH

!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "TradChinese"
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Japanese"
!insertmacro MUI_LANGUAGE "Korean"
!insertmacro MUI_LANGUAGE "Spanish"
!insertmacro MUI_LANGUAGE "PortugueseBR"
!insertmacro MUI_LANGUAGE "Russian"
!insertmacro MUI_LANGUAGE "German"
!insertmacro MUI_LANGUAGE "French"
!insertmacro MUI_RESERVEFILE_LANGDLL

!macro Labels language desktop menu quit empty
  LangString DesktopLink ${language} "${desktop}"
  LangString StartLink ${language} "${menu}"
  LangString QuitApp ${language} "${quit}"
  LangString EmptyFolder ${language} "${empty}"
!macroend
!insertmacro Labels ${LANG_SIMPCHINESE} "创建桌面快捷方式" "添加到开始菜单" "请先退出 VRChat Live Translator 和其他安装程序，然后重试。" "请选择一个空文件夹。此目录已有其他文件。"
!insertmacro Labels ${LANG_TRADCHINESE} "建立桌面捷徑" "新增至開始功能表" "請先關閉 VRChat Live Translator 和其他安裝程式，再重試。" "這個資料夾已有檔案，請選擇空資料夾。"
!insertmacro Labels ${LANG_ENGLISH} "Create a desktop shortcut" "Add to the Start menu" "Close VRChat Live Translator and other copies of Setup, then try again." "This folder contains other files. Choose an empty folder."
!insertmacro Labels ${LANG_JAPANESE} "デスクトップにショートカットを作成" "スタートメニューに追加" "VRChat Live Translator と他のセットアップを終了し、再試行してください。" "ファイルが存在します。空のフォルダーを選択してください。"
!insertmacro Labels ${LANG_KOREAN} "바탕 화면 바로 가기 만들기" "시작 메뉴에 추가" "VRChat Live Translator와 다른 설치 프로그램을 종료한 후 다시 시도하세요." "파일이 있습니다. 빈 폴더를 선택하세요."
!insertmacro Labels ${LANG_SPANISH} "Crear un acceso directo en el escritorio" "Añadir al menú Inicio" "Cierra VRChat Live Translator y los demás instaladores e inténtalo de nuevo." "Hay archivos en esta carpeta. Elige una carpeta vacía."
!insertmacro Labels ${LANG_PORTUGUESEBR} "Criar atalho na área de trabalho" "Adicionar ao menu Iniciar" "Feche o VRChat Live Translator e outros instaladores e tente novamente." "Esta pasta contém arquivos. Escolha uma pasta vazia."
!insertmacro Labels ${LANG_RUSSIAN} "Создать ярлык на рабочем столе" "Добавить в меню «Пуск»" "Закройте VRChat Live Translator и другие установщики и повторите попытку." "Папка содержит файлы. Выберите пустую папку."
!insertmacro Labels ${LANG_GERMAN} "Desktopverknüpfung erstellen" "Zum Startmenü hinzufügen" "Schließen Sie VRChat Live Translator und andere Installationsprogramme und versuchen Sie es erneut." "Der Ordner enthält Dateien. Wählen Sie einen leeren Ordner."
!insertmacro Labels ${LANG_FRENCH} "Créer un raccourci sur le bureau" "Ajouter au menu Démarrer" "Fermez VRChat Live Translator et les autres programmes d’installation, puis réessayez." "Ce dossier contient des fichiers. Choisissez un dossier vide."

Var Existing
Var SetupMutex
Var Staging
Var Previous

; Only the main app uses this mutex. Never close it from the installer.
!macro LockSetup
  SetShellVarContext current
  SetRegView 64
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\VRChatLiveTranslator-Setup") p.r0 ?e'
  Pop $1
  StrCpy $SetupMutex $0
  ${If} $0 == 0
  ${OrIf} $1 == 183
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(QuitApp)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
!macroend

!macro RequireClosed
  checkApp:
  System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, w "Local\VRCTranslate") p.r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(QuitApp)" /SD IDCANCEL IDRETRY checkApp
    SetErrorLevel 2
    Abort
  ${EndIf}
!macroend

Function DirectoryPre
  StrCmp $Existing "" +2
    Abort
FunctionEnd

Function CheckFolder
  StrCpy $2 1
  StrCmp $Existing $INSTDIR folderDone
  StrCmp $Existing "" +3
    StrCpy $2 0
    Return
  FindFirst $0 $1 "$INSTDIR\*"
  loop:
    StrCmp $1 "" finished
    StrCmp $1 "." more
    StrCmp $1 ".." more
    StrCpy $2 0
    Goto finished
  more:
    FindNext $0 $1
    Goto loop
  finished:
    FindClose $0
  folderDone:
  ClearErrors
FunctionEnd

Function DirectoryLeave
  Call CheckFolder
  ${If} $2 == 0
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(EmptyFolder)" /SD IDOK
    Abort
  ${EndIf}
FunctionEnd

; Never delete arbitrary files in the application directory, even on uninstall.
!macro Payload action
  !insertmacro ${action} "${APP}"
  !insertmacro ${action} "${APP}.config"
  !insertmacro ${action} "LICENSE"
  !insertmacro ${action} "THIRD-PARTY-NOTICES.txt"
  !insertmacro ${action} "speaker\APACHE-2.0.txt"
  !insertmacro ${action} "speaker\sherpa-onnx-c-api.dll"
  !insertmacro ${action} "speaker\speaker.onnx"
  !insertmacro ${action} "Uninstall.exe"
!macroend

!macro Replace file
  ${If} ${FileExists} "$INSTDIR\${file}"
    Rename "$INSTDIR\${file}" "$Previous\${file}"
    IfErrors rollback
  ${EndIf}
  Rename "$Staging\${file}" "$INSTDIR\${file}"
  IfErrors rollback
!macroend
!macro Restore file
  ${Unless} ${FileExists} "$Staging\${file}"
    Delete "$INSTDIR\${file}"
  ${EndUnless}
  ${If} ${FileExists} "$Previous\${file}"
    Rename "$Previous\${file}" "$INSTDIR\${file}"
  ${EndIf}
!macroend
!macro RemovePrevious file
  Delete "$Previous\${file}"
!macroend
!macro RemoveStage file
  Delete "$Staging\${file}"
!macroend
!macro RemoveInstalled file
  Delete "$INSTDIR\${file}"
!macroend

Function CleanStage
  !insertmacro Payload RemoveStage
  RMDir "$Previous\speaker"
  RMDir "$Previous"
  RMDir "$Staging\speaker"
  RMDir "$Staging"
FunctionEnd

; Preserve any shortcut that has been moved, edited or created independently.
!macro RemoveOwnedLink file key
  ReadRegStr $0 HKCU "${REGKEY}" "${key}"
  ${If} $0 != ""
  ${AndIf} ${FileExists} "${file}"
    GetFileTime "${file}" $1 $2
    StrCmp "$1:$2" $0 0 +2
      Delete "${file}"
  ${EndIf}
!macroend

!macro MakeLink file key
  ${Unless} ${FileExists} "${file}"
    CreateShortcut "${file}" "$INSTDIR\${APP}" "" "$INSTDIR\${APP}" 0
    IfErrors +3
    GetFileTime "${file}" $1 $2
    WriteRegStr HKCU "${REGKEY}" "${key}" "$1:$2"
  ${EndUnless}
!macroend

Section "!${PRODUCT}" Core
  SectionIn RO
  !insertmacro RequireClosed
  Call CheckFolder
  ${If} $2 == 0
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(EmptyFolder)" /SD IDOK
    SetErrorLevel 3
    Abort
  ${EndIf}
  SetOutPath "$INSTDIR"
  GetTempFileName $Staging "$INSTDIR"
  IfErrors failed
  Delete "$Staging"
  IfErrors failed
  StrCpy $Previous "$Staging\previous"
  SetOutPath "$Staging"
  File "${PAYLOAD}\${APP}"
  File "${PAYLOAD}\${APP}.config"
  File "${PAYLOAD}\LICENSE"
  File "${PAYLOAD}\THIRD-PARTY-NOTICES.txt"
  SetOutPath "$Staging\speaker"
  File "${PAYLOAD}\speaker\APACHE-2.0.txt"
  File "${PAYLOAD}\speaker\sherpa-onnx-c-api.dll"
  File "${PAYLOAD}\speaker\speaker.onnx"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$Staging\Uninstall.exe"
  CreateDirectory "$INSTDIR\speaker"
  CreateDirectory "$Previous\speaker"
  IfErrors cleanFailed
  !insertmacro Payload Replace
  !insertmacro Payload RemovePrevious
  Call CleanStage
  ClearErrors
  WriteRegStr HKCU "${REGKEY}" "DisplayName" "${PRODUCT}"
  WriteRegStr HKCU "${REGKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${REGKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${REGKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${REGKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegStr HKCU "${REGKEY}" "DisplayIcon" "$INSTDIR\${APP},0"
  WriteRegStr HKCU "${REGKEY}" "Publisher" "Karma114514"
  WriteRegStr HKCU "${REGKEY}" "URLInfoAbout" "https://github.com/Karma114514/VRChat-Live-Translator"
  WriteRegStr HKCU "${REGKEY}" "SetupLanguage" "$LANGUAGE"
  WriteRegDWORD HKCU "${REGKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${REGKEY}" "NoRepair" 1
  SectionGetSize ${Core} $0
  WriteRegDWORD HKCU "${REGKEY}" "EstimatedSize" $0
  IfErrors failed
  Goto installed

  rollback:
    !insertmacro Payload Restore
  cleanFailed:
    Call CleanStage
  failed:
    SetErrorLevel 4
    Abort "$(^CantWrite)$INSTDIR"
  installed:
SectionEnd

Section "$(DesktopLink)" Desktop
  IfFileExists "${DESK}\VRChatTranslator*.lnk" done
  !insertmacro MakeLink "${DESKLINK}" Desktop
  done:
SectionEnd

Section "$(StartLink)" StartMenu
  !insertmacro MakeLink "${MENULINK}" Menu
SectionEnd

Section -Finish
  ${Unless} ${SectionIsSelected} ${Desktop}
    !insertmacro RemoveOwnedLink "${DESKLINK}" Desktop
    DeleteRegValue HKCU "${REGKEY}" "Desktop"
  ${EndUnless}
  ${Unless} ${SectionIsSelected} ${StartMenu}
    !insertmacro RemoveOwnedLink "${MENULINK}" Menu
    DeleteRegValue HKCU "${REGKEY}" "Menu"
  ${EndUnless}
  SetOutPath "$INSTDIR"
  SetErrorLevel 0
SectionEnd

!macro InitShortcut section file pattern key
  ReadRegStr $0 HKCU "${REGKEY}" "${key}"
  ${If} ${FileExists} "${pattern}"
    GetFileTime "${file}" $1 $2
    ${If} "$1:$2" != $0
      SectionSetFlags ${section} ${SF_RO}
    ${EndIf}
  ${ElseIf} $Existing != ""
    !insertmacro UnselectSection ${section}
  ${EndIf}
  ClearErrors
!macroend

Function .onInit
  StrCpy $LANGUAGE ${LANG_SIMPCHINESE}
  !insertmacro MUI_LANGDLL_DISPLAY
  ${Unless} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "Windows x64 + .NET Framework 4.8" /SD IDOK
    SetErrorLevel 5
    Abort
  ${EndUnless}
  !insertmacro LockSetup
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 528040
    MessageBox MB_OK|MB_ICONSTOP "Microsoft .NET Framework 4.8$\r$\nhttps://dotnet.microsoft.com/download/dotnet-framework/net48" /SD IDOK
    SetErrorLevel 5
    Abort
  ${EndIf}
  !insertmacro RequireClosed
  ReadRegStr $Existing HKCU "${REGKEY}" "InstallLocation"
  ${If} $Existing != ""
  ${AndIf} ${FileExists} "$Existing\Uninstall.exe"
    StrCpy $INSTDIR "$Existing"
  ${Else}
    StrCpy $Existing ""
  ${EndIf}
  !insertmacro InitShortcut ${Desktop} "${DESKLINK}" "${DESK}\VRChatTranslator*.lnk" Desktop
  !insertmacro InitShortcut ${StartMenu} "${MENULINK}" "${MENULINK}" Menu
FunctionEnd

Function un.onInit
  !insertmacro LockSetup
  ReadRegStr $LANGUAGE HKCU "${REGKEY}" "SetupLanguage"
  ReadRegStr $Existing HKCU "${REGKEY}" "InstallLocation"
  ${If} $Existing != $INSTDIR
    SetErrorLevel 3
    Abort
  ${EndIf}
  !insertmacro RequireClosed
FunctionEnd

Section "Uninstall"
  !insertmacro RequireClosed
  !insertmacro RemoveOwnedLink "${DESKLINK}" Desktop
  !insertmacro RemoveOwnedLink "${MENULINK}" Menu
  !insertmacro Payload RemoveInstalled
  RMDir "$INSTDIR\speaker"
  RMDir "$INSTDIR"
  DeleteRegKey HKCU "${REGKEY}"
SectionEnd
