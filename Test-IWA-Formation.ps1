[CmdletBinding()]
param([Parameter(Mandatory)][string]$Executable)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
$utf8 = [Text.UTF8Encoding]::new($false)
$run = Join-Path $PSScriptRoot "out/formation-test/$([Guid]::NewGuid().ToString('N'))"
$inns = Join-Path $run 'Inns'
$null = New-Item -ItemType Directory -Path $inns -Force
$save = Join-Path $inns 'test.json'
$party = @('リサ', 'ロアン', 'ミナ' | ForEach-Object { @{ name = $_; level = 1; coupons = @{} } })
$longTraits = @('秀麗', '高貴の出', '都会育ち', '裕福', '厚き信仰', '誠実', '冷静沈着', '貪欲',
    '献身的', '秩序派', '進取派', '神経質', '好奇心旺盛', '過激', '楽観的', '勤勉',
    '陽気', '派手', '高慢', '上品', '武骨', '硬派', 'お人好し', '名誉こそ命')
$waiting = @(
    @{ name = 'ノア'; level = 2; coupons = @{}; registration = @{
        id = 1; profile = @{ sex = '女性'; age = '老人'; aptitude = '豪傑型'; traits = $longTraits; portrait = $null }
    } },
    @{ name = 'レン'; level = 1; coupons = @{}; registration = @{
        id = 2; profile = @{ sex = '男性'; age = '若者'; aptitude = '標準型'; traits = @(); portrait = $null }
    } }
)
[IO.File]::WriteAllText($save, (@{
    format = 'reiwa-cardwirth-inn'; version = 7; name = 'パーティ編成の検証'; last_adventurer_id = 2
    party = @{ money = 0; backpack = @(); members = $party }; adventurers = $waiting
} | ConvertTo-Json -Depth 8), $utf8)
[IO.File]::WriteAllText((Join-Path $run 'settings.json'), '{"DarkMode":true}', $utf8)
$fonts = Join-Path $run 'fonts.json'
[IO.File]::WriteAllText($fonts, '{}', $utf8)

$app = (Resolve-Path -LiteralPath $Executable).Path
$inspector = Join-Path $PSScriptRoot 'Inspect-IWA.ps1'
$start = [Diagnostics.ProcessStartInfo]::new('powershell.exe')
$start.UseShellExecute = $false
$start.RedirectStandardInput = $start.RedirectStandardOutput = $true
$start.StandardOutputEncoding = $utf8
$start.Arguments = "-NoProfile -File `"$inspector`" -Executable `"$app`" -InnDirectory `"$inns`" -FontSettings `"$fonts`""
$process = [Diagnostics.Process]::Start($start)

function Read-Reply {
    $reply = $process.StandardOutput.ReadLineAsync()
    if (!$reply.Wait([TimeSpan]::FromSeconds(25)) -or $null -eq $reply.Result) {
        throw 'Inspect-IWA did not reply.'
    }
    $reply.Result | ConvertFrom-Json
}

function Request($command, $fields = @{}) {
    $fields.command = $command
    $bytes = $utf8.GetBytes(($fields | ConvertTo-Json -Compress) + "`n")
    $process.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
    $process.StandardInput.BaseStream.Flush()
    $reply = Read-Reply
    if (!$reply.ok) { throw "$command failed. $($reply.error)" }
    $reply.result
}

function Push-Button($name) {
    $null = Request wait @{ name = $name; type = 'Button' }
    $null = Request activate @{ name = $name; type = 'Button' }
}

function Find-Element($property, [string]$value) {
    $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new($property, $value))
}

function Assert-SearchTextCentered($label) {
    $state = Request state @{ bounds = $true }
    $search = @($state.controls | Where-Object { $_.type -eq 'Edit' -and $_.name -eq '冒険者名で検索' })[0]
    $path = Join-Path $run "$label.png"
    $shot = Request screenshot @{ path = $path }
    $image = [Drawing.Bitmap]::new($path)
    try {
        $bounds = $search.bounds
        $x = [int]($bounds.x - $state.window.x)
        $y = [int]($bounds.y - $state.window.y)
        $inkRows = @(
            for ($row = $y + 3; $row -lt $y + $bounds.height - 3; $row++) {
                for ($column = $x + 4; $column -lt $x + [Math]::Min($bounds.width - 34, 190); $column++) {
                    $pixel = $image.GetPixel($column, $row)
                    if ($pixel.R -gt 115 -and $pixel.G -gt 105) { $row; break }
                }
            }
        )
        if ($inkRows.Count -lt 8) { throw "Search text was not detected in $path." }
        $offset = ($inkRows[0] + $inkRows[-1] + 1) / 2 - ($y + $bounds.height / 2)
        if ([Math]::Abs($offset) -gt 5 * $shot.dpi / 96) {
            throw "$label search text was $offset px away from the vertical center. $path"
        }
        Write-Output "$label search text offset $offset px"
    } finally {
        $image.Dispose()
    }
}

try {
    $ready = Read-Reply
    if (!$ready.ready) { throw 'IWA did not start.' }
    $null = Request resize @{ width = 1600; height = 1000 }
    Push-Button 'スタート'
    Push-Button '入る'
    Push-Button 'パーティ編成'
    $null = Request wait @{ name = '冒険者名で検索'; type = 'Edit' }
    foreach ($w in 955, 760, 500, 1600) {
        $h = if ($w -eq 500) { 600 } else { 700 }
        $null = Request resize @{width = $w; height = $h}
        Start-Sleep -Milliseconds 450
        $null = Request screenshot @{path = (Join-Path $run "$w.png")}
    }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle(
        [Diagnostics.Process]::GetProcessById($ready.pid).MainWindowHandle)
    $automationId = [System.Windows.Automation.AutomationElement]::AutomationIdProperty
    $nameProperty = [System.Windows.Automation.AutomationElement]::NameProperty
    $search = Find-Element $nameProperty '冒険者名で検索'
    Assert-SearchTextCentered 'wide-placeholder'
    $search.SetFocus()
    $null = Request set @{ name = '冒険者名で検索'; type = 'Edit'; value = 'ノア' }
    Start-Sleep -Milliseconds 250
    Assert-SearchTextCentered 'wide-entered'

    $scrollPattern = [System.Windows.Automation.ScrollPattern]::Pattern
    $traits = (Find-Element $automationId 'FormationTraits').GetCurrentPattern($scrollPattern)
    if (!$traits.Current.VerticallyScrollable) { throw 'Long traits did not scroll.' }
    $viewport = Find-Element $automationId 'FormationPage'
    $outer = $null
    if ($viewport.TryGetCurrentPattern($scrollPattern, [ref]$outer) -and $outer.Current.VerticallyScrollable) {
        throw "Long traits made the whole page scroll at the desktop size (visible $($outer.Current.VerticalViewSize)%)."
    }
    $traits.SetScrollPercent(-1, 100)
    Start-Sleep -Milliseconds 250
    if ($traits.Current.VerticalScrollPercent -lt 99) { throw 'Could not reach the end of the traits.' }
    $null = Request screenshot @{ path = (Join-Path $run 'wide-traits-end.png') }

    $entry = Find-Element $automationId 'roster-adventurer-1'
    $before = $entry.GetRuntimeId() -join '.'
    Push-Button 'リサ'
    Push-Button '後ろへ'
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    do {
        $names = ((Get-Content -LiteralPath $save -Raw -Encoding UTF8 | ConvertFrom-Json).party.members.name -join ',')
        if ($names -eq 'ロアン,リサ,ミナ') { break }
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Reordering the party was not saved.' }
        Start-Sleep -Milliseconds 75
    } while ($true)
    Start-Sleep -Milliseconds 300
    if (((Find-Element $automationId 'roster-adventurer-1').GetRuntimeId() -join '.') -ne $before -or
        $null -ne (Find-Element $automationId 'roster-adventurer-2') -or
        $traits.Current.VerticalScrollPercent -lt 99) {
        throw 'Reordering replaced the roster or reset its search or trait scroll position.'
    }
    $null = Request resize @{ width = 480; height = 820 }
    Start-Sleep -Milliseconds 400
    $search.SetFocus()
    Start-Sleep -Milliseconds 250
    Assert-SearchTextCentered 'narrow-entered'
    $null = Request set @{ name = '冒険者名で検索'; type = 'Edit'; value = '' }
    $null = Request wait @{ name = 'レン'; type = 'ListItem' }
    Assert-SearchTextCentered 'narrow-placeholder'
    Write-Output "Formation layout checks passed. $run"
} finally {
    $process.StandardInput.Close()
    $null = $process.WaitForExit(5000)
    $process.Dispose()
}
