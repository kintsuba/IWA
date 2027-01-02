using System.Diagnostics;
using System.Runtime.InteropServices;

namespace IWA;

// XAML can open the caret-browsing dialog for F7 even when PreviewKeyDown is
// handled. Windows Terminal also intercepts this key before handing it to XAML
// (microsoft/terminal#638). Scope the interception to our UI thread and the
// registered debugger HWND, leaving text selection and every other app intact.
internal sealed class DebugStepF7Shortcut : IDisposable
{
    private const int WhGetMessage = 3;
    private const int HcAction = 0;
    private const int PmRemove = 1;
    private const uint WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmNull = 0;
    private const int VkF7 = 0x76, VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkLWin = 0x5B, VkRWin = 0x5C;
    private const uint GaRoot = 2;

    // Only the thread that owns a debugger window installs or removes its hook.
    [ThreadStatic] private static Dictionary<nint, Action>? _windows;
    [ThreadStatic] private static nint _hook;
    private static readonly HookProc Callback = OnMessage;
    private readonly nint _window;
    private bool _disposed;

    private DebugStepF7Shortcut(nint window) => _window = window;
    internal bool IsRegistered { get; private set; }

    internal static DebugStepF7Shortcut Register(nint window, Action stepInto)
    {
        var registration = new DebugStepF7Shortcut(window);
        if (_hook == 0)
        {
            _hook = SetWindowsHookExW(WhGetMessage, Callback, 0, GetCurrentThreadId());
            if (_hook == 0)
            {
                Trace.TraceWarning("Could not register the debugger F7 shortcut: {0}", Marshal.GetLastWin32Error());
                return registration;
            }
        }

        (_windows ??= new())[window] = stepInto;
        registration.IsRegistered = true;
        return registration;
    }

    private static nint OnMessage(int code, nint wParam, nint lParam)
    {
        if (code == HcAction && wParam == PmRemove && lParam != 0 && _windows is { Count: > 0 } windows)
        {
            try
            {
                var message = Marshal.PtrToStructure<Message>(lParam);
                if (message.Id is WmKeyDown or WmKeyUp && message.WParam == VkF7 &&
                    message.Hwnd != 0 && GetAncestor(message.Hwnd, GaRoot) is var target &&
                    target == GetForegroundWindow() && windows.TryGetValue(target, out var stepInto) &&
                    !Down(VkShift) && !Down(VkControl) && !Down(VkMenu) && !Down(VkLWin) && !Down(VkRWin))
                {
                    bool firstPress = message.Id == WmKeyDown && (message.LParam.ToInt64() & (1L << 30)) == 0;
                    // Replace only the handled F7 message, before WinUI sees it.
                    message.Id = WmNull;
                    message.WParam = 0;
                    message.LParam = 0;
                    Marshal.StructureToPtr(message, lParam, false);
                    if (firstPress) stepInto();
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning("Debugger F7 shortcut: {0}", error.Message);
            }
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static bool Down(int key) => (GetKeyState(key) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _windows?.Remove(_window);
        if (_windows is { Count: 0 } && _hook != 0)
        {
            if (UnhookWindowsHookEx(_hook)) _hook = 0;
            else Trace.TraceWarning("Could not remove the debugger F7 shortcut: {0}", Marshal.GetLastWin32Error());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Hwnd;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    private delegate nint HookProc(int code, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int idHook, HookProc callback, nint module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
