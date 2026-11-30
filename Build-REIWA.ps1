param(
    [Parameter(Mandatory)][string]$EngineRoot,
    [string]$ClassicSkinRoot
)
$ErrorActionPreference = 'Stop'
$engine = (Resolve-Path -LiteralPath $EngineRoot).Path
$target = Join-Path $PSScriptRoot 'out/cargo'
$output = Join-Path $PSScriptRoot 'out/REIWA'
cargo build --locked --release --manifest-path (Join-Path $engine 'Cargo.toml') --target-dir $target
if ($LASTEXITCODE) { throw 'CardWirthRE のビルドに失敗しました。' }
dotnet publish (Join-Path $PSScriptRoot 'IWA.csproj') -c Release -r win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true -o $output
if ($LASTEXITCODE) { throw 'IWA のビルドに失敗しました。' }
Copy-Item -LiteralPath (Join-Path $target 'release/cardwirth-engine.exe') -Destination $output
if ($ClassicSkinRoot) { & (Join-Path $PSScriptRoot 'Import-ClassicTitle.ps1') -SkinRoot $ClassicSkinRoot -AppDirectory $output }
$iwaRevision = git -C $PSScriptRoot rev-parse HEAD
if ($LASTEXITCODE) { throw 'IWA のリビジョンを取得できませんでした。' }
$reRevision = git -C $engine rev-parse HEAD
if ($LASTEXITCODE) { throw 'CardWirthRE のリビジョンを取得できませんでした。' }
[ordered]@{ IWA = $iwaRevision; CardWirthRE = $reRevision } | ConvertTo-Json | Set-Content (Join-Path $output 'versions.json') -Encoding utf8
Write-Output (Join-Path $output 'IWA.exe')
