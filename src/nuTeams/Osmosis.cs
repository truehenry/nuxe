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
            // Tune JavaScriptCore for a 390 MB process: keep the JS heap close to live
            // size instead of doubling it. JIT off: every critical memory release calls
            // deleteAllCode(), so under pressure JIT code is thrown away and rebuilt
            // constantly anyway; without JIT the release is free and the compiler data
            // (20-30 MB) is never allocated.
            SetJscOption("JSC_useJIT", "0");
            SetJscOption("JSC_smallHeapRAMFraction", "0.01");
            SetJscOption("JSC_mediumHeapRAMFraction", "0.02");
            SetJscOption("JSC_smallHeapGrowthFactor", "1.08");
            SetJscOption("JSC_mediumHeapGrowthFactor", "1.06");
            SetJscOption("JSC_largeHeapGrowthFactor", "1.06");
            SetJscOption("JSC_largeHeapSize", "16777216");
            SetJscOption("JSC_useSourceProviderCache", "0");
            // Single GC marker thread, no parallel constraint solver, low concurrent
            // headroom and a low "critical memory" threshold (aggressive GC + sync sweep).
            SetJscOption("JSC_numberOfGCMarkers", "1");
            SetJscOption("JSC_useParallelMarkingConstraintSolver", "0");
            SetJscOption("JSC_concurrentGCMaxHeadroom", "1.10");
            SetJscOption("JSC_criticalGCMemoryThreshold", "0.5");
            // Teams allocates tens of MB of short-lived JS objects per boot second; without a
            // per-cycle cap the eden drifts to 100+ MB before a full collection. Request a GC
            // after 16 MB allocated in a cycle (in every VM, including the CDL worker) so the
            // heap tracks live size (~50 MB main, ~100 MB worker) instead of overshooting.
            SetJscOption("JSC_gcMaxHeapSize", "4194304");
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

        static IntPtr webkitModule;
        public static string WebkitDirectory = "";

        static void EnsureWebkit()
        {
            if (webkitModule != IntPtr.Zero) return;
            IntPtr module = IntPtr.Zero;
            if (!string.IsNullOrEmpty(WebkitDirectory))
            {
                try { module = LoadLibrary(WebkitDirectory.TrimEnd('\\') + "\\webkit.dll"); } catch { }
            }
            if (module == IntPtr.Zero) module = LoadLibrary("webkit.dll");
            if (module == IntPtr.Zero) throw new Exception("webkit.dll is not available in the runtime framework package.");
            lw_init_Ptr = (lw_init_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_init"), typeof(lw_init_Fn));
            lw_suspend_Ptr = (lw_suspend_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_suspend"), typeof(lw_suspend_Fn));
            lw_resume_Ptr = (lw_resume_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_resume"), typeof(lw_resume_Fn));
            lw_memory_pressure_Ptr = (lw_memory_pressure_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_memory_pressure"), typeof(lw_memory_pressure_Fn));
            lw_network_changed_Ptr = (lw_network_changed_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_network_changed"), typeof(lw_network_changed_Fn));
            lw_trace_enable_Ptr = (lw_trace_enable_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_trace_enable"), typeof(lw_trace_enable_Fn));
            lw_memory_report_Ptr = (lw_memory_report_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_memory_report"), typeof(lw_memory_report_Fn));
            lw_command_Ptr = (lw_command_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_command"), typeof(lw_command_Fn));
            lw_view_create_Ptr = (lw_view_create_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_create"), typeof(lw_view_create_Fn));
            lw_view_destroy_Ptr = (lw_view_destroy_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_destroy"), typeof(lw_view_destroy_Fn));
            lw_view_resize_Ptr = (lw_view_resize_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_resize"), typeof(lw_view_resize_Fn));
            lw_view_set_visible_Ptr = (lw_view_set_visible_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_set_visible"), typeof(lw_view_set_visible_Fn));
            lw_view_set_user_agent_Ptr = (lw_view_set_user_agent_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_set_user_agent"), typeof(lw_view_set_user_agent_Fn));
            lw_view_load_url_Ptr = (lw_view_load_url_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_load_url"), typeof(lw_view_load_url_Fn));
            lw_view_reload_Ptr = (lw_view_reload_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_reload"), typeof(lw_view_reload_Fn));
            lw_view_stop_Ptr = (lw_view_stop_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_stop"), typeof(lw_view_stop_Fn));
            lw_view_go_back_Ptr = (lw_view_go_back_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_go_back"), typeof(lw_view_go_back_Fn));
            lw_view_go_forward_Ptr = (lw_view_go_forward_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_go_forward"), typeof(lw_view_go_forward_Fn));
            lw_view_find_Ptr = (lw_view_find_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_find"), typeof(lw_view_find_Fn));
            lw_view_run_script_Ptr = (lw_view_run_script_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_run_script"), typeof(lw_view_run_script_Fn));
            lw_view_download_Ptr = (lw_view_download_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_download"), typeof(lw_view_download_Fn));
            lw_view_exit_fullscreen_Ptr = (lw_view_exit_fullscreen_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_view_exit_fullscreen"), typeof(lw_view_exit_fullscreen_Fn));
            lw_input_touch_Ptr = (lw_input_touch_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_input_touch"), typeof(lw_input_touch_Fn));
            lw_input_pan_Ptr = (lw_input_pan_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_input_pan"), typeof(lw_input_pan_Fn));
            lw_input_zoom_Ptr = (lw_input_zoom_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_input_zoom"), typeof(lw_input_zoom_Fn));
            lw_input_tap_Ptr = (lw_input_tap_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_input_tap"), typeof(lw_input_tap_Fn));
            lw_input_double_tap_Ptr = (lw_input_double_tap_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_input_double_tap"), typeof(lw_input_double_tap_Fn));
            lw_input_long_press_Ptr = (lw_input_long_press_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_input_long_press"), typeof(lw_input_long_press_Fn));
            lw_input_key_Ptr = (lw_input_key_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_input_key"), typeof(lw_input_key_Fn));
            lw_text_edit_Ptr = (lw_text_edit_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_text_edit"), typeof(lw_text_edit_Fn));
            lw_text_enter_Ptr = (lw_text_enter_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_text_enter"), typeof(lw_text_enter_Fn));
            lw_text_blur_Ptr = (lw_text_blur_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_text_blur"), typeof(lw_text_blur_Fn));
            lw_dialog_reply_Ptr = (lw_dialog_reply_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_dialog_reply"), typeof(lw_dialog_reply_Fn));
            lw_file_chooser_reply_Ptr = (lw_file_chooser_reply_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_file_chooser_reply"), typeof(lw_file_chooser_reply_Fn));
            lw_download_reply_Ptr = (lw_download_reply_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_download_reply"), typeof(lw_download_reply_Fn));
            lw_picker_reply_Ptr = (lw_picker_reply_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_picker_reply"), typeof(lw_picker_reply_Fn));
            lw_password_reply_Ptr = (lw_password_reply_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_password_reply"), typeof(lw_password_reply_Fn));
            lw_permission_reply_Ptr = (lw_permission_reply_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_permission_reply"), typeof(lw_permission_reply_Fn));
            lw_geolocation_update_Ptr = (lw_geolocation_update_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_geolocation_update"), typeof(lw_geolocation_update_Fn));
            lw_geolocation_error_Ptr = (lw_geolocation_error_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_geolocation_error"), typeof(lw_geolocation_error_Fn));
            lw_notification_clicked_Ptr = (lw_notification_clicked_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_notification_clicked"), typeof(lw_notification_clicked_Fn));
            lw_window_reply_Ptr = (lw_window_reply_Fn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "lw_window_reply"), typeof(lw_window_reply_Fn));
            webkitModule = module;
        }

        public static bool WebkitLoaded { get { return webkitModule != IntPtr.Zero; } }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int lw_init_Fn(ref Config config);
        static lw_init_Fn lw_init_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_suspend_Fn(IntPtr done, IntPtr context);
        static lw_suspend_Fn lw_suspend_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_resume_Fn();
        static lw_resume_Fn lw_resume_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_memory_pressure_Fn(int critical);
        static lw_memory_pressure_Fn lw_memory_pressure_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_network_changed_Fn(int online, int switched);
        static lw_network_changed_Fn lw_network_changed_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_trace_enable_Fn(int enabled);
        static lw_trace_enable_Fn lw_trace_enable_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_memory_report_Fn();
        static lw_memory_report_Fn lw_memory_report_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_command_Fn([MarshalAs(UnmanagedType.LPStr)] string command);
        static lw_command_Fn lw_command_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr lw_view_create_Fn(IntPtr swapChainPanel, int width, int height, float deviceScale);
        static lw_view_create_Fn lw_view_create_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_view_destroy_Fn(IntPtr view);
        static lw_view_destroy_Fn lw_view_destroy_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_view_resize_Fn(IntPtr view, int width, int height);
        static lw_view_resize_Fn lw_view_resize_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_view_set_visible_Fn(IntPtr view, int visible);
        static lw_view_set_visible_Fn lw_view_set_visible_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_view_set_user_agent_Fn(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string userAgent);
        static lw_view_set_user_agent_Fn lw_view_set_user_agent_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_view_load_url_Fn(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string url);
        static lw_view_load_url_Fn lw_view_load_url_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_view_reload_Fn(IntPtr view);
        static lw_view_reload_Fn lw_view_reload_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_view_stop_Fn(IntPtr view);
        static lw_view_stop_Fn lw_view_stop_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_view_go_back_Fn(IntPtr view);
        static lw_view_go_back_Fn lw_view_go_back_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_view_go_forward_Fn(IntPtr view);
        static lw_view_go_forward_Fn lw_view_go_forward_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_view_find_Fn(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string text, int backwards);
        static lw_view_find_Fn lw_view_find_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_view_run_script_Fn(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string script);
        static lw_view_run_script_Fn lw_view_run_script_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_view_download_Fn(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string url);
        static lw_view_download_Fn lw_view_download_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_view_exit_fullscreen_Fn(IntPtr view);
        static lw_view_exit_fullscreen_Fn lw_view_exit_fullscreen_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_input_touch_Fn(IntPtr view, int pointerId, int phase, float x, float y, ulong timestampUs);
        static lw_input_touch_Fn lw_input_touch_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_input_pan_Fn(IntPtr view, int phase, float x, float y, float dx, float dy, ulong timestampUs);
        static lw_input_pan_Fn lw_input_pan_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_input_zoom_Fn(IntPtr view, int phase, float scale, float centerX, float centerY);
        static lw_input_zoom_Fn lw_input_zoom_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_input_tap_Fn(IntPtr view, float x, float y, ulong timestampUs);
        static lw_input_tap_Fn lw_input_tap_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_input_double_tap_Fn(IntPtr view, float x, float y);
        static lw_input_double_tap_Fn lw_input_double_tap_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_input_long_press_Fn(IntPtr view, float x, float y);
        static lw_input_long_press_Fn lw_input_long_press_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_input_key_Fn(IntPtr view, int virtualKey, int down);
        static lw_input_key_Fn lw_input_key_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_text_edit_Fn(IntPtr view, uint sequence, int start, int end, [MarshalAs(UnmanagedType.LPWStr)] string text, int selectionStart, int selectionEnd);
        static lw_text_edit_Fn lw_text_edit_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_text_enter_Fn(IntPtr view);
        static lw_text_enter_Fn lw_text_enter_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_text_blur_Fn(IntPtr view);
        static lw_text_blur_Fn lw_text_blur_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_dialog_reply_Fn(IntPtr view, int id, int accepted, [MarshalAs(UnmanagedType.LPWStr)] string value);
        static lw_dialog_reply_Fn lw_dialog_reply_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_file_chooser_reply_Fn(IntPtr view, int id, IntPtr paths, int count);
        static lw_file_chooser_reply_Fn lw_file_chooser_reply_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_download_reply_Fn(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string path);
        static lw_download_reply_Fn lw_download_reply_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_picker_reply_Fn(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string value);
        static lw_picker_reply_Fn lw_picker_reply_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate void lw_password_reply_Fn(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string user, [MarshalAs(UnmanagedType.LPWStr)] string password);
        static lw_password_reply_Fn lw_password_reply_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_permission_reply_Fn(IntPtr view, int id, int allowed);
        static lw_permission_reply_Fn lw_permission_reply_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_geolocation_update_Fn(double latitude, double longitude, double accuracy, double altitude, double altitudeAccuracy, double heading, double speed);
        static lw_geolocation_update_Fn lw_geolocation_update_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_geolocation_error_Fn(int code);
        static lw_geolocation_error_Fn lw_geolocation_error_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void lw_notification_clicked_Fn(IntPtr view, int id);
        static lw_notification_clicked_Fn lw_notification_clicked_Ptr;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr lw_window_reply_Fn(IntPtr opener, int id, IntPtr swapChainPanel, int width, int height, float deviceScale);
        static lw_window_reply_Fn lw_window_reply_Ptr;

        public static int lw_init(ref Config config)
        {
            EnsureWebkit();
            return lw_init_Ptr(ref config);
        }

        public static void lw_suspend(IntPtr done, IntPtr context)
        {
            EnsureWebkit();
            lw_suspend_Ptr(done, context);
        }

        public static void lw_resume()
        {
            EnsureWebkit();
            lw_resume_Ptr();
        }

        public static void lw_memory_pressure(int critical)
        {
            EnsureWebkit();
            lw_memory_pressure_Ptr(critical);
        }

        public static void lw_network_changed(int online, int switched)
        {
            EnsureWebkit();
            lw_network_changed_Ptr(online, switched);
        }

        public static void lw_trace_enable(int enabled)
        {
            EnsureWebkit();
            lw_trace_enable_Ptr(enabled);
        }

        public static void lw_memory_report()
        {
            EnsureWebkit();
            lw_memory_report_Ptr();
        }

        public static void lw_command([MarshalAs(UnmanagedType.LPStr)] string command)
        {
            EnsureWebkit();
            lw_command_Ptr(command);
        }

        public static IntPtr lw_view_create(IntPtr swapChainPanel, int width, int height, float deviceScale)
        {
            EnsureWebkit();
            return lw_view_create_Ptr(swapChainPanel, width, height, deviceScale);
        }

        public static void lw_view_destroy(IntPtr view)
        {
            EnsureWebkit();
            lw_view_destroy_Ptr(view);
        }

        public static void lw_view_resize(IntPtr view, int width, int height)
        {
            EnsureWebkit();
            lw_view_resize_Ptr(view, width, height);
        }

        public static void lw_view_set_visible(IntPtr view, int visible)
        {
            EnsureWebkit();
            lw_view_set_visible_Ptr(view, visible);
        }

        public static void lw_view_set_user_agent(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string userAgent)
        {
            EnsureWebkit();
            lw_view_set_user_agent_Ptr(view, userAgent);
        }

        public static void lw_view_load_url(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string url)
        {
            EnsureWebkit();
            lw_view_load_url_Ptr(view, url);
        }

        public static void lw_view_reload(IntPtr view)
        {
            EnsureWebkit();
            lw_view_reload_Ptr(view);
        }

        public static void lw_view_stop(IntPtr view)
        {
            EnsureWebkit();
            lw_view_stop_Ptr(view);
        }

        public static void lw_view_go_back(IntPtr view)
        {
            EnsureWebkit();
            lw_view_go_back_Ptr(view);
        }

        public static void lw_view_go_forward(IntPtr view)
        {
            EnsureWebkit();
            lw_view_go_forward_Ptr(view);
        }

        public static void lw_view_find(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string text, int backwards)
        {
            EnsureWebkit();
            lw_view_find_Ptr(view, id, text, backwards);
        }

        public static void lw_view_run_script(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string script)
        {
            EnsureWebkit();
            lw_view_run_script_Ptr(view, id, script);
        }

        public static void lw_view_download(IntPtr view, [MarshalAs(UnmanagedType.LPWStr)] string url)
        {
            EnsureWebkit();
            lw_view_download_Ptr(view, url);
        }

        public static void lw_view_exit_fullscreen(IntPtr view)
        {
            EnsureWebkit();
            lw_view_exit_fullscreen_Ptr(view);
        }

        public static void lw_input_touch(IntPtr view, int pointerId, int phase, float x, float y, ulong timestampUs)
        {
            EnsureWebkit();
            lw_input_touch_Ptr(view, pointerId, phase, x, y, timestampUs);
        }

        public static void lw_input_pan(IntPtr view, int phase, float x, float y, float dx, float dy, ulong timestampUs)
        {
            EnsureWebkit();
            lw_input_pan_Ptr(view, phase, x, y, dx, dy, timestampUs);
        }

        public static void lw_input_zoom(IntPtr view, int phase, float scale, float centerX, float centerY)
        {
            EnsureWebkit();
            lw_input_zoom_Ptr(view, phase, scale, centerX, centerY);
        }

        public static void lw_input_tap(IntPtr view, float x, float y, ulong timestampUs)
        {
            EnsureWebkit();
            lw_input_tap_Ptr(view, x, y, timestampUs);
        }

        public static void lw_input_double_tap(IntPtr view, float x, float y)
        {
            EnsureWebkit();
            lw_input_double_tap_Ptr(view, x, y);
        }

        public static void lw_input_long_press(IntPtr view, float x, float y)
        {
            EnsureWebkit();
            lw_input_long_press_Ptr(view, x, y);
        }

        public static void lw_input_key(IntPtr view, int virtualKey, int down)
        {
            EnsureWebkit();
            lw_input_key_Ptr(view, virtualKey, down);
        }

        public static void lw_text_edit(IntPtr view, uint sequence, int start, int end, [MarshalAs(UnmanagedType.LPWStr)] string text, int selectionStart, int selectionEnd)
        {
            EnsureWebkit();
            lw_text_edit_Ptr(view, sequence, start, end, text, selectionStart, selectionEnd);
        }

        public static void lw_text_enter(IntPtr view)
        {
            EnsureWebkit();
            lw_text_enter_Ptr(view);
        }

        public static void lw_text_blur(IntPtr view)
        {
            EnsureWebkit();
            lw_text_blur_Ptr(view);
        }

        public static void lw_dialog_reply(IntPtr view, int id, int accepted, [MarshalAs(UnmanagedType.LPWStr)] string value)
        {
            EnsureWebkit();
            lw_dialog_reply_Ptr(view, id, accepted, value);
        }

        public static void lw_file_chooser_reply(IntPtr view, int id, IntPtr paths, int count)
        {
            EnsureWebkit();
            lw_file_chooser_reply_Ptr(view, id, paths, count);
        }

        public static void lw_download_reply(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string path)
        {
            EnsureWebkit();
            lw_download_reply_Ptr(view, id, path);
        }

        public static void lw_picker_reply(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string value)
        {
            EnsureWebkit();
            lw_picker_reply_Ptr(view, id, value);
        }

        public static void lw_password_reply(IntPtr view, int id, [MarshalAs(UnmanagedType.LPWStr)] string user, [MarshalAs(UnmanagedType.LPWStr)] string password)
        {
            EnsureWebkit();
            lw_password_reply_Ptr(view, id, user, password);
        }

        public static void lw_permission_reply(IntPtr view, int id, int allowed)
        {
            EnsureWebkit();
            lw_permission_reply_Ptr(view, id, allowed);
        }

        public static void lw_geolocation_update(double latitude, double longitude, double accuracy, double altitude, double altitudeAccuracy, double heading, double speed)
        {
            EnsureWebkit();
            lw_geolocation_update_Ptr(latitude, longitude, accuracy, altitude, altitudeAccuracy, heading, speed);
        }

        public static void lw_geolocation_error(int code)
        {
            EnsureWebkit();
            lw_geolocation_error_Ptr(code);
        }

        public static void lw_notification_clicked(IntPtr view, int id)
        {
            EnsureWebkit();
            lw_notification_clicked_Ptr(view, id);
        }

        public static IntPtr lw_window_reply(IntPtr opener, int id, IntPtr swapChainPanel, int width, int height, float deviceScale)
        {
            EnsureWebkit();
            return lw_window_reply_Ptr(opener, id, swapChainPanel, width, height, deviceScale);
        }

    }
}
