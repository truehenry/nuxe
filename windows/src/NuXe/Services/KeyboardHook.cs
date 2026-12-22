using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NuXe.Services;

internal enum AppShortcut
{
    ToggleFullscreen,
    Reload,
    Back,
    Escape
}

/// <summary>
/// WinUI 3's WebView2 does not expose CoreWebView2Controller.AcceleratorKeyPressed, and
/// browser accelerator keys are intentionally disabled. A low-level keyboard hook lets the
/// three required app shortcuts work even while the X page inside WebView2 has focus.
/// It only reacts when the nuXe main window is the foreground window and consumes nothing else.
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;

    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLeft = 0x25;
    private const int VkEscape = 0x1B;
    private const int VkR = 0x52;
    private const int VkF5 = 0x74;
    private const int VkF11 = 0x7A;

    private readonly LowLevelKeyboardProc _callback;
    private readonly Action<AppShortcut> _onShortcut;
    private readonly Func<AppShortcut, bool>? _canHandle;
    private readonly IntPtr _targetWindow;
    private readonly IntPtr _hook;

    public KeyboardHook(
        IntPtr targetWindow,
        Action<AppShortcut> onShortcut,
        Func<AppShortcut, bool>? canHandle = null)
    {
        _targetWindow = targetWindow;
        _onShortcut = onShortcut;
        _canHandle = canHandle;
        _callback = HookCallback;
        _hook = SetWindowsHookEx(WhKeyboardLl, _callback, GetModuleHandle(null), 0);
    }

    public bool IsInstalled => _hook != IntPtr.Zero;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 &&
            (wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown) &&
            GetForegroundWindow() == _targetWindow)
        {
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            var ctrl = IsDown(VkControl);
            var alt = IsDown(VkMenu);
            var shift = IsDown(VkShift);

            AppShortcut? shortcut = null;
            switch (info.VkCode)
            {
                case VkF11 when !ctrl && !alt && !shift:
                    shortcut = AppShortcut.ToggleFullscreen;
                    break;
                case VkR when ctrl && !alt:
                    shortcut = AppShortcut.Reload;
                    break;
                case VkF5 when !ctrl && !alt:
                    shortcut = AppShortcut.Reload;
                    break;
                case VkLeft when alt && !ctrl:
                    shortcut = AppShortcut.Back;
                    break;
                case VkEscape when !ctrl && !alt && !shift:
                    shortcut = AppShortcut.Escape;
                    break;
            }

            if (shortcut.HasValue && (_canHandle?.Invoke(shortcut.Value) ?? true))
            {
                _onShortcut(shortcut.Value);
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool IsDown(int virtualKey)
    {
        return (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
        }
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc callback, IntPtr moduleHandle, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
