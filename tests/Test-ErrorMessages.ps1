param([string]$Engine, [string]$LegacyEngine)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$probe = Join-Path $root ('out/error-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$probe/Resources" | Out-Null
foreach ($file in 'Localization.cs','EngineFailure.cs','EngineConnection.cs','NumericDisplay.cs','ErrorMessages.cs','Resources/Messages.resx') {
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination (Join-Path $probe $file)
}
Copy-Item "$PSScriptRoot/ErrorMessages.cs.txt" "$probe/Program.cs"
# EngineConnection also uses settings; keep the fixture isolated and use the
# actual LocalizedException defined in ErrorMessages.cs.
$fixture = [IO.File]::ReadAllText("$PSScriptRoot/EngineConnectionFixtureSettings.cs.txt")
$boundary = $fixture.IndexOf('internal sealed class LocalizedException', [StringComparison]::Ordinal)
if ($boundary -lt 0) { throw 'Missing fixture exception boundary' }
[IO.File]::WriteAllText("$probe/IsolatedSettings.cs", $fixture.Substring(0,$boundary), [Text.UTF8Encoding]::new($false))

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

# Validate literal keys in the application as well as the standalone fixture.
[xml]$resources = Get-Content "$root/Resources/Messages.resx" -Raw -Encoding utf8
$keys = $resources.root.data.name
foreach ($source in Get-ChildItem $root -Filter '*.cs') {
    foreach ($match in [regex]::Matches([IO.File]::ReadAllText($source.FullName), '"((?:Engine|Error)\.[\w.]+)"')) {
        if ($keys -cnotcontains $match.Groups[1].Value) { throw "Missing resource $match in $source" }
    }
}
$engines = @()
foreach ($path in $Engine, $LegacyEngine) {
    if ($path) { $engines += (Resolve-Path $path).Path }
}
dotnet run --project "$probe/Test.csproj" -- @engines
if ($LASTEXITCODE -ne 0) { throw "Error message tests failed ($LASTEXITCODE)" }
