param(
    [Parameter(Mandatory)][string]$EngineRoot,
    [string]$ClassicSkinRoot,
    [string]$TestScenarioRoot,
    [string]$LauncherIcon,
    [switch]$WithoutReferenceAssets,
    [switch]$DistributionBuild
)
$ErrorActionPreference = 'Stop'
$engine = (Resolve-Path -LiteralPath $EngineRoot).Path
$target = Join-Path $PSScriptRoot 'out/cargo'
$buildId = [Guid]::NewGuid().ToString('N')
$output = Join-Path $PSScriptRoot "out/reiwa-builds/$buildId/REIWA"
# Development can use the locally selected icon. Distribution must receive an
# explicitly approved icon from New-REIWAReleaseZip.ps1; never pick it up implicitly.
if (!$LauncherIcon -and !$DistributionBuild) {
    $localIcon = Join-Path $env:USERPROFILE 'Downloads/REIWA-release-inputs/CardWirth-REIWA.ico'
    if (Test-Path -LiteralPath $localIcon -PathType Leaf) { $LauncherIcon = $localIcon }
}
if ($LauncherIcon) {
    $icon = Get-Item -LiteralPath $LauncherIcon
    if ($icon.PSIsContainer -or $icon.Extension -ne '.ico') { throw 'LauncherIcon must be an .ico file.' }
    $LauncherIcon = $icon.FullName
}
$py = Join-Path $engine 'references/CardWirthPy'
$skin = if ($ClassicSkinRoot) { (Resolve-Path -LiteralPath $ClassicSkinRoot).Path }
    else { Join-Path $py 'Data/Skin/Classic' }
$testScenarios = if ($TestScenarioRoot) { Get-Item -LiteralPath $TestScenarioRoot }
$askScenarios = Join-Path $py 'Scenario/Ask'
if ($testScenarios -and !$testScenarios.PSIsContainer) { throw 'TestScenarioRoot にはフォルダーを指定してください。' }

$lockPath = Join-Path $engine 'Cargo.lock'
$notices = Join-Path $engine 'THIRD-PARTY-NOTICES.txt'
$archiveDependencies = (Get-Content -LiteralPath $lockPath -Raw) -match '(?m)^name = "(cab|delharc)"\s*$'
$hasNotices = Test-Path -LiteralPath $notices -PathType Leaf
if (!$hasNotices -and $archiveDependencies) {
    throw 'Missing CardWirthRE THIRD-PARTY-NOTICES.txt; no package was built.'
}
if ($hasNotices) {
    $noticeHeader = (Get-Content -LiteralPath $notices -Encoding utf8 -TotalCount 20) -join "`n"
    $lockText = [IO.File]::ReadAllText($lockPath).Replace("`r`n", "`n")
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try { $locked = [BitConverter]::ToString($sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($lockText))).Replace('-', '') }
    finally { $sha256.Dispose() }
    if ($noticeHeader -notmatch '(?im)^Cargo\.lock SHA-256: ([0-9a-f]{64})\s*$' -or $Matches[1] -ne $locked) {
        throw 'CardWirthRE third-party notices do not match this Cargo.lock; no package was built.'
    }
}

function Get-SourceVersion($repository) {
    $revision = git -C $repository rev-parse HEAD
    if ($LASTEXITCODE) { throw "リビジョンを取得できませんでした。 $repository" }
    $changes = git -C $repository status --porcelain
    if ($LASTEXITCODE) { throw "作業ツリーの状態を取得できませんでした。 $repository" }
    @{ revision = $revision; dirty = [bool]$changes }
}
$iwaVersion = Get-SourceVersion $PSScriptRoot
$engineVersion = Get-SourceVersion $engine

cargo build --locked --release --manifest-path (Join-Path $engine 'Cargo.toml') --target-dir $target | Out-Host
if ($LASTEXITCODE) { throw 'CardWirthRE のビルドに失敗しました。' }
$publishArgs = @('publish', (Join-Path $PSScriptRoot 'IWA.csproj'), '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', $output)
$publishArgs += "-p:ApplicationIcon=$LauncherIcon"
if ($DistributionBuild) { $publishArgs += '-p:ReiwaDistributionBuild=true' }
else { $publishArgs += '-p:ReiwaDistributionBuild=false' }
dotnet @publishArgs | Out-Host
if ($LASTEXITCODE) { throw 'IWA のビルドに失敗しました。' }
# The window's ICO and the icon Explorer extracts from the apphost must match.
if ($LauncherIcon) {
    python -X utf8 (Join-Path $PSScriptRoot 'tools/verify-application-icon.py') $LauncherIcon (Join-Path $output 'IWA.exe') | Out-Host
    if ($LASTEXITCODE) { throw 'IWA.exe の埋め込みアイコンが指定したICOと一致しません。' }
}
# The release packager adds the separately audited copy and its rights notice.
if ($LauncherIcon -and !$DistributionBuild) {
    Copy-Item -LiteralPath $LauncherIcon -Destination (Join-Path $output 'REIWA.ico')
}
Copy-Item -LiteralPath (Join-Path $target 'release/cardwirth-engine.exe') -Destination $output
# Older engine checkouts predate the project license. Do not invent a license
# for those binaries; use the notices that ship with the selected checkout.
$licenseFiles = @{
    'LICENSE' = 'LICENSE-CardWirthRE.txt'
    'THIRD-PARTY-SOURCE.txt' = 'THIRD-PARTY-SOURCE-RE.txt'
}
foreach ($file in $licenseFiles.GetEnumerator()) {
    $source = Join-Path $engine $file.Key
    if (Test-Path -LiteralPath $source -PathType Leaf) {
        Copy-Item -LiteralPath $source -Destination (Join-Path $output $file.Value)
    }
}
if ($hasNotices) {
    Copy-Item -LiteralPath $notices -Destination (Join-Path $output 'THIRD-PARTY-NOTICES-RE.txt')
}
if (!$WithoutReferenceAssets -and (Test-Path -LiteralPath $skin -PathType Container)) {
    powershell.exe -NoProfile -File (Join-Path $PSScriptRoot 'Import-ClassicTitle.ps1') -SkinRoot $skin -AppDirectory $output
    if ($LASTEXITCODE) { throw 'Classic の画像素材を取り込めませんでした。' }
    $tableOutput = Join-Path $output 'ClassicTable'
    New-Item -ItemType Directory -Path $tableOutput | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $skin 'Table') -File |
        Where-Object { $_.Extension -in '.png', '.bmp', '.gif', '.jpg' } |
        Copy-Item -Destination $tableOutput
}
if (!$WithoutReferenceAssets -and ($testScenarios -or (Test-Path -LiteralPath $askScenarios -PathType Container))) {
    $scenarioOutput = Join-Path $output 'Scenario'
    New-Item -ItemType Directory -Path $scenarioOutput | Out-Null
    if ($testScenarios) {
        foreach ($entry in Get-ChildItem -LiteralPath $testScenarios.FullName -Force) {
            Copy-Item -LiteralPath $entry.FullName -Destination $scenarioOutput -Recurse -Force
        }
    } else {
        Copy-Item -LiteralPath $askScenarios -Destination $scenarioOutput -Recurse
    }
}
$audioFiles = @{
    'DefOpen.mid'   = 'Bgm/DefOpen.mid'
    'DefInn.mid'    = 'Bgm/DefInn.mid'
    'DefBattle.mid' = 'Bgm/DefBattle.mid'
    'DefOver.mid'   = 'Bgm/DefOver.mid'
    'Click.ogg'     = 'Sound/システム・クリック.ogg'
    'Screenshot.ogg' = 'Sound/システム・スクリーンショット.ogg'
    'Harvest.ogg'   = 'Sound/システム・収穫.ogg'
}
$audioOutput = Join-Path $output 'ClassicAudio'
foreach ($file in $audioFiles.GetEnumerator()) {
    if ($WithoutReferenceAssets) { break }
    $source = Join-Path $skin $file.Value
    if (Test-Path -LiteralPath $source -PathType Leaf) {
        New-Item -ItemType Directory -Force -Path $audioOutput | Out-Null
        Copy-Item -LiteralPath $source -Destination (Join-Path $audioOutput $file.Key)
    }
}
[ordered]@{
    IWA = $iwaVersion.revision
    CardWirthRE = $engineVersion.revision
    IwaDirty = $iwaVersion.dirty
    CardWirthReDirty = $engineVersion.dirty
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'versions.json') -Encoding utf8
Write-Output (Join-Path $output 'IWA.exe')
