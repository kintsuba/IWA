param([Parameter(Mandatory=$true)][string]$Engine)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$probe = Join-Path $root ('out/scenario-import-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$probe/Resources" | Out-Null
foreach ($file in 'Localization.cs','EngineFailure.cs','EngineConnection.cs','NumericDisplay.cs','ScenarioImportPolicy.cs','Resources/Messages.resx') {
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination (Join-Path $probe $file)
}
Copy-Item "$PSScriptRoot/EngineConnectionFixtureSettings.cs.txt" "$probe/IsolatedSettings.cs"
Copy-Item "$PSScriptRoot/ScenarioImportFixture.cs.txt" "$probe/Program.cs"
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
    <PlatformTarget>x64</PlatformTarget>
    <RootNamespace>IWA</RootNamespace>
    <NeutralLanguage>ja</NeutralLanguage>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
"@ | Set-Content "$probe/Test.csproj"
'<configuration><packageSources><clear /></packageSources></configuration>' | Set-Content "$probe/NuGet.Config"
$enginePath = (Resolve-Path -LiteralPath $Engine).Path
dotnet run --project "$probe/Test.csproj" -- $enginePath
if ($LASTEXITCODE -ne 0) { throw "Scenario import tests failed ($LASTEXITCODE)" }
