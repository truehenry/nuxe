using System;
using System.Runtime.InteropServices;

namespace NuTeams
{
    /// <summary>
    /// Managed bindings for the Osmosis WebKit runtime C ABI (third_party/upstream/lumiaweb.h).
    /// Every call returns immediately; events arrive on engine threads and are forwarded by the host.
    /// </summary>
    internal static class Osmosis
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct Config
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string Resources;
            [MarshalAs(UnmanagedType.LPWStr)] public string Data;
            [MarshalAs(UnmanagedType.LPWStr)] public string Cache;
            public ulong MemoryLimit;
            [MarshalAs(UnmanagedType.LPWStr)] public string UserAgent;
            public IntPtr Callback;
            public IntPtr Context;
            [MarshalAs(UnmanagedType.LPWStr)] public string Downloads;
            public int KeepSessionCookies;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LwEvent
        {
            public int Type;
            public int Id;
            public long Number;
            public IntPtr Text;
            public IntPtr Text2;
            public IntPtr Field;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LwField
        {
            public int Kind;
            public IntPtr Text;
            public int SelectionStart;
            public int SelectionEnd;
            public int X;
            public int Y;
            public int Width;
            public int Height;
            public int EnterAction;
            public int MaxLength;
            public uint Sequence;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void LwEventCallback(IntPtr context, IntPtr view, IntPtr ev);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void SuspendedCallback(IntPtr context);

        // Event types from lumiaweb.h.
        public const int LW_EVENT_TITLE = 1;
        public const int LW_EVENT_URL = 2;
        public const int LW_EVENT_PROGRESS = 3;
        public const int LW_EVENT_LOAD_STATE = 4;
        public const int LW_EVENT_HISTORY = 5;
        public const int LW_EVENT_FIELD_FOCUS = 6;
        public const int LW_EVENT_FIELD_UPDATE = 7;
        public const int LW_EVENT_DIALOG = 8;
        public const int LW_EVENT_FILE_CHOOSER = 9;
        public const int LW_EVENT_DOWNLOAD = 10;
        public const int LW_EVENT_NEW_WINDOW = 11;
        public const int LW_EVENT_CLOSE_WINDOW = 12;
        public const int LW_EVENT_CONTEXT_MENU = 13;
        public const int LW_EVENT_FULLSCREEN = 14;
        public const int LW_EVENT_SCRIPT_RESULT = 15;
        public const int LW_EVENT_CONSOLE = 16;
        public const int LW_EVENT_TRACE = 17;
        public const int LW_EVENT_FIND_RESULT = 18;
        public const int LW_EVENT_DOWNLOAD_PROGRESS = 19;
        public const int LW_EVENT_DOWNLOAD_FINISHED = 20;
        public const int LW_EVENT_PICKER = 21;
        public const int LW_EVENT_PASSWORD = 22;
        public const int LW_EVENT_PERMISSION = 23;
        public const int LW_EVENT_GEOLOCATION = 24;
        public const int LW_EVENT_NOTIFICATION = 25;
        public const int LW_EVENT_SHARE = 26;
        public const int LW_EVENT_CLIPBOARD = 27;

        // Load states.
        public const int LW_LOAD_STARTED = 1;
        public const int LW_LOAD_COMMITTED = 2;
        public const int LW_LOAD_FINISHED = 3;
        public const int LW_LOAD_FAILED = 4;

        // Input phases.
        public const int LW_PHASE_BEGIN = 1;
        public const int LW_PHASE_UPDATE = 2;
        public const int LW_PHASE_END = 3;
        public const int LW_PHASE_CANCEL = 4;

        // Field kinds.
        public const int LW_FIELD_NONE = 0;
        public const int LW_FIELD_TEXT = 1;
        public const int LW_FIELD_URL = 2;
        public const int LW_FIELD_EMAIL = 3;
        public const int LW_FIELD_NUMBER = 4;
        public const int LW_FIELD_PHONE = 5;
        public const int LW_FIELD_PASSWORD = 6;
        public const int LW_FIELD_SEARCH = 7;
        public const int LW_FIELD_MULTILINE = 8;

        // Dialog kinds.
        public const int LW_DIALOG_ALERT = 1;
        public const int LW_DIALOG_CONFIRM = 2;
        public const int LW_DIALOG_PROMPT = 3;
        public const int LW_DIALOG_BEFOREUNLOAD = 4;

        // Picker kinds.
        public const int LW_PICKER_CLOSE = 0;
        public const int LW_PICKER_SELECT = 1;
        public const int LW_PICKER_DATE = 2;
        public const int LW_PICKER_COLOR = 3;

        // Permission kinds.
        public const int LW_PERMISSION_GEOLOCATION = 1;
        public const int LW_PERMISSION_NOTIFICATIONS = 2;

        // Kept for App lifecycle helpers.
        public static volatile bool Initialized;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        public static extern bool SetEnvironmentVariable(string name, string value);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibrary(string fileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr module, string procName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FreeLibrary(IntPtr module);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string moduleName);

        public delegate int WidePutenvDelegate(IntPtr name, IntPtr value);

        static bool jscEnvApplied;

        // Set JSC_* options in the process environment as early as possible (before
        // webkit.dll is loaded) so JavaScriptCore picks them up when it initialises.
        // JSC reads them with getenv() on first use; on this port the CRT is inside
        // webkit.dll, so the process environment block (SetEnvironmentVariableW) is
        // what its startup reads. _wputenv_s covers the UCRT instance of the .NET app.
        public static void ApplyJscEnvironment()
        {
            if (jscEnvApplied) return;
            jscEnvApplied = true;
            try
            {
                IntPtr pre = IntPtr.Zero;
                try { pre = GetModuleHandle("webkit.dll"); } catch { }
                Log.Write("engine", "webkit.dll already loaded=" + (pre != IntPtr.Zero));
            }
            catch { }
            // Tune JavaScriptCore for a 390 MB process: no JIT tiers/helper threads,
            // and keep the JS heap close to live size instead of doubling it.
            SetJscOption("JSC_useJIT", "0");
            SetJscOption("JSC_useConcurrentJIT", "0");
            SetJscOption("JSC_useConcurrentGC", "0");
            SetJscOption("JSC_useRegExpJIT", "0");
            SetJscOption("JSC_numberOfGCMarkers", "1");
            SetJscOption("JSC_smallHeapRAMFraction", "0.01");
            SetJscOption("JSC_mediumHeapRAMFraction", "0.02");
            SetJscOption("JSC_smallHeapGrowthFactor", "1.25");
            SetJscOption("JSC_mediumHeapGrowthFactor", "1.15");
            SetJscOption("JSC_largeHeapGrowthFactor", "1.10");
            SetJscOption("JSC_largeHeapSize", "16777216");
            SetJscOption("JSC_useSourceProviderCache", "0");
        }

        static void SetJscOption(string name, string value)
        {
            bool k = false;
            try { k = SetEnvironmentVariable(name, value); } catch (Exception ex) { Log.Error("engine", "SetEnvironmentVariable " + name, ex); }
            int c = -999;
            string via = "";
            IntPtr nPtr = IntPtr.Zero, vPtr = IntPtr.Zero, fnPtr = IntPtr.Zero, mod = IntPtr.Zero;
            try
            {
                foreach (var dll in new[] { "ucrtbase.dll", "api-ms-win-crt-environment-l1-1-0.dll", "msvcrt.dll" })
                {
                    IntPtr h = LoadLibrary(dll);
                    if (h == IntPtr.Zero) continue;
                    IntPtr p = GetProcAddress(h, "_wputenv_s");
                    if (p == IntPtr.Zero) { FreeLibrary(h); continue; }
                    mod = h; fnPtr = p; via = dll;
                    break;
                }
                if (fnPtr != IntPtr.Zero)
                {
                    nPtr = Marshal.StringToHGlobalUni(name);
                    vPtr = Marshal.StringToHGlobalUni(value);
                    var fn = (WidePutenvDelegate)Marshal.GetDelegateForFunctionPointer(fnPtr, typeof(WidePutenvDelegate));
                    c = fn(nPtr, vPtr);
                }
            }
            catch (Exception ex) { Log.Error("engine", "wputenv_s " + name, ex); }
            finally
            {
                if (nPtr != IntPtr.Zero) Marshal.FreeHGlobal(nPtr);
                if (vPtr != IntPtr.Zero) Marshal.FreeHGlobal(vPtr);
                if (mod != IntPtr.Zero) FreeLibrary(mod);
            }
            Log.Write("engine", "env " + name + "=" + value + " kernel32=" + k + " ucrt=" + c + " via=" + via);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int WidePutenvDelegate(IntPtr name, IntPtr value);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int lw_init(ref Config config);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_suspend(IntPtr done, IntPtr context);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_resume();

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_memory_pressure(int critical);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_network_changed(int online, int switched);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_trace_enable(int enabled);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_memory_report();

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_command([MarshalAs(UnmanagedType.LPStr)] string command);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr lw_view_create(IntPtr swapChainPanel, int width, int height, float deviceScale);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_view_destroy(IntPtr view);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_view_resize(IntPtr view, int width, int height);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_view_set_visible(IntPtr view, int visible);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_view_set_user_agent(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string userAgent);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_view_load_url(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string url);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_view_reload(IntPtr view);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_view_stop(IntPtr view);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_view_go_back(IntPtr view);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_view_go_forward(IntPtr view);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_view_find(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string text, int backwards);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_view_run_script(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string script);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_view_download(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string url);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_view_exit_fullscreen(IntPtr view);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_input_touch(IntPtr view, int pointerId, int phase, float x, float y, ulong timestampUs);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_input_pan(IntPtr view, int phase, float x, float y, float dx, float dy, ulong timestampUs);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_input_zoom(IntPtr view, int phase, float scale, float centerX, float centerY);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_input_tap(IntPtr view, float x, float y, ulong timestampUs);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_input_double_tap(IntPtr view, float x, float y);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_input_long_press(IntPtr view, float x, float y);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_input_key(IntPtr view, int virtualKey, int down);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_text_edit(IntPtr view, uint sequence, int start, int end, [MarshalAs(UnmanagedType.LPWStr)] string text, int selectionStart, int selectionEnd);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_text_enter(IntPtr view);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_text_blur(IntPtr view);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_dialog_reply(IntPtr view, int id, int accepted, [MarshalAs(UnmanagedType.LPWStr)] string value);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_file_chooser_reply(IntPtr view, int id, IntPtr paths, int count);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_download_reply(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string path);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_picker_reply(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string value);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern void lw_password_reply(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string user, [MarshalAs(UnmanagedType.LPWStr)] string password);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_permission_reply(IntPtr view, int id, int allowed);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_geolocation_update(double latitude, double longitude, double accuracy, double altitude, double altitudeAccuracy, double heading, double speed);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_geolocation_error(int code);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void lw_notification_clicked(IntPtr view, int id);

        [DllImport("webkit.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr lw_window_reply(IntPtr opener, int id, IntPtr swapChainPanel, int width, int height, float deviceScale);
    }
}
