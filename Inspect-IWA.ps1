[CmdletBinding(DefaultParameterSetName = 'Launch')]
param(
    [Parameter(ParameterSetName = 'Launch', Mandatory)]
    [string]$Executable,
    [Parameter(ParameterSetName = 'Launch')]
    [string]$InnDirectory,
    [Parameter(ParameterSetName = 'Launch')]
    [string]$FontSettings,
    [Parameter(ParameterSetName = 'Launch')]
    [string]$ScenarioDirectory,
    [Parameter(ParameterSetName = 'Attach', Mandatory)]
    [int]$ProcessId,
    [Parameter(ParameterSetName = 'Launch')]
    [switch]$KeepOpen,
    [Parameter(ParameterSetName = 'Attach')]
    [switch]$AllowForceQuit
)

$ErrorActionPreference = 'Stop'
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

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
        public Point(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public UIntPtr ExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput { public ushort Key, Scan; public uint Flags, Time; public UIntPtr ExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputData Data; }

    private static Input Key(ushort code, bool up)
    {
        return new Input { Type = 1, Data = new InputData {
            Keyboard = new KeyboardInput { Key = code, Flags = up ? 2u : 0u }
        } };
    }

    public static void Press(IntPtr window, ushort code, bool shift, bool ctrl)
    {
        var inputs = new System.Collections.Generic.List<Input>();
        if (ctrl) inputs.Add(Key(17, false));
        if (shift) inputs.Add(Key(16, false));
        inputs.Add(Key(code, false));
        inputs.Add(Key(code, true));
        if (shift) inputs.Add(Key(16, true));
        if (ctrl) inputs.Add(Key(17, true));
        if (GetForegroundWindow() != window)
            throw new InvalidOperationException("Click inside IWA before sending keys.");
        if (SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(Input))) != inputs.Count)
            throw new Win32Exception();
    }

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

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr window, ref Point point);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    public static int[] Bounds(IntPtr window)
    {
        IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            Rect rect;
            if (!GetWindowRect(window, out rect)) throw new Win32Exception();
            return new[] { rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top };
        }
        finally
        {
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }
    }

    private static Input Pointer(uint flags, int delta = 0)
    {
        return new Input { Data = new InputData {
            Mouse = new MouseInput { Flags = flags, Data = unchecked((uint)delta) }
        } };
    }

    public static void PointInput(IntPtr window, int x, int y, int wheelDelta, bool left, int holdMilliseconds, bool hover = false, int endX = -1, int endY = -1)
    {
        if (IsIconic(window)) throw new InvalidOperationException("Restore IWA before clicking it.");
        const uint KeepSizePositionAndFocus = 0x13;
        const uint Root = 2;
        bool raised = false;
        IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            Rect rect, client;
            if (!GetWindowRect(window, out rect) || !GetClientRect(window, out client)) throw new Win32Exception();
            if (x < 0 || y < 0 || x >= rect.Right - rect.Left || y >= rect.Bottom - rect.Top)
                throw new ArgumentOutOfRangeException("x/y", "The point is outside the IWA window.");
            var screen = new Point(rect.Left + x, rect.Top + y);
            var point = screen;
            if (!ScreenToClient(window, ref point)) throw new Win32Exception();
            if (point.X < 0 || point.Y < 0 || point.X >= client.Right || point.Y >= client.Bottom)
                throw new InvalidOperationException("Pointer coordinates must be inside IWA's client area.");
            if (GetForegroundWindow() != window) SetForegroundWindow(window);
            const int ExtendedStyle = -20, TopmostStyle = 0x8;
            // A script running in the background may be denied foreground activation.
            // Raise only IWA for the click and verify the actual target before injecting input.
            if (GetAncestor(WindowFromPoint(screen), Root) != window &&
                (GetWindowLong(window, ExtendedStyle) & TopmostStyle) == 0)
            {
                if (!SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, KeepSizePositionAndFocus))
                    throw new Win32Exception();
                raised = true;
            }
            if (GetAncestor(WindowFromPoint(screen), Root) != window)
                throw new InvalidOperationException("The point is outside the visible area of IWA or is covered by another window.");
            if (!SetCursorPos(screen.X, screen.Y))
                throw new InvalidOperationException("Windows did not allow moving the mouse pointer.", new Win32Exception());
            if (hover) return;
            const uint LeftDown = 2, LeftUp = 4, RightDown = 8, RightUp = 16, Wheel = 0x0800;
            if (endX >= 0 && endY >= 0)
            {
                var destination = new Point(rect.Left + endX, rect.Top + endY);
                var target = destination;
                if (!ScreenToClient(window, ref target) || target.X < 0 || target.Y < 0 ||
                    target.X >= client.Right || target.Y >= client.Bottom ||
                    GetAncestor(WindowFromPoint(destination), Root) != window)
                    throw new InvalidOperationException("Drag destination must be inside the visible IWA client.");
                if (SendInput(1, new[] { Pointer(LeftDown) }, Marshal.SizeOf(typeof(Input))) != 1)
                    throw new Win32Exception();
                try
                {
                    System.Threading.Thread.Sleep(120);
                    for (int step = 1; step <= 16; step++)
                    {
                        var next = new Point(screen.X + (destination.X - screen.X) * step / 16,
                                             screen.Y + (destination.Y - screen.Y) * step / 16);
                        if (GetAncestor(WindowFromPoint(next), Root) != window)
                            throw new InvalidOperationException("The drag crossed outside IWA.");
                        var move = new Input { Data = new InputData { Mouse = new MouseInput {
                            X = (int)Math.Round((next.X - GetSystemMetrics(76)) * 65535.0 / (GetSystemMetrics(78) - 1)),
                            Y = (int)Math.Round((next.Y - GetSystemMetrics(77)) * 65535.0 / (GetSystemMetrics(79) - 1)),
                            Flags = 0xC001 } } };
                        if (SendInput(1, new[] { move }, Marshal.SizeOf(typeof(Input))) != 1) throw new Win32Exception();
                        System.Threading.Thread.Sleep(35);
                    }
                }
                finally
                {
                    if (SendInput(1, new[] { Pointer(LeftUp) }, Marshal.SizeOf(typeof(Input))) != 1)
                        throw new Win32Exception();
                }
                return;
            }
            if (holdMilliseconds > 0)
            {
                if (!left || wheelDelta != 0 || holdMilliseconds > 2000)
                    throw new ArgumentOutOfRangeException("holdMilliseconds");
                if (SendInput(1, new[] { Pointer(LeftDown) }, Marshal.SizeOf(typeof(Input))) != 1)
                    throw new InvalidOperationException("Windows did not allow pressing the pointer.", new Win32Exception());
                try { System.Threading.Thread.Sleep(holdMilliseconds); }
                finally
                {
                    if (SendInput(1, new[] { Pointer(LeftUp) }, Marshal.SizeOf(typeof(Input))) != 1)
                        throw new InvalidOperationException("Windows did not allow releasing the pointer.", new Win32Exception());
                }
            }
            else
            {
                var inputs = wheelDelta != 0
                    ? new[] { Pointer(Wheel, wheelDelta) }
                    : new[] { Pointer(left ? LeftDown : RightDown), Pointer(left ? LeftUp : RightUp) };
                if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Input))) != inputs.Length)
                    throw new InvalidOperationException("Windows did not allow sending the pointer input.", new Win32Exception());
            }
            if (raised)
                for (int attempt = 0; attempt < 10 && GetForegroundWindow() != window; attempt++)
                    System.Threading.Thread.Sleep(20);
        }
        finally
        {
            if (raised) SetWindowPos(window, new IntPtr(-2), 0, 0, 0, 0, KeepSizePositionAndFocus);
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }
    }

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
            Rect client;
            var origin = new Point { X = rect.Left, Y = rect.Top };
            if (!GetClientRect(window, out client) || !ScreenToClient(window, ref origin))
                throw new Win32Exception();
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
                return new[] { image.Width, image.Height, -origin.Y, client.Bottom - origin.Y,
                    (int)GetDpiForWindow(window), -origin.X };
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

# Only the IWA process selected by this inspector may be terminated.
# Closing through AppWindow can be refused during an adventure.
function Stop-InspectedIwa {
    if ($process.HasExited) { return }
    try { $process.Kill() }
    catch [InvalidOperationException] { if (!$process.HasExited) { throw } }
    if (!$process.WaitForExit(5000)) { throw 'IWA did not exit after forced termination.' }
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
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    Get-Controls | Where-Object {
        (!$Request.name -or $_.Current.Name -ceq $Request.name) -and
        (!$Request.id -or $_.Current.AutomationId -ceq $Request.id) -and
        (!$Request.type -or $_.Current.ControlType.ProgrammaticName -ceq "ControlType.$($Request.type)")
    } | Where-Object { $seen.Add(($_.GetRuntimeId() -join ',')) }
}

function Get-Pattern($Element, $Pattern) {
    $implementation = $null
    if ($Element.TryGetCurrentPattern($Pattern, [ref]$implementation)) { return $implementation }
}

$ownsProcess = $PSCmdlet.ParameterSetName -eq 'Launch'
$process = $null
$sessionId = $null
$setupUsed = $false
try {
    if ($ownsProcess) {
        $program = (Resolve-Path -LiteralPath $Executable).Path
        $start = [Diagnostics.ProcessStartInfo]::new($program)
        $start.UseShellExecute = $false
        $start.WorkingDirectory = [IO.Path]::GetDirectoryName($program)
        if ($InnDirectory) {
            $sessionId = [Guid]::NewGuid().ToString('N')
            $start.EnvironmentVariables['IWA_INSPECT_SESSION'] = $sessionId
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
        $program = $process.MainModule.FileName
    }
    # An explicitly isolated launch is eligible for automatic cleanup.
    # Attaching is non-owning, and needs a separate opt-in for force-quit.
    $isIwa = [IO.Path]::GetFileName($program) -ieq 'IWA.exe' -and $process.ProcessName -ieq 'IWA'
    $canForceQuit = $isIwa -and (($ownsProcess -and $InnDirectory) -or (!$ownsProcess -and $AllowForceQuit))
    $startup = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($process.HasExited) { throw "IWA exited during startup (code $($process.ExitCode))." }
        $process.Refresh()
        $windowHandle = $process.MainWindowHandle
        if ($windowHandle -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 100 }
    } until ($windowHandle -ne [IntPtr]::Zero -or $startup.Elapsed.TotalSeconds -ge 15)
    if ($windowHandle -eq [IntPtr]::Zero) { throw 'The IWA window did not open.' }
    $mainWindowHandle = $windowHandle
    $versionPath = Join-Path (Split-Path $program) 'versions.json'
    $versions = if (Test-Path -LiteralPath $versionPath -PathType Leaf) {
        Get-Content -LiteralPath $versionPath -Raw | ConvertFrom-Json
    }
    Write-Reply @{ ready = $true; pid = $process.Id; executable = $program; versions = $versions }

    while ($null -ne ($line = $requests.ReadLine())) {
        try {
            $request = ConvertFrom-Json -InputObject $line
            if ($request.command -isnot [string]) { throw 'Specify a command string.' }
            if ($request.command -ceq 'quit') { Write-Reply @{ ok = $true }; break }
            if ($request.command -ceq 'force-quit') {
                if (!$canForceQuit) { throw 'force-quit requires an isolated -InnDirectory launch or an explicit -AllowForceQuit attach to a test IWA.' }
                Stop-InspectedIwa
                Write-Reply @{ ok = $true; result = @{ pid = $process.Id; exited = $true } }
                break
            }
            if ($process.HasExited) { throw 'IWA has closed.' }
            $result = switch -CaseSensitive ($request.command) {
                'open-screen' {
                    if (!$sessionId -or $setupUsed) { throw 'open-screen requires a fresh -InnDirectory launch.' }
                    if ($request.screen -cnotin 'inn','board','inventory' -or $request.inn -isnot [string] -or
                        [string]::IsNullOrWhiteSpace($request.inn)) { throw 'Specify screen (inn, board, inventory) and inn.' }
                    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "iwa-$sessionId", [IO.Pipes.PipeDirection]::InOut, [IO.Pipes.PipeOptions]::Asynchronous)
                    try {
                        $pipe.Connect(3000)
                        $setupUsed = $true
                        $writer = [IO.StreamWriter]::new($pipe, $utf8)
                        $reader = [IO.StreamReader]::new($pipe, $utf8)
                        $writer.WriteLine((ConvertTo-Json -Compress -InputObject @{ screen=$request.screen; inn=$request.inn }))
                        $writer.Flush()
                        $reply = $reader.ReadLineAsync()
                        if (!$reply.Wait(30000)) { throw 'Timed out opening screen.' }
                        if (!$reply.Result) { throw 'IWA closed the inspection connection.' }
                        $opened = ConvertFrom-Json -InputObject $reply.Result
                        if ($opened.error) { throw $opened.error }
                        $opened
                    } finally { $pipe.Dispose() }
                }
                'select-window' {
                    if ($request.main -eq $true) { $windowHandle = $mainWindowHandle }
                    else {
                        if ($request.title -isnot [string] -or !$request.title) { throw 'Specify a nonempty window title prefix.' }
                        $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, [int]$process.Id)
                        $match = $null
                        for ($attempt = 0; $attempt -lt 25 -and !$match; $attempt++) {
                            $match = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children',$condition) | Where-Object {
                                $_.Current.Name -and $_.Current.Name.StartsWith($request.title,[StringComparison]::Ordinal)
                            }) | Select-Object -First 1
                            if (!$match) { Start-Sleep -Milliseconds 100 }
                        }
                        if (!$match) { throw 'Window not found for inspected IWA.' }
                        $windowHandle = [IntPtr]$match.Current.NativeWindowHandle
                    }
                    @{ handle = $windowHandle.ToInt64() }
                }
                'close-secondary-window' {
                    if ($windowHandle -eq $mainWindowHandle) { throw 'Cannot close the main IWA window using this command.' }
                    $element = [System.Windows.Automation.AutomationElement]::FromHandle($windowHandle)
                    $pattern = Get-Pattern $element ([System.Windows.Automation.WindowPattern]::Pattern)
                    if (!$pattern) { throw 'Selected window cannot be closed.' }
                    $pattern.Close()
                    $windowHandle = $mainWindowHandle
                    @{ closed = $true }
                }
                'state' {
                    $process.Refresh()
                    $state = @{
                        title = [System.Windows.Automation.AutomationElement]::FromHandle($windowHandle).Current.Name
                        controls = @(Get-Controls | ForEach-Object {
                            $control = $_.Current
                            # A row can disappear between enumeration and reading its UIA properties.
                            $typeName = $control.ControlType.ProgrammaticName
                            if (!$typeName) { return }
                            $type = $typeName.Substring(12)
                            if ($type -in 'Button', 'Edit', 'ListItem', 'ComboBox', 'CheckBox', 'RadioButton', 'TabItem', 'MenuItem', 'Slider' -or
                                ($type -ceq 'Text' -and $request.text -eq $true) -or ($type -ceq 'Pane' -and $request.scrolls -eq $true)) {
                                $info = @{ name = $control.Name; id = $control.AutomationId; type = $type; enabled = $control.IsEnabled }
                                $info.hasFocus = $control.HasKeyboardFocus
                                if ($control.ItemStatus) { $info.itemStatus = $control.ItemStatus }
                                if ($type -ceq 'TabItem' -and ($selection = Get-Pattern $_ ([System.Windows.Automation.SelectionItemPattern]::Pattern))) {
                                    $info.selected = $selection.Current.IsSelected
                                }
                                if ($type -ceq 'Slider' -and ($range = Get-Pattern $_ ([System.Windows.Automation.RangeValuePattern]::Pattern))) {
                                    $info.value = $range.Current.Value
                                }
                                if ($request.scrolls -eq $true -and ($scroll = Get-Pattern $_ ([System.Windows.Automation.ScrollPattern]::Pattern))) {
                                    $info.scrollPercent = $scroll.Current.VerticalScrollPercent
                                }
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
                    if ($request.bounds -eq $true) {
                        $x, $y, $width, $height = [IwaWindowCapture]::Bounds($windowHandle)
                        $state.window = @{ x = $x; y = $y; width = $width; height = $height }
                    }
                    $state
                }
                'screenshot' {
                    if ($request.path -isnot [string] -or [IO.Path]::GetExtension($request.path) -ine '.png') {
                        throw 'Specify a .png output path.'
                    }
                    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($request.path)
                    $size = [IwaWindowCapture]::Save($windowHandle, $path)
                    @{ path = $path; width = $size[0]; height = $size[1]; clientTop = $size[2];
                        clientBottom = $size[3]; dpi = $size[4]; clientLeft = $size[5] }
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
                'key' {
                    $keys = @{ Tab = 9; Enter = 13; Escape = 27; Space = 32; F6 = 117; F7 = 118; F8 = 119; F10 = 121; F11 = 122; D = 68; L = 76; R = 82; S = 83 }
                    if ($request.key -isnot [string] -or !$keys.ContainsKey($request.key)) { throw 'Use Tab, Enter, Escape, Space, F6-F8, F10, F11 or Ctrl+D/L/R/S.' }
                    if ($null -ne $request.shift -and $request.shift -isnot [bool]) { throw 'shift must be boolean.' }
                    if ($null -ne $request.ctrl -and $request.ctrl -isnot [bool]) { throw 'ctrl must be boolean.' }
                    if (($request.key -in @('D','L','R','S')) -ne [bool]$request.ctrl) { throw 'Use Ctrl only with D, L, R or S.' }
                    [IwaWindowCapture]::Press($windowHandle, $keys[$request.key], [bool]$request.shift, [bool]$request.ctrl)
                }
                { $_ -cin 'left-click', 'right-click', 'wheel', 'hold-click', 'hover', 'drag' } {
                    foreach ($axis in 'x', 'y') {
                        if (($request.$axis -isnot [int] -and $request.$axis -isnot [long]) -or
                            $request.$axis -lt 0 -or $request.$axis -gt [int]::MaxValue) {
                            throw "Specify a non-negative integer $axis in pixels."
                        }
                    }
                    $delta = 0
                    if ($request.command -ceq 'wheel') {
                        if ($request.direction -cnotin 'up', 'down') { throw 'Specify wheel direction up or down.' }
                        $delta = if ($request.direction -ceq 'up') { 120 } else { -120 }
                    }
                    $hold = 0
                    if ($request.command -ceq 'hold-click') {
                        $hold = if ($null -eq $request.milliseconds) { 650 } else { $request.milliseconds }
                        if (($hold -isnot [int] -and $hold -isnot [long]) -or $hold -lt 100 -or $hold -gt 2000) {
                            throw 'hold-click milliseconds must be an integer between 100 and 2000.'
                        }
                    }
                    $endX = -1; $endY = -1
                    if ($request.command -ceq 'drag') {
                        foreach ($axis in 'endX', 'endY') {
                            if (($request.$axis -isnot [int] -and $request.$axis -isnot [long]) -or
                                $request.$axis -lt 0 -or $request.$axis -gt [int]::MaxValue) { throw "Specify a non-negative integer $axis in pixels." }
                        }
                        $endX = $request.endX; $endY = $request.endY
                    }
                    [IwaWindowCapture]::PointInput($windowHandle, $request.x, $request.y, $delta, ($request.command -cin 'left-click','hold-click'), $hold, ($request.command -ceq 'hover'), $endX, $endY)
                    @{ x = $request.x; y = $request.y }
                }
                { $_ -cin 'activate', 'set', 'set-range', 'wait', 'focus', 'scroll' } {
                    foreach ($field in 'name', 'id', 'type') {
                        if ($null -ne $request.$field -and $request.$field -isnot [string]) { throw "$field must be a string." }
                    }
                    if (!$request.name -and !$request.id) { throw 'Specify a control name or id.' }
                    $until = 'enabled'
                    if ($request.command -ceq 'wait' -and $null -ne $request.until) {
                        $until = $request.until
                        if ($until -cnotin 'enabled','disabled','absent','focused','visible') { throw 'Invalid wait condition.' }
                    }
                    $timeout = [Diagnostics.Stopwatch]::StartNew()
                    do {
                        $matchesFound = @(Find-Controls $request)
                        if ($request.command -cne 'wait' -and !($request.command -ceq 'activate' -and $request.wait -eq $true)) { break }
                        if ($until -ceq 'absent' -and !$matchesFound.Count) { break }
                        if ($matchesFound.Count -gt 1 -and $until -cne 'absent') { throw 'Ambiguous control.' }
                        if ($matchesFound.Count -eq 1) {
                            $current = $matchesFound[0].Current
                            if ($until -ceq 'visible' -or ($until -ceq 'focused' -and $current.HasKeyboardFocus) -or
                                ($until -ceq 'enabled' -and $current.IsEnabled) -or
                                ($until -ceq 'disabled' -and !$current.IsEnabled)) { break }
                        }
                        if ($timeout.Elapsed.TotalSeconds -ge 15) { throw "Timed out waiting for $($request.name) $($request.id) ($until)." }
                        Start-Sleep -Milliseconds 100
                    } while ($true)
                    if ($until -ceq 'absent') { @{ absent = $true }; break }
                    if ($matchesFound.Count -ne 1) { throw "Expected one matching control, found $($matchesFound.Count)." }
                    $target = $matchesFound[0]
                    if ($request.command -cne 'wait' -and !$target.Current.IsEnabled) { throw 'The control is disabled.' }
                    $name = $target.Current.Name
                    if ($request.command -ceq 'focus') {
                        $target.SetFocus()
                    } elseif ($request.command -ceq 'scroll') {
                        $scroll = Get-Pattern $target ([System.Windows.Automation.ScrollPattern]::Pattern)
                        if (!$scroll -or !$scroll.Current.VerticallyScrollable) { throw 'The control cannot scroll vertically.' }
                        if (($request.percent -isnot [int] -and $request.percent -isnot [long] -and $request.percent -isnot [double]) -or
                            $request.percent -lt 0 -or $request.percent -gt 100) { throw 'Specify a scroll percentage from 0 to 100.' }
                        $scroll.SetScrollPercent(-1, [double]$request.percent)
                    } elseif ($request.command -ceq 'set') {
                        if ($request.value -isnot [string]) { throw 'Specify a string value.' }
                        $value = Get-Pattern $target ([System.Windows.Automation.ValuePattern]::Pattern)
                        if (!$value -or $value.Current.IsReadOnly) { throw 'The control does not accept text.' }
                        $value.SetValue($request.value)
                    } elseif ($request.command -ceq 'set-range') {
                        $range = Get-Pattern $target ([System.Windows.Automation.RangeValuePattern]::Pattern)
                        if (!$range -or $range.Current.IsReadOnly) { throw 'The control does not accept a range value.' }
                        if ($request.value -isnot [int] -and $request.value -isnot [long] -and $request.value -isnot [double]) {
                            throw 'Specify a numeric value.'
                        }
                        $range.SetValue($request.value)
                    } elseif ($request.command -ceq 'activate') {
                        $invoke = Get-Pattern $target ([System.Windows.Automation.InvokePattern]::Pattern)
                        $select = Get-Pattern $target ([System.Windows.Automation.SelectionItemPattern]::Pattern)
                        $toggle = Get-Pattern $target ([System.Windows.Automation.TogglePattern]::Pattern)
                        $expand = Get-Pattern $target ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                        if ($invoke) { $invoke.Invoke() }
                        elseif ($select) { $select.Select() }
                        elseif ($toggle) { $toggle.Toggle() }
                        elseif ($expand) {
                            if ($expand.Current.ExpandCollapseState -eq 'Expanded') { $expand.Collapse() }
                            else { $expand.Expand() }
                        }
                        else { throw 'The control cannot be activated.' }
                    }
                    @{ name = $name }
                }
                default { throw 'Unknown command. See docs/guide.md for inspector commands.' }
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
        if ($ownsProcess -and !$KeepOpen -and !$process.HasExited) {
            [void]$process.CloseMainWindow()
            # Preserve normal close for normal save data; a test launch with an
            # explicit inn directory must not linger on a modal close rejection.
            if ($canForceQuit -and !$process.WaitForExit(3000)) { Stop-InspectedIwa }
        }
        $process.Dispose()
    }
}
