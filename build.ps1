[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [switch]$Test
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
$exe = Join-Path $output 'VRChatTranslator.exe'
$sources = @('AssemblyInfo.cs', 'Core.cs', 'Audio.cs', 'Screenshot.cs', 'Speech.cs', 'App.cs') |
    ForEach-Object { Join-Path $source $_ }
$references = @('System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Net.Http.dll',
    'System.Web.Extensions.dll', 'System.Security.dll')
$references += @('System.Runtime.dll', 'System.Runtime.WindowsRuntime.dll', 'System.Runtime.InteropServices.WindowsRuntime.dll') |
    ForEach-Object { Join-Path $framework $_ }
$references += @('Windows.Foundation.winmd', 'Windows.Media.winmd', 'Windows.Storage.winmd') |
    ForEach-Object {
        $file = Join-Path $metadata $_
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) {
            throw "Required Windows runtime metadata is missing: $file"
        }
        $file
    }
$referenceArguments = $references | ForEach-Object { "/reference:$_" }
$manifest = Join-Path $source 'app.manifest'
$icon = Join-Path $source 'app.ico'
$arguments = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    "/win32manifest:$manifest", "/win32icon:$icon", "/out:$exe") + $referenceArguments + $sources
& $compiler @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (exit code $LASTEXITCODE)."
}
Copy-Item -LiteralPath (Join-Path $source 'VRChatTranslator.exe.config') -Destination $output -Force
if ($Test) {
    $testExe = Join-Path $output 'ProtocolTests.exe'
    $testSource = Join-Path $PSScriptRoot 'tests\ProtocolTests.cs'
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /main:ProtocolTests "/out:$testExe" $referenceArguments $sources $testSource
    if ($LASTEXITCODE -ne 0) { throw "Test compilation failed (exit code $LASTEXITCODE)." }
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw "Protocol tests failed (exit code $LASTEXITCODE)." }
}
Write-Output $exe
