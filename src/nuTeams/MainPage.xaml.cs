using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.Networking.Connectivity;
using Windows.Storage;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace NuTeams
{
    public sealed partial class MainPage : Page
    {
        // School / work Teams web app. The sign-in redirect chain
        // (login.microsoftonline.com) is followed in this same view because this
        // phone cannot host a second WebKit view.
        const string HomeUrl = "https://teams.microsoft.com/";
        // Teams redirects every phone/tablet UA to /v2/unsupported-browser on this
        // endpoint, so present as desktop Safari (same WebKit family as the engine).
        const string BrowserUserAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.6 Safari/605.1.15";

        const int ScriptCalm = 1;
        const int ScriptScroll = 2;
        const int ScriptHealth = 4;
        const int ScriptMobile = 8;
        const int ScriptProbe = 16;
        const int ScriptDiag = 32;
        const int ScriptShim = 64;

        // Health watchdog: a tiny script round-trip proves the page's own JavaScript
        // thread still runs. A view whose web process died keeps its last frame and
        // silently swallows taps, so the only way to notice is a script that never returns.
        const double HealthAfterSeconds = 3.0;
        // Teams keeps its JavaScript thread busy for seconds at a time on this phone,
        // so only a long silence counts as a hung view.
        const double HealthTimeoutSeconds = 12.0;
        DateTime healthSentAt = DateTime.MinValue;
        DateTime nextHealthAt = DateTime.MinValue;
        int healthMisses;
        int healthRecoveries;
        int consoleBudget = 700;

        internal static MainPage Current;

        sealed class ViewHost
        {
            public IntPtr View;
            public SwapChainPanel Surface;
            public InputController Input;
            public Grid Overlay;
            public bool IsPopup;
            public string Url = "";
            public bool CanGoBack;
            public bool CanGoForward;
            public bool Committed;
            public bool Finished;
            public bool Failed;
            public bool Fullscreen;
            public DateTime ResizeAt = DateTime.MinValue;
            public int ConsoleCount;
        }

        sealed class EngineEvent
        {
            public int Type;
            public int Id;
            public long Number;
            public IntPtr View;
            public string Text = "";
            public string Text2 = "";
            public bool HasField;
            public int FieldKind;
            public string FieldText = "";
            public int SelectionStart;
            public int SelectionEnd;
            public int FieldX, FieldY, FieldW, FieldH;
            public int EnterAction;
            public int MaxLength;
            public uint Sequence;
        }

        readonly Dictionary<IntPtr, ViewHost> hosts = new Dictionary<IntPtr, ViewHost>();
        readonly List<ViewHost> popups = new List<ViewHost>();
        readonly ConcurrentQueue<EngineEvent> engineEvents = new ConcurrentQueue<EngineEvent>();
        readonly ConcurrentQueue<Action> uiActions = new ConcurrentQueue<Action>();
        Osmosis.LwEventCallback engineCallback;
        ViewHost main;
        DispatcherTimer timer;
        float displayScale = 1f;
        bool initialised;
        bool initialising;
        bool pageLoaded;
        bool suspended;

        // Splash (a solid Teams-coloured cover shown until the first page commits).
        bool splashActive;
        bool splashFading;
        DateTime fadeStart;
        DateTime splashStart;

        bool networkOnline = true;
        Guid lastNetworkAdapter = Guid.Empty;
        DateTime lastNetworkCheck = DateTime.MinValue;
        DateTime engineStartedAt = DateTime.MinValue;
        DateTime lastHeartbeat = DateTime.MinValue;
        DateTime lastMemReport = DateTime.MinValue;
        DateTime lastMemPressure = DateTime.MinValue;
        DateTime nextMemReportAt = DateTime.MinValue;
        int traceLogged;
        int dropLogged;

        const string SplashPurple = "#4B53BC";

        public MainPage()
        {
            InitializeComponent();
            Current = this;
            Loaded += OnPageLoaded;
            Unloaded += OnPageUnloaded;
            HiddenInput.TextChanged += HiddenInputTextChanged;
            HiddenInput.LostFocus += HiddenInputLostFocus;
            HiddenInput.KeyDown += HiddenInputKeyDown;
            SplashOverlay.ManipulationMode = ManipulationModes.None;
            ErrorOverlay.ManipulationMode = ManipulationModes.All;
            try
            {
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            catch { }
        }

        internal static bool ReportFatal(Exception ex, string message)
        {
            try
            {
                MainPage page = Current;
                if (page == null) return false;
                page.uiActions.Enqueue(() =>
                {
                    try
                    {
                        page.EndSplashImmediate();
                        page.ShowLoadError("nuTeams hit an error", string.IsNullOrEmpty(message) ? "An unexpected error occurred." : message);
                    }
                    catch (Exception uiEx) { Log.Error("crash", "failed to show fatal error", uiEx); }
                });
                return true;
            }
            catch { return false; }
        }

        internal static void NotifyResumed()
        {
            MainPage page = Current;
            if (page != null)
            {
                page.suspended = false;
                page.uiActions.Enqueue(page.OnResumedOnUi);
            }
        }

        internal static void NotifySuspending()
        {
            MainPage page = Current;
            if (page != null)
            {
                page.suspended = true;
                page.uiActions.Enqueue(page.OnSuspendingOnUi);
            }
        }

        static bool IsHexColor(string s)
        {
            if (string.IsNullOrEmpty(s) || s[0] != '#' || (s.Length != 7 && s.Length != 4)) return false;
            for (int i = 1; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return false;
            }
            return true;
        }

        static Color ParseColor(string s, Color fallback)
        {
            if (!IsHexColor(s)) return fallback;
            try
            {
                string h = s.Substring(1);
                if (h.Length == 3) h = new string(new[] { h[0], h[0], h[1], h[1], h[2], h[2] });
                byte r = byte.Parse(h.Substring(0, 2), NumberStyles.HexNumber);
                byte g = byte.Parse(h.Substring(2, 2), NumberStyles.HexNumber);
                byte b = byte.Parse(h.Substring(4, 2), NumberStyles.HexNumber);
                return Color.FromArgb(255, r, g, b);
            }
            catch { return fallback; }
        }

        void ApplySplashTheme()
        {
            Color bg = ParseColor(SplashPurple, Color.FromArgb(255, 0x4B, 0x53, 0xBC));
            SplashSolid.Fill = new SolidColorBrush(bg);
            SplashOverlay.Background = new SolidColorBrush(bg);
        }

        void ShowSplashInitial()
        {
            ApplySplashTheme();
            splashActive = true;
            splashFading = false;
            SplashOverlay.Opacity = 1;
            SplashOverlay.Visibility = Visibility.Visible;
            SplashTitle.Visibility = Visibility.Visible;
            splashStart = DateTime.UtcNow;
        }

        void EndSplashImmediate()
        {
            splashActive = false;
            splashFading = false;
            SplashOverlay.Opacity = 1;
            SplashOverlay.Visibility = Visibility.Collapsed;
            SplashTitle.Visibility = Visibility.Collapsed;
        }

        void BeginSplashFadeOut(double milliseconds)
        {
            if (!splashActive || splashFading) return;
            Log.Write("splash", "fade out ms=" + milliseconds);
            splashFading = true;
            fadeStart = DateTime.UtcNow;
            SplashOverlay.Opacity = 1;
            SplashOverlay.Visibility = Visibility.Visible;
        }

        void TickSplash()
        {
            if (!splashActive) return;
            if (splashFading)
            {
                double t = (DateTime.UtcNow - fadeStart).TotalMilliseconds / 180.0;
                if (t >= 1.0) EndSplashImmediate();
                else SplashOverlay.Opacity = 1.0 - (1.0 - Math.Pow(1.0 - t, 2.0));
                return;
            }
            // Never leave the cover over a page that has started rendering.
            if (main != null && main.Committed && (DateTime.UtcNow - splashStart).TotalSeconds > 12)
            {
                Log.Write("splash", "committed timeout");
                BeginSplashFadeOut(150);
            }
        }

        async void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            pageLoaded = true;
            Log.Write("ui", "PageLoaded root=" + Root.ActualWidth + "x" + Root.ActualHeight + " surface=" + Surface.ActualWidth + "x" + Surface.ActualHeight);
            try
            {
                ShowSplashInitial();
                ApplySystemUi();
                SetupNetwork();
                SetupMemory();
            }
            catch (Exception ex) { Log.Error("ui", "OnPageLoaded setup", ex); }
            await StartEngineAsync();
            Log.Flush();
        }

        void OnPageUnloaded(object sender, RoutedEventArgs e)
        {
            pageLoaded = false;
            Log.Write("ui", "PageUnloaded");
        }

        void ApplySystemUi()
        {
            try
            {
                var av = ApplicationView.GetForCurrentView();
                av.SetDesiredBoundsMode(ApplicationViewBoundsMode.UseCoreWindow);
            }
            catch { }
            HideStatusBar();
            try
            {
                var display = DisplayInformation.GetForCurrentView();
                display.OrientationChanged += (s, a) => ScheduleResize();
            }
            catch { }
        }

        void HideStatusBar()
        {
            try
            {
                var av = ApplicationView.GetForCurrentView();
                if (!av.IsFullScreenMode)
                {
                    av.TryEnterFullScreenMode();
                }
            }
            catch { }
        }

        async Task StartEngineAsync()
        {
            if (main != null || initialising) return;
            initialising = true;
            try
            {
                if (Surface.ActualWidth < 1)
                {
                    // Layout has not run yet; try again shortly.
                    await Task.Delay(30);
                    initialising = false;
                    if (pageLoaded) await StartEngineAsync();
                    return;
                }

                if (timer == null)
                {
                    timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                    timer.Tick += TimerTick;
                    timer.Start();
                }

                displayScale = GetDisplayScale();
                SetupInputPane();
                Log.Write("engine", "start surface=" + Surface.ActualWidth + "x" + Surface.ActualHeight + " scale=" + displayScale + " initialized=" + Osmosis.Initialized);

                if (!Osmosis.Initialized)
                {
                    Package runtime = Package.Current.Dependencies.FirstOrDefault(p => p.Id.Name == "OsmosisView.Runtime");
                    if (runtime == null)
                    {
                        throw new Exception("The OsmosisView.Runtime framework package is not installed.");
                    }

                    StorageFolder local = ApplicationData.Current.LocalFolder;
                    StorageFolder cache = await local.CreateFolderAsync("cache", CreationCollisionOption.OpenIfExists);
                    // The compiled-script cache is tens of MB and WebKit loads its index
                    // into memory at lw_init; drop it before opening the engine, then
                    // keep bytecode caching off (see lw_command below).
                    try
                    {
                        StorageFolder webkitCache = await cache.CreateFolderAsync("WebKitCache", CreationCollisionOption.OpenIfExists);
                        StorageFolder bytecode = await webkitCache.TryGetItemAsync("JSBytecode") as StorageFolder;
                        if (bytecode != null)
                        {
                            await bytecode.DeleteAsync(StorageDeleteOption.PermanentDelete);
                            Log.Write("engine", "deleted JSBytecode cache");
                        }
                    }
                    catch (Exception ex) { Log.Error("engine", "delete bytecode cache", ex); }
                    string downloadPath = await PrepareDownloadFolder(local);

                    // Tune JavaScriptCore for a 390 MB process. By default JSC doubles the
                    // JS heap whenever it is under 25% of RAM (i.e. always on a 1 GB
                    // phone), and libpas keeps those pages committed; drop the growth
                    // fractions/factors so GC runs earlier and the heap stays ~1.1x live.
                    // JSC reads these JSC_* options from the environment when it first
                    // initialises, so set them before lw_init loads webkit.dll's engine.
                    SetJscOption("JSC_useConcurrentJIT", "0");
                    SetJscOption("JSC_useConcurrentGC", "0");
                    SetJscOption("JSC_numberOfGCMarkers", "1");
                    SetJscOption("JSC_smallHeapRAMFraction", "0.01");
                    SetJscOption("JSC_mediumHeapRAMFraction", "0.02");
                    SetJscOption("JSC_smallHeapGrowthFactor", "1.25");
                    SetJscOption("JSC_mediumHeapGrowthFactor", "1.15");
                    SetJscOption("JSC_largeHeapGrowthFactor", "1.10");
                    SetJscOption("JSC_largeHeapSize", "16777216");
                    SetJscOption("JSC_useSourceProviderCache", "0");
                    SetJscOption("JSC_dumpOptions", "1");

                    engineCallback = OnEngineEvent;
                    var config = new Osmosis.Config
                    {
                        Resources = runtime.InstalledLocation.Path,
                        Data = local.Path,
                        Cache = cache.Path,
                        // WebKit self-kills when private bytes exceed 90% of this value
                        // (observed: 351 MB kill threshold for a 390 MB limit). Give it
                        // headroom so the OS limit, not WebKit's watchdog, is the bound.
                        MemoryLimit = (ulong)(MemoryManager.AppMemoryUsageLimit * 1.25),
                        UserAgent = BrowserUserAgent,
                        Callback = Marshal.GetFunctionPointerForDelegate(engineCallback),
                        Context = IntPtr.Zero,
                        Downloads = downloadPath,
                        KeepSessionCookies = 1
                    };

                    Log.Write("engine", "lw_init runtime=" + runtime.Id.Name + " " + runtime.Id.Version.Major + "." + runtime.Id.Version.Minor + "." + runtime.Id.Version.Build + "." + runtime.Id.Version.Revision +
                        " resources=" + config.Resources + " data=" + config.Data + " cache=" + config.Cache + " downloads=" + config.Downloads + " memLimit=" + config.MemoryLimit);
                    int code = Osmosis.lw_init(ref config);
                    Log.Immediate("engine", "lw_init code=" + code);
                    if (code != 0)
                    {
                        throw new Exception("WebKit runtime failed to initialise (code " + code + ").");
                    }
                    Osmosis.Initialized = true;
                    initialised = true;
                    engineStartedAt = DateTime.UtcNow;
                    // Console forwarding only seems to work once trace is enabled
                    // (0.1.0.6/0.1.0.7 called this and had [con]; 0.1.0.8 did not).
                    try { Osmosis.lw_trace_enable(1); Log.Write("engine", "trace enabled"); }
                    catch (Exception ex) { Log.Error("engine", "trace enable", ex); }
                    // Bytecode disk cache keeps tens of MB of compiled scripts around;
                    // on a 390 MB phone that is a large share of the budget.
                    try { Osmosis.lw_command("bytecode"); Log.Write("engine", "bytecode cache toggled"); } catch (Exception ex) { Log.Error("engine", "bytecode cmd", ex); }
                    nextMemReportAt = engineStartedAt.AddSeconds(3);
                }

                double w = Math.Max(1.0, Surface.ActualWidth);
                double h = Math.Max(1.0, Surface.ActualHeight);
                IntPtr panel = Marshal.GetIUnknownForObject(Surface);
                IntPtr view;
                try
                {
                    view = Osmosis.lw_view_create(panel, Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)), displayScale);
                }
                finally
                {
                    Marshal.Release(panel);
                }
                Log.Write("engine", "lw_view_create ptr=" + view + " size=" + Math.Max(1, (int)Math.Round(w)) + "x" + Math.Max(1, (int)Math.Round(h)) + " scale=" + displayScale);
                if (view == IntPtr.Zero) throw new Exception("The browser surface could not be created.");

                main = new ViewHost
                {
                    View = view,
                    Surface = Surface,
                    IsPopup = false
                };
                main.Input = new InputController(Surface, () => main == null ? IntPtr.Zero : main.View);
                hosts[view] = main;
                main.Input.Attach();
                Osmosis.lw_view_set_user_agent(view, BrowserUserAgent);
                Osmosis.lw_view_set_visible(view, 1);
                Osmosis.lw_view_load_url(view, HomeUrl);
                Log.Immediate("engine", "load_url " + HomeUrl + " ua=" + BrowserUserAgent);
                initialising = false;
            }
            catch (Exception ex)
            {
                initialising = false;
                Log.Immediate("engine", "start failed: " + ex.GetType().FullName + ": " + ex.Message + "\r\n" + ex.StackTrace);
                ShowLoadError("nuTeams could not start.", ex.Message);
            }
        }

        void SetJscOption(string name, string value)
        {
            bool k = false;
            try { k = Osmosis.SetEnvironmentVariable(name, value); } catch (Exception ex) { Log.Error("engine", "SetEnvironmentVariable " + name, ex); }
            int c = -999;
            string via = "";
            IntPtr nPtr = IntPtr.Zero, vPtr = IntPtr.Zero, fnPtr = IntPtr.Zero, mod = IntPtr.Zero;
            try
            {
                foreach (var dll in new[] { "ucrtbase.dll", "api-ms-win-crt-environment-l1-1-0.dll", "msvcrt.dll" })
                {
                    IntPtr h = Osmosis.LoadLibrary(dll);
                    if (h == IntPtr.Zero) continue;
                    IntPtr p = Osmosis.GetProcAddress(h, "_wputenv_s");
                    if (p == IntPtr.Zero) { Osmosis.FreeLibrary(h); continue; }
                    mod = h; fnPtr = p; via = dll;
                    break;
                }
                if (fnPtr != IntPtr.Zero)
                {
                    nPtr = Marshal.StringToHGlobalUni(name);
                    vPtr = Marshal.StringToHGlobalUni(value);
                    var fn = (Osmosis.WidePutenvDelegate)Marshal.GetDelegateForFunctionPointer(fnPtr, typeof(Osmosis.WidePutenvDelegate));
                    c = fn(nPtr, vPtr);
                }
            }
            catch (Exception ex) { Log.Error("engine", "wputenv_s " + name, ex); }
            finally
            {
                if (nPtr != IntPtr.Zero) Marshal.FreeHGlobal(nPtr);
                if (vPtr != IntPtr.Zero) Marshal.FreeHGlobal(vPtr);
                if (mod != IntPtr.Zero) Osmosis.FreeLibrary(mod);
            }
            Log.Write("engine", "env " + name + "=" + value + " kernel32=" + k + " ucrt=" + c + " via=" + via);
        }

        float GetDisplayScale()
        {
            try
            {
                var display = DisplayInformation.GetForCurrentView();
                float scale = (float)(display.LogicalDpi / 96.0);
                if (!(scale > 0.1f) || float.IsNaN(scale) || float.IsInfinity(scale)) scale = 1f;
                return scale;
            }
            catch { return 1f; }
        }

        async Task<string> PrepareDownloadFolder(StorageFolder local)
        {
            try
            {
                StorageFolder sub = await local.CreateFolderAsync("Downloads", CreationCollisionOption.OpenIfExists);
                return sub.Path;
            }
            catch { return local.Path; }
        }

        void SetupNetwork()
        {
            try
            {
                networkOnline = NetworkInformation.GetInternetConnectionProfile() != null;
                NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
            }
            catch { }
        }

        void OnNetworkStatusChanged(object sender)
        {
            try
            {
                bool online = NetworkInformation.GetInternetConnectionProfile() != null;
                Guid adapter = Guid.Empty;
                var profiles = NetworkInformation.GetConnectionProfiles();
                if (profiles != null)
                {
                    foreach (var p in profiles)
                    {
                        try
                        {
                            var n = p.NetworkAdapter;
                            if (n != null) { adapter = n.NetworkAdapterId; break; }
                        }
                        catch { }
                    }
                }
                bool switched = online && lastNetworkAdapter != Guid.Empty && adapter != Guid.Empty && adapter != lastNetworkAdapter;
                lastNetworkAdapter = adapter;
                networkOnline = online;
                uiActions.Enqueue(() =>
                {
                    if (!Osmosis.Initialized) return;
                    try { Osmosis.lw_network_changed(online ? 1 : 0, switched ? 1 : 0); } catch { }
                });
            }
            catch { }
        }

        void SetupMemory()
        {
            try
            {
                MemoryManager.AppMemoryUsageIncreased += (s, a) =>
                {
                    try
                    {
                        var level = MemoryManager.AppMemoryUsageLevel;
                        Log.Write("mem", "increased level=" + level + " uiMB=" + ((double)MemoryManager.AppMemoryUsage / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " limitMB=" + ((double)MemoryManager.AppMemoryUsageLimit / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture));
                        if (level == AppMemoryUsageLevel.High || level == AppMemoryUsageLevel.OverLimit)
                        {
                            uiActions.Enqueue(() =>
                            {
                                if (Osmosis.Initialized)
                                {
                                    try { Osmosis.lw_memory_pressure(1); } catch { }
                                }
                            });
                        }
                    }
                    catch { }
                };
                MemoryManager.AppMemoryUsageDecreased += (s, a) => { };
            }
            catch { }
        }

        void OnSuspendingOnUi()
        {
            BlurInput();
            StopGeolocation();
        }

        void OnResumedOnUi()
        {
            healthSentAt = DateTime.MinValue;
            nextHealthAt = DateTime.UtcNow.AddSeconds(HealthAfterSeconds);
            healthMisses = 0;
            if (main != null && main.View != IntPtr.Zero)
            {
                try { Osmosis.lw_view_set_visible(main.View, 1); } catch { }
            }
            if (geolocationWant > 0 && geolocator == null)
            {
                StartGeolocationAsync(geolocationWant == 2);
            }
            ScheduleResize();
        }

        void ScheduleResize()
        {
            if (main != null) main.ResizeAt = DateTime.UtcNow.AddMilliseconds(120);
            foreach (var p in popups) p.ResizeAt = DateTime.UtcNow.AddMilliseconds(120);
        }

        void TimerTick(object sender, object e)
        {
            if (!pageLoaded && !initialised) return;
            try
            {
                EngineEvent ev;
                while (engineEvents.TryDequeue(out ev))
                {
                    try { DispatchEngineEvent(ev); }
                    catch (Exception ex) { Log.Error("engine", "dispatch event type=" + ev.Type + " id=" + ev.Id, ex); }
                }
                Action action;
                while (uiActions.TryDequeue(out action))
                {
                    try { action(); }
                    catch (Exception ex) { Log.Error("ui", "ui action", ex); }
                }

                try { TickSplash(); }
                catch (Exception ex)
                {
                    Log.Immediate("splash", "TickSplash failed, ending splash: " + ex.GetType().FullName + ": " + ex.Message + "\r\n" + ex.StackTrace);
                    try { EndSplashImmediate(); } catch { }
                }
                try { SyncHiddenInputFromUi(); } catch (Exception ex) { Log.Error("input", "SyncHiddenInputFromUi", ex); }
                try { TickPendingInputHide(); } catch (Exception ex) { Log.Error("input", "TickPendingInputHide", ex); }
                try { TickBanner(); } catch { }
                if (inputScrollUntil != DateTime.MinValue) TickInputScroll();

                DateTime now = DateTime.UtcNow;
                if ((now - lastHeartbeat).TotalMilliseconds >= 1000)
                {
                    lastHeartbeat = now;
                    try
                    {
                        double ws = (double)MemoryManager.AppMemoryUsage / 1048576.0;
                        double limit = (double)MemoryManager.AppMemoryUsageLimit / 1048576.0;
                        double age = engineStartedAt == DateTime.MinValue ? 0 : (now - engineStartedAt).TotalSeconds;
                        Log.Write("hb", "age=" + ((int)age) + "s uiMB=" + ws.ToString("0.0", CultureInfo.InvariantCulture) +
                            " limitMB=" + limit.ToString("0.0", CultureInfo.InvariantCulture) +
                            " level=" + MemoryManager.AppMemoryUsageLevel + " splash=" + splashActive);
                        if (limit > 1 && ws > limit * 0.55)
                        {
                            bool crit = ws > limit * 0.66;
                            double gap = crit ? 1.0 : 2.0;
                            if ((now - lastMemPressure).TotalSeconds >= gap)
                            {
                                lastMemPressure = now;
                                Log.Write("mem", "pressure critical=" + (crit ? 1 : 0) + " uiMB=" + ws.ToString("0.0", CultureInfo.InvariantCulture));
                                try { Osmosis.lw_memory_pressure(crit ? 1 : 0); } catch { }
                            }
                        }
                    }
                    catch { }
                }
                if (engineStartedAt != DateTime.MinValue && nextMemReportAt != DateTime.MinValue && now >= nextMemReportAt &&
                    (now - engineStartedAt).TotalSeconds < 240)
                {
                    nextMemReportAt = now.AddSeconds(8);
                    traceLogged = 0;
                    try { Osmosis.lw_memory_report(); } catch { }
                }
                if ((now - lastNetworkCheck).TotalMilliseconds >= 4000)
                {
                    lastNetworkCheck = now;
                    try { RefreshNetworkIfNeeded(); } catch (Exception ex) { Log.Error("network", "RefreshNetworkIfNeeded", ex); }
                }

                List<ViewHost> all = new List<ViewHost>(hosts.Values);
                foreach (var host in all)
                {
                    if (host.View == IntPtr.Zero) continue;
                    if (host.ResizeAt != DateTime.MinValue && now >= host.ResizeAt)
                    {
                        host.ResizeAt = DateTime.MinValue;
                        ResizeHost(host);
                    }
                    if (host == main && host.View != IntPtr.Zero && host.Finished && !suspended)
                    {
                        if (healthSentAt == DateTime.MinValue)
                        {
                            if (now >= nextHealthAt) SendHealth(host);
                        }
                        else if ((now - healthSentAt).TotalSeconds >= HealthTimeoutSeconds)
                        {
                            // A script that never returns means the page's JavaScript
                            // thread is gone: taps on the page are silently lost.
                            healthMisses++;
                            healthSentAt = DateTime.MinValue;
                            nextHealthAt = now.AddSeconds(4);
                            Log.Immediate("health", "no answer misses=" + healthMisses + " url=" + host.Url);
                            if (healthMisses == 3)
                            {
                                try { Osmosis.lw_memory_pressure(1); } catch { }
                            }
                            else if (healthMisses >= 5)
                            {
                                healthMisses = 0;
                                RecoverHungView(host);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("timer", "TimerTick", ex);
            }
            finally
            {
                Log.Flush();
            }
        }

        void RefreshNetworkIfNeeded()
        {
            try
            {
                bool online = NetworkInformation.GetInternetConnectionProfile() != null;
                if (online != networkOnline)
                {
                    networkOnline = online;
                    if (Osmosis.Initialized)
                    {
                        try { Osmosis.lw_network_changed(online ? 1 : 0, 0); } catch { }
                    }
                }
                var profile = NetworkInformation.GetInternetConnectionProfile();
                if (profile != null)
                {
                    try
                    {
                        var n = profile.NetworkAdapter;
                        if (n != null) lastNetworkAdapter = n.NetworkAdapterId;
                    }
                    catch { }
                }
            }
            catch { }
        }

        // ---- engine events ----

        void OnEngineEvent(IntPtr context, IntPtr view, IntPtr evPtr)
        {
            if (evPtr == IntPtr.Zero) return;
            try
            {
                var raw = (Osmosis.LwEvent)Marshal.PtrToStructure(evPtr, typeof(Osmosis.LwEvent));
                var copy = new EngineEvent
                {
                    Type = raw.Type,
                    Id = raw.Id,
                    Number = raw.Number,
                    View = view,
                    Text = raw.Text == IntPtr.Zero ? "" : (Marshal.PtrToStringUni(raw.Text) ?? ""),
                    Text2 = raw.Text2 == IntPtr.Zero ? "" : (Marshal.PtrToStringUni(raw.Text2) ?? "")
                };
                if (raw.Field != IntPtr.Zero)
                {
                    var f = (Osmosis.LwField)Marshal.PtrToStructure(raw.Field, typeof(Osmosis.LwField));
                    copy.HasField = true;
                    copy.FieldKind = f.Kind;
                    copy.FieldText = f.Text == IntPtr.Zero ? "" : (Marshal.PtrToStringUni(f.Text) ?? "");
                    copy.SelectionStart = f.SelectionStart;
                    copy.SelectionEnd = f.SelectionEnd;
                    copy.FieldX = f.X;
                    copy.FieldY = f.Y;
                    copy.FieldW = f.Width;
                    copy.FieldH = f.Height;
                    copy.EnterAction = f.EnterAction;
                    copy.MaxLength = f.MaxLength;
                    copy.Sequence = f.Sequence;
                }
                engineEvents.Enqueue(copy);
            }
            catch (Exception ex)
            {
                Log.Error("engine", "OnEngineEvent", ex);
            }
        }

        void DispatchEngineEvent(EngineEvent ev)
        {
            ViewHost host;
            if (!hosts.TryGetValue(ev.View, out host))
            {
                // Some events (e.g. downloads) can arrive without a usable view.
                host = null;
            }
            switch (ev.Type)
            {
                case Osmosis.LW_EVENT_URL:
                    if (host != null)
                    {
                        host.Url = ev.Text;
                    }
                    break;
                case Osmosis.LW_EVENT_HISTORY:
                    if (host != null)
                    {
                        host.CanGoBack = (ev.Number & 1) != 0;
                        host.CanGoForward = (ev.Number & 2) != 0;
                    }
                    break;
                case Osmosis.LW_EVENT_LOAD_STATE:
                    HandleLoadState(host, ev);
                    break;
                case Osmosis.LW_EVENT_FIELD_FOCUS:
                    if (host != null)
                    {
                        HandleFieldFocus(host, ev);
                    }
                    break;
                case Osmosis.LW_EVENT_FIELD_UPDATE:
                    if (host != null)
                    {
                        HandleFieldUpdate(host, ev);
                    }
                    break;
                case Osmosis.LW_EVENT_CONSOLE:
                    if (host != null && host == main && host.ConsoleCount < consoleBudget)
                    {
                        host.ConsoleCount++;
                        string msg = SanitizeConsole(ev.Text);
                        Log.Write("con", "lvl=" + ev.Number + " " + msg + " @" + SanitizeConsole(ev.Text2));
                    }
                    else if (dropLogged < 6)
                    {
                        dropLogged++;
                        Log.Write("con", "drop host=" + (host == null ? "null" : (host == main ? "main" : "other")) + " count=" + (host == null ? -1 : host.ConsoleCount));
                    }
                    break;
                case Osmosis.LW_EVENT_SCRIPT_RESULT:
                    if (ev.Id != ScriptHealth)
                    {
                        Log.Write("script", "result id=" + ev.Id + " exc=" + ev.Number + " " + SanitizeConsole(ev.Text));
                    }
                    if (ev.Id == ScriptHealth)
                    {
                        double ms = healthSentAt == DateTime.MinValue ? 0 : (DateTime.UtcNow - healthSentAt).TotalMilliseconds;
                        healthSentAt = DateTime.MinValue;
                        nextHealthAt = DateTime.UtcNow.AddSeconds(HealthAfterSeconds);
                        if (healthMisses > 0 || ms > 2000)
                        {
                            Log.Immediate("health", "answer ms=" + ((int)ms) + " misses=" + healthMisses);
                        }
                        healthMisses = 0;
                        break;
                    }
                    break;
                case Osmosis.LW_EVENT_DIALOG:
                    if (host != null) HandleDialog(host, ev);
                    break;
                case Osmosis.LW_EVENT_FILE_CHOOSER:
                    if (host != null) { var t = HandleFileChooserAsync(host, ev.Id, ev.Text, ev.Number == 1); }
                    break;
                case Osmosis.LW_EVENT_PICKER:
                    if (host != null) HandlePicker(host, ev);
                    break;
                case Osmosis.LW_EVENT_PASSWORD:
                    if (host != null) HandlePassword(host, ev);
                    break;
                case Osmosis.LW_EVENT_PERMISSION:
                    if (host != null) HandlePermission(host, ev);
                    break;
                case Osmosis.LW_EVENT_GEOLOCATION:
                    HandleGeolocationRequest(ev);
                    break;
                case Osmosis.LW_EVENT_NOTIFICATION:
                    if (host != null) HandleNotification(host, ev);
                    break;
                case Osmosis.LW_EVENT_SHARE:
                    HandleShare(ev);
                    break;
                case Osmosis.LW_EVENT_CLIPBOARD:
                    HandleClipboard(ev);
                    break;
                case Osmosis.LW_EVENT_CONTEXT_MENU:
                    if (host != null) HandleContextMenu(host, ev);
                    break;
                case Osmosis.LW_EVENT_FULLSCREEN:
                    HandleFullscreen(host, ev);
                    break;
                case Osmosis.LW_EVENT_DOWNLOAD:
                    HandleDownload(ev);
                    break;
                case Osmosis.LW_EVENT_DOWNLOAD_PROGRESS:
                    break;
                case Osmosis.LW_EVENT_DOWNLOAD_FINISHED:
                    HandleDownloadFinished(ev);
                    break;
                case Osmosis.LW_EVENT_NEW_WINDOW:
                    if (host != null) HandleNewWindow(host, ev);
                    break;
                case Osmosis.LW_EVENT_CLOSE_WINDOW:
                    if (host != null) ClosePopup(host);
                    break;
                case Osmosis.LW_EVENT_FIND_RESULT:
                    break;
                case Osmosis.LW_EVENT_TITLE:
                    break;
                case Osmosis.LW_EVENT_PROGRESS:
                    break;
                case Osmosis.LW_EVENT_TRACE:
                    if (traceLogged < 80 && !string.IsNullOrEmpty(ev.Text))
                    {
                        traceLogged++;
                        Log.Write("trace", SanitizeConsole(ev.Text));
                    }
                    break;
            }
        }

        static bool LooksLikeAuthUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            string u = url.ToLowerInvariant();
            return u.Contains("login.microsoftonline.com") || u.Contains("login.live.com") ||
                u.Contains("/oauth") || u.Contains("/login") || u.Contains("/session");
        }

        void HandleLoadState(ViewHost host, EngineEvent ev)
        {
            if (host == null)
            {
                Log.Write("nav", "load state " + ev.Number + " for unknown view");
                return;
            }
            int state = (int)ev.Number;
            string stateName = state == Osmosis.LW_LOAD_STARTED ? "STARTED" :
                state == Osmosis.LW_LOAD_COMMITTED ? "COMMITTED" :
                state == Osmosis.LW_LOAD_FINISHED ? "FINISHED" :
                state == Osmosis.LW_LOAD_FAILED ? "FAILED" : ("?" + state);
            Log.Write("nav", (host.IsPopup ? "popup" : "main") + " load=" + stateName + " url=" + (host.Url ?? ""));
            if (state == Osmosis.LW_LOAD_STARTED)
            {
                host.Committed = false;
                host.Finished = false;
                host.Failed = false;
                host.ConsoleCount = 0;
                if (host == main)
                {
                    healthSentAt = DateTime.MinValue;
                    nextHealthAt = DateTime.UtcNow.AddSeconds(HealthAfterSeconds);
                    ErrorOverlay.Visibility = Visibility.Collapsed;
                }
            }
            else if (state == Osmosis.LW_LOAD_COMMITTED)
            {
                host.Committed = true;
                host.Failed = false;
                SendCalmScript(host);
                SendMobileScript(host);
                SendShimScript(host);
                SendDiagScript(host);
            }
            else if (state == Osmosis.LW_LOAD_FINISHED)
            {
                host.Committed = true;
                host.Finished = true;
                host.Failed = false;
                SendCalmScript(host);
                SendMobileScript(host);
                SendShimScript(host);
                SendDiagScript(host);
                SendProbeScript(host);
                if (host == main)
                {
                    ErrorOverlay.Visibility = Visibility.Collapsed;
                    if (splashActive && !splashFading) BeginSplashFadeOut(150);
                }
            }
            else if (state == Osmosis.LW_LOAD_FAILED)
            {
                host.Finished = true;
                host.Failed = true;
                if (host == main)
                {
                    EndSplashImmediate();
                    Log.Immediate("nav", "show error overlay url=" + (ev.Text2 ?? "") + " error=" + (ev.Text ?? ""));
                    ShowLoadError("Can't load Teams", "Check your connection and try again.");
                }
            }
        }

        DateTime bannerHideAt = DateTime.MinValue;

        void ShowBanner(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            try
            {
                BannerText.Text = message;
                Banner.Visibility = Visibility.Visible;
                bannerHideAt = DateTime.UtcNow.AddSeconds(6);
            }
            catch { }
        }

        void TickBanner()
        {
            if (bannerHideAt == DateTime.MinValue) return;
            if (DateTime.UtcNow < bannerHideAt) return;
            bannerHideAt = DateTime.MinValue;
            try { Banner.Visibility = Visibility.Collapsed; } catch { }
        }

        void ShowLoadError(string title, string message)
        {
            ErrorTitle.Text = title;
            ErrorMessage.Text = message;
            ErrorOverlay.Visibility = Visibility.Visible;
        }

        void RetryButtonClick(object sender, RoutedEventArgs e)
        {
            ErrorOverlay.Visibility = Visibility.Collapsed;
            ShowSplashInitial();
            if (main != null && main.View != IntPtr.Zero)
            {
                main.Failed = false;
                main.Finished = false;
                main.Committed = false;
                healthSentAt = DateTime.MinValue;
                nextHealthAt = DateTime.UtcNow.AddSeconds(HealthAfterSeconds);
                healthMisses = 0;
                try { Osmosis.lw_view_load_url(main.View, HomeUrl); } catch { }
            }
            else if (!initialising)
            {
                initialising = false;
                var t = StartEngineAsync();
            }
        }

        void SurfaceLoaded(object sender, RoutedEventArgs e)
        {
            if (!initialised && !initialising)
            {
                var t = StartEngineAsync();
            }
        }

        void SurfaceSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (main != null)
            {
                main.ResizeAt = DateTime.UtcNow.AddMilliseconds(80);
            }
        }

        void ResizeHost(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            double w = host.IsPopup ? Math.Max(1.0, Root.ActualWidth) : Math.Max(1.0, Surface.ActualWidth);
            double h = host.IsPopup ? Math.Max(1.0, Root.ActualHeight) : Math.Max(1.0, Surface.ActualHeight);
            try
            {
                Osmosis.lw_view_resize(host.View, Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)));
            }
            catch { }
        }

        void SendCalmScript(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            try { Osmosis.lw_view_run_script(host.View, ScriptCalm, Scripts.Calm); } catch (Exception ex) { Log.Error("script", "send Calm", ex); }
        }

        void SendMobileScript(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            try { Osmosis.lw_view_run_script(host.View, ScriptMobile, Scripts.MobileFit); } catch (Exception ex) { Log.Error("script", "send MobileFit", ex); }
        }

        void SendProbeScript(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            try { Osmosis.lw_view_run_script(host.View, ScriptProbe, Scripts.Probe); } catch (Exception ex) { Log.Error("script", "send Probe", ex); }
        }

        void SendDiagScript(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            try { Osmosis.lw_view_run_script(host.View, ScriptDiag, Scripts.Diag); } catch (Exception ex) { Log.Error("script", "send Diag", ex); }
        }

        void SendShimScript(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            try { Osmosis.lw_view_run_script(host.View, ScriptShim, Scripts.PlatformShim); } catch (Exception ex) { Log.Error("script", "send PlatformShim", ex); }
        }

        void SendHealth(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            healthSentAt = DateTime.UtcNow;
            nextHealthAt = DateTime.MaxValue;
            try { Osmosis.lw_view_run_script(host.View, ScriptHealth, Scripts.Ping); }
            catch { healthSentAt = DateTime.MinValue; nextHealthAt = DateTime.UtcNow.AddSeconds(3); }
        }

        void RecoverHungView(ViewHost host)
        {
            string url = string.IsNullOrEmpty(host.Url) ? HomeUrl : host.Url;
            healthRecoveries++;
            Log.Immediate("health", "reload hung view #" + healthRecoveries + " url=" + url);
            host.Finished = false;
            host.Committed = false;
            host.Failed = false;
            host.ConsoleCount = 0;
            healthSentAt = DateTime.MinValue;
            nextHealthAt = DateTime.UtcNow.AddSeconds(6);
            try { Osmosis.lw_memory_pressure(1); } catch { }
            try { Osmosis.lw_view_load_url(host.View, url); }
            catch (Exception ex) { Log.Error("health", "reload", ex); }
        }

        static string SanitizeConsole(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                sb.Append(c == '\r' || c == '\n' || c == '\t' ? ' ' : (char.IsControl(c) ? ' ' : c));
                if (sb.Length >= 320) break;
            }
            string s = sb.ToString().Trim();
            // Never let a stray page message carry an address or a token into the log.
            return s.Length > 0 && s.IndexOf('@') >= 0 ? s.Replace("@", "(at)") : s;
        }

        void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (ErrorOverlay.Visibility == Visibility.Visible)
            {
                e.Handled = true;
                return;
            }
            if (main != null)
            {
                if (main.Fullscreen)
                {
                    e.Handled = true;
                    try { Osmosis.lw_view_exit_fullscreen(main.View); } catch { }
                    return;
                }
            }
            for (int i = popups.Count - 1; i >= 0; i--)
            {
                ViewHost p = popups[i];
                if (p.Fullscreen)
                {
                    e.Handled = true;
                    try { Osmosis.lw_view_exit_fullscreen(p.View); } catch { }
                    return;
                }
                if (p.CanGoBack)
                {
                    e.Handled = true;
                    try { Osmosis.lw_view_go_back(p.View); } catch { }
                    return;
                }
            }
            if (popups.Count > 0)
            {
                e.Handled = true;
                ClosePopup(popups[popups.Count - 1]);
                return;
            }
            if (main != null && main.CanGoBack)
            {
                e.Handled = true;
                try { Osmosis.lw_view_go_back(main.View); } catch { }
                return;
            }
            e.Handled = false;
        }
    }
}
