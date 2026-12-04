param(
    [Parameter(Mandatory)][string]$EngineRoot,
    [string]$ClassicSkinRoot
)
$ErrorActionPreference = 'Stop'
$engine = (Resolve-Path -LiteralPath $EngineRoot).Path
$target = Join-Path $PSScriptRoot 'out/cargo'
$buildId = [Guid]::NewGuid().ToString('N')
$output = Join-Path $PSScriptRoot "out/reiwa-builds/$buildId/REIWA"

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
dotnet publish (Join-Path $PSScriptRoot 'IWA.csproj') -c Release -r win-x64 --self-contained true -o $output | Out-Host
if ($LASTEXITCODE) { throw 'IWA のビルドに失敗しました。' }
Copy-Item -LiteralPath (Join-Path $target 'release/cardwirth-engine.exe') -Destination $output
if ($ClassicSkinRoot) { & (Join-Path $PSScriptRoot 'Import-ClassicTitle.ps1') -SkinRoot $ClassicSkinRoot -AppDirectory $output }
[ordered]@{
    IWA = $iwaVersion.revision
    CardWirthRE = $engineVersion.revision
    IwaDirty = $iwaVersion.dirty
    CardWirthReDirty = $engineVersion.dirty
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'versions.json') -Encoding utf8
Write-Output (Join-Path $output 'IWA.exe')
