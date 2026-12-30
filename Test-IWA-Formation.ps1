[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Executable,
    [ValidateSet('Formation','Settings','Appearance','Input','Tabs','Enlist','Description','Funds','Toolbar','Titles')]
    [string]$Case = 'Formation',
    [ValidateSet(500,760,955,1600)]
    [int]$Width = 955,
    [ValidateSet('Both','Formation','Settings')]
    [string]$Screen = 'Both',
    [switch]$Light,
    [switch]$KeepOpen,
    [switch]$Baseline,
    [switch]$LargeText
)

$ErrorActionPreference = 'Stop'
if ($Case -ne 'Appearance' -and $PSBoundParameters.ContainsKey('Screen')) { throw 'Screen requires Appearance.' }
if ($Case -eq 'Formation' -and $PSBoundParameters.ContainsKey('Width')) { throw 'Formation uses both fixed sizes.' }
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
if ($Case -eq 'Titles') {
    $coupons = @{}
    foreach ($number in 1..30) { $coupons[('旅の称号{0:D2}' -f $number)] = 0 }
    $coupons['＿秘密の称号'] = 0
    $party[0].coupons = $coupons
    $waiting[0].coupons = $coupons
}
[IO.File]::WriteAllText($save, (@{
    format = 'reiwa-cardwirth-inn'; version = 7; name = 'パーティ編成の検証'; last_adventurer_id = 2
    party = @{ money = 0; backpack = @(); members = $party }; adventurers = $waiting
} | ConvertTo-Json -Depth 8), $utf8)
if ($Case -eq 'Description') {
    $fixture = Get-Content -Raw -LiteralPath $save -Encoding UTF8 | ConvertFrom-Json
    $fixture.party.money = 1200
    $fixture | Add-Member -NotePropertyName shared_money -NotePropertyValue 9999500
    [IO.File]::WriteAllText($save, ($fixture | ConvertTo-Json -Depth 10), $utf8)
}
if ($Case -eq 'Toolbar') {
    # A Classic item is needed because a completely empty pane hides its toolbar.
    $fixture = Get-Content -Raw -LiteralPath $save -Encoding UTF8 | ConvertFrom-Json
    $fixture.version = 8
    $bytes = [Convert]::FromBase64String('AwAAAAAHAAAAlduKx5byAEKcAAABAAAAAAAAAAABAAAAAAACBAIAAAAAAAEAAAAACAQAAAAAAAIAAAAAAAAAAAAAAAAAAAAACQAAAIFpgsiCtYFqAAkAAACBaYLIgrWBagABAAAAAAEAAAAAAQAAAAABAAAAAAEAAAAAAAEAAAAAAQAAAAAAAAAAAAEAAAABAAAAAAAAAAAAAAAAAAAAAAAAAA==')
    $fixture | Add-Member -NotePropertyName storage -NotePropertyValue @(
        @{ kind = 'classic_item'; id = 2; name = '保管薬'; quantity = 1; origin = $run; classic_wid = [int[]]$bytes }
    )
    [IO.File]::WriteAllText($save, ($fixture | ConvertTo-Json -Depth 10), $utf8)
}
$settings = Join-Path $run 'settings.json'
$folder = Join-Path $run 'custom'
$preferences = @{ DarkMode = !$Light; ScreenshotFolder = $folder }
if ($Case -eq 'Settings') {
    $preferences.DataFolder = Join-Path $run 'previous'
    $source = Join-Path $preferences.DataFolder 'Portraits'
    $null = New-Item -ItemType Directory -Path $source
    [IO.File]::WriteAllText((Join-Path $source 'test.img'), 'portrait', $utf8)
    $null = New-Item -ItemType Directory -Path (Join-Path $preferences.DataFolder 'ImportedPortraits')
}
[IO.File]::WriteAllText($settings, ($preferences | ConvertTo-Json), $utf8)
$fonts = Join-Path $run 'fonts.json'
$fontSettings = if ($LargeText) {
    $roles = @{}
    foreach ($role in 'heading','input','status','button','listDetail','listItem','tab','body','fieldLabel','profileName','profileDetail','rosterName') { $roles[$role] = @{ scale = 1.5 } }
    $roles | ConvertTo-Json
} else { '{}' }
[IO.File]::WriteAllText($fonts, $fontSettings, $utf8)

$app = (Resolve-Path -LiteralPath $Executable).Path
$inspector = Join-Path $PSScriptRoot 'Inspect-IWA.ps1'
$start = [Diagnostics.ProcessStartInfo]::new('powershell.exe')
$start.UseShellExecute = $false
$start.RedirectStandardInput = $start.RedirectStandardOutput = $true
$start.StandardOutputEncoding = $utf8
$start.Arguments = "-NoProfile -File `"$inspector`" -Executable `"$app`" -InnDirectory `"$inns`" -FontSettings `"$fonts`""
if ($Case -in 'Toolbar','Settings') {
    $scenario = Join-Path $run 'Scenario'
    $null = New-Item -ItemType Directory -Path $scenario
    $start.Arguments += " -ScenarioDirectory `"$scenario`""
}
if ($KeepOpen) { $start.Arguments += ' -KeepOpen' }
$padFile = Join-Path $run 'pad.txt'
if ($Case -eq 'Titles') {
    [IO.File]::WriteAllText($padFile, '', $utf8)
    $start.EnvironmentVariables['IWA_PAD_TEST_INPUT'] = $padFile
}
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
    if (!$reply.ok) { throw "$command $($fields.name) $($fields.id) failed. $($reply.error)" }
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

function Wait-For($description, [scriptblock]$condition) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $value = & $condition
        if ($value) { return $value }
        Start-Sleep -Milliseconds 80
    } while ($timer.Elapsed.TotalSeconds -lt 8)
    throw "Timed out waiting for $description."
}

function Resize-Window($w, $h) {
    $null = Request resize @{ width = $w; height = $h }
    $previous = ''
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $state = Request state @{ bounds = $true }
        $layout = ($state.controls | ForEach-Object {
            "$($_.name) $($_.bounds.x) $($_.bounds.y) $($_.bounds.width) $($_.bounds.height)"
        }) -join '|'
        if ($layout -and $layout -eq $previous -and $state.window.width -eq $w -and $state.window.height -eq $h) { return }
        $previous = $layout
        Start-Sleep -Milliseconds 80
    } while ($timer.Elapsed.TotalSeconds -lt 8)
    throw "Layout did not settle at $w x $h."
}

function Click-Control($name) {
    $null = Request wait @{ name = $name }
    $state = Request state @{ bounds = $true }
    $targets = @($state.controls | Where-Object name -CEQ $name)
    if ($targets.Count -ne 1 -or !$targets[0].bounds) { throw "No unique bounds for $name." }
    $b = $targets[0].bounds
    $null = Request left-click @{
        x = [int]($b.x + $b.width / 2 - $state.window.x)
        y = [int]($b.y + $b.height / 2 - $state.window.y)
    }
}

function Press-Button($name) {
    $null = Request wait @{ name = $name; type = 'Button' }
    $null = Request focus @{ name = $name; type = 'Button' }
    $null = Request wait @{ name = $name; type = 'Button'; until = 'focused' }
    $null = Request key @{ key = 'Space' }
}

function Wait-Party {
    $null = Wait-For 'saved party order' {
        $names = (Get-Content -LiteralPath $save -Raw -Encoding UTF8 | ConvertFrom-Json).party.members.name
        ($names -join ',') -eq 'ロアン,リサ,ミナ'
    }
}

function Open-Settings {
    # WinUI removes the buttons before ShowAsync returns. Only retry opening the dialog.
    $null = Wait-For 'settings dialog' {
        $controls = (Request state).controls
        if ($controls.id -contains 'PrimaryButton') { return $true }
        if ($controls.name -contains '設定') { Push-Button '設定' }
    }
    $null = Request wait @{ name = '保存'; type = 'Button' }
    $null = Request wait @{ name = '一般'; type = 'ListItem' }
}

function Show-SettingsButton($name, $anchor, $type) {
    $state = Request state @{ bounds = $true }
    $minimumHeight = 36 * ($state.controls | Where-Object id -eq 'PrimaryButton').bounds.height / 40 - 1
    if (($state.controls | Where-Object name -eq $name).bounds.height -ge $minimumHeight) { return }
    $field = ($state.controls | Where-Object { $_.name -eq $anchor -and $_.type -eq $type }).bounds
    if (!$field) { throw "No settings scroll anchor for $anchor." }
    $point = @{ x = [int]($field.x - $state.window.x + 10)
        y = [int]($field.y - $state.window.y + 10); direction = 'down' }
    $null = Wait-For $name {
        $button = (Request state @{ bounds = $true }).controls | Where-Object name -eq $name
        if ($button.bounds.height -ge $minimumHeight) { return $true }
        $null = Request wheel $point
    }
}

function Assert-SettingsActionLabels {
    $state = Request state @{ bounds = $true }
    $path = Join-Path $run "settings-actions-$Width.png"
    $shot = Request screenshot @{ path = $path }
    $image = [Drawing.Bitmap]::new($path)
    $offsets = @()
    $rows = @()
    try {
        foreach ($id in 'PrimaryButton', 'CloseButton') {
            $matches = @($state.controls | Where-Object { $_.type -ceq 'Button' -and $_.id -ceq $id })
            if ($matches.Count -ne 1 -or !$matches[0].bounds) { throw "Missing bounds for $id." }
            $b = $matches[0].bounds
            $x = [int][Math]::Round($b.x - $state.window.x)
            $y = [int][Math]::Round($b.y - $state.window.y)
            $w = [int][Math]::Round($b.width)
            $h = [int][Math]::Round($b.height)
            $rows += $y + $h / 2
            # The flat background can differ between the accent and outline buttons.
            # Detect contrasting glyph pixels, excluding edges and focus rings.
            $ink = @(
                for ($row = $y + 5; $row -lt $y + $h - 5; $row++) {
                    $baseline = $image.GetPixel($x + 10, $row)
                    for ($column = $x + [int]($w / 4); $column -lt $x + [int]($w * 3 / 4); $column++) {
                        $pixel = $image.GetPixel($column, $row)
                        $delta = [Math]::Abs([int]$pixel.R - [int]$baseline.R) +
                            [Math]::Abs([int]$pixel.G - [int]$baseline.G) + [Math]::Abs([int]$pixel.B - [int]$baseline.B)
                        if ($delta -gt 105) { $row; break }
                    }
                }
            )
            if ($ink.Count -lt 5) { throw "$id text was not detected in $path." }
            $offset = ($ink[0] + $ink[-1] + 1) / 2 - ($y + $h / 2)
            $offsets += $offset
            if ([Math]::Abs($offset) -gt 3 * $shot.dpi / 96) {
                throw "$id text is $offset px off center at $($shot.dpi) DPI. $path"
            }
        }
        if ([Math]::Abs($rows[0] - $rows[1]) -gt 1 -or
            [Math]::Abs($offsets[0] - $offsets[1]) -gt 2 * $shot.dpi / 96) {
            throw "Inconsistent settings action alignment: $offsets. $path"
        }
        Write-Output "Settings action text offsets: $offsets px ($($shot.dpi) DPI, $path)"
    } finally {
        $image.Dispose()
    }
}

function Assert-ToolbarLabels($name, $controls) {
    $state = Request state @{ bounds = $true }
    $path = Join-Path $run "$name-$Width.png"
    $shot = Request screenshot @{ path = $path }
    $image = [Drawing.Bitmap]::new($path)
    try {
        foreach ($spec in $controls) {
            $match = @($state.controls | Where-Object { $_.name -ceq $spec.Name -and $_.type -ceq $spec.Type })
            if ($match.Count -ne 1 -or !$match[0].bounds) { throw "Missing toolbar control: $($spec.Name)" }
            $b = $match[0].bounds
            $x = [int][Math]::Round($b.x - $state.window.x)
            $y = [int][Math]::Round($b.y - $state.window.y)
            $w = [int][Math]::Round($b.width)
            $h = [int][Math]::Round($b.height)
            $scale = $shot.dpi / 96
            $left = $x + [int]($spec.Inset * $scale)
            $edge = [int][Math]::Ceiling(8 * $scale)
            $right = [Math]::Min($x + $w - [int](27 * $scale), $left + [int](165 * $scale))
            $sampleX = $x + $w - [int](6 * $scale)
            $ink = @(
                for ($row = $y + $edge; $row -lt $y + $h - $edge; $row++) {
                    $baseline = $image.GetPixel($sampleX, $row)
                    for ($column = $left; $column -lt $right; $column++) {
                        $pixel = $image.GetPixel($column, $row)
                        $contrast = [Math]::Abs([int]$pixel.R - [int]$baseline.R) +
                            [Math]::Abs([int]$pixel.G - [int]$baseline.G) + [Math]::Abs([int]$pixel.B - [int]$baseline.B)
                        if ($contrast -gt 115) { $row; break }
                    }
                }
            )
            if ($ink.Count -lt 5) { throw "No toolbar text detected for $($spec.Name). $path" }
            $offset = ($ink[0] + $ink[-1] + 1) / 2 - ($y + $h / 2)
            Write-Output "$($spec.Name) optical offset: $offset px ($($shot.dpi) DPI)"
            if ([Math]::Abs($offset) -gt 2 * $scale) {
                throw "Toolbar text is off center: $($spec.Name). $path"
            }
        }
    } finally { $image.Dispose() }
}

function Test-Toolbar {
    $buttons = (Request state @{ bounds = $true }).controls
    $guild = ($buttons | Where-Object { $_.type -eq 'Button' -and $_.name -eq '冒険者のギルド' }).bounds
    $notice = ($buttons | Where-Object { $_.type -eq 'Button' -and $_.name -eq '貼紙を見る' }).bounds
    if (!$guild -or !$notice -or $notice.y -lt ($guild.y - 1) -or
        ([Math]::Abs($notice.y - $guild.y) -le 1 -and $notice.x -le $guild.x)) {
        throw 'The notice board should occupy the menu slot after the guild.'
    }
    $null = Request screenshot @{ path = (Join-Path $run "inn-menu-$Width.png") }
    Push-Button '貼紙を見る'
    $null = Request wait @{ name = 'シナリオを検索'; type = 'Edit' }
    $null = Request screenshot @{ path = (Join-Path $run "board-filter-closed-$Width.png") }
    $board = @(@{ Name = 'シナリオを検索'; Type = 'Edit'; Inset = 32 })
    if ((Request state @{ bounds = $true }).controls | Where-Object { $_.type -eq 'ComboBox' -and $_.name -eq '並び順' }) {
        $board += @{ Name = '並び順'; Type = 'ComboBox'; Inset = 7 }
    }
    Assert-ToolbarLabels 'board-placeholder' $board
    $null = Request set @{ name = 'シナリオを検索'; type = 'Edit'; value = 'さがす' }
    Assert-ToolbarLabels 'board-entered' $board
    Push-Button '絞り込み'
    $null = Request wait @{ name = '範囲指定'; type = 'RadioButton' }
    Push-Button 'キャンセル'
    $null = Request wait @{ name = '範囲指定'; type = 'RadioButton'; until = 'absent' }
    Push-Button '宿へ戻る'
    Push-Button 'カード置場'
    $null = Request wait @{ name = 'カード置場を検索'; type = 'Edit' }
    $organize = @(
        @{ Name = 'カード置場を検索'; Type = 'Edit'; Inset = 5 },
        @{ Name = 'カード置場の並べ替え'; Type = 'ComboBox'; Inset = 6 }
    )
    Push-Button 'カード置場の絞り込み'
    $null = Request wait @{ name = 'カード置場の種類'; type = 'ComboBox' }
    $organize += @{ Name = 'カード置場の種類'; Type = 'ComboBox'; Inset = 6 }
    Assert-ToolbarLabels 'storage-placeholder' $organize
    $null = Request set @{ name = 'カード置場を検索'; type = 'Edit'; value = '回復' }
    Assert-ToolbarLabels 'storage-entered' $organize
}

function Test-Funds {
    $state = Request state @{ bounds = $true; text = $true }
    $path = Join-Path $run "funds-$Width.png"
    $shot = Request screenshot @{ path = $path }
    $allocation = @($state.controls | Where-Object { $_.name -ceq '資金の振り分け' -and $_.type -ceq 'Button' })[0].bounds
    if (!$allocation) { throw 'Missing balance allocation button.' }
    $target = $allocation.y + $allocation.height / 2 - $state.window.y
    $scale = $shot.dpi / 96
    $image = [Drawing.Bitmap]::new($path)
    try {
        $centers = @(
            foreach ($name in '共有資金', 'InnSharedMoney', 'パーティ所持金', 'InnPartyMoney') {
                $text = @($state.controls | Where-Object { $_.type -ceq 'Text' -and ($_.name -ceq $name -or $_.id -ceq $name) })
                if ($text.Count -ne 1 -or !$text[0].bounds) { throw "Missing balance text: $name." }
                $b = $text[0].bounds
                $left = [int][Math]::Ceiling($b.x - $state.window.x)
                $right = [int][Math]::Floor($b.x + $b.width - $state.window.x)
                $top = [int][Math]::Ceiling($b.y - $state.window.y)
                $bottom = [Math]::Min($image.Height, [int][Math]::Floor($b.y + $b.height - $state.window.y))
                $ink = @(
                    for ($y = $top; $y -lt $bottom; $y++) {
                        for ($x = $left; $x -lt $right; $x++) {
                            $px = $image.GetPixel($x, $y)
                            if ($px.R -gt 160 -and $px.G -gt 145 -and $px.B -gt 110) { $y; break }
                        }
                    }
                )
                if ($ink.Count -lt 4) { throw "No balance text detected for $name. $path" }
                ($ink[0] + $ink[-1] + 1) / 2
            }
        )
        $offsets = @($centers | ForEach-Object { $_ - $target })
        Write-Output "Balance optical offsets: $offsets px at $($shot.dpi) DPI ($path)"
        if (@($offsets | Where-Object { [Math]::Abs($_) -gt 1.5 * $scale }).Count -gt 0) {
            throw 'Balance text is not centered on its status-bar row.'
        }
    } finally { $image.Dispose() }
}

function Test-Settings {
    Open-Settings
    Push-Button 'データの保存先を既定に戻す'
    $null = Request wait @{ name = '現在のデータを新しい保存先にコピーする'; type = 'CheckBox' }
    $null = Request activate @{ name = '現在のデータを新しい保存先にコピーする'; type = 'CheckBox' }
    Push-Button '保存'
    $null = Request wait @{ name = '保存'; type = 'Button'; until = 'absent' }
    foreach ($directory in $source, (Join-Path $run 'Portraits')) {
        if ([IO.File]::ReadAllText((Join-Path $directory 'test.img')) -ne 'portrait') { throw 'Portrait copy failed.' }
    }
    foreach ($action in 'キャンセル','保存') {
        Open-Settings
        if ($action -eq 'キャンセル') { Assert-SettingsActionLabels }
        $state = Request state @{ bounds = $true }
        $header = ($state.controls | Where-Object name -EQ '保存先を個別に設定する').bounds
        $point = @{ x = [int]($header.x + 20 - $state.window.x); y = [int]($header.y + 12 - $state.window.y) }
        $null = Request left-click $point
        $null = Wait-For 'screenshot folder' {
            if ((Request state).controls.name -contains '既定に戻す') { return $true }
            $null = Request wheel ($point + @{ direction = 'down' })
        }
        Press-Button '既定に戻す'
        # The copy option appears above the expanded folder list.
        $null = Wait-For 'reset screenshot folder' {
            $button = (Request state).controls | Where-Object name -EQ '既定に戻す'
            if ($button) { return !$button.enabled }
            $null = Request wheel ($point + @{ direction = 'down' })
        }
        Push-Button $action
        $null = Request wait @{ name = '保存'; type = 'Button'; until = 'absent' }
        $expected = if ($action -eq 'キャンセル') { $folder }
        $null = Wait-For "settings after $action" {
            (Get-Content -LiteralPath $settings -Raw -Encoding UTF8 | ConvertFrom-Json).ScreenshotFolder -eq $expected
        }
    }
}

function Test-Formation {
    $window = [System.Windows.Automation.AutomationElement]::FromHandle(
        [Diagnostics.Process]::GetProcessById($ready.pid).MainWindowHandle)
    $automationId = [System.Windows.Automation.AutomationElement]::AutomationIdProperty
    $nameProperty = [System.Windows.Automation.AutomationElement]::NameProperty
    $search = Wait-For 'search field' { Find-Element $nameProperty '冒険者名で検索' }
    Assert-SearchTextCentered 'wide-placeholder'
    $search.SetFocus()
    $null = Request set @{ name = '冒険者名で検索'; type = 'Edit'; value = 'ノア' }
    $null = Request wait @{ id = 'roster-adventurer-2'; until = 'absent' }
    Assert-SearchTextCentered 'wide-entered'

    $scrollPattern = [System.Windows.Automation.ScrollPattern]::Pattern
    $traits = Wait-For 'FormationProfileScroll scroll pattern' {
        $element = Find-Element $automationId 'FormationProfileScroll'
        $pattern = $null
        if ($element -and $element.TryGetCurrentPattern($scrollPattern, [ref]$pattern)) { $pattern }
    }
    $profileScrollable = $traits.Current.VerticallyScrollable
    $null = Wait-For 'FormationTraits' { Find-Element $automationId 'FormationTraits' }
    $viewport = Wait-For 'FormationPage' { Find-Element $automationId 'FormationPage' }
    $outer = $null
    if ($viewport.TryGetCurrentPattern($scrollPattern, [ref]$outer) -and $outer.Current.VerticallyScrollable) {
        throw "Long traits made the whole page scroll at the desktop size (visible $($outer.Current.VerticalViewSize)%)."
    }
    if($profileScrollable){
        $traits.SetScrollPercent(-1,100)
        $null=Wait-For 'end of profile' {$traits.Current.VerticalScrollPercent -ge 99}
    }

    $entry = Wait-For 'first roster entry' { Find-Element $automationId 'roster-adventurer-1' }
    $before = $entry.GetRuntimeId() -join '.'
    Push-Button 'リサ'
    Push-Button 'リサを後ろへ'
    Wait-Party
    $null = Request wait @{ name = 'リサ'; type = 'Button' }
    $after = Wait-For 'first roster entry after reorder' { Find-Element $automationId 'roster-adventurer-1' }
    if (($after.GetRuntimeId() -join '.') -ne $before -or
        $null -ne (Find-Element $automationId 'roster-adventurer-2') -or
        ($profileScrollable -and $traits.Current.VerticalScrollPercent -lt 99)) {
        throw 'Reordering replaced the roster or reset its search or trait scroll position.'
    }
    Resize-Window 480 820
    $search.SetFocus()
    $null = Request wait @{ name = '冒険者名で検索'; until = 'focused' }
    Assert-SearchTextCentered 'narrow-entered'
    $null = Request set @{ name = '冒険者名で検索'; type = 'Edit'; value = '' }
    $null = Request wait @{ name = 'レン'; type = 'ListItem' }
    Assert-SearchTextCentered 'narrow-placeholder'
}

function Test-Appearance($page, $beforeSelection) {
    $shot = Request screenshot @{ path = (Join-Path $run "$page-$Width.png") }
    $controls = (Request state @{ bounds = $true }).controls
    $scale = $shot.dpi / 96
    if ($page -eq 'Formation') {
        $card = ($controls | Where-Object { $_.name -eq 'ロアン' -and $_.type -eq 'Button' }).bounds
        if (!$card.height -or [Math]::Abs($card.width / $card.height - 8/11) -gt 0.025) {
            throw 'Unexpected party card aspect ratio.'
        }
        foreach ($name in 'リサ', 'ロアン', 'ミナ', '戻る') {
            $before = ($beforeSelection | Where-Object { $_.name -eq $name -and $_.type -eq 'Button' }).bounds
            $after = ($controls | Where-Object { $_.name -eq $name -and $_.type -eq 'Button' }).bounds
            if (!$before -or !$after -or $before.x -ne $after.x -or $before.y -ne $after.y -or
                $before.width -ne $after.width -or $before.height -ne $after.height) {
                throw "Selecting a member moved or resized $name."
            }
        }
        $below = $Width -in 500, 760
        $cards = ($controls | Where-Object { $_.type -eq 'Button' -and $_.name -in @('リサ','ロアン','ミナ') }).bounds
        $sizes = @{ 'ロアンを前へ' = 36; 'ロアンを後ろへ' = 36; 'ロアンを外す' = 36 }
        $arrows = @('ロアンを前へ', 'ロアンを後ろへ' | ForEach-Object { ($controls | Where-Object name -CEQ $_).bounds })
        $remove = ($controls | Where-Object name -CEQ 'ロアンを外す').bounds
        $arrowCenter = $arrows[0].y + $arrows[0].height / 2
        if ([Math]::Abs($arrowCenter - ($arrows[1].y + $arrows[1].height / 2)) -gt 1 -or
            (!$below -and [Math]::Abs($arrowCenter - ($card.y + $card.height / 2)) -gt 1)) {
            throw 'Party action buttons are not vertically centered.'
        }
        $right = $card.x + $card.width
        $next = $arrows[1]
        if ($below) {
            if ([Math]::Abs($remove.x + $remove.width / 2 - ($card.x + $card.width / 2)) -gt 1 -or
                [Math]::Abs($remove.y + $remove.height / 2 - $arrowCenter) -gt 1 -or
                $remove.y -lt $card.y + $card.height -or $arrows[0].x -ge $remove.x -or $next.x -le $remove.x) {
                throw 'Remove must be centered below the selected member between the arrows.'
            }
        } elseif ([Math]::Abs($remove.x + $remove.width / 2 - ($next.x + $next.width / 2)) -gt 1 -or
            $remove.y + $remove.height -gt $next.y -or $remove.x -le $right -or
            [Math]::Abs($remove.y - $card.y) -gt 6 * $scale) {
            throw 'Remove button must stay outside and align above the next button.'
        }
        foreach ($arrow in $arrows) {
            if ($arrow.x -lt $remove.x + $remove.width -and $arrow.x + $arrow.width -gt $remove.x -and
                $arrow.y -lt $remove.y + $remove.height -and $arrow.y + $arrow.height -gt $remove.y) {
                throw 'Remove button overlaps a move button.'
            }
        }
        if ($controls | Where-Object id -eq 'FormationMemberDetail') { throw 'The redundant details button must not take space.' }
        $beforeSearch = ($beforeSelection | Where-Object { $_.name -eq '冒険者名で検索' -and $_.type -eq 'Edit' }).bounds
        $afterSearch = ($controls | Where-Object { $_.name -eq '冒険者名で検索' -and $_.type -eq 'Edit' }).bounds
        if (!$beforeSearch -or !$afterSearch -or $beforeSearch.y -ne $afterSearch.y) { throw 'Selecting a card moved the roster.' }
    } else {
        $sizes = @{ '保存' = 40; 'キャンセル' = 40; 'データの保存先を選択' = 36; 'データの保存先を既定に戻す' = 32 }
    }
    foreach ($name in $sizes.Keys) {
        $bounds = ($controls | Where-Object { $_.name -eq $name -and $_.type -eq 'Button' }).bounds
        $expected = $sizes[$name] * $scale
        if (!$bounds -or [Math]::Abs($bounds.height - $expected) -gt 1) {
            throw "$name height $($bounds.height) px, expected $expected px."
        }
        if ($page -eq 'Formation') {
            if ([Math]::Abs($bounds.width - $expected) -gt 1 -or
                ($name -cne 'ロアンを外す' -and ($bounds.y -ge $card.y + $card.height) -ne $below)) {
                throw "Unexpected placement or width of $name."
            }
            foreach ($other in $cards) {
                if ($bounds.x -lt $other.x + $other.width -and $bounds.x + $bounds.width -gt $other.x -and
                    $bounds.y -lt $other.y + $other.height -and $bounds.y + $bounds.height -gt $other.y) {
                    throw "$name overlapped a party card."
                }
            }
        }
    }
}

function Test-Tabs {
    Open-Settings
    $pages = [ordered]@{ '画面' = '表示モード'; '会話' = '会話の表示方針'; 'サウンド' = 'BGMを再生する'; '一般' = '起動時に最後に開いた宿に入る' }
    foreach ($tab in $pages.Keys) {
        $null = Request activate @{ name = $tab; type = 'ListItem' }
        $type = if ($tab -in '画面', '会話') { 'ComboBox' } else { 'CheckBox' }
        $null = Request wait @{ name = $pages[$tab]; type = $type }
        if ($tab -eq '画面') {
            Show-SettingsButton 'テーマカラーを選ぶ' '起動時に全画面表示にする' 'CheckBox'
            Push-Button 'テーマカラーを選ぶ'
            Push-Button 'カラーピッカーを閉じる'
            $null = Request wait @{ name = '保存' }
        }
    }
}

try {
    $ready = Read-Reply
    if (!$ready.ready) { throw "IWA did not start. $($ready.error)" }
    if ($KeepOpen) { Write-Output "Reconnect with .\Inspect-IWA.ps1 -ProcessId $($ready.pid)" }
    if ($Case -eq 'Formation') { $Width = 1600 }
    $height = if ($Width -eq 500) { 600 } else { 700 }
    if ($Case -ne 'Settings' -and !($Case -eq 'Appearance' -and $Screen -eq 'Settings')) {
        Push-Button 'スタート'
        Push-Button '入る'
        $null = Request wait @{ name = 'パーティ編成' }
    }
    Resize-Window $Width $height
    if ($Case -in 'Formation','Input','Enlist','Description','Titles' -or ($Case -eq 'Appearance' -and $Screen -ne 'Settings')) {
        Push-Button 'パーティ編成'
        $null = Request wait @{ name = '冒険者名で検索'; type = 'Edit' }
    }
    switch ($Case) {
        Formation { Test-Formation }
        Titles {
            if ($Width -lt 760) {
                try { $null = Request scroll @{ id = 'FormationPage'; percent = 100 } } catch {}
                $null = Request wait @{ id = 'roster-adventurer-1' }
                $null = Request focus @{ id = 'roster-adventurer-1' }
                [IO.File]::AppendAllText($padFile, "Inspect`n", $utf8)
                $null = Request wait @{ id = 'FormationDetailBack' }
            }
            $null = Request wait @{ id = 'FormationProfileScroll' }
            Start-Sleep -Milliseconds 300
            $null = Request screenshot @{ path = (Join-Path $run 'profile-top.png') }
            if (!$Baseline) { $null = Request scroll @{ id = 'FormationProfileScroll'; percent = 100 } }
            else { try { $null = Request scroll @{ id = 'FormationProfileScroll'; percent = 100 } } catch {} }
            Start-Sleep -Milliseconds 300
            $null = Request screenshot @{ path = (Join-Path $run 'profile-bottom.png') }
            if (!$Baseline) {
                $controls = (Request state @{ text = $true }).controls
                if (!($controls.name -match '^旅の称号\d+$')) { throw 'No visible titles at the bottom.' }
                if ($controls.name -contains '経歴' -or $controls.name -contains '＿秘密の称号') { throw 'Old heading or hidden title exposed.' }
                if ($controls | Where-Object { $_.name -eq '称号' -and $_.type -eq 'Button' }) { throw 'Titles must not be collapsible.' }
            }
            if ($Width -lt 760) {
                $null = Request activate @{ id = 'FormationDetailBack' }
                try { $null = Request scroll @{ id = 'FormationPage'; percent = 0 } } catch {}
            }
            $null = Request focus @{ name = 'リサ'; type = 'Button' }
            [IO.File]::AppendAllText($padFile, "Inspect`n", $utf8)
            $null = Request wait @{ id = 'InspectorPersonTab1' }
            $null = Request activate @{ id = 'InspectorPersonTab1' }
            Start-Sleep -Milliseconds 300
            $null = Request screenshot @{ path = (Join-Path $run 'inspector-titles.png') }
            $controls = (Request state @{ text = $true }).controls
            $expected = if ($Baseline) { '経歴' } else { '称号' }
            if (($controls | Where-Object id -eq 'InspectorPersonTab1').name -ne $expected) { throw 'Incorrect inspector tab label.' }
            if (!$Baseline -and ($controls.name -contains '＿秘密の称号')) { throw 'Hidden title exposed in inspector.' }
        }
        Description {
            $null = Request screenshot @{ path = (Join-Path $run 'formation.png') }
            $null = Request set @{ name = '冒険者名で検索'; type = 'Edit'; value = 'レン' }
            if ($Width -lt 760) {
                $null = Request wait @{ id = 'roster-adventurer-2' }
                $state = Request state @{ bounds = $true }
                $b = ($state.controls | Where-Object id -eq 'roster-adventurer-2').bounds
                $null = Request left-click @{ x = [int]($b.x + 85 - $state.window.x); y = [int]($b.y + $b.height / 2 - $state.window.y) }
            }
            $null = Request wait @{ id = 'EditDescription' }
            Start-Sleep -Milliseconds 220
            $null = Request screenshot @{ path = (Join-Path $run 'waiting-profile.png') }
            $before = [IO.File]::ReadAllText($save)
            foreach ($action in 'キャンセル','保存') {
                Write-Output "Testing $action"
                if ($Width -ge 760) { $null = Request wait @{ name = '新規登録'; type = 'Button' ; until = 'enabled' } }
                $null = Request wait @{ id = 'EditDescription' }
                Start-Sleep -Milliseconds 300
                $null = Request activate @{ id = 'EditDescription' }
                $null = Request wait @{ id = 'DescriptionText' }
                $null = Request screenshot @{ path = (Join-Path $run "edit-$action.png") }
                $null = Request set @{ id = 'DescriptionText'; value = "　北の街の出身。`r旅の剣士。" }
                Push-Button $action
                $null = Request wait @{ id = 'DescriptionText'; until = 'absent' }
                if ($action -eq 'キャンセル' -and [IO.File]::ReadAllText($save) -cne $before) {
                    throw 'Cancelling a description edit changed the inn.'
                }
            }
            $null = Wait-For 'description saved to the selected adventurer' {
                $data = [IO.File]::ReadAllText($save) | ConvertFrom-Json
                $data.adventurers[1].source_profile.description -ceq "　北の街の出身。`n旅の剣士。" -and
                    !$data.adventurers[0].source_profile
            }
            if ($Width -lt 760) { $null = Request activate @{ id = 'FormationDetailBack' } }
            $null = Request wait @{ name = 'ロアン'; type = 'Button' }
            Push-Button 'ロアン'
            Push-Button 'ロアンを前へ'
            Wait-Party
            $state = Request state @{ bounds = $true }
            $member = ($state.controls | Where-Object { $_.name -eq 'ロアン' -and $_.type -eq 'Button' }).bounds
            $null = Request 'right-click' @{ x = [int]($member.x + $member.width/2 - $state.window.x); y = [int]($member.y + $member.height/2 - $state.window.y) }
            $null = Request wait @{ id = 'InspectorEdit' }
            Start-Sleep -Milliseconds 350
            $null = Request screenshot @{ path = (Join-Path $run 'member-profile.png') }
            $null = Request activate @{ id = 'InspectorNext' }
            $null = Request activate @{ id = 'InspectorEdit' }
            $null = Request wait @{ id = 'DescriptionText' }
            $null = Request set @{ id = 'DescriptionText'; value = "リサだけの解説。`r二行目。" }
            Push-Button '保存'
            $null = Wait-For 'reordered member description' {
                $data = [IO.File]::ReadAllText($save) | ConvertFrom-Json
                $data.party.members[1].source_profile.description -ceq "リサだけの解説。`n二行目。" -and
                    !$data.party.members[0].source_profile
            }
            $null = Request wait @{ id = 'InspectorEdit' }
            Start-Sleep -Milliseconds 300
            $null = Request screenshot @{ path = (Join-Path $run 'member-saved.png') }
            $null = Request activate @{ id = 'InspectorEdit' }
            $null = Request wait @{ id = 'DescriptionText' }
            $null = Request set @{ id = 'DescriptionText'; value = '' }
            Push-Button '保存'
            $null = Wait-For 'cleared description' {
                $data = [IO.File]::ReadAllText($save) | ConvertFrom-Json
                $null -ne $data.party.members[1].source_profile -and !$data.party.members[1].source_profile.description
            }
            $null = Request wait @{ id = 'InspectorClose' }
            $null = Request activate @{ id = 'InspectorClose' }
            $null = Request wait @{ id = 'InspectorClose'; until = 'absent' }
            # Switching parks the active party instead of disbanding it.
            $null = Request activate @{ id = 'PartyActions' }
            $null = Request wait @{ id = 'ParkParty' }
            $null = Request screenshot @{ path = (Join-Path $run 'switch-new.png') }
            $null = Request activate @{ id = 'ParkParty' }
            $null = Request wait @{ id = 'DissolveParty'; until = 'absent' }
            $null = Request activate @{ id = 'PartyActions' }
            $null = Request wait @{ id = 'SwitchParty0' }
            $null = Request screenshot @{ path = (Join-Path $run 'switch-existing.png') }
            $null = Request activate @{ id = 'SwitchParty0' }
            Wait-Party
            $restored = [IO.File]::ReadAllText($save) | ConvertFrom-Json
            if ($restored.party.money -ne 1200 -or $restored.shared_money -ne 9999500) { throw 'Switching lost party funds.' }
            # Two removals leave the last member; the explicit disband action must be safe.
            foreach ($member in 'ロアン','リサ') {
                Push-Button $member
                Push-Button ($member + 'を外す')
                $null = Request wait @{ name = $member; type = 'Button'; until = 'absent' }
            }
            $beforeDissolve = [IO.File]::ReadAllText($save)
            if ($Width -ge 760) {
                $state = Request state @{ bounds = $true }
                $member = ($state.controls | Where-Object { $_.name -eq 'ミナ' -and $_.type -eq 'Button' }).bounds
                $target = ($state.controls | Where-Object id -eq 'roster-adventurer-2').bounds
                $null = Request drag @{ x = [int]($member.x + $member.width/2 - $state.window.x); y = [int]($member.y + $member.height/2 - $state.window.y); endX = [int]($target.x + 80 - $state.window.x); endY = [int]($target.y + $target.height/2 - $state.window.y) }
            } else {
                $null = Request activate @{ id = 'DissolveParty' }
            }
            $null = Request wait @{ name = '解散する'; type = 'Button' }
            $null = Request screenshot @{ path = (Join-Path $run 'dissolve.png') }
            Push-Button 'キャンセル'
            $null = Request wait @{ name = '解散する'; type = 'Button'; until = 'absent' }
            if ([IO.File]::ReadAllText($save) -cne $beforeDissolve) { throw 'Cancelled dissolution changed the inn.' }
            Start-Sleep -Milliseconds 300
            $null = Request activate @{ id = 'DissolveParty' }
            Push-Button '解散する'
            $null = Request wait @{ id = 'DissolveParty'; until = 'absent' }
            $null = Wait-For 'party dissolved' {
                $data = [IO.File]::ReadAllText($save) | ConvertFrom-Json
                !$data.party.members -and $data.adventurers.name -contains 'ミナ' -and $data.shared_money -eq 9999999 -and $data.party.money -eq 0
            }
        }
        Settings { Test-Settings }
        Funds { Test-Funds }
        Toolbar { Test-Toolbar }
        Tabs { Test-Tabs }
        Enlist {
            $null = Request wait @{ id = 'roster-enlist-2'; type = 'Button' }
            $controls = (Request state @{ text = $true; bounds = $true }).controls
            $level = ($controls | Where-Object { $_.name -ceq 'Lv. 1' -and $_.type -ceq 'Text' }).bounds
            $button = ($controls | Where-Object id -CEQ 'roster-enlist-2').bounds
            if (!$level -or !$button -or $button.x -lt $level.x + $level.width) {
                throw 'The enlist action is not to the right of the adventurer level.'
            }
            # ノア is selected by default. The button must enlist the other row, レン.
            $null = Request activate @{ id = 'roster-enlist-2'; type = 'Button' }
            $null = Wait-For 'enlist the requested row' {
                $inn = Get-Content -LiteralPath $save -Raw -Encoding UTF8 | ConvertFrom-Json
                ($inn.party.members.name -join ',') -ceq 'リサ,ロアン,ミナ,レン' -and
                    ($inn.adventurers.name -join ',') -ceq 'ノア'
            }
        }
        Input {
            Click-Control 'ロアン'
            Press-Button 'ロアンを前へ'
            Wait-Party
        }
        Appearance {
            if ($Screen -ne 'Settings') {
                $beforeSelection = (Request state @{ bounds = $true }).controls
                Push-Button 'ロアン'
                $null = Request wait @{ name = 'ロアンを前へ' }
                Test-Appearance Formation $beforeSelection
                if ($Screen -eq 'Both') { Push-Button '戻る' }
            }
            if ($Screen -ne 'Formation') {
                Open-Settings
                $null = Request wait @{ name = 'データの保存先'; type = 'Edit' }
                Show-SettingsButton 'データの保存先を選択' '起動時に最後に開いた宿に入る' 'CheckBox'
                # SelectorBar items enter the UIA tree before their entrance animation finishes.
                Start-Sleep -Milliseconds 350
                Test-Appearance Settings
            }
        }
    }
    Write-Output "$Case passed. $run"
} catch {
    if ($ready.ready) {
        try { $null = Request screenshot @{ path = (Join-Path $run 'failure.png') } }
        catch { Write-Warning $_ }
    }
    Write-Warning "$Case failed. $run"
    throw
} finally {
    if ($ready.ready -and !$KeepOpen) {
        try { $result = Request 'force-quit'; if (!$result.exited) { Write-Warning 'Test app did not exit.' } } catch { Write-Warning $_ }
    }
    $process.StandardInput.Close()
    $null = $process.WaitForExit(5000)
    $process.Dispose()
}
