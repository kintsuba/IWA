$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$run = New-Item -ItemType Directory -Path (Join-Path $root "out/gamepad-input-$([guid]::NewGuid().ToString('N'))")
Copy-Item -LiteralPath "$root/PadInput.cs", "$root/PadSpatial.cs", "$root/PadButtonProfile.cs" -Destination $run.FullName
Copy-Item -LiteralPath "$root/tests/PadInputFixture.cs.txt" -Destination (Join-Path $run.FullName 'Program.cs')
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
if ($LASTEXITCODE) { throw 'Gamepad input tests failed.' }

