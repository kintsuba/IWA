# Compare logical line boundaries independently of WinUI and the installed fonts.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$run = New-Item -ItemType Directory -Path (Join-Path $root "out/dialogue-lines-$([guid]::NewGuid().ToString('N'))")
Copy-Item -LiteralPath "$root/DialogueLines.cs" -Destination $run.FullName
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
@"
using IWA;

static void Check(string text, bool portrait, int[] expected, Dictionary<int,int>? images = null)
{
    var actual = DialogueLines.Breaks(text, portrait, images);
    if (!actual.SetEquals(expected))
        throw new Exception(text + " breaks: " + string.Join(",", actual));
}

foreach (bool portrait in new[] { true, false })
{
    int n = portrait ? 17 : 22;
    string full = new('あ', n);
    Check(full, portrait, []);
    Check(full + "い", portrait, [n]);
    Check(full + "\r\n\n" + full, portrait, []);
    Check("\n\n" + full + full + "終", portrait, [n+2, 2*n+2]);
    Check(full[..^1] + "「次の行へ」", portrait, [n]);
    Check(new string('W', n*2+1), portrait, [2*n]);
    Check(new string('ｶ', n*2+1), portrait, [2*n]);
    Check(full[..^1] + "…次", portrait, [n]);
    Check(full[..^1] + "か\u3099次", portrait, [n+1]);
    Check(full[..^1] + "🌸次", portrait, [n+1]);
    Check(full[..^1] + "#3次", portrait, [n+1], new() { [n-1] = 2 });
}
Console.WriteLine("Dialogue line checks passed.");
"@ | Set-Content "$run/Program.cs"
dotnet run --project "$run/Test.csproj"
if ($LASTEXITCODE) { throw 'Dialogue line checks failed.' }
