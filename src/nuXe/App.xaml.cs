using System;
using Windows.ApplicationModel.Activation;
using Windows.Foundation.Diagnostics;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace NuXe
{
    sealed partial class App : Application
    {
        private static readonly Uri Home = new Uri("https://x.com/");
        private readonly LoggingChannel diagnostics = new LoggingChannel("nuXe");
        private WebView browser;

        public App()
        {
            InitializeComponent();
            MemoryManager.AppMemoryUsageIncreased += OnMemoryUsageIncreased;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            if (args.PrelaunchActivated)
            {
                return;
            }

            var window = Window.Current;
            if (browser != null)
            {
                window.Activate();
                return;
            }

            // Keep a single WebView. The platform manages cookies, HTTP cache and its worker thread.
            browser = new WebView();
            browser.NavigationCompleted += OnNavigationCompleted;
            SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;

            window.Content = browser;
            window.Activate();
            ApplicationView.GetForCurrentView().TryEnterFullScreenMode();
            browser.Navigate(Home);
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs args)
        {
            if (!args.Handled && browser.CanGoBack)
            {
                args.Handled = true;
                browser.GoBack();
            }
        }

        private void OnNavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            if (args.IsSuccess)
            {
                diagnostics.LogMessage("WebView navigation completed.", LoggingLevel.Information);
            }
            else
            {
                diagnostics.LogMessage("WebView navigation failed: " + args.WebErrorStatus, LoggingLevel.Warning);
            }
        }

        private void OnMemoryUsageIncreased(object sender, object args)
        {
            diagnostics.LogMessage(
                "App memory usage: " + MemoryManager.AppMemoryUsage + " / "
                + MemoryManager.AppMemoryUsageLimit + " bytes (" + MemoryManager.AppMemoryUsageLevel + ").",
                LoggingLevel.Information);
        }
    }
}
