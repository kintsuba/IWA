[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EngineRoot,
    [Parameter(Mandatory)][string]$OutputZip,
    [string]$LauncherIcon,
    [switch]$IncludeClassicMedia,
    [string]$ApprovedClassicAssets
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-CleanRevision([string]$Root) {
    $revision = git -C $Root rev-parse --verify HEAD
    if ($LASTEXITCODE) { throw "Cannot read Git revision: $Root" }
    $changes = git -C $Root status --porcelain
    if ($LASTEXITCODE -or $changes) { throw "Commit or stash source changes before packaging: $Root" }
    return $revision
}

$engine = (Resolve-Path -LiteralPath $EngineRoot).Path
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputZip)
if ([IO.Path]::GetExtension($destination) -ne '.zip') { throw 'OutputZip must have a .zip extension.' }
if (Test-Path -LiteralPath $destination) { throw "Output already exists: $destination" }
$icon = if ($LauncherIcon) {
    $item = Get-Item -LiteralPath $LauncherIcon
    if ($item.PSIsContainer -or $item.Extension -ne '.ico') { throw 'LauncherIcon must be an .ico file.' }
    $item.FullName
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'The Windows .NET Framework C# compiler is required.' }
$iwaRevision = Get-CleanRevision $PSScriptRoot
$engineRevision = Get-CleanRevision $engine

# All names are relative to the one folder shown to the recipient.
$files = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
function Add-ReleaseFile([string]$Source, [string]$Name) {
    $item = Get-Item -LiteralPath $Source
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected an ordinary file: $Source"
    }
    $files.Add($Name, $item.FullName)
}

# The approved asset directory is optional and external to both source trees.
# Package only the artwork enumerated in the accompanying redistribution notice.
if ($ApprovedClassicAssets) {
    $assets = (Resolve-Path -LiteralPath $ApprovedClassicAssets).Path
    $notices = @('CLASSIC-ASSET-NOTICES.txt', 'CardWirth-1.28-ReadMe_1st_Full.txt', 'CardWirthPy-Classic-Skin-ReadMe.txt')
    $noticeFolder = '素材の出典と利用条件'
    $noticeSource = if (Test-Path -LiteralPath (Join-Path $assets $notices[0])) {
        $assets
    } else {
        Join-Path (Split-Path -Parent $assets) $noticeFolder
    }
    foreach ($name in $notices) { Add-ReleaseFile (Join-Path $noticeSource $name) "$noticeFolder/$name" }
    $imageCount = 0
    foreach ($line in Get-Content -LiteralPath (Join-Path $noticeSource $notices[0]) -Encoding UTF8) {
        if ($line -match '^(Classic(?:Table|Title)/(?:[A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+\.(?:bmp|png))(?: <- |$)') {
            Add-ReleaseFile (Join-Path $assets $Matches[1]) "app/$($Matches[1])"
            $imageCount++
        }
    }
    if (!$imageCount) { throw 'No approved images were listed in CLASSIC-ASSET-NOTICES.txt.' }
}

$iwaExe = & (Join-Path $PSScriptRoot 'Build-REIWA.ps1') -EngineRoot $engine -WithoutReferenceAssets
$build = Split-Path -Parent $iwaExe
$versionFile = Join-Path $build 'versions.json'
$version = Get-Content -LiteralPath $versionFile -Raw | ConvertFrom-Json
if ($version.IWA -ne $iwaRevision -or $version.CardWirthRE -ne $engineRevision -or
    $version.IwaDirty -or $version.CardWirthReDirty -or
    (Get-CleanRevision $PSScriptRoot) -ne $iwaRevision -or (Get-CleanRevision $engine) -ne $engineRevision) {
    throw 'The source checkouts changed during the build.'
}

$musicNote = if ($IncludeClassicMedia) {
    if (!$ApprovedClassicAssets) { throw 'Classic media requires the Classic notices in -ApprovedClassicAssets.' }
    $skin = Join-Path $engine 'references/CardWirthPy/Data/Skin/Classic'
    foreach ($relative in Get-Content -LiteralPath (Join-Path $PSScriptRoot 'tools/ClassicMedia.txt') -Encoding UTF8) {
        if ($relative -notmatch '^(Bgm|Sound|Table)/([^/\\:]+\.(mid|ogg|png))$') { throw "Invalid media path: $relative" }
        $folder = if ($Matches[1] -eq 'Table') { 'ClassicTable' } else { 'ClassicAudio' }
        Add-ReleaseFile (Join-Path $skin $relative) "app/$folder/$($Matches[2])"
    }
    Add-ReleaseFile (Join-Path $build 'Audio/Aspirin.sf2') 'app/Audio/Aspirin.sf2'
    'BGM・効果音・追加背景はCardWirthPy Classicより（groupAsk・赤塚晋也、ループ情報等の改変はハルキゲニア）。一部の効果音は含まれません。利用条件は「素材の出典と利用条件」内の CardWirthPy-Classic-Skin-ReadMe.txt、同梱音源の出典は app\Audio\SoundFont.txt をご覧ください。'
} else {
    '起動曲とSoundFontは同梱していません。MIDIの再生には設定でSoundFontまたはWindows MIDI Servicesの出力先を指定してください。'
}

foreach ($item in Get-ChildItem -LiteralPath $build -Recurse -File -Force) {
    $name = $item.FullName.Substring($build.Length + 1).Replace('\', '/')
    if ($item.Extension -in '.pdb', '.sf2') { continue }
    if ($name -match '^(?:Inns?|Yado|Saves?|Scenario|ClassicTable|ClassicTitle|ClassicAudio)(?:/|$)' -or
        $item.Extension -in '.wsm', '.wid', '.wyd', '.wpt', '.wch', '.wsn', '.log', '.zip' -or
        $name -in 'settings.json', 'fonts.json') {
        throw "Unexpected local data in clean publish output: $name"
    }
    Add-ReleaseFile $item.FullName "app/$name"
}
foreach ($required in @('IWA.exe', 'cardwirth-engine.exe', 'LICENSE-IWA.txt', 'LICENSE-CardWirthRE.txt',
    'THIRD-PARTY-NOTICES-RE.txt', 'versions.json')) {
    if (!$files.ContainsKey("app/$required")) { throw "Missing required package file: $required" }
}

$outputDir = Split-Path -Parent $destination
[IO.Directory]::CreateDirectory($outputDir) | Out-Null
$id = [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) "reiwa-package-$id"
[IO.Directory]::CreateDirectory($scratch) | Out-Null
$launcher = Join-Path $scratch 'CardWirth REIWA.exe'
$readme = Join-Path $scratch 'はじめに.txt'
$creditName = '原作素材の著作表示（groupAsk）.txt'
$credit = Join-Path $scratch $creditName
$temporaryZip = Join-Path $outputDir ".$id.tmp"
try {
    $compilerArgs = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
        '/reference:System.Windows.Forms.dll', "/out:$launcher")
    if ($icon) {
        $compilerArgs += "/win32icon:$icon"
        Add-ReleaseFile $icon 'app/REIWA.ico'
    }
    & $compiler @compilerArgs (Join-Path $PSScriptRoot 'tools/ReleaseLauncher.cs.txt') | Out-Host
    if ($LASTEXITCODE) { throw 'Launcher build failed.' }
    $assetNote = if ($ApprovedClassicAssets) {
        $creditText = @"
同梱した原作画像の著作権は groupAsk にあります。
画像は CardWirth version 1.28 フルパックに収録されたもので、
IWA と CardWirthRE の MIT ライセンスの対象外です。

「$noticeFolder」フォルダーに以下の資料を収めています。

■ 原作の利用条件
CardWirth-1.28-ReadMe_1st_Full.txt（原文、Shift_JIS）
「著作権／免責／転載に関して」第3項をご覧ください。

■ 原作画像の一覧と加工内容
CLASSIC-ASSET-NOTICES.txt
一覧のファイル名は app フォルダーを基準にしています。
"@
        if ($IncludeClassicMedia) {
            $creditText += "`r`n`r`n■ 画像一覧とは別に同梱した音楽・効果音・背景`r`n$musicNote"
        }
        [IO.File]::WriteAllText($credit, $creditText + [Environment]::NewLine, [Text.UTF8Encoding]::new($true))
        Add-ReleaseFile $credit $creditName
        "同梱した原作画像の著作権は groupAsk にあります。詳しくは「$creditName」をご覧ください。"
    }
        else { '原作の画像素材は同梱していません。' }
    $date = [DateTime]::UtcNow.AddHours(9).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $contents = @"
CardWirth REIWA α版（Windows x64）
$date

■ 起動
1. ZIPを右クリックし、「すべて展開」を選びます。
2. 展開先の「CardWirth REIWA」フォルダーで「CardWirth REIWA.exe」を開きます。
   app フォルダーは起動ファイルと同じ場所に置いたままにしてください。
3. 「スタート」から試遊用の新しい宿を作ります。作品はゲーム内の取り込みで追加してください。

■ このα版について
シナリオ、宿データ、原作の起動アイコンは同梱していません。
宿は通常 %LOCALAPPDATA%\CardWirth REIWA\Inns に保存されます。
起動ファイルは未署名です。Windowsが実行を止めた場合は、保護機能を変更せず配布元までお知らせください。

■ 素材について
$assetNote
$musicNote

IWA: $iwaRevision
CardWirthRE: $engineRevision
"@
    [IO.File]::WriteAllText($readme, $contents + [Environment]::NewLine, [Text.UTF8Encoding]::new($true))
    Add-ReleaseFile $launcher 'CardWirth REIWA.exe'
    Add-ReleaseFile $readme 'はじめに.txt'

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $prefix = 'CardWirth REIWA/'
    $archive = [IO.Compression.ZipFile]::Open($temporaryZip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in ($files.Keys | Sort-Object)) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $files[$name],
                ($prefix + $name), [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $archive.Dispose() }

    # Read back each file before publishing the archive under its final name.
    $archive = [IO.Compression.ZipFile]::OpenRead($temporaryZip)
    try {
        if ($archive.Entries.Count -ne $files.Count) { throw 'ZIP entry count mismatch.' }
        foreach ($name in $files.Keys) {
            $entry = $archive.GetEntry($prefix + $name)
            if ($null -eq $entry) { throw "Missing ZIP entry: $name" }
            $stream = $entry.Open()
            try {
                if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $files[$name]).Hash) {
                    throw "ZIP verification failed: $name"
                }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }

    [IO.File]::Move($temporaryZip, $destination)
    [pscustomobject]@{ Path = $destination; SHA256 = (Get-FileHash -LiteralPath $destination).Hash;
        IWA = $iwaRevision; CardWirthRE = $engineRevision }
} finally {
    foreach ($file in @($temporaryZip, $launcher, $readme, $credit)) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { [IO.File]::Delete($file) }
    }
    [IO.Directory]::Delete($scratch)
}
