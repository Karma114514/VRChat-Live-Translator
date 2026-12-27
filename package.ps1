[CmdletBinding()]
param(
    [string] $MakeNSIS = 'makensis.exe',
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'dist\release')
)

# Windows x64, .NET Framework 4.8, NSIS 3.13 (Unicode).
# Build from source, never from an installed instance or a user profile.
$ErrorActionPreference = 'Stop'
$compiler = (Get-Command $MakeNSIS -CommandType Application).Source
$destination = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $destination) -and (Get-ChildItem -LiteralPath $destination -Force | Select-Object -First 1)) {
    throw 'Choose an empty release directory to avoid mixing releases.'
}
$work = Join-Path $PSScriptRoot ('dist\package-' + [guid]::NewGuid().ToString('N'))
$build = Join-Path $work 'build'
$payload = Join-Path $work 'payload'
$products = Join-Path $work 'products'
$files = @('VRChatTranslator.exe','VRChatTranslator.exe.config','LICENSE','THIRD-PARTY-NOTICES.txt',
    'speaker\speaker.onnx','speaker\sherpa-onnx-c-api.dll','speaker\APACHE-2.0.txt')

New-Item -ItemType Directory -Path $work | Out-Null
try {
    & (Join-Path $PSScriptRoot 'build.ps1') -Test -OutputDirectory $build
    $info = (Get-Item -LiteralPath (Join-Path $build $files[0])).VersionInfo
    $version = $info.ProductVersion
    if ($version -notmatch '^\d+\.\d+\.\d+$' -or $info.FileVersion -ne "$version.0") {
        throw 'Only a stable build with matching version numbers can be packaged.'
    }
    New-Item -ItemType Directory -Path (Join-Path $payload 'speaker'),$products -Force | Out-Null
    foreach ($name in $files) {
        $from = if ($name -eq 'LICENSE') { $PSScriptRoot } else { $build }
        Copy-Item -LiteralPath (Join-Path $from $name) -Destination (Join-Path $payload $name)
    }
    $zip = Join-Path $products "VRCTranslate-v$version-win-x64.zip"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($payload, $zip)
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $entries = @($archive.Entries | ForEach-Object { $_.FullName.Replace('/','\') })
        if (Compare-Object -CaseSensitive $entries $files) { throw 'ZIP payload differs from the release allowlist.' }
        foreach ($entry in $archive.Entries) {
            $content = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $content -Algorithm SHA256).Hash }
            finally { $content.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $payload $entry.FullName)).Hash) {
                throw "SHA256 mismatch in $($entry.FullName)"
            }
        }
    } finally { $archive.Dispose() }
    & $compiler /V2 /WX /INPUTCHARSET UTF8 "/DVERSION=$version" "/DPAYLOAD=$payload" "/DDEST=$products" (Join-Path $PSScriptRoot 'installer\installer.nsi')
    if ($LASTEXITCODE) { throw 'NSIS compilation failed.' }
    $installer = Join-Path $products 'install.exe'
    if ((Get-Item -LiteralPath $installer).VersionInfo.ProductVersion -ne $version) { throw 'Installer version mismatch.' }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    foreach ($file in @($installer,$zip)) {
        $name = [IO.Path]::GetFileName($file)
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        Copy-Item -LiteralPath $file -Destination $destination
        Set-Content -LiteralPath (Join-Path $destination "$name.sha256") -Value "$hash  $name" -Encoding Ascii
        Write-Output "$hash  $name"
    }
} finally {
    $parent = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'dist'))
    $actual = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path $actual -Parent) -eq $parent -and (Split-Path $actual -Leaf) -match '^package-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
