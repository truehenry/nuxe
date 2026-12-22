using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using NuXe.Core;
using NuXe.Services;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using WinRT.Interop;

namespace NuXe;

public sealed partial class MainWindow : Window
{
    private const string HomeUrl = "https://x.com/home";
    private const string LandingUrl = "https://x.com/";
    private const string WebView2DownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    private readonly string _dataDirectory;
    private readonly string _logPath;
    private readonly DispatcherTimer _startupTimeout;
    private readonly Dictionary<string, CoreWebView2Notification> _pendingNotifications = new();
    private readonly IntPtr _windowHandle;

    private CoreWebView2Environment? _environment;
    private KeyboardHook? _keyboardHook;
    private StartupFlow? _startupFlow;
    private Storyboard? _splashStoryboard;
    private RgbColor _currentBackground;
    private bool _signedIn;
    private bool _initialized;
    private bool _siteThemeKnown;
    private bool _splashRevealStarted;
    private bool _isFullscreen;
    private bool _notificationsRegistered;

    public MainWindow()
    {
        InitializeComponent();

        _dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "nuXe");
        _logPath = Path.Combine(_dataDirectory, "logs", "nuXe.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
        }
        catch
        {
            // Logging is best-effort only.
        }

        _windowHandle = WindowNative.GetWindowHandle(this);

        _startupTimeout = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(25)
        };
        _startupTimeout.Tick += OnStartupTimeout;

        ConfigureWindow();
        ApplyBackground(ThemePalette.DefaultBackground(IsSystemDark()));

        RootGrid.Loaded += OnRootLoaded;
        RootGrid.ActualThemeChanged += OnActualThemeChanged;
        Closed += OnWindowClosed;
    }

    public void BringToFront()
    {
        try
        {
            if (!AppWindow.IsVisible)
            {
                AppWindow.Show();
            }

            if (AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            Activate();
            SetForegroundWindow(_windowHandle);
        }
        catch (Exception ex)
        {
            Log("BringToFront failed: " + ex.Message);
        }
    }

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);
        AppWindow.Title = "𝕏";

        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "nuXe.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }
        }
        catch (Exception ex)
        {
            Log("Could not set window icon: " + ex.Message);
        }

        var titleBar = AppWindow.TitleBar;
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        }

        PositionWindowInitially();
        AppWindow.Changed += OnAppWindowChanged;
    }

    private void PositionWindowInitially()
    {
        try
        {
            var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            var workArea = display.WorkArea;
            var width = Math.Min(1320, Math.Max(900, (int)(workArea.Width * 0.78)));
            var height = Math.Min(860, Math.Max(620, (int)(workArea.Height * 0.82)));
            width = Math.Min(width, workArea.Width);
            height = Math.Min(height, workArea.Height);
            var x = workArea.X + (workArea.Width - width) / 2;
            var y = workArea.Y + (workArea.Height - height) / 2;
            AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        }
        catch (Exception ex)
        {
            Log("Initial window placement failed: " + ex.Message);
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPresenterChange || args.DidSizeChange || args.DidPositionChange)
        {
            UpdateTitleBarLayout();
        }
    }

    private void UpdateTitleBarLayout()
    {
        try
        {
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var rightInset = AppWindow.TitleBar.RightInset;
                TitleBarDragRegion.Margin = new Thickness(0, 0, Math.Max(0, rightInset), 0);
            }
        }
        catch
        {
            // Non-fatal: the default drag region still works.
        }
    }

    private async void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        UpdateTitleBarLayout();
        await InitializeWebViewAsync();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            _keyboardHook = new KeyboardHook(
                _windowHandle,
                OnShortcut,
                shortcut => shortcut != AppShortcut.Escape || _isFullscreen);

            var userDataFolder = Path.Combine(_dataDirectory, "WebView2");
            Directory.CreateDirectory(userDataFolder);
            _environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, userDataFolder, null);
            await XWebView.EnsureCoreWebView2Async(_environment);

            var core = XWebView.CoreWebView2;
            await ConfigureCoreAsync(core);

            var cookies = await core.CookieManager.GetCookiesAsync("https://x.com");
            _signedIn = HasValidAuthCookie(cookies);
            var nightMode = cookies.FirstOrDefault(c => c.Name.Equals("night_mode", StringComparison.OrdinalIgnoreCase))?.Value;
            var systemDark = IsSystemDark();
            var initialDark = _signedIn && nightMode is "1" or "2"
                ? true
                : _signedIn && nightMode == "0"
                    ? false
                    : systemDark;

            ApplyBackground(ThemePalette.DefaultBackground(initialDark));

            _startupFlow = new StartupFlow(_signedIn);
            RegisterNotifications();

            if (_signedIn)
            {
                PrepareSplash();
                _startupTimeout.Start();
                Log("Signed-in session detected; starting launch flow.");
            }
            else
            {
                SplashOverlay.Visibility = Visibility.Collapsed;
                _startupTimeout.Stop();
                Log("Signed-out session; loading X normally.");
            }

            core.Navigate(_signedIn ? HomeUrl : LandingUrl);
        }
        catch (Exception ex)
        {
            ShowStartupError(ex);
        }
    }

    private async Task ConfigureCoreAsync(CoreWebView2 core)
    {
        var settings = core.Settings;
        settings.AreDefaultContextMenusEnabled = true;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = true;
        settings.IsBuiltInErrorPageEnabled = true;
        settings.AreDevToolsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = true;
        settings.IsGeneralAutofillEnabled = true;

        try
        {
            core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Auto;
        }
        catch (Exception ex)
        {
            Log("Could not set preferred color scheme: " + ex.Message);
        }

        core.NavigationStarting += OnNavigationStarting;
        core.NavigationCompleted += OnNavigationCompleted;
        core.NewWindowRequested += OnNewWindowRequested;
        core.DownloadStarting += OnDownloadStarting;
        core.PermissionRequested += OnPermissionRequested;
        core.WebMessageReceived += OnWebMessageReceived;
        core.NotificationReceived += OnNotificationReceived;
        core.ContainsFullScreenElementChanged += OnContainsFullScreenElementChanged;
        core.ProcessFailed += OnProcessFailed;

        await core.AddScriptToExecuteOnDocumentCreatedAsync(ProbeScript.Source);
        Log("WebView2 runtime " + core.Environment.BrowserVersionString);
    }

    private static bool HasValidAuthCookie(IReadOnlyList<CoreWebView2Cookie> cookies)
    {
        var auth = cookies.FirstOrDefault(c =>
            c.Name.Equals("auth_token", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(c.Value));

        if (auth is null)
        {
            return false;
        }

        if (auth.IsSession)
        {
            return true;
        }

        var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return auth.Expires <= 0 || auth.Expires > nowSeconds;
    }

    private bool IsSystemDark()
    {
        return Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    private void PrepareSplash()
    {
        _splashRevealStarted = false;
        _splashStoryboard?.Stop();
        _splashStoryboard = null;

        SplashBackground.Opacity = 1;
        SplashLogo.Opacity = 1;
        SplashScale.ScaleX = 1;
        SplashScale.ScaleY = 1;
        ApplyBackground(_currentBackground);
        SplashOverlay.Visibility = Visibility.Visible;
    }

    private void ApplyBackground(RgbColor background)
    {
        _currentBackground = new RgbColor(background.R, background.G, background.B);
        var color = ToColor(_currentBackground);
        RootGrid.Background = new SolidColorBrush(color);
        XWebView.DefaultBackgroundColor = color;

        SplashBackground.Background = new SolidColorBrush(color);
        var splashForeground = ThemePalette.ForBackground(_currentBackground).Foreground;
        SplashLogo.Fill = new SolidColorBrush(ToColor(splashForeground));

        ApplyTitleBarTheme(_currentBackground);
    }

    private void ApplyTitleBarTheme(RgbColor background)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        try
        {
            var theme = ThemePalette.ForBackground(background);
            var titleBar = AppWindow.TitleBar;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = ToColor(theme.Foreground);
            titleBar.ButtonInactiveForegroundColor = ToColor(theme.InactiveForeground);
            titleBar.ButtonHoverForegroundColor = ToColor(theme.Foreground);
            titleBar.ButtonPressedForegroundColor = ToColor(theme.Foreground);
            titleBar.ButtonHoverBackgroundColor = ToColor(theme.HoverBackground);
            titleBar.ButtonPressedBackgroundColor = ToColor(theme.PressedBackground);
        }
        catch (Exception ex)
        {
            Log("Title bar theme update failed: " + ex.Message);
        }
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        if (!_siteThemeKnown)
        {
            ApplyBackground(ThemePalette.DefaultBackground(RootGrid.ActualTheme == ElementTheme.Dark));
        }
    }

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        var kind = NavigationPolicy.Classify(args.Uri);
        switch (kind)
        {
            case NavigationKind.External:
                args.Cancel = true;
                LaunchExternal(args.Uri);
                break;
            case NavigationKind.UnsupportedScheme:
                args.Cancel = true;
                break;
            case NavigationKind.Ignore:
                if (!string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    args.Cancel = true;
                }
                break;
            case NavigationKind.Internal:
            case NavigationKind.Auth:
                break;
        }
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            Log("Navigation completed with error: " + args.WebErrorStatus);
            if (_startupFlow is not null && _startupFlow.SignedIn)
            {
                HandleSplashAction(_startupFlow.AbortOrTimeout());
            }
            return;
        }

        if (Uri.TryCreate(sender.Source, UriKind.Absolute, out var uri) && IsLoginLocation(uri.AbsolutePath))
        {
            MarkSignedOutFromPage();
        }
    }

    private async void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        var kind = NavigationPolicy.Classify(args.Uri);
        switch (kind)
        {
            case NavigationKind.External:
                args.Handled = true;
                if (args.IsUserInitiated)
                {
                    LaunchExternal(args.Uri);
                }
                break;
            case NavigationKind.UnsupportedScheme:
                args.Handled = true;
                break;
            case NavigationKind.Internal:
                args.Handled = true;
                if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var internalUri))
                {
                    sender.Navigate(internalUri.AbsoluteUri);
                }
                break;
            case NavigationKind.Auth:
            case NavigationKind.Ignore:
                args.Handled = true;
                await OpenPopupWindowAsync(args);
                break;
        }
    }

    private async Task OpenPopupWindowAsync(CoreWebView2NewWindowRequestedEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            if (_environment is null)
            {
                return;
            }

            var popup = new Window
            {
                Title = "𝕏"
            };
            var popupWebView = new WebView2
            {
                DefaultBackgroundColor = ToColor(_currentBackground)
            };
            popup.Content = popupWebView;
            try
            {
                popup.AppWindow.Resize(new SizeInt32(540, 720));
            }
            catch
            {
                // Keep the system default popup size.
            }

            popup.Activate();
            await popupWebView.EnsureCoreWebView2Async(_environment);
            var popupCore = popupWebView.CoreWebView2;
            popupCore.Settings.AreBrowserAcceleratorKeysEnabled = false;
            popupCore.Settings.AreDevToolsEnabled = false;
            popupCore.Settings.IsStatusBarEnabled = false;
            popupCore.NavigationStarting += (_, popupNavArgs) =>
            {
                var navKind = NavigationPolicy.Classify(popupNavArgs.Uri);
                if (navKind == NavigationKind.External)
                {
                    popupNavArgs.Cancel = true;
                    LaunchExternal(popupNavArgs.Uri);
                }
                else if (navKind == NavigationKind.UnsupportedScheme)
                {
                    popupNavArgs.Cancel = true;
                }
                else if (navKind == NavigationKind.Ignore &&
                         !string.Equals(popupNavArgs.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    popupNavArgs.Cancel = true;
                }
            };
            popupCore.NewWindowRequested += (_, popupArgs) =>
            {
                var popupKind = NavigationPolicy.Classify(popupArgs.Uri);
                if (popupKind == NavigationKind.External)
                {
                    popupArgs.Handled = true;
                    if (popupArgs.IsUserInitiated)
                    {
                        LaunchExternal(popupArgs.Uri);
                    }
                }
                else if (popupKind == NavigationKind.UnsupportedScheme)
                {
                    popupArgs.Handled = true;
                }
                else if (popupKind == NavigationKind.Internal &&
                         Uri.TryCreate(popupArgs.Uri, UriKind.Absolute, out var uri))
                {
                    popupArgs.Handled = true;
                    popupCore.Navigate(uri.AbsoluteUri);
                }
            };
            popup.Closed += (_, _) =>
            {
                try
                {
                    popupWebView.Close();
                }
                catch
                {
                }
            };

            args.NewWindow = popupCore;
        }
        catch (Exception ex)
        {
            Log("Popup window failed: " + ex.Message);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnDownloadStarting(CoreWebView2 sender, CoreWebView2DownloadStartingEventArgs args)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(args.ResultFilePath))
            {
                return;
            }

            var fullPath = args.ResultFilePath;
            if (File.Exists(fullPath))
            {
                fullPath = MakeUniquePath(fullPath);
            }

            args.ResultFilePath = fullPath;
            // Handled stays false, so WebView2 keeps its native download dialog and progress UI.
            Log("Download started.");
        }
        catch (Exception ex)
        {
            Log("Download path preparation failed: " + ex.Message);
        }
    }

    private static string MakeUniquePath(string path)
    {
        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var i = 1; i < 1000; i++)
        {
            var candidate = Path.Combine(directory, $"{name} ({i}){extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{name} ({Guid.NewGuid():N}){extension}");
    }

    private void OnPermissionRequested(CoreWebView2 sender, CoreWebView2PermissionRequestedEventArgs args)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) || !NavigationPolicy.IsXHost(uri.Host))
        {
            return;
        }

        switch (args.PermissionKind)
        {
            case CoreWebView2PermissionKind.Notifications:
            case CoreWebView2PermissionKind.ClipboardRead:
            case CoreWebView2PermissionKind.Autoplay:
                args.State = CoreWebView2PermissionState.Allow;
                args.SavesInProfile = true;
                args.Handled = true;
                break;
        }
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            if (!Uri.TryCreate(args.Source, UriKind.Absolute, out var sourceUri) ||
                !NavigationPolicy.IsXHost(sourceUri.Host))
            {
                return;
            }

            using var document = JsonDocument.Parse(args.WebMessageAsJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("source", out var source) ||
                source.GetString() != "nuxe" ||
                !root.TryGetProperty("type", out var type) ||
                type.GetString() != "probe")
            {
                return;
            }

            var nativeSplash = root.TryGetProperty("nativeSplash", out var native) && native.ValueKind == JsonValueKind.True;
            var ready = root.TryGetProperty("ready", out var readyProp) && readyProp.ValueKind == JsonValueKind.True;
            var signedOut = root.TryGetProperty("signedOut", out var signedOutProp) && signedOutProp.ValueKind == JsonValueKind.True;
            var path = root.TryGetProperty("path", out var pathProp) ? pathProp.GetString() : null;

            if (root.TryGetProperty("background", out var bgProp) &&
                bgProp.GetString() is { } bg &&
                ThemePalette.TryParseCssColor(bg, out var color) &&
                !color.IsTransparent)
            {
                _siteThemeKnown = true;
                ApplyBackground(color);
            }

            if (signedOut || IsLoginLocation(path))
            {
                MarkSignedOutFromPage();
                return;
            }

            if (_startupFlow is not null)
            {
                HandleSplashAction(_startupFlow.Update(nativeSplash, ready));
            }
        }
        catch (Exception ex)
        {
            Log("Probe message failed: " + ex.Message);
        }
    }

    private static bool IsLoginLocation(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return path.StartsWith("/i/flow/login", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/login", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/account/access", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/i/flow/signup", StringComparison.OrdinalIgnoreCase);
    }

    private void MarkSignedOutFromPage()
    {
        if (_startupFlow is null ||
            !_startupFlow.SignedIn ||
            _startupFlow.Phase == SplashPhase.Disabled)
        {
            return;
        }

        _startupFlow.MarkSignedOut();
        _startupTimeout.Stop();
        HideSplashImmediately();
        Log("X presented a signed-out page; hiding the signed-in launch overlay.");
    }

    private void HandleSplashAction(SplashAction action)
    {
        switch (action)
        {
            case SplashAction.DismissForSiteAnimation:
                _startupTimeout.Stop();
                HideSplashImmediately();
                _startupFlow?.MarkRevealComplete();
                Log("X's own launch animation detected; custom overlay stepped aside.");
                break;
            case SplashAction.StartReveal:
                _startupTimeout.Stop();
                BeginRevealAnimation();
                break;
        }
    }

    private void OnStartupTimeout(object? sender, object e)
    {
        _startupTimeout.Stop();
        if (_startupFlow is null || !_startupFlow.SignedIn)
        {
            return;
        }

        var action = _startupFlow.AbortOrTimeout();
        HandleSplashAction(action);
        if (action == SplashAction.None && _startupFlow.Phase == SplashPhase.Complete)
        {
            HideSplashImmediately();
        }
        Log("Launch readiness timeout reached; overlay resolved.");
    }

    private void HideSplashImmediately()
    {
        _splashStoryboard?.Stop();
        _splashStoryboard = null;
        SplashOverlay.Visibility = Visibility.Collapsed;
    }

    private void BeginRevealAnimation()
    {
        if (_splashRevealStarted)
        {
            return;
        }

        _splashRevealStarted = true;

        var animationsEnabled = true;
        try
        {
            animationsEnabled = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        }
        catch
        {
        }

        if (!animationsEnabled)
        {
            HideSplashImmediately();
            _startupFlow?.MarkRevealComplete();
            Log("Launch reveal skipped because system animations are disabled.");
            return;
        }

        SplashOverlay.Visibility = Visibility.Visible;
        SplashBackground.Opacity = 1;
        SplashLogo.Opacity = 1;
        SplashScale.ScaleX = 1;
        SplashScale.ScaleY = 1;

        var storyboard = new Storyboard();

        var scaleX = new DoubleAnimation
        {
            From = 1,
            To = 64,
            Duration = TimeSpan.FromMilliseconds(950),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(scaleX, SplashScale);
        Storyboard.SetTargetProperty(scaleX, nameof(CompositeTransform.ScaleX));
        storyboard.Children.Add(scaleX);

        var scaleY = new DoubleAnimation
        {
            From = 1,
            To = 64,
            Duration = TimeSpan.FromMilliseconds(950),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(scaleY, SplashScale);
        Storyboard.SetTargetProperty(scaleY, nameof(CompositeTransform.ScaleY));
        storyboard.Children.Add(scaleY);

        var backgroundFade = new DoubleAnimation
        {
            From = 1,
            To = 0,
            BeginTime = TimeSpan.FromMilliseconds(140),
            Duration = TimeSpan.FromMilliseconds(600),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(backgroundFade, SplashBackground);
        Storyboard.SetTargetProperty(backgroundFade, "Opacity");
        storyboard.Children.Add(backgroundFade);

        var logoFade = new DoubleAnimation
        {
            From = 1,
            To = 0,
            BeginTime = TimeSpan.FromMilliseconds(740),
            Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(logoFade, SplashLogo);
        Storyboard.SetTargetProperty(logoFade, "Opacity");
        storyboard.Children.Add(logoFade);

        storyboard.Completed += (_, _) =>
        {
            HideSplashImmediately();
            _startupFlow?.MarkRevealComplete();
            Log("Launch reveal completed.");
        };

        _splashStoryboard = storyboard;
        storyboard.Begin();
        Log("Timeline ready; starting launch reveal.");
    }

    private void OnShortcut(AppShortcut shortcut)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            switch (shortcut)
            {
                case AppShortcut.ToggleFullscreen:
                    SetFullscreen(!_isFullscreen);
                    break;
                case AppShortcut.Reload:
                    XWebView.CoreWebView2?.Reload();
                    break;
                case AppShortcut.Back:
                    if (XWebView.CoreWebView2?.CanGoBack == true)
                    {
                        XWebView.CoreWebView2.GoBack();
                    }
                    break;
                case AppShortcut.Escape:
                    if (_isFullscreen)
                    {
                        SetFullscreen(false);
                    }
                    break;
            }
        });
    }

    private void SetFullscreen(bool fullscreen)
    {
        if (_isFullscreen == fullscreen)
        {
            return;
        }

        try
        {
            if (fullscreen)
            {
                _isFullscreen = true;
                AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
                TitleBarRow.Height = new GridLength(0);
                TitleBarDragRegion.Visibility = Visibility.Collapsed;
            }
            else
            {
                _isFullscreen = false;
                AppWindow.SetPresenter(AppWindowPresenterKind.Default);
                TitleBarRow.Height = new GridLength(32);
                TitleBarDragRegion.Visibility = Visibility.Visible;
                ApplyTitleBarTheme(_currentBackground);
                UpdateTitleBarLayout();
                if (XWebView.CoreWebView2?.ContainsFullScreenElement == true)
                {
                    _ = XWebView.CoreWebView2.ExecuteScriptAsync(
                        "document.fullscreenElement && document.exitFullscreen()");
                }
            }
        }
        catch (Exception ex)
        {
            Log("Fullscreen toggle failed: " + ex.Message);
            _isFullscreen = false;
            TitleBarRow.Height = new GridLength(32);
            TitleBarDragRegion.Visibility = Visibility.Visible;
        }
    }

    private void OnContainsFullScreenElementChanged(CoreWebView2 sender, object args)
    {
        var isHtmlFullscreen = sender.ContainsFullScreenElement;
        DispatcherQueue.TryEnqueue(() => SetFullscreen(isHtmlFullscreen));
    }

    private void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        Log($"WebView2 process failure: {args.ProcessFailedKind} ({args.Reason})");
        if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            try
            {
                sender.Reload();
            }
            catch (Exception ex)
            {
                Log("Reload after renderer failure failed: " + ex.Message);
            }
        }
    }

    private void RegisterNotifications()
    {
        if (_notificationsRegistered)
        {
            return;
        }

        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                Log("Native app notifications are not supported on this system.");
                return;
            }

            var manager = AppNotificationManager.Default;
            manager.NotificationInvoked += OnNotificationInvoked;
            manager.Register();
            _notificationsRegistered = true;
        }
        catch (Exception ex)
        {
            Log("Native notifications unavailable: " + ex.Message);
        }
    }

    private void OnNotificationReceived(CoreWebView2 sender, CoreWebView2NotificationReceivedEventArgs args)
    {
        try
        {
            if (!Uri.TryCreate(args.SenderOrigin, UriKind.Absolute, out var origin) ||
                !NavigationPolicy.IsXHost(origin.Host))
            {
                return;
            }

            var notification = args.Notification;
            var title = string.IsNullOrWhiteSpace(notification.Title) ? "X" : notification.Title.Trim();
            var body = notification.Body ?? string.Empty;
            var id = Guid.NewGuid().ToString("N");

            var builder = new AppNotificationBuilder()
                .AddArgument("nid", id)
                .AddText(title);
            if (!string.IsNullOrWhiteSpace(body))
            {
                builder.AddText(body);
            }

            AppNotificationManager.Default.Show(builder.BuildNotification());
            args.Handled = true;

            _pendingNotifications[id] = notification;
            try
            {
                notification.ReportShown();
            }
            catch
            {
            }

            if (_pendingNotifications.Count > 40)
            {
                foreach (var stale in _pendingNotifications.Keys.Take(_pendingNotifications.Count - 30).ToList())
                {
                    _pendingNotifications.Remove(stale);
                }
            }
        }
        catch (Exception ex)
        {
            // Leave Handled false so WebView2 can fall back to its own notification UI.
            Log("Native notification failed: " + ex.Message);
        }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        var id = args.Arguments is not null && args.Arguments.TryGetValue("nid", out var value) ? value : null;
        DispatcherQueue.TryEnqueue(() =>
        {
            BringToFront();
            if (id is not null && _pendingNotifications.Remove(id, out var notification))
            {
                try
                {
                    notification.ReportClicked();
                }
                catch
                {
                }
            }
        });
    }

    private void ShowStartupError(Exception exception)
    {
        Log($"WebView2 initialization failed: {exception.GetType().Name}: {exception.Message}");
        _startupTimeout.Stop();
        HideSplashImmediately();

        if (!exception.GetType().Name.Contains("WebView2RuntimeNotFound", StringComparison.OrdinalIgnoreCase))
        {
            ErrorTitle.Text = "nuXe could not start";
            ErrorDetail.Text = "Microsoft Edge WebView2 could not be initialised. " + exception.Message;
        }

        ErrorPanel.Visibility = Visibility.Visible;
    }

    private void OnInstallRuntimeClick(object sender, RoutedEventArgs e)
    {
        _ = LaunchExternalAsync(new Uri(WebView2DownloadUrl));
    }

    private void LaunchExternal(string uriText)
    {
        if (Uri.TryCreate(uriText, UriKind.Absolute, out var uri) &&
            NavigationPolicy.ShouldLaunchExternally(uri))
        {
            _ = LaunchExternalAsync(uri);
        }
    }

    private async Task LaunchExternalAsync(Uri uri)
    {
        try
        {
            if (await Launcher.LaunchUriAsync(uri))
            {
                return;
            }
        }
        catch (Exception ex)
        {
            Log("Launcher failed for external link: " + ex.GetType().Name);
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log("Could not open external link: " + ex.Message);
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _startupTimeout.Stop();
        _splashStoryboard?.Stop();
        _keyboardHook?.Dispose();
        _keyboardHook = null;

        if (_notificationsRegistered)
        {
            try
            {
                AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
            }
            catch
            {
            }
        }

        try
        {
            XWebView.Close();
        }
        catch
        {
        }
    }

    private void Log(string message)
    {
        try
        {
            File.AppendAllText(_logPath, $"{DateTimeOffset.Now:O} {message}\r\n");
        }
        catch
        {
            // Never let diagnostics interfere with the app.
        }
    }

    private static Color ToColor(RgbColor color)
    {
        return Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
