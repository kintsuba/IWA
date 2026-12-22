# Test scenario audio cache without WinUI or any third-party assets.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$run = New-Item -ItemType Directory -Path (Join-Path $root "out/scenario-audio-cache-$([guid]::NewGuid().ToString('N'))")
Copy-Item -LiteralPath "$root/ScenarioAudioCache.cs" -Destination $run.FullName
Copy-Item -LiteralPath "$PSScriptRoot/ScenarioAudioCacheFixture.cs.txt" -Destination "$run/Program.cs"
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
"@ | Set-Content "$run/Test.csproj"
'<configuration><packageSources><clear /></packageSources></configuration>' | Set-Content "$run/NuGet.Config"
dotnet run --project "$run/Test.csproj"
if ($LASTEXITCODE) { throw 'Scenario audio cache checks failed.' }

