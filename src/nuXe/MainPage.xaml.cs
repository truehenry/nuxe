using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Devices.Geolocation;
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
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;

namespace NuXe
{
    public sealed partial class MainPage : Page
    {
        const string HomeUrl = "https://x.com/";
        static string StartUrl { get { return string.IsNullOrEmpty(DebugConfig.StartUrl) ? HomeUrl : DebugConfig.StartUrl; } }
        // X's logged-out iOS page treats a Safari 17+ user agent without Safari-only
        // JS globals as an in-app webview and redirects to the iOS x-safari-https
        // scheme, which this engine cannot open. Reporting a genuine iOS 16.6 Safari
        // keeps X on its normal web page.
        const string MobileUserAgent = "Mozilla/5.0 (iPhone; CPU iPhone OS 16_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/16.6 Mobile/15E148 Safari/604.1";

        const int ScriptTheme = 1;
        const int ScriptViewport = 2;
        const int ScriptScroll = 3;
        const int ScriptDiagBase = 500;
        const int ScriptProbeBase = 1000;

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
            public int ProbeId;
            public bool NeedProbe;
            public DateTime NextProbeAt = DateTime.MinValue;
            public DateTime LastProbeAt = DateTime.MinValue;
            public string LastPath = "";
            public bool SignedOut;
            public bool Ready;
            public bool NativeSplash;
            public DateTime ResizeAt = DateTime.MinValue;
            public DateTime DiagAt = DateTime.MinValue;
            public int DiagCount;
            public string FirstFrameUrl;
            public bool AuthFlow;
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

        // Theme / splash.
        bool currentDark;
        string splashBackground = "#000000";
        bool likelySignedIn;
        bool splashActive;
        bool splashRevealing;
        DateTime splashFinishedAt = DateTime.MinValue;
        DateTime revealStart;
        DateTime splashStart;
        double revealScale = 1.0;
        bool revealFading;
        DateTime fadeStart;
        GeometryGroup maskGeometry;
        PathGeometry maskXGeometry;
        MatrixTransform maskTransform;
        DateTime lastThemeCheck = DateTime.MinValue;

        // Probe / lifecycle.
        int probeCounter = ScriptProbeBase;
        int nextScriptId = 10;
        bool networkOnline = true;
        Guid lastNetworkAdapter = Guid.Empty;
        DateTime lastNetworkCheck = DateTime.MinValue;
        int safariRewriteCount;
        string lastProbeLog = "";
        int traceLogged;
        int consoleLogged;
        DateTime engineStartedAt = DateTime.MinValue;
        DateTime lastHeartbeat = DateTime.MinValue;
        DateTime lastMemReport = DateTime.MinValue;

        const string SettingSignedIn = "likelySignedIn";
        const string SettingBackground = "lastBackground";

        public MainPage()
        {
            InitializeComponent();
            Current = this;
            Loaded += OnPageLoaded;
            Unloaded += OnPageUnloaded;
            HiddenInput.TextChanged += HiddenInputTextChanged;
            HiddenInput.LostFocus += HiddenInputLostFocus;
            HiddenInput.KeyDown += HiddenInputKeyDown;
            LoadSettings();
            BuildSplashGeometry();
            SplashOverlay.ManipulationMode = ManipulationModes.None;
            ErrorOverlay.ManipulationMode = ManipulationModes.All;
            try
            {
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            catch { }
            Log.Write("ui", "MainPage constructed signedInHint=" + likelySignedIn + " bg=" + splashBackground + " dark=" + currentDark);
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
                        page.ShowLoadError("nuXe hit an error", string.IsNullOrEmpty(message) ? "An unexpected error occurred." : message);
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

        void LoadSettings()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                object signedIn;
                if (values.TryGetValue(SettingSignedIn, out signedIn) && signedIn is bool)
                {
                    likelySignedIn = (bool)signedIn;
                }
                object bg;
                if (values.TryGetValue(SettingBackground, out bg) && bg is string)
                {
                    string s = (string)bg;
                    if (IsHexColor(s)) splashBackground = s;
                }
            }
            catch { }
            currentDark = DetectDarkTheme();
            if (!IsDarkColor(splashBackground) && currentDark) splashBackground = "#000000";
            else if (!currentDark && IsDarkColor(splashBackground)) splashBackground = "#ffffff";
        }

        void SaveSetting(string key, object value)
        {
            try { ApplicationData.Current.LocalSettings.Values[key] = value; } catch { }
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

        static bool IsDarkColor(string s)
        {
            Color c = ParseColor(s, Colors.Black);
            int lum = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
            return lum < 128;
        }

        static bool DetectDarkTheme()
        {
            bool dark = false;
            bool known = false;
            try
            {
                var settings = new UISettings();
                Color bg = settings.GetColorValue(UIColorType.Background);
                int lum = (bg.R * 299 + bg.G * 587 + bg.B * 114) / 1000;
                dark = lum < 128;
                known = true;
            }
            catch { }
            if (!known)
            {
                try { dark = Application.Current.RequestedTheme == ApplicationTheme.Dark; } catch { dark = false; }
            }
            return dark;
        }

        static Point[] XLogoPoints = new[]
        {
            new Point(18.901, 1.153), new Point(22.581, 1.153), new Point(14.541, 10.343), new Point(24, 22.846),
            new Point(16.594, 22.846), new Point(10.794, 15.262), new Point(4.156, 22.846), new Point(0.475, 22.846),
            new Point(9.075, 13.016), new Point(0, 1.154), new Point(7.594, 1.154), new Point(12.837, 8.086)
        };

        static Point[] XLogoHole = new[]
        {
            new Point(17.61, 20.644), new Point(19.649, 20.644), new Point(6.486, 3.24), new Point(4.298, 3.24)
        };

        static PathGeometry BuildXGeometry()
        {
            var geo = new PathGeometry { FillRule = FillRule.EvenOdd };
            var fig1 = new PathFigure { StartPoint = XLogoPoints[0], IsClosed = true, IsFilled = true };
            var poly1 = new PolyLineSegment();
            for (int i = 1; i < XLogoPoints.Length; i++) poly1.Points.Add(XLogoPoints[i]);
            fig1.Segments.Add(poly1);
            geo.Figures.Add(fig1);

            var fig2 = new PathFigure { StartPoint = XLogoHole[0], IsClosed = true, IsFilled = true };
            var poly2 = new PolyLineSegment();
            for (int i = 1; i < XLogoHole.Length; i++) poly2.Points.Add(XLogoHole[i]);
            fig2.Segments.Add(poly2);
            geo.Figures.Add(fig2);
            return geo;
        }

        void BuildSplashGeometry()
        {
            SplashLogo.Data = BuildXGeometry();
            SplashLogo.Stretch = Stretch.Uniform;
            SplashMask.Stretch = Stretch.None;
            SplashMask.Visibility = Visibility.Collapsed;
        }

        Color SplashColor()
        {
            return ParseColor(splashBackground, currentDark ? Colors.Black : Colors.White);
        }

        void ApplySplashTheme()
        {
            Color bg = SplashColor();
            SplashSolid.Fill = new SolidColorBrush(bg);
            SplashMask.Fill = new SolidColorBrush(bg);
            bool darkBg = (bg.R * 299 + bg.G * 587 + bg.B * 114) / 1000 < 128;
            SplashLogo.Fill = new SolidColorBrush(darkBg ? Colors.White : Colors.Black);
            Root.Background = new SolidColorBrush(bg);
            SplashOverlay.Background = new SolidColorBrush(bg);
        }

        void ShowSplashInitial()
        {
            Color bg = SplashColor();
            splashBackground = string.Format("#{0:X2}{1:X2}{2:X2}", bg.R, bg.G, bg.B).ToLowerInvariant();
            ApplySplashTheme();
            splashActive = true;
            splashRevealing = false;
            revealFading = false;
            splashFinishedAt = DateTime.MinValue;
            revealScale = 1.0;
            SplashOverlay.Opacity = 1;
            SplashOverlay.Visibility = Visibility.Visible;
            SplashSolid.Visibility = Visibility.Visible;
            SplashLogo.Visibility = likelySignedIn ? Visibility.Visible : Visibility.Collapsed;
            SplashMask.Visibility = Visibility.Collapsed;
            splashStart = DateTime.UtcNow;
        }

        void EndSplashImmediate()
        {
            if (splashActive) Log.Write("splash", "end immediate");
            splashActive = false;
            splashRevealing = false;
            revealFading = false;
            SplashOverlay.Opacity = 1;
            SplashOverlay.Visibility = Visibility.Collapsed;
            SplashMask.Visibility = Visibility.Collapsed;
            SplashSolid.Visibility = Visibility.Collapsed;
            SplashLogo.Visibility = Visibility.Collapsed;
        }

        void BeginSplashFadeOut(double milliseconds)
        {
            if (!splashActive) return;
            Log.Write("splash", "fade out ms=" + milliseconds);
            splashRevealing = false;
            revealFading = true;
            fadeStart = DateTime.UtcNow;
            SplashMask.Visibility = Visibility.Collapsed;
            SplashSolid.Visibility = Visibility.Collapsed;
            SplashLogo.Visibility = Visibility.Collapsed;
            SplashOverlay.Opacity = 1;
            SplashOverlay.Visibility = Visibility.Visible;
        }

        void BeginRevealMask()
        {
            if (!splashActive || splashRevealing) return;
            Log.Write("splash", "reveal mask start");
            splashRevealing = true;
            revealFading = false;
            revealStart = DateTime.UtcNow;
            revealScale = 1.0;
            SplashSolid.Visibility = Visibility.Collapsed;
            SplashLogo.Visibility = Visibility.Collapsed;
            SplashMask.Visibility = Visibility.Visible;
            SplashOverlay.Opacity = 1;
            UpdateMaskGeometry(1.0);
        }

        void UpdateMaskGeometry(double zoom)
        {
            double w = Math.Max(1.0, Root.ActualWidth);
            double h = Math.Max(1.0, Root.ActualHeight);
            if (maskGeometry == null)
            {
                maskGeometry = new GeometryGroup { FillRule = FillRule.EvenOdd };
                maskXGeometry = BuildXGeometry();
                maskTransform = new MatrixTransform();
                maskXGeometry.Transform = maskTransform;
                maskGeometry.Children.Add(new RectangleGeometry { Rect = new Rect(0, 0, w, h) });
                maskGeometry.Children.Add(maskXGeometry);
                SplashMask.Data = maskGeometry;
            }
            var rect = maskGeometry.Children[0] as RectangleGeometry;
            if (rect != null) rect.Rect = new Rect(0, 0, w, h);
            double baseSize = 96.0 * zoom;
            double scale = baseSize / 24.0;
            double tx = (w - 24.0 * scale) / 2.0;
            double ty = (h - 24.0 * scale) / 2.0;
            maskTransform.Matrix = new Matrix { M11 = scale, M22 = scale, OffsetX = tx, OffsetY = ty };
        }

        void TickSplash()
        {
            if (!splashActive) return;
            if (revealFading)
            {
                double t = (DateTime.UtcNow - fadeStart).TotalMilliseconds / 180.0;
                if (t >= 1.0)
                {
                    EndSplashImmediate();
                }
                else
                {
                    double eased = 1.0 - Math.Pow(1.0 - t, 2.0);
                    SplashOverlay.Opacity = 1.0 - eased;
                }
                return;
            }
            if (splashRevealing)
            {
                double t = (DateTime.UtcNow - revealStart).TotalMilliseconds / 420.0;
                if (t >= 1.0)
                {
                    UpdateMaskGeometry(26.0);
                    BeginSplashFadeOut(180);
                    return;
                }
                double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
                revealScale = 1.0 + (26.0 - 1.0) * eased;
                UpdateMaskGeometry(revealScale);
                return;
            }
            // Fallback: never leave the splash covering a live page forever.
            if (!likelySignedIn && !splashRevealing && splashFinishedAt != DateTime.MinValue &&
                (DateTime.UtcNow - splashFinishedAt).TotalMilliseconds > 1200)
            {
                BeginSplashFadeOut(150);
                splashFinishedAt = DateTime.MinValue;
                return;
            }
            if (likelySignedIn && splashStart != DateTime.MinValue && (DateTime.UtcNow - splashStart).TotalSeconds > 12)
            {
                BeginRevealMask();
            }
        }

        async void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            pageLoaded = true;
            Log.Write("ui", "PageLoaded root=" + Root.ActualWidth + "x" + Root.ActualHeight + " surface=" + Surface.ActualWidth + "x" + Surface.ActualHeight);
            try
            {
                await DebugConfig.LoadAsync();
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
            try
            {
                var ui = new UISettings();
                ui.ColorValuesChanged += (s, a) =>
                {
                    try { uiActions.Enqueue(() => CheckSystemTheme()); } catch { }
                };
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
                await DebugConfig.LoadAsync();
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
                    string downloadPath = await PrepareDownloadFolder(local);
                    try
                    {
                        string bytecodeDir = System.IO.Path.Combine(cache.Path, "WebKitCache", "JSBytecode");
                        if (Directory.Exists(bytecodeDir))
                        {
                            Directory.Delete(bytecodeDir, true);
                            Log.Write("engine", "removed old JS bytecode cache");
                        }
                    }
                    catch (Exception ex) { Log.Write("engine", "JS bytecode cache cleanup failed: " + ex.Message); }

                    engineCallback = OnEngineEvent;
                    var config = new Osmosis.Config
                    {
                        Resources = runtime.InstalledLocation.Path,
                        Data = local.Path,
                        Cache = cache.Path,
                        MemoryLimit = MemoryManager.AppMemoryUsageLimit,
                        UserAgent = MobileUserAgent,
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
                    try { Osmosis.lw_trace_enable(DebugConfig.EnableTrace ? 1 : 0); Log.Write("engine", "trace " + (DebugConfig.EnableTrace ? "enabled" : "disabled")); }
                    catch (Exception ex) { Log.Error("engine", "trace enable", ex); }
                    try { Osmosis.lw_command("bytecode"); Log.Write("engine", "bytecode cache disabled"); }
                    catch (Exception ex) { Log.Error("engine", "bytecode command", ex); }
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
                Osmosis.lw_view_set_user_agent(view, MobileUserAgent);
                Osmosis.lw_view_set_visible(view, 1);
                Osmosis.lw_view_load_url(view, StartUrl);
                Log.Immediate("engine", "load_url " + StartUrl + " ua=" + MobileUserAgent);
                initialising = false;
            }
            catch (Exception ex)
            {
                initialising = false;
                Log.Immediate("engine", "start failed: " + ex.GetType().FullName + ": " + ex.Message + "\r\n" + ex.StackTrace);
                ShowLoadError("nuXe could not start.", ex.Message);
            }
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
                    if (online && main != null && main.Failed)
                    {
                        // Surface recovery without stealing the page.
                    }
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
                        if (level == AppMemoryUsageLevel.High || level == AppMemoryUsageLevel.OverLimit)
                        {
                            bool critical = level == AppMemoryUsageLevel.OverLimit || MemoryManager.AppMemoryUsage > (MemoryManager.AppMemoryUsageLimit * 90) / 100;
                            uiActions.Enqueue(() =>
                            {
                                if (Osmosis.Initialized)
                                {
                                    try { Osmosis.lw_memory_pressure(critical ? 1 : 0); } catch { }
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
            try { SplashOverlay.Opacity = 1; } catch { }
        }

        void OnResumedOnUi()
        {
            CheckSystemTheme();
            if (main != null && main.View != IntPtr.Zero)
            {
                try { Osmosis.lw_view_set_visible(main.View, popups.Count == 0 ? 1 : 0); } catch { }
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
                        if (age < 45 || ((int)age % 10) == 0)
                        {
                            Log.Write("hb", "age=" + ((int)age) + "s uiMB=" + ws.ToString("0.0", CultureInfo.InvariantCulture) +
                                " limitMB=" + limit.ToString("0.0", CultureInfo.InvariantCulture) +
                                " level=" + MemoryManager.AppMemoryUsageLevel + " splash=" + splashActive);
                        }
                    }
                    catch { }
                }
                if (engineStartedAt != DateTime.MinValue && (now - lastMemReport).TotalMilliseconds >= 2500 &&
                    (now - engineStartedAt).TotalSeconds < 60)
                {
                    lastMemReport = now;
                    try { Osmosis.lw_memory_report(); } catch { }
                }
                if ((now - lastThemeCheck).TotalMilliseconds >= 1500)
                {
                    lastThemeCheck = now;
                    try { CheckSystemTheme(); } catch (Exception ex) { Log.Error("theme", "CheckSystemTheme", ex); }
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
                    if (!host.IsPopup && host.NeedProbe && now >= host.NextProbeAt)
                    {
                        host.NextProbeAt = now.AddMilliseconds(450);
                        if (DebugConfig.EnableProbe) SendProbe(host);
                    }
                    if (!host.IsPopup && DebugConfig.EnableDiag && host.DiagAt != DateTime.MinValue && now >= host.DiagAt && host.DiagCount < 4)
                    {
                        host.DiagCount++;
                        host.DiagAt = now.AddSeconds(host.DiagCount == 1 ? 4 : 8);
                        try { Osmosis.lw_view_run_script(host.View, ScriptDiagBase + host.DiagCount, Scripts.Diag); } catch { }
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

        void CheckSystemTheme()
        {
            bool dark = DetectDarkTheme();
            if (dark == currentDark) return;
            currentDark = dark;
            string themedBg = dark ? "#000000" : "#ffffff";
            bool splashWasNeutral = !IsHexColor(splashBackground);
            if (splashWasNeutral || splashBackground == "#000000" || splashBackground == "#ffffff")
            {
                splashBackground = themedBg;
            }
            if (splashActive && !splashRevealing && !revealFading)
            {
                ApplySplashTheme();
            }
            else
            {
                Root.Background = new SolidColorBrush(ParseColor(splashBackground, dark ? Colors.Black : Colors.White));
            }
            foreach (var host in hosts.Values)
            {
                if (host.View != IntPtr.Zero)
                {
                    SendThemeScript(host);
                }
            }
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
                        if (host.IsPopup && LooksLikeAuthUrl(ev.Text)) host.AuthFlow = true;
                        Log.Write("nav", (host.IsPopup ? "popup" : "main") + " url=" + ev.Text);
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
                case Osmosis.LW_EVENT_SCRIPT_RESULT:
                    if (host != null && ev.Id >= ScriptProbeBase)
                    {
                        HandleProbeResult(host, ev);
                    }
                    else if (host != null && ev.Id >= ScriptDiagBase && ev.Id < ScriptDiagBase + 100)
                    {
                        Log.Write("diag", "id=" + ev.Id + " status=" + ev.Number + " " + Log.Trim(ev.Text, 1200));
                    }
                    else if (host != null && ev.Id >= 20 && ev.Id < 40)
                    {
                        Log.Write("cfg", "script id=" + ev.Id + " status=" + ev.Number + " " + Log.Trim(ev.Text, 300));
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
                case Osmosis.LW_EVENT_CONSOLE:
                    if (Interlocked.Increment(ref consoleLogged) <= 300)
                    {
                        Log.Write("console", "level=" + ev.Number + " " + Log.Trim(ev.Text, 600) +
                            (string.IsNullOrEmpty(ev.Text2) ? "" : " @" + Log.Trim(ev.Text2, 200)));
                    }
                    break;
                case Osmosis.LW_EVENT_TRACE:
                {
                    string trace = ev.Text ?? "";
                    bool inputTrace = trace.StartsWith("tap:") || trace.StartsWith("campo:") || trace.StartsWith("testo:") ||
                        trace.StartsWith("touch:") || trace.StartsWith("lw pan:") || trace.StartsWith("evidenziazione:");
                    if (inputTrace || Interlocked.Increment(ref traceLogged) <= 1500)
                    {
                        Log.Write("trace", Log.Trim(trace, 400));
                    }
                    break;
                }
                case Osmosis.LW_EVENT_FIND_RESULT:
                    break;
                case Osmosis.LW_EVENT_TITLE:
                    if (host != null) Log.Write("nav", (host.IsPopup ? "popup" : "main") + " title=" + Log.Trim(ev.Text, 200));
                    break;
                case Osmosis.LW_EVENT_PROGRESS:
                    break;
            }
        }

        static bool LooksLikeAuthUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            string u = url.ToLowerInvariant();
            return u.Contains("/i/flow/") || u.Contains("/login") || u.Contains("/oauth") || u.Contains("/session");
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
            Log.Write("nav", (host.IsPopup ? "popup" : "main") + " load=" + stateName +
                " url=" + host.Url +
                (state == Osmosis.LW_LOAD_FAILED ? " error=[" + Log.Trim(ev.Text, 300) + "] failedUrl=[" + Log.Trim(ev.Text2, 300) + "]" : ""));
            if (state == Osmosis.LW_LOAD_STARTED)
            {
                host.Committed = false;
                host.Finished = false;
                host.Failed = false;
                host.ProbeId = 0;
                host.NeedProbe = false;
                host.DiagAt = DateTime.MinValue;
                host.DiagCount = 0;
                if (host == main)
                {
                    ErrorOverlay.Visibility = Visibility.Collapsed;
                }
            }
            else if (state == Osmosis.LW_LOAD_COMMITTED)
            {
                host.Committed = true;
                host.Failed = false;
                SendThemeScript(host);
                SendViewportScript(host);
                SendDebugScripts(host);
                if (host == main)
                {
                    host.NeedProbe = true;
                    host.NextProbeAt = DateTime.UtcNow;
                    if (!likelySignedIn && splashActive && !splashRevealing && !revealFading)
                    {
                        // Signed-out start: no logo animation; wait for the first frame.
                    }
                }
            }
            else if (state == Osmosis.LW_LOAD_FINISHED)
            {
                host.Committed = true;
                host.Finished = true;
                host.Failed = false;
                SendThemeScript(host);
                SendViewportScript(host);
                SendDebugScripts(host);
                if (host == main)
                {
                    if (ErrorOverlay.Visibility == Visibility.Visible) ErrorOverlay.Visibility = Visibility.Collapsed;
                    host.NeedProbe = true;
                    host.NextProbeAt = DateTime.UtcNow;
                    if (DebugConfig.EnableDiag) host.DiagAt = DateTime.UtcNow.AddSeconds(2 + DebugConfig.DiagDelaySec);
                    host.DiagCount = 0;
                    if (splashActive && !splashRevealing && !revealFading && !likelySignedIn)
                    {
                        splashFinishedAt = DateTime.UtcNow;
                    }
                }
            }
            else if (state == Osmosis.LW_LOAD_FAILED)
            {
                string failedUrl = ev.Text2 ?? "";
                if (failedUrl.StartsWith("x-safari-", StringComparison.OrdinalIgnoreCase) && safariRewriteCount < 4)
                {
                    string rewritten = failedUrl.Substring("x-safari-".Length);
                    Uri uri;
                    if (Uri.TryCreate(rewritten, UriKind.Absolute, out uri) &&
                        (uri.Scheme == "http" || uri.Scheme == "https"))
                    {
                        safariRewriteCount++;
                        Log.Immediate("nav", "rewriting unsupported x-safari url to " + Log.Trim(rewritten, 300));
                        host.Failed = false;
                        host.Finished = false;
                        host.NeedProbe = true;
                        host.NextProbeAt = DateTime.UtcNow;
                        Osmosis.lw_view_load_url(host.View, rewritten);
                        return;
                    }
                }
                host.Finished = true;
                host.Failed = true;
                host.NeedProbe = false;
                if (host == main)
                {
                    EndSplashImmediate();
                    ShowLoadError("Can't load X", string.IsNullOrEmpty(ev.Text) ? "Check your connection and try again." : "Check your connection and try again.");
                    Log.Immediate("nav", "show error overlay: " + Log.Trim(ev.Text, 300) + " url=" + Log.Trim(ev.Text2, 300));
                }
                else if (host.IsPopup)
                {
                    ClosePopup(host);
                    ShowTransientMessage("Couldn't open the sign-in window.");
                }
            }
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
                main.NeedProbe = true;
                main.NextProbeAt = DateTime.UtcNow;
                Osmosis.lw_view_load_url(main.View, StartUrl);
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
            UpdateMaskGeometry(revealScale);
        }

        void ResizeHost(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            double w = host.IsPopup ? Math.Max(1.0, Root.ActualWidth) : Math.Max(1.0, Surface.ActualWidth);
            double h = host.IsPopup ? Math.Max(1.0, Root.ActualHeight) : Math.Max(1.0, Surface.ActualHeight);
            try
            {
                Osmosis.lw_view_resize(host.View, Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)));
                SendViewportScript(host);
            }
            catch { }
        }

        void SendThemeScript(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            if (!DebugConfig.EnableTheme) return;
            try { Osmosis.lw_view_run_script(host.View, ScriptTheme, Scripts.ThemeScript(currentDark)); } catch { }
        }

        void SendViewportScript(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            if (!DebugConfig.EnableViewport) return;
            double w = host.IsPopup ? Math.Max(1.0, Root.ActualWidth) : Math.Max(1.0, Surface.ActualWidth);
            try { Osmosis.lw_view_run_script(host.View, ScriptViewport, Scripts.BuildViewportScript(w)); } catch { }
        }

        void SendDebugScripts(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            try
            {
                if (!string.IsNullOrEmpty(DebugConfig.FontMode) && DebugConfig.FontMode != "default")
                {
                    Osmosis.lw_view_run_script(host.View, 20, Scripts.FontScript(DebugConfig.FontMode));
                    Log.Write("cfg", "sent fontMode=" + DebugConfig.FontMode);
                }
                if (DebugConfig.BlockGsi)
                {
                    Osmosis.lw_view_run_script(host.View, 21, Scripts.GsiScript);
                    Log.Write("cfg", "sent blockGsi");
                }
                if (!string.IsNullOrEmpty(DebugConfig.ExtraCss))
                {
                    Osmosis.lw_view_run_script(host.View, 22, Scripts.ExtraCssScript(DebugConfig.ExtraCss));
                    Log.Write("cfg", "sent extraCss len=" + DebugConfig.ExtraCss.Length);
                }
                if (!string.IsNullOrEmpty(DebugConfig.ExtraJs))
                {
                    Osmosis.lw_view_run_script(host.View, 23, DebugConfig.ExtraJs);
                    Log.Write("cfg", "sent extraJs len=" + DebugConfig.ExtraJs.Length);
                }
            }
            catch (Exception ex) { Log.Error("cfg", "SendDebugScripts", ex); }
        }

        void SendProbe(ViewHost host)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            int id = ++probeCounter;
            host.ProbeId = id;
            host.LastProbeAt = DateTime.UtcNow;
            try
            {
                Osmosis.lw_view_run_script(host.View, id, Scripts.Probe);
            }
            catch { }
        }

        void HandleProbeResult(ViewHost host, EngineEvent ev)
        {
            if (ev.Number != 0)
            {
                Log.Write("probe", "script error: " + Log.Trim(ev.Text, 500));
                return;
            }
            try
            {
                var obj = Windows.Data.Json.JsonObject.Parse(ev.Text);
                bool nativeSplash = GetBool(obj, "nativeSplash");
                bool ready = GetBool(obj, "ready");
                bool signedOut = GetBool(obj, "signedOut");
                bool dark = GetBool(obj, "dark");
                string bg = GetString(obj, "background");
                string path = GetString(obj, "path");
                string prevPath = host.LastPath;
                host.LastPath = path;
                if (!string.IsNullOrEmpty(path) && path != prevPath)
                {
                    Log.Write("cfg", "path changed " + (prevPath ?? "") + " -> " + path + " -> resend debug scripts");
                    SendDebugScripts(host);
                }
                host.Ready = ready;
                host.NativeSplash = nativeSplash;
                host.SignedOut = signedOut;

                string summary = path + " ready=" + ready + " signedOut=" + signedOut + " nativeSplash=" + nativeSplash +
                    " dark=" + dark + " bg=" + bg + " rs=" + GetString(obj, "readyState") +
                    " href=" + GetString(obj, "href");
                if (summary != lastProbeLog)
                {
                    lastProbeLog = summary;
                    Log.Write("probe", summary + " finished=" + host.Finished + " splash=" + splashActive +
                        " revealing=" + splashRevealing + " fading=" + revealFading + " likelySignedIn=" + likelySignedIn);
                }

                if (IsHexColor(bg) && host == main && !IsNearNeutral(bg))
                {
                    // Track X's own background for the next cold start.
                    string normalized = bg.ToLowerInvariant();
                    if (normalized != splashBackground)
                    {
                        splashBackground = normalized;
                        SaveSetting(SettingBackground, splashBackground);
                    }
                }

                if (host != main) return;

                if (signedOut && IsLoginPath(path))
                {
                    SetSignedIn(false);
                    if (splashActive && !splashRevealing && !revealFading)
                    {
                        BeginSplashFadeOut(150);
                    }
                    host.NeedProbe = false;
                    return;
                }
                if (signedOut && !ready)
                {
                    // Landing page with login buttons; show normal X login UI.
                    bool authLike = path == "/" || path == "" || IsLoginPath(path);
                    if (authLike)
                    {
                        SetSignedIn(false);
                        if (splashActive && !splashRevealing && !revealFading)
                        {
                            BeginSplashFadeOut(150);
                        }
                        host.NeedProbe = false;
                        return;
                    }
                }

                if (nativeSplash && splashActive && !splashRevealing && !revealFading)
                {
                    // X is showing its own startup logo animation: just uncover it.
                    SetSignedIn(true);
                    BeginSplashFadeOut(160);
                    host.NeedProbe = false;
                    return;
                }

                if (ready)
                {
                    SetSignedIn(true);
                    if (splashActive && !splashRevealing && !revealFading)
                    {
                        if (likelySignedIn)
                        {
                            BeginRevealMask();
                        }
                        else
                        {
                            BeginSplashFadeOut(160);
                        }
                    }
                    host.NeedProbe = false;
                    return;
                }

                // Not ready yet. If this is a signed-out page and splash is only the solid cover, uncover after finish.
                if (!likelySignedIn && host.Finished && splashActive && !splashRevealing && !revealFading)
                {
                    BeginSplashFadeOut(150);
                    host.NeedProbe = false;
                    return;
                }
                if (likelySignedIn && host.Finished && splashActive && !splashRevealing && !revealFading)
                {
                    DateTime since = host.LastProbeAt;
                    // Keep probing for a few seconds, then let the page show rather than hiding behind the splash.
                    if ((DateTime.UtcNow - splashStart).TotalSeconds > 10)
                    {
                        Log.Write("probe", "reveal after 10s timeout");
                        BeginRevealMask();
                        host.NeedProbe = false;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("probe", "HandleProbeResult", ex);
                Log.Write("probe", "raw=[" + Log.Trim(ev.Text, 500) + "]");
            }
        }

        static bool GetBool(Windows.Data.Json.JsonObject o, string key)
        {
            try
            {
                if (o.ContainsKey(key) && o[key].ValueType == Windows.Data.Json.JsonValueType.Boolean)
                {
                    return o[key].GetBoolean();
                }
            }
            catch { }
            return false;
        }

        static string GetString(Windows.Data.Json.JsonObject o, string key)
        {
            try
            {
                if (o.ContainsKey(key) && o[key].ValueType == Windows.Data.Json.JsonValueType.String)
                {
                    return o[key].GetString();
                }
            }
            catch { }
            return "";
        }

        static bool IsLoginPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.ToLowerInvariant();
            return p.StartsWith("/i/flow/login") || p.StartsWith("/login") || p.StartsWith("/account/access") || p.StartsWith("/i/flow/signup");
        }

        static bool IsNearNeutral(string color)
        {
            Color c = ParseColor(color, Colors.Black);
            int max = Math.Max(c.R, Math.Max(c.G, c.B));
            int min = Math.Min(c.R, Math.Min(c.G, c.B));
            return max - min < 24 && (max > 235 || max < 20);
        }

        void SetSignedIn(bool value)
        {
            if (likelySignedIn == value) return;
            likelySignedIn = value;
            SaveSetting(SettingSignedIn, value);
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
