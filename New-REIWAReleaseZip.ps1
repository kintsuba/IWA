[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EngineRoot,
    [Parameter(Mandatory)][string]$OutputZip,
    [ValidatePattern('^\d+\.\d+\.\d+-alpha\.\d+$')][string]$ReleaseVersion,
    [string]$SoundFontReceipt,
    [string]$LauncherIcon,
    [string]$LauncherIconRights,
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
    if (!$LauncherIconRights) { throw 'LauncherIcon requires LauncherIconRights (source and redistribution permission).'}
    $rightsFile = Get-Item -LiteralPath $LauncherIconRights
    if ($rightsFile.PSIsContainer -or !$rightsFile.Length) { throw 'LauncherIconRights must be a nonempty file.' }
    $iconDigest = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
    if ((Get-Content -LiteralPath $rightsFile.FullName -Encoding UTF8 -Raw) -notmatch [regex]::Escape($iconDigest)) {
        throw 'LauncherIconRights must identify the exact icon by SHA-256.'
    }
    $item.FullName
} elseif ($LauncherIconRights) { throw 'LauncherIconRights requires LauncherIcon.' }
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
$noticeName = '著作権・利用条件.txt'
$assetHeading = '■ 原作画像の出典と利用条件'
if ($ApprovedClassicAssets) {
    $assets = (Resolve-Path -LiteralPath $ApprovedClassicAssets).Path
    $notices = @('CardWirth-1.28-ReadMe_1st_Full.txt', 'CardWirthPy-Classic-Skin-ReadMe.txt')
    foreach ($name in $notices) { Add-ReleaseFile (Join-Path $assets $name) "App/$name" }
    $manifest = Join-Path $assets 'CLASSIC-ASSET-NOTICES.txt'
    if (Test-Path -LiteralPath $manifest -PathType Leaf) {
        $assetText = Get-Content -LiteralPath $manifest -Encoding UTF8 -Raw
    } else {
        $manifest = Join-Path (Split-Path -Parent $assets) $noticeName
        $previous = Get-Content -LiteralPath $manifest -Encoding UTF8 -Raw
        $parts = $previous -split [regex]::Escape($assetHeading), 2
        if ($parts.Count -ne 2) { throw "Missing image notice in $manifest" }
        $assetText = $parts[1].TrimStart()
    }
    # The legacy exclusion list describes one old ZIP, not the image permissions.
    $assetText = $assetText -replace '(?m)^原作EXE由来の起動アイコン、権利の分かれるMIDI・効果音、シナリオ、NEXT由来のAspirin音源は含めていません。\r?\n', ''
    $assetText = $assetText.Replace('app/', 'App/').Replace('appから', 'Appから').Replace(
        '同梱の CardWirth-1.28-', '同梱の App/CardWirth-1.28-')
    $imageCount = 0
    foreach ($line in $assetText -split '\r?\n') {
        if ($line -match '^(Classic(?:Table|Title)/(?:[A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+\.(?:bmp|png))(?: <- |$)') {
            Add-ReleaseFile (Join-Path $assets $Matches[1]) "App/$($Matches[1])"
            $imageCount++
        }
    }
    if (!$imageCount) { throw "No approved images were listed in $manifest" }
}

$iwaExe = & (Join-Path $PSScriptRoot 'Build-REIWA.ps1') -EngineRoot $engine -WithoutReferenceAssets -DistributionBuild -LauncherIcon $icon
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
        Add-ReleaseFile (Join-Path $skin $relative) "App/$folder/$($Matches[2])"
    }
    'BGM・効果音・追加背景は CardWirthPy Classic に収録された素材です。
「システム・スクリーンショット.ogg」は同スキンの説明書でパブリックドメインと明記されています。
その他の同梱素材の著作権は groupAsk と赤塚晋也氏にあります。ループ情報などはハルキゲニア氏が変更しています。
一部の効果音は含まれません。
素材の利用条件は App\CardWirthPy-Classic-Skin-ReadMe.txt に記載されています。
MIDI音源については下記のSoundFontの項をご覧ください。'
} else {
    '起動曲は同梱していません。'
}

# Audit the actual clean publish, including native files missing from .deps.json.
$distributionLicenses = Join-Path $build 'DistributionLicenses'
python -X utf8 (Join-Path $PSScriptRoot 'tools/collect-distribution-notices.py') `
    --build $build --assets (Join-Path $PSScriptRoot 'obj/project.assets.json') --output $distributionLicenses | Out-Host
if ($LASTEXITCODE) { throw 'Review the published dependencies and redistribution notices before packaging.' }

foreach ($item in Get-ChildItem -LiteralPath $build -Recurse -File -Force) {
    $name = $item.FullName.Substring($build.Length + 1).Replace('\', '/')
    if ($item.Extension -eq '.pdb') { continue }
    if ($item.Extension -eq '.sf2' -or $name -eq 'Audio/SoundFont.txt') { throw "Unexpected legacy SoundFont in distribution build: $name" }
    if ($name -match '^(?:Inns?|Yado|Saves?|Scenario|ClassicTable|ClassicTitle|ClassicAudio)(?:/|$)' -or
        $item.Extension -in '.wsm', '.wid', '.wyd', '.wpt', '.wch', '.wsn', '.log', '.zip' -or
        $name -in 'settings.json', 'fonts.json') {
        throw "Unexpected local data in clean publish output: $name"
    }
    Add-ReleaseFile $item.FullName "App/$name"
}
foreach ($required in @('IWA.exe', 'cardwirth-engine.exe', 'LICENSE-IWA.txt', 'LICENSE-CardWirthRE.txt',
    'THIRD-PARTY-NOTICES-RE.txt', 'THIRD-PARTY-SOURCE-RE.txt', 'TOOLKIT-LICENSES.txt', 'versions.json',
    'DistributionLicenses/inventory.json', 'DistributionLicenses/DistributionTerms.txt',
    'Assets/PadPrompts/LICENSE-Kenney.txt', 'Assets/PadPrompts/source.json')) {
    if (!$files.ContainsKey("App/$required")) { throw "Missing required package file: $required" }
}

# The vendored controller artwork is redistributed under the original CC0 notice.
$padRoot = Join-Path $build 'Assets/PadPrompts'
$padManifest = Get-Content -LiteralPath (Join-Path $padRoot 'source.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($padManifest.license -ne 'CC0-1.0' -or $padManifest.author -ne 'Kenney') { throw 'Unexpected gamepad artwork notice.' }
foreach ($entry in $padManifest.files) {
    if ($entry.file -notmatch '^[A-Za-z0-9_-]+\.(svg|txt)$') { throw "Invalid gamepad artwork name: $($entry.file)" }
    $source = Join-Path $padRoot $entry.file
    if (!$files.ContainsKey("App/Assets/PadPrompts/$($entry.file)") -or
        (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $entry.sha256) {
        throw "Missing or changed gamepad artwork: $($entry.file)"
    }
}

# The UI dependencies and their licenses must describe the actual runtime build.
$deps = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $build 'IWA.deps.json') | ConvertFrom-Json
$toolkitVersions = @(
    'CommunityToolkit.Common/8.2.1',
    'CommunityToolkit.WinUI.Animations/8.2.251219',
    'CommunityToolkit.WinUI.Behaviors/8.2.251219',
    'CommunityToolkit.WinUI.Controls.Primitives/8.2.251219',
    'CommunityToolkit.WinUI.Controls.SettingsControls/8.2.251219',
    'CommunityToolkit.WinUI.Extensions/8.2.251219',
    'CommunityToolkit.WinUI.Helpers/8.2.251219',
    'CommunityToolkit.WinUI.Triggers/8.2.251219',
    'Microsoft.Xaml.Behaviors.WinUI.Managed/3.0.0'
)
$actualToolkitVersions = @($deps.libraries.PSObject.Properties.Name | Where-Object {
    $_ -match '^(CommunityToolkit\.|Microsoft\.Xaml\.Behaviors\.)'
})
if (Compare-Object $toolkitVersions $actualToolkitVersions) {
    throw 'Update TOOLKIT-LICENSES.txt and its version check for the published UI dependencies before packaging.'
}

$outputDir = Split-Path -Parent $destination
[IO.Directory]::CreateDirectory($outputDir) | Out-Null
$id = [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) "reiwa-package-$id"
[IO.Directory]::CreateDirectory($scratch) | Out-Null
$launcher = Join-Path $scratch 'CardWirth REIWA.exe'
$readmeName = 'はじめに.txt'
$notice = Join-Path $scratch $noticeName
$readme = Join-Path $scratch $readmeName
$releaseInventory = Join-Path $scratch 'release-inventory.json'
$soundFontFiles = @('Aspirin.sf2', 'SoundFont.txt', 'Fairytale-LICENSE.txt', 'Fairytale-Credits.md', 'Fairytale-Readme.md', 'Fairytale-Release.json')
$temporaryZip = Join-Path $outputDir ".$id.tmp"
try {
    if ($ReleaseVersion) {
        $releaseMarker = Join-Path $scratch 'release-version.txt'
        [IO.File]::WriteAllText($releaseMarker, $ReleaseVersion)
        Add-ReleaseFile $releaseMarker 'App/release-version.txt'
    }
    $bankArgs = if ($SoundFontReceipt) { @('--receipt', (Resolve-Path -LiteralPath $SoundFontReceipt).Path) } else { @() }
    python -X utf8 (Join-Path $PSScriptRoot 'tools/fetch-fairytale-soundfont.py') --output $scratch @bankArgs | Out-Host
    if ($LASTEXITCODE) { throw 'Could not verify the Fairytale SoundFont; no ZIP was created.' }
    foreach ($name in $soundFontFiles) { Add-ReleaseFile (Join-Path $scratch $name) "App/Audio/$name" }
    $bank = Get-Content -LiteralPath (Join-Path $scratch 'Fairytale-Release.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $compilerArgs = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
        '/reference:System.Windows.Forms.dll', "/out:$launcher")
    if ($icon) {
        $compilerArgs += "/win32icon:$icon"
        Add-ReleaseFile $icon 'App/REIWA.ico'
        Add-ReleaseFile $LauncherIconRights 'App/REIWA-ICON-RIGHTS.txt'
    }
    & $compiler @compilerArgs (Join-Path $PSScriptRoot 'tools/ReleaseLauncher.cs.txt') (Join-Path $PSScriptRoot 'DistributionTerms.cs') | Out-Host
    if ($LASTEXITCODE) { throw 'Launcher build failed.' }
    if ($icon) {
        if ((Get-FileHash -LiteralPath $icon -Algorithm SHA256).Hash -ne $iconDigest) {
            throw 'The approved icon changed during packaging.'
        }
        python -X utf8 (Join-Path $PSScriptRoot 'tools/verify-application-icon.py') $icon $launcher $iwaExe | Out-Host
        if ($LASTEXITCODE) { throw 'The embedded icons do not match the approved ICO.' }
    }
    $assetNote = if ($ApprovedClassicAssets) {
        '原作画像（CardWirth 1.28）の著作権は groupAsk にあります。
CardWirthPy Classic の素材については、App\CardWirthPy-Classic-Skin-ReadMe.txt もご覧ください。'
    } else { '原作の画像素材は同梱していません。' }
    $rights = @"
CardWirth REIWA　著作権・利用条件

$assetNote

■ プログラム
Copyright (c) 2026 kintsuba
IWA と CardWirthRE は MIT ライセンスで公開しています。
このライセンスは、原作画像や音楽などの素材には適用されません。

IWA　App\LICENSE-IWA.txt
https://github.com/kintsuba/IWA
同梱ライブラリとMicrosoftランタイムの利用条件　App\DistributionLicenses\inventory.json
画面表示の依存ライブラリ　App\TOOLKIT-LICENSES.txt
CardWirthRE　App\LICENSE-CardWirthRE.txt
https://github.com/kintsuba/CardWirthRE

■ ゲームパッドの操作アイコン
Kenney Input Prompts 1.5A / CC0 1.0
https://kenney.nl/assets/input-prompts
ライセンス原文・取得情報　App\Assets\PadPrompts\LICENSE-Kenney.txt、source.json
"@
    if ($IncludeClassicMedia) {
        $rights += "`r`n`r`n■ 音楽・効果音・追加背景`r`n$musicNote"
    }
    if ($icon) {
        $rights += "`r`n`r`n■ 起動アイコン`r`n出典・利用条件は App\REIWA-ICON-RIGHTS.txt をご覧ください。`r`nSHA-256: $iconDigest"
    }
    $rights += @"

■ SoundFont
Aspirin DX Soundbank - Fairytale Edition ($($bank.tag)) / CC0 1.0
$($bank.release)
SHA-256: $($bank.sha256)
ライセンス原文・素材の出典・取得情報は App\Audio\Fairytale-LICENSE.txt、Fairytale-Credits.md、Fairytale-Release.json に記載しています。
従来のNEXT由来のAspirin音源は同梱していません。
"@
    if ($ApprovedClassicAssets) {
        $rights += "`r`n`r`n$assetHeading`r`n$($assetText.TrimEnd())"
    }
    [IO.File]::WriteAllText($notice, $rights + [Environment]::NewLine, [Text.UTF8Encoding]::new($true))
    Add-ReleaseFile $notice $noticeName
    $date = [DateTime]::UtcNow.AddHours(9).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $contents = @"
CardWirth REIWA α版（Windows x64） $ReleaseVersion
$date

素材の出典と利用条件は「$noticeName」をご覧ください。

■ 起動
1. ZIPを右クリックし、「すべて展開」を選びます。
2. 展開先の「CardWirth REIWA」フォルダーで「CardWirth REIWA.exe」を開きます。
   App フォルダーは起動ファイルと同じ場所に置いたままにしてください。
3. 初回起動時は App\DistributionLicenses\DistributionTerms.txt と記載のライセンス原文を確認し、同意する場合のみ起動してください。
4. 「スタート」で宿の選択画面を開きます。新しい宿を作るか、「取込」で既存の宿を取り込みます。
5. 新しい宿では「パーティ編成」で冒険者を登録し、パーティを組みます。
6. 宿の「貼紙を見る」を開き、シナリオのフォルダーやZIPをドロップして追加します。
   展開済みの作品は App\Scenario に置くこともできます。Scenario がなければ作成してください。
7. 遊びたい作品を選び、「依頼を受ける」を押します。

■ 更新
起動時に GitHub Releases で新版を確認します。宿や冒険の画面下の「…」に赤い点が付いたら、
「最新版に更新…」からダウンロードできます。更新はゲーム終了後に適用されます。
旧版は .update- で始まるフォルダーに残ります。新版で遊べることを確認してから整理してください。

$(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'docs/alpha-guide.txt') -Raw -Encoding UTF8)

■ このα版について
シナリオ、宿データは同梱していません。MIDI音源はAspirin DX Soundbank - Fairytale Editionです。起動アイコンは別途出典・利用条件を確認できた素材に限り同梱します。
宿は通常 %LOCALAPPDATA%\CardWirth REIWA\Inns に保存されます。
$(if (!$IncludeClassicMedia) { $musicNote } else { "一部の効果音は含まれません。" })
起動ファイルは未署名です。Windowsが実行を止めた場合は、保護機能を変更せず配布元までお知らせください。

IWA: $iwaRevision
CardWirthRE: $engineRevision
"@
    [IO.File]::WriteAllText($readme, $contents + [Environment]::NewLine, [Text.UTF8Encoding]::new($true))
    Add-ReleaseFile $launcher 'CardWirth REIWA.exe'
    Add-ReleaseFile $readme $readmeName
    # Seal the full release entry set, including the approved optional assets.
    $releaseRows = foreach ($name in ($files.Keys | Sort-Object)) {
        [ordered]@{ file = $name; sha256 = (Get-FileHash -LiteralPath $files[$name] -Algorithm SHA256).Hash.ToLowerInvariant() }
    }
    [IO.File]::WriteAllText($releaseInventory, (ConvertTo-Json -InputObject @($releaseRows) -Depth 3),
        [Text.UTF8Encoding]::new($false))
    Add-ReleaseFile $releaseInventory 'App/DistributionLicenses/release-inventory.json'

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
    foreach ($file in @($temporaryZip, $launcher, $readme, $notice, $releaseInventory) + @($soundFontFiles | ForEach-Object { Join-Path $scratch $_ })) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { [IO.File]::Delete($file) }
    }
    [IO.Directory]::Delete($scratch)
}
