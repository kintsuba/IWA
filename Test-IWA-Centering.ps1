[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Executable,
    [ValidateRange(0.5, 2.0)]
    [double]$CardCaptionScale = 1,
    [ValidateRange(1, 300)]
    [int]$ResponseTimeoutSeconds = 30
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;

public static class IwaCoverBounds
{
    public static int[] Read(string path, int clientLeft, int clientTop, int clientBottom)
    {
        using (var image = new Bitmap(path))
        {
            // The visible binding background from LedgerTheme.Cover.
            int binding = Color.FromArgb(0x34, 0x21, 0x2A).ToArgb();
            int left = image.Width, right = -1;
            for (int x = 0; x < image.Width; x++)
            {
                int samples = 0;
                for (int y = clientTop; y < clientBottom; y += 4)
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
            // The status bar is solid along the edge, outside the book and controls.
            int footerTop = clientBottom - 4;
            int footerSampleX = clientLeft + 4;
            int footer = image.GetPixel(footerSampleX, footerTop).ToArgb();
            while (footerTop > clientTop && image.GetPixel(footerSampleX, footerTop - 1).ToArgb() == footer)
                footerTop--;
            if (clientBottom - footerTop < 24 || footerTop < (clientTop + clientBottom) / 2)
                throw new InvalidOperationException("Could not find the status bar in " + path);

            int top = -1, bottom = -1;
            for (int y = clientTop; y < footerTop; y++)
            {
                int samples = 0;
                for (int x = left + 28; x < right - 28; x += 4)
                    if (image.GetPixel(x, y).ToArgb() == binding) samples++;
                if (samples * 8 < right - left - 56) continue;
                if (top == -1) top = y;
                bottom = y;
            }
            return new[] { left, right, top, bottom, footerTop };
        }
    }
}
'@

$run = Join-Path $PSScriptRoot "out/centering-test/$([Guid]::NewGuid().ToString('N'))"
$null = New-Item -ItemType Directory -Path $run -Force
$fonts = Join-Path $run 'fonts.json'
[IO.File]::WriteAllText($fonts, (@{ cardCaption = @{ scale = $CardCaptionScale } } | ConvertTo-Json -Compress))
$inspect = Join-Path $PSScriptRoot 'Inspect-IWA.ps1'
$inns = Join-Path $run 'Inns'
$scenarioRoot = Join-Path $run 'Scenario'
$questPath = Join-Path $scenarioRoot '見本の依頼/洞窟'
$null = New-Item -ItemType Directory -Path $questPath -Force
$cp932 = [Text.Encoding]::GetEncoding(932)
$summary = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $questPath 'Summary.wsm')))
try {
    $summary.Write([int]0)
    foreach ($value in '洞窟の調査', '洞窟の奥を調査してください。', '見本の作者', '') {
        $bytes = $cp932.GetBytes($value + "`0")
        $summary.Write([int]$bytes.Length)
        $summary.Write([byte[]]$bytes)
    }
    foreach ($value in 0, 40001, 0, 0, 0, 1, 3) { $summary.Write([int]$value) }
} finally { $summary.Dispose() }
[IO.File]::WriteAllText((Join-Path $questPath 'Readme.txt'), '依頼書の添付文書です。', $cp932)
[IO.File]::WriteAllText((Join-Path $questPath '旅の記録.md'), 'こちらも同梱文書です。')
$app = (Resolve-Path -LiteralPath $Executable).Path
Write-Output "Executable: $app"
$start = [Diagnostics.ProcessStartInfo]::new('powershell.exe')
$start.UseShellExecute = $false
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
$start.Arguments = "-NoProfile -File `"$inspect`" -Executable `"$app`" -InnDirectory `"$inns`" -FontSettings `"$fonts`" -ScenarioDirectory `"$scenarioRoot`""
$agent = [Diagnostics.Process]::Start($start)
$inputStream = $agent.StandardInput.BaseStream
$failures = [Collections.Generic.List[string]]::new()
$screen = 'title'
$lastActivation = ''

function Read-Reply($command) {
    $context = "$command (layout check: $screen, last activation: '$lastActivation')"
    $reply = $agent.StandardOutput.ReadLineAsync()
    if (!$reply.Wait([TimeSpan]::FromSeconds($ResponseTimeoutSeconds))) {
        throw "Timed out after ${ResponseTimeoutSeconds}s waiting for $context."
    }
    $line = $reply.GetAwaiter().GetResult()
    if ($null -eq $line) { throw "Inspector closed before replying to $context." }
    $line | ConvertFrom-Json
}

function Send-Request($request) {
    # Write UTF-8 bytes without a BOM so the first line starts with JSON in Windows PowerShell.
    $bytes = [Text.Encoding]::UTF8.GetBytes(($request | ConvertTo-Json -Compress) + "`n")
    $inputStream.Write($bytes, 0, $bytes.Length)
    $inputStream.Flush()
    $command = "$($request.command) $($request.name)$($request.id)".TrimEnd()
    $reply = Read-Reply $command
    if (!$reply.ok) { throw "$command (layout check: $screen, last activation: '$lastActivation') failed: $($reply.error)" }
    $reply.result
}

function Wait-Control($name, $type = 'Button') {
    $null = Send-Request @{ command = 'wait'; name = $name; type = $type }
}

function Click($name, $type = 'Button') {
    Wait-Control $name $type
    $null = Send-Request @{ command = 'activate'; name = $name; type = $type }
    $script:lastActivation = $name
}

function Get-CardBounds($state, $name) {
    $cards = @($state.controls | Where-Object { $_.type -eq 'Button' -and $_.name -ceq $name })
    if ($cards.Count -eq 1) { $cards[0].bounds }
}

function Assert-CardRatios($screen, $width, $cardNames) {
    $state = Send-Request @{ command = 'state'; bounds = $true }
    foreach ($name in $cardNames) {
        $bounds = Get-CardBounds $state $name
        if (!$bounds.width -or !$bounds.height) {
            throw "Expected visible card '$name' in $screen at ${width}px."
        }
        $expectedHeight = $bounds.width * 110 / 80
        if ([Math]::Abs($bounds.height - $expectedHeight) -gt 2) {
            $failures.Add("$screen at ${width}px, card '$name' was $($bounds.width)x$($bounds.height) (expected 8:11)")
        }
    }
}

function Assert-Centered($screen, $cardNames, $wideCardNames, $narrowHeight = 730, $wideHeight = 1000) {
    $script:screen = $screen
    foreach ($width in 560, 1600) {
        $height = if ($width -eq 560) { $narrowHeight } else { $wideHeight }
        $null = Send-Request @{ command = 'resize'; width = $width; height = $height }
        $path = Join-Path $run "$screen-$width.png"
        Start-Sleep -Milliseconds 350
        $shot = Send-Request @{ command = 'screenshot'; path = $path }
        if ($shot.width -ne $width -or $shot.height -ne $height) {
            throw "Requested ${width}x$height, captured $($shot.width)x$($shot.height). See $path"
        }
        $left, $right, $top, $bottom, $footerTop = [IwaCoverBounds]::Read($path, $shot.clientLeft, $shot.clientTop, $shot.clientBottom)
        $offset = ($left + $right + 1 - $shot.width) / 2
        $check = "$screen at $($width)x$height (horizontal offset $($offset)px)"
        if ([Math]::Abs($offset) -gt 4) { $failures.Add("$check exceeded 4px") }
        if ($top -ge $shot.clientTop -and $bottom - $top -gt 100) {
            $coverCenter = ($top + $bottom + 1) / 2
            $clientCenter = ($shot.clientTop + $shot.clientBottom) / 2
            $coverHalfHeight = ($bottom + 1 - $top) / 2
            $centerAboveBar = $footerTop - 14 * $shot.dpi / 96 - $coverHalfHeight
            $verticalOffset = $coverCenter - [Math]::Min($clientCenter, $centerAboveBar)
            $check += " (vertical offset $($verticalOffset)px)"
            if ([Math]::Abs($verticalOffset) -gt 4) { $failures.Add("$check exceeded 4px") }
        } elseif ($width -eq 1600) {
            $failures.Add("Could not find both horizontal cover edges for $check")
        }
        $cards = @($cardNames | Where-Object { $_ })
        if ($width -eq 1600 -and $wideCardNames) { $cards += $wideCardNames }
        if ($cards.Count) { Assert-CardRatios $screen $width $cards }
        Write-Output $check
    }
}

try {
    $ready = Read-Reply 'startup'
    if (!$ready.ready) { throw "IWA failed to start: $($ready.error)" }
    if ($ready.versions) { Write-Output "Versions: $($ready.versions | ConvertTo-Json -Compress)" }
    else { Write-Output 'Versions: no versions.json found beside the executable.' }
    if ($env:CARDWIRTHRE_ENGINE) { Write-Output "Engine override: $env:CARDWIRTHRE_ENGINE" }

    Wait-Control 'スタート'
    Assert-Centered 'title' @('スタート', '終了')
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
    Assert-Centered 'inn-empty' @('宿帳を開く', 'アルバム')
    Click '貼紙を見る'
    Wait-Control '見本の依頼' 'ListItem'
    Click 'フォルダーを開く'
    Wait-Control '洞窟の調査' 'ListItem'
    $null = Send-Request @{ command = 'wait'; id = 'ScenarioOverview'; name = '洞窟の奥を調査してください。' }
    Assert-Centered 'scenario-board'
    $null = Send-Request @{ command = 'resize'; width = 560; height = 730 }
    Click '依頼を見る'
    Wait-Control '一覧に戻る'
    Assert-Centered 'scenario-quest'
    Click '添付文書'
    $null = Send-Request @{ command = 'wait'; id = 'ScenarioDocument'; name = '依頼書の添付文書です。' }
    Assert-Centered 'scenario-document'
    Click '上のフォルダーへ'
    $null = Send-Request @{ command = 'set'; name = 'シナリオを検索'; type = 'Edit'; value = '見本の作者' }
    Wait-Control '洞窟の調査' 'ListItem'
    Click '宿へ戻る'
    Click '宿帳を開く'
    Wait-Control '新規登録'
    Assert-Centered 'book-empty'
    Click '新規登録'
    Wait-Control '名前' 'Edit'
    $null = Send-Request @{ command = 'set'; name = '名前'; type = 'Edit'; value = 'リサ' }
    Wait-Control '次へ'
    Assert-Centered 'registration-basic'
    $portraitButtons = @{}
    $portraitState = Send-Request @{ command = 'state'; bounds = $true }
    foreach ($label in '前の顔画像', '次の顔画像', '顔画像を解除', '画像を選ぶ…') {
        $portraitButtons[$label] = Get-CardBounds $portraitState $label
        if (!$portraitButtons[$label].width) { throw "Expected visible portrait button '$label'." }
    }
    $previous = $portraitButtons['前の顔画像']
    $next = $portraitButtons['次の顔画像']
    $clear = $portraitButtons['顔画像を解除']
    $pick = $portraitButtons['画像を選ぶ…']
    $clearOffset = ($clear.x + $clear.width / 2) - ($next.x + $next.width / 2)
    if ($previous.x -ge $next.x -or [Math]::Abs($clearOffset) -gt 2 -or
        ($clear.y + $clear.height) -gt $next.y -or $pick.y -le $next.y) {
        throw 'Expected portrait arrows on either side, clear above the right arrow, and image picker below.'
    }
    if (Test-Path (Join-Path (Split-Path $app) 'ClassicTitle/Face')) {
        Click '前の顔画像'
        Click '顔画像を解除'
        Start-Sleep -Milliseconds 150
        Click '次の顔画像'
    }
    Click '次へ'
    Wait-Control '知将型'
    Assert-Centered 'registration-aptitude'
    Click '次へ'
    Wait-Control '登録'
    Click '誠実'
    Click '無欲'
    Assert-Centered 'registration-traits'
    $traitState = Send-Request @{ command = 'state'; bounds = $true }
    $firstTrait = Get-CardBounds $traitState '秀麗'
    $secondRowTrait = Get-CardBounds $traitState '都会育ち'
    if (!$firstTrait.height -or !$secondRowTrait.height -or
        [Math]::Abs($secondRowTrait.y - ($firstTrait.y + $firstTrait.height)) -gt 2) {
        throw 'Expected adjacent trait rows separated only by the rule line.'
    }
    Click '登録'
    Wait-Control '編入'
    Assert-Centered 'book-populated'
    Click '編入'
    Wait-Control '新規登録'
    Click '戻る'
    Wait-Control 'パーティ情報'
    Assert-Centered 'inn-party' @('宿帳を開く', 'リサ') @('パーティ情報') -narrowHeight 1260
    $firstCard = Get-CardBounds (Send-Request @{ command = 'state'; bounds = $true }) 'リサ'
    Click '宿帳を開く'
    Click '新規登録'
    Wait-Control '名前' 'Edit'
    $null = Send-Request @{ command = 'set'; name = '名前'; type = 'Edit'; value = 'レオン' }
    Click '次へ'
    Click '次へ'
    Click '登録'
    Click '編入'
    Wait-Control '新規登録'
    Click '戻る'
    Wait-Control 'レオン'
    Assert-Centered 'inn-party-two' @('宿帳を開く', 'リサ', 'レオン') -narrowHeight 1260
    $state = Send-Request @{ command = 'state'; bounds = $true }
    $leftCard = Get-CardBounds $state 'リサ'
    $rightCard = Get-CardBounds $state 'レオン'
    if ([Math]::Abs($leftCard.x - $firstCard.x) -gt 2 -or
        [Math]::Abs($leftCard.y - $rightCard.y) -gt 2 -or
        $rightCard.x -lt ($leftCard.x + $leftCard.width)) {
        $failures.Add('Adding a party member moved the first card or failed to place the new card to its right')
    }

    Click 'パーティ情報'
    Wait-Control '宿画面へ'
    Assert-Centered 'party-order'
    $null = Send-Request @{ command = 'quit' }
    if ($failures.Count) { throw "Layout checks failed: $($failures -join '; ')." }
    Write-Output 'PASS: covers are centered, tested cards retain the Classic ratio, and party cards fill from the left.'
} finally {
    $inputStream.Close()
    if (!$agent.WaitForExit(5000)) {
        # Windows PowerShell runs on .NET Framework, where Process.Kill has no tree option.
        taskkill.exe /PID $agent.Id /T /F | Out-Host
    }
    $agent.Dispose()
    Write-Output "Test captures: $run"
}
