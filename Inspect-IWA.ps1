[CmdletBinding(DefaultParameterSetName = 'Launch')]
param(
    [Parameter(ParameterSetName = 'Launch')]
    [string]$Executable,
    [Parameter(ParameterSetName = 'Launch')]
    [string]$InnDirectory,
    [Parameter(ParameterSetName = 'Launch')]
    [string]$FontSettings,
    [Parameter(ParameterSetName = 'Launch')]
    [string]$ScenarioDirectory,
    [Parameter(ParameterSetName = 'Attach', Mandatory)]
    [int]$ProcessId
)

$ErrorActionPreference = 'Stop'
if (!$Executable) { $Executable = Join-Path $PSScriptRoot 'out/REIWA/IWA.exe' }
$utf8 = [Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = [Console]::OutputEncoding = $utf8
$requests = [IO.StreamReader]::new([Console]::OpenStandardInput(), $utf8)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class IwaWindowCapture
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    public static void Resize(IntPtr window, int width, int height)
    {
        IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            const uint KeepPositionZOrderAndFocus = 0x16;
            if (!SetWindowPos(window, IntPtr.Zero, 0, 0, width, height, KeepPositionZOrderAndFocus))
                throw new Win32Exception();
        }
        finally
        {
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }
    }

    public static int[] Save(IntPtr window, string path)
    {
        if (IsIconic(window)) throw new InvalidOperationException("Restore IWA before capturing it.");
        IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            Rect rect;
            if (!GetWindowRect(window, out rect)) throw new Win32Exception();
            using (var image = new Bitmap(rect.Right - rect.Left, rect.Bottom - rect.Top))
            {
                using (var graphics = Graphics.FromImage(image))
                {
                    IntPtr target = graphics.GetHdc();
                    try
                    {
                        const uint RenderFullContent = 2;
                        if (!PrintWindow(window, target, RenderFullContent))
                            throw new InvalidOperationException("Windows could not capture the IWA window.");
                    }
                    finally { graphics.ReleaseHdc(target); }
                }
                image.Save(path, ImageFormat.Png);
                return new[] { image.Width, image.Height };
            }
        }
        finally
        {
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }
    }
}
'@

function Write-Reply($Reply) {
    [Console]::WriteLine(($Reply | ConvertTo-Json -Depth 6 -Compress))
}

function Get-Controls {
    for ($attempt = 0; $attempt -lt 5; $attempt++) {
        try {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($windowHandle)
            $visible = foreach ($element in $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) {
                if ($element.Current.IsControlElement -and !$element.Current.IsOffscreen) { $element }
            }
            return $visible
        } catch {
            $failure = $_.Exception.GetBaseException()
            if ($attempt -eq 4 -or ($failure -isnot [Runtime.InteropServices.COMException] -and
                $failure -isnot [System.Windows.Automation.ElementNotAvailableException])) { throw }
            Start-Sleep -Milliseconds 80
        }
    }
}

function Find-Controls($Request) {
    Get-Controls | Where-Object {
        (!$Request.name -or $_.Current.Name -ceq $Request.name) -and
        (!$Request.id -or $_.Current.AutomationId -ceq $Request.id) -and
        (!$Request.type -or $_.Current.ControlType.ProgrammaticName -ceq "ControlType.$($Request.type)")
    }
}

function Get-Pattern($Element, $Pattern) {
    $implementation = $null
    if ($Element.TryGetCurrentPattern($Pattern, [ref]$implementation)) { return $implementation }
}

$ownsProcess = $PSCmdlet.ParameterSetName -eq 'Launch'
$process = $null
try {
    if ($ownsProcess) {
        $program = (Resolve-Path -LiteralPath $Executable).Path
        $start = [Diagnostics.ProcessStartInfo]::new($program)
        $start.UseShellExecute = $false
        $start.WorkingDirectory = [IO.Path]::GetDirectoryName($program)
        if ($InnDirectory) {
            $start.EnvironmentVariables['IWA_INN_DIRECTORY'] = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($InnDirectory)
        }
        if ($FontSettings) {
            $start.EnvironmentVariables['IWA_FONT_SETTINGS_PATH'] = (Resolve-Path -LiteralPath $FontSettings).Path
        }
        if ($ScenarioDirectory) {
            $start.EnvironmentVariables['IWA_SCENARIO_DIRECTORY'] = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ScenarioDirectory)
        }
        $process = [Diagnostics.Process]::Start($start)
    } else {
        $process = [Diagnostics.Process]::GetProcessById($ProcessId)
        if ($process.ProcessName -ine 'IWA') { throw 'Specify the process ID of IWA.exe.' }
    }
    $startup = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($process.HasExited) { throw "IWA exited during startup (code $($process.ExitCode))." }
        $process.Refresh()
        $windowHandle = $process.MainWindowHandle
        if ($windowHandle -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 100 }
    } until ($windowHandle -ne [IntPtr]::Zero -or $startup.Elapsed.TotalSeconds -ge 15)
    if ($windowHandle -eq [IntPtr]::Zero) { throw 'The IWA window did not open.' }
    Write-Reply @{ ready = $true; pid = $process.Id }

    while ($null -ne ($line = $requests.ReadLine())) {
        try {
            $request = ConvertFrom-Json -InputObject $line
            if ($request.command -isnot [string]) { throw 'Specify a command string.' }
            if ($request.command -ceq 'quit') { Write-Reply @{ ok = $true }; break }
            if ($process.HasExited) { throw 'IWA has closed.' }
            $result = switch -CaseSensitive ($request.command) {
                'state' {
                    $process.Refresh()
                    @{
                        title = $process.MainWindowTitle
                        controls = @(Get-Controls | ForEach-Object {
                            $control = $_.Current
                            $type = $control.ControlType.ProgrammaticName.Substring(12)
                            if ($type -in 'Button', 'Edit', 'ListItem', 'ComboBox', 'CheckBox', 'RadioButton', 'TabItem', 'MenuItem') {
                                $info = @{ name = $control.Name; id = $control.AutomationId; type = $type; enabled = $control.IsEnabled }
                                if ($request.bounds -eq $true) {
                                    $rect = $control.BoundingRectangle
                                    if (!$rect.IsEmpty) {
                                        $info.bounds = @{ x = $rect.X; y = $rect.Y; width = $rect.Width; height = $rect.Height }
                                    }
                                }
                                $info
                            }
                        })
                    }
                }
                'screenshot' {
                    if ($request.path -isnot [string] -or [IO.Path]::GetExtension($request.path) -ine '.png') {
                        throw 'Specify a .png output path.'
                    }
                    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($request.path)
                    $size = [IwaWindowCapture]::Save($windowHandle, $path)
                    @{ path = $path; width = $size[0]; height = $size[1] }
                }
                'resize' {
                    foreach ($dimension in 'width', 'height') {
                        if (($request.$dimension -isnot [int] -and $request.$dimension -isnot [long]) -or
                            $request.$dimension -lt 1 -or $request.$dimension -gt [int]::MaxValue) {
                            throw "Specify a positive integer $dimension in pixels."
                        }
                    }
                    [IwaWindowCapture]::Resize($windowHandle, $request.width, $request.height)
                }
                { $_ -cin 'activate', 'set', 'wait' } {
                    foreach ($field in 'name', 'id', 'type') {
                        if ($null -ne $request.$field -and $request.$field -isnot [string]) { throw "$field must be a string." }
                    }
                    if (!$request.name -and !$request.id) { throw 'Specify a control name or id.' }
                    $timeout = [Diagnostics.Stopwatch]::StartNew()
                    do {
                        $matchesFound = @(Find-Controls $request)
                        if ($request.command -cne 'wait' -or $matchesFound.Count -gt 1 -or
                            ($matchesFound.Count -eq 1 -and $matchesFound[0].Current.IsEnabled)) { break }
                        Start-Sleep -Milliseconds 100
                    } while ($timeout.Elapsed.TotalSeconds -lt 15)
                    if ($matchesFound.Count -ne 1) { throw "Expected one matching control, found $($matchesFound.Count)." }
                    $target = $matchesFound[0]
                    if (!$target.Current.IsEnabled) { throw 'The control is disabled.' }
                    $name = $target.Current.Name
                    if ($request.command -ceq 'set') {
                        if ($request.value -isnot [string]) { throw 'Specify a string value.' }
                        $value = Get-Pattern $target ([System.Windows.Automation.ValuePattern]::Pattern)
                        if (!$value -or $value.Current.IsReadOnly) { throw 'The control does not accept text.' }
                        $value.SetValue($request.value)
                    } elseif ($request.command -ceq 'activate') {
                        $invoke = Get-Pattern $target ([System.Windows.Automation.InvokePattern]::Pattern)
                        $select = Get-Pattern $target ([System.Windows.Automation.SelectionItemPattern]::Pattern)
                        $toggle = Get-Pattern $target ([System.Windows.Automation.TogglePattern]::Pattern)
                        if ($invoke) { $invoke.Invoke() }
                        elseif ($select) { $select.Select() }
                        elseif ($toggle) { $toggle.Toggle() }
                        else { throw 'The control cannot be activated.' }
                    }
                    @{ name = $name }
                }
                default { throw 'Unknown command. Use state, activate, set, wait, resize, screenshot or quit.' }
            }
            Write-Reply @{ ok = $true; result = $result }
        } catch {
            Write-Reply @{ ok = $false; error = $_.Exception.Message }
        }
    }
} catch {
    Write-Reply @{ ok = $false; error = $_.Exception.Message }
    exit 1
} finally {
    $requests.Dispose()
    if ($process) {
        if ($ownsProcess -and !$process.HasExited) { [void]$process.CloseMainWindow() }
        $process.Dispose()
    }
}
