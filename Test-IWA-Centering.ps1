[CmdletBinding()]
param([string]$Executable)

$ErrorActionPreference = 'Stop'
if (!$Executable) { $Executable = Join-Path $PSScriptRoot 'out/REIWA/IWA.exe' }
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;

public static class IwaCoverBounds
{
    public static int[] Read(string path)
    {
        using (var image = new Bitmap(path))
        {
            // The visible binding background from LedgerTheme.Cover.
            int binding = Color.FromArgb(0x34, 0x21, 0x2A).ToArgb();
            int left = image.Width, right = -1;
            for (int x = 0; x < image.Width; x++)
            {
                int samples = 0;
                for (int y = 0; y < image.Height; y += 4)
                {
                    if (image.GetPixel(x, y).ToArgb() != binding) continue;
                    samples++;
                    if (samples < 12) continue;
                    left = Math.Min(left, x);
                    right = x;
                    break;
                }
            }
            if (right - left < 100) throw new InvalidOperationException("Could not find both edges of the cover in " + path);
            return new[] { left, right };
        }
    }
}
'@

$run = Join-Path $PSScriptRoot "out/centering-test/$([Guid]::NewGuid().ToString('N'))"
$null = New-Item -ItemType Directory -Path $run -Force
$fonts = Join-Path $run 'fonts.json'
[IO.File]::WriteAllText($fonts, '{}')
$inspect = Join-Path $PSScriptRoot 'Inspect-IWA.ps1'
$inns = Join-Path $run 'Inns'
$app = (Resolve-Path -LiteralPath $Executable).Path
$start = [Diagnostics.ProcessStartInfo]::new('powershell.exe')
$start.UseShellExecute = $false
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
$start.Arguments = "-NoProfile -File `"$inspect`" -Executable `"$app`" -InnDirectory `"$inns`" -FontSettings `"$fonts`""
$agent = [Diagnostics.Process]::Start($start)
$agent.StandardInput.AutoFlush = $true
$failures = [Collections.Generic.List[string]]::new()

function Send-Request($request) {
    # Write UTF-8 bytes without a BOM so the first line starts with JSON in Windows PowerShell.
    $bytes = [Text.Encoding]::UTF8.GetBytes(($request | ConvertTo-Json -Compress) + "`n")
    $agent.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
    $agent.StandardInput.BaseStream.Flush()
    $reply = $agent.StandardOutput.ReadLine() | ConvertFrom-Json
    if (!$reply.ok) { throw "$($request.command): $($reply.error)" }
    $reply.result
}

function Wait-Control($name, $type = 'Button') {
    $null = Send-Request @{ command = 'wait'; name = $name; type = $type }
}

function Click($name, $type = 'Button') {
    Wait-Control $name $type
    $null = Send-Request @{ command = 'activate'; name = $name; type = $type }
}

function Assert-Centered($screen) {
    foreach ($width in 560, 1600) {
        $null = Send-Request @{ command = 'resize'; width = $width; height = 730 }
        $path = Join-Path $run "$screen-$width.png"
        Start-Sleep -Milliseconds 350
        $shot = Send-Request @{ command = 'screenshot'; path = $path }
        if ($shot.width -ne $width -or $shot.height -ne 730) {
            throw "Requested ${width}x730, captured $($shot.width)x$($shot.height). See $path"
        }
        $left, $right = [IwaCoverBounds]::Read($path)
        $offset = ($left + $right + 1 - $shot.width) / 2
        $check = "$screen at ${width}px (offset ${offset}px)"
        if ([Math]::Abs($offset) -gt 4) { $failures.Add($check) }
        Write-Output $check
    }
}

try {
    $ready = $agent.StandardOutput.ReadLine() | ConvertFrom-Json
    if (!$ready.ready) { throw "IWA failed to start: $($ready.error)" }

    Wait-Control 'スタート'
    Assert-Centered 'title'
    Click 'スタート'
    Wait-Control '新規作成'
    Assert-Centered 'picker-empty'
    Click '新規作成'
    Wait-Control '宿の名前' 'Edit'
    $null = Send-Request @{ command = 'set'; name = '宿の名前'; type = 'Edit'; value = '中央揃え検証の宿' }
    Wait-Control '作成'
    Assert-Centered 'inn-create'
    Click '作成'
    Wait-Control '入る'
    Assert-Centered 'picker-selected'
    Click '入る'
    Wait-Control '宿帳を開く'
    Assert-Centered 'inn-empty'
    Click '宿帳を開く'
    Wait-Control '新規登録'
    Assert-Centered 'book-empty'
    Click '新規登録'
    Wait-Control '名前' 'Edit'
    $null = Send-Request @{ command = 'set'; name = '名前'; type = 'Edit'; value = 'リサ' }
    Wait-Control '次へ'
    Assert-Centered 'registration-basic'
    Click '次へ'
    Wait-Control '知将型'
    Assert-Centered 'registration-aptitude'
    Click '次へ'
    Wait-Control '登録'
    Assert-Centered 'registration-traits'
    Click '登録'
    Wait-Control '編入'
    Assert-Centered 'book-populated'
    Click '編入'
    Wait-Control '新規登録'
    Click '戻る'
    Wait-Control 'パーティ情報'
    Assert-Centered 'inn-party'
    Click 'パーティ情報'
    Wait-Control '宿画面へ'
    Assert-Centered 'party-order'
    $null = Send-Request @{ command = 'quit' }
    if ($failures.Count) { throw "Cover center moved by more than 4px: $($failures -join ', ')." }
    Write-Output 'PASS: all covers are centered.'
} finally {
    $agent.StandardInput.Close()
    [void]$agent.WaitForExit(5000)
    $agent.Dispose()
    Write-Output "Test captures: $run"
}
