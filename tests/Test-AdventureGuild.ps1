param([switch]$Live)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
# Keep probe outside WinUI's source glob.
$probe = Join-Path ([IO.Path]::GetTempPath()) ("iwa-guild-test-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $probe | Out-Null
$source = [Security.SecurityElement]::Escape((Resolve-Path (Join-Path $PSScriptRoot '..\AdventureGuildClient.cs')).Path)
$cache = [Security.SecurityElement]::Escape((Resolve-Path (Join-Path $PSScriptRoot '..\GuildListingCache.cs')).Path)
$detailCache = [Security.SecurityElement]::Escape((Resolve-Path (Join-Path $PSScriptRoot '..\GuildDetailCache.cs')).Path)
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net9.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>
  <Nullable>enable</Nullable><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup><Compile Include="$source" Link="AdventureGuildClient.cs"/><Compile Include="$cache" Link="GuildListingCache.cs"/><Compile Include="$detailCache" Link="GuildDetailCache.cs"/></ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $probe 'GuildVerify.csproj')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'GuildParserFixture.cs.txt') -Destination (Join-Path $probe 'Program.cs')
'<configuration><packageSources><clear /></packageSources></configuration>' |
    Set-Content -LiteralPath (Join-Path $probe 'NuGet.Config')
$dotnetArgs = @('run', '--project', (Join-Path $probe 'GuildVerify.csproj'), '--disable-build-servers', '--verbosity', 'quiet')
if ($Live) { $dotnetArgs += @('--', '--live') }
dotnet @dotnetArgs
if ($LASTEXITCODE -ne 0) { throw "Guild parser check failed ($LASTEXITCODE)" }
