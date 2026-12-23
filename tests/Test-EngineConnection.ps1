param([string]$Engine)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$probe = Join-Path $root ('out/engine-connection-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$probe/Resources" | Out-Null
foreach ($file in 'Localization.cs','EngineFailure.cs','EngineConnection.cs','NumericDisplay.cs','Resources/Messages.resx') {
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination (Join-Path $probe $file)
}
Copy-Item "$PSScriptRoot/EngineConnectionFixture.cs.txt" "$probe/Program.cs"
Copy-Item "$PSScriptRoot/EngineConnectionFixtureSettings.cs.txt" "$probe/IsolatedSettings.cs"
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <RootNamespace>IWA</RootNamespace>
    <NeutralLanguage>ja</NeutralLanguage>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
'@ | Set-Content "$probe/Test.csproj"
'<configuration><packageSources><clear /></packageSources></configuration>' | Set-Content "$probe/NuGet.Config"

$engines = @()
if ($Engine) { $engines += (Resolve-Path -LiteralPath $Engine).Path }
dotnet run --project "$probe/Test.csproj" -- @engines
if ($LASTEXITCODE -ne 0) { throw "Engine connection tests failed ($LASTEXITCODE)" }
