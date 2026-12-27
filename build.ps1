[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [switch]$Test,
    [switch]$Trial,
    [switch]$ListenCheck,
    [switch]$ListenLab
)

$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'src'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The 64-bit .NET Framework C# compiler was not found. This project builds on Windows with .NET Framework 4.8.'
}

$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$manifest = Join-Path $source 'app.manifest'
$icon = Join-Path $source 'app.ico'
if ($ListenCheck) {
    $captureProbe = Join-Path $output 'VRCListenCheck.exe'
    $checkSources = @((Join-Path $source 'ListenCapture.cs'), (Join-Path $PSScriptRoot 'tools/ListenCaptureCheck.cs'))
    $checkArguments = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
        "/win32manifest:$manifest", "/win32icon:$icon", "/out:$captureProbe",
        '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll') + $checkSources
    & $compiler @checkArguments
    if ($LASTEXITCODE -ne 0) { throw "Listen check failed to build (exit code $LASTEXITCODE)." }
    Write-Output $captureProbe
    return
}
$exe = Join-Path $output 'VRChatTranslator.exe'
$sources = @('AssemblyInfo.cs', 'Core.cs', 'Audio.cs', 'Screenshot.cs', 'Speech.cs', 'QuickSetup.cs',
    'InterfaceText.cs', 'DesktopTheme.cs', 'Motion.cs', 'MotionPicker.cs', 'ThemeControls.cs', 'ThemeScrolling.cs', 'ScreenSnipRegion.cs', 'PairTranslation.cs', 'PairSetup.cs', 'PairServiceChecks.cs', 'PairWindow.cs', 'PairToolDrawer.cs', 'PairTranslationDrawer.cs',
    'PairRecording.cs','SpeechMode.cs', 'PairReadAloud.cs', 'PairVoiceSend.cs', 'VoiceRender.cs', 'VoiceCableSetup.cs', 'PairScreenshot.cs', 'DesktopScreenshotRegionWindow.cs','CaptureToolbar.cs','ReadableCapture.cs', 'PairChatbox.cs', 'PairConditions.cs', 'PairGlossary.cs', 'GlossaryResearch.cs', 'PairGlossaryWindow.cs', 'PairReply.cs', 'VrcChatbox.cs', 'ListenCapture.cs', 'ListenSegments.cs', 'ListenSession.cs', 'ListenVad.cs', 'ListenSpeakers.cs', 'ListenTurnReview.cs',
    'PairListening.cs', 'PairHistory.cs', 'VrRuntime.cs', 'VrOverlayTexture.cs', 'VrMirrorTexture.cs', 'VrCaptureGeometry.cs', 'VrGameWindow.cs',
    'VrOverlay.cs', 'VrCaptureCalibration.cs', 'VrCaptureGuide.cs', 'VrCapturePanel.cs', 'VrCaptureReader.cs', 'VrCaptureCue.cs', 'VrScreenshotLayout.cs', 'VrHistory.cs', 'VrHistoryPanel.cs', 'VrOptions.cs',
    'OvrRecordingBinding.cs', 'OvrShortcutWindow.cs', 'PairControllerShortcuts.cs', 'PairDesktopShortcuts.cs', 'PairSituation.cs', 'PairReadings.cs', 'App.cs') |
    ForEach-Object { Join-Path $source $_ }
$sources += @('PairWorkspace.cs','ListenSpeechEnhancer.cs','VrCaptureArtwork.cs','LocalScreenshotOcr.cs','ScreenshotTextRegions.cs','VrGameSceneWatch.cs','VrConversation.cs','VrWorkspaceInput.cs','ShortcutBinding.cs','VrShortcutPage.cs','SettingsCenter.cs','SettingsCenterKeys.cs','SettingsDevices.cs','SettingsServices.cs','InlinePage.cs','VrWorkspace.cs','VrWorkspaceActions.cs','HandsFreeTurn.cs') | ForEach-Object { Join-Path $source $_ }
$references = @('System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Net.Http.dll',
    'System.Web.Extensions.dll', 'System.Security.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll')
$references += @('System.Runtime.dll', 'System.Runtime.WindowsRuntime.dll', 'System.Runtime.InteropServices.WindowsRuntime.dll') |
    ForEach-Object { Join-Path $framework $_ }
$references += @('Windows.Foundation.winmd', 'Windows.Media.winmd', 'Windows.Storage.winmd', 'Windows.Graphics.winmd',
    'Windows.Globalization.winmd') |
    ForEach-Object {
        $file = Join-Path $metadata $_
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) {
            throw "Required Windows runtime metadata is missing: $file"
        }
        $file
    }
$referenceArguments = $references | ForEach-Object { "/reference:$_" }
$resources = @('png','wav') | ForEach-Object {
    $asset = Join-Path $source "samples/setup.$_"
    "/resource:$asset,QuickSetup.Sample.$_"
}
$resources = @($resources) + "/resource:$(Join-Path $source 'ui-strings.tsv'),VRCTranslate.InterfaceText.tsv"
$resources += "/resource:$(Join-Path $source 'screenshot-assets/PP-OCRv5_mobile_det.onnx'),VRCTranslate.Screenshot.Detector"
$resources += "/resource:$(Join-Path $source 'screenshot-assets/PP-OCRv5_mobile_rec.onnx'),VRCTranslate.Screenshot.Reader"
$resources += "/resource:$(Join-Path $source 'screenshot-assets/PP-OCRv5_mobile_rec.txt'),VRCTranslate.Screenshot.Dictionary"
$resources += "/resource:$(Join-Path $source 'voice-assets/VBCABLE_Driver_Pack46.zip'),VRCTranslate.VBCable.Pack46"
$resources += @('actions.json','touch-grip.json') | ForEach-Object {
    "/resource:$(Join-Path $source ('vr-input/' + $_)),VRCTranslate.VrInput.$_"
}
foreach ($asset in @{
    'VRCTranslate.Listen.Model'='silero-v6.2.onnx'
    'VRCTranslate.Listen.TurnModel'='pyannote-segmentation-3.0.int8.onnx'
    'VRCTranslate.Listen.TurnModelLicense'='Pyannote-LICENSE.txt'
    'VRCTranslate.Listen.Enhancement'='gtcrn-simple.onnx'
    'VRCTranslate.Listen.EnhancementLicense'='GTCRN-LICENSE.txt'
    'VRCTranslate.Listen.Runtime'='onnxruntime-x64.dll.gz'
    'VRCTranslate.Listen.SileroLicense'='Silero-LICENSE.txt'
    'VRCTranslate.Listen.RuntimeLicense'='ONNX-LICENSE.txt'
    'VRCTranslate.Listen.Notices'='ONNX-ThirdPartyNotices.txt'
}.GetEnumerator()) {
    $assetFile=Join-Path $source ('listen-assets/' + $asset.Value)
    $resources += "/resource:$assetFile,$($asset.Key)"
}
$defines = @()
if ($Trial) { $defines += '/define:TRIAL' }
function Copy-SpeakerAssets {
    $speakerDestination = (New-Item -ItemType Directory -Path (Join-Path $output 'speaker') -Force).FullName
    foreach ($name in @('speaker.onnx','sherpa-onnx-c-api.dll','APACHE-2.0.txt')) {
        Copy-Item -LiteralPath (Join-Path $source ('speaker-assets/' + $name)) -Destination $speakerDestination -Force
    }
}
if ($ListenLab) {
    $lab = Join-Path $output 'VRCListenLab.exe'
    $labSources = $sources + (Join-Path $PSScriptRoot 'tools/ListenLab.cs')
    $labArgs = @('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001',
        '/main:VrLanguage.ListenLab',"/win32manifest:$manifest","/win32icon:$icon","/out:$lab") +
        $referenceArguments + $resources + $labSources
    & $compiler @labArgs
    if ($LASTEXITCODE -ne 0) { throw "Listen lab failed to build (exit code $LASTEXITCODE)." }
    Copy-SpeakerAssets
    Write-Output $lab
    return
}
$arguments = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    "/win32manifest:$manifest", "/win32icon:$icon", "/out:$exe") + $referenceArguments + $resources + $defines + $sources
& $compiler @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (exit code $LASTEXITCODE)."
}
Copy-Item -LiteralPath (Join-Path $source 'VRChatTranslator.exe.config') -Destination $output -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') -Destination $output -Force
Copy-SpeakerAssets
if ($Test) {
    $testExe = Join-Path $output 'ProtocolTests.exe'
    $testSource = Join-Path $PSScriptRoot 'tests\ProtocolTests.cs'
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /define:VR_LAYOUT_TEST /main:ProtocolTests "/out:$testExe" $referenceArguments $resources $defines $sources $testSource
    if ($LASTEXITCODE -ne 0) { throw "Test compilation failed (exit code $LASTEXITCODE)." }
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw "Protocol tests failed (exit code $LASTEXITCODE)." }
}
Write-Output $exe
