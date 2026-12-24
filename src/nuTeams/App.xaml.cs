using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace NuTeams
{
    sealed partial class App : Application
    {
        static readonly Osmosis.SuspendedCallback SuspendDone = OnSuspendDone;
        static SuspendingDeferral suspendDeferral;
        static int suspendCompleted;

        public App()
        {
            InitializeComponent();
            Log.Init();
            Osmosis.ApplyJscEnvironment();
            UnhandledException += OnUnhandledException;
            Suspending += OnSuspending;
            Resuming += OnResuming;
            try
            {
                var v = Package.Current.Id.Version;
                string device = "";
                try
                {
                    var info = Windows.System.Profile.AnalyticsInfo.VersionInfo;
                    device = info.DeviceFamily + " " + info.DeviceFamilyVersion;
                }
                catch { }
                Log.Immediate("app", "start version=" + v.Major + "." + v.Minor + "." + v.Build + "." + v.Revision +
                    " device=" + device + " log=" + Log.FilePath);
            }
            catch { }
        }

        void OnUnhandledException(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            string details = "UnhandledException message=" + (e.Message ?? "");
            if (e.Exception != null)
            {
                details += "\r\n" + e.Exception.GetType().FullName + ": " + e.Exception.Message + "\r\n" + e.Exception.StackTrace;
                if (e.Exception.InnerException != null)
                {
                    details += "\r\ninner: " + e.Exception.InnerException.GetType().FullName + ": " + e.Exception.InnerException.Message + "\r\n" + e.Exception.InnerException.StackTrace;
                }
            }
            Log.Immediate("crash", details);
            try
            {
                if (MainPage.ReportFatal(e.Exception, e.Message))
                {
                    e.Handled = true;
                }
            }
            catch { }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            try { Log.Write("app", "OnLaunched prelaunch=" + e.PrelaunchActivated + " args=[" + Log.Trim(e.Arguments, 200) + "]"); } catch { }
            if (e.PrelaunchActivated)
            {
                return;
            }

            ActivateMainWindow();
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            var protocol = args as ProtocolActivatedEventArgs;
            if (protocol != null && protocol.Uri != null &&
                string.Equals(protocol.Uri.AbsoluteUri.TrimEnd('/'), "noteams://return", StringComparison.OrdinalIgnoreCase))
            {
                // Activation only. Never accept credentials or a redirect target.
                ActivateMainWindow();
                return;
            }
            base.OnActivated(args);
        }

        static void ActivateMainWindow()
        {
            var window = Window.Current;
            var frame = window.Content as Frame;
            if (frame == null)
            {
                frame = new Frame();
                window.Content = frame;
            }
            if (frame.Content == null)
            {
                frame.Navigate(typeof(MainPage));
            }
            window.Activate();
            Log.Flush();
        }

        static void OnSuspendDone(IntPtr context)
        {
            CompleteSuspendDeferral();
        }

        static void CompleteSuspendDeferral()
        {
            if (Interlocked.Exchange(ref suspendCompleted, 1) != 0)
            {
                return;
            }
            SuspendingDeferral deferral = Interlocked.Exchange(ref suspendDeferral, null);
            if (deferral != null)
            {
                try { deferral.Complete(); } catch { }
            }
        }

        void OnSuspending(object sender, SuspendingEventArgs e)
        {
            Log.Write("app", "suspending");
            SuspendingDeferral deferral = e.SuspendingOperation.GetDeferral();
            if (!Osmosis.Initialized)
            {
                Log.Flush();
                deferral.Complete();
                return;
            }

            suspendDeferral = deferral;
            suspendCompleted = 0;
            try { MainPage.NotifySuspending(); } catch { }
            Log.Flush();
            try
            {
                IntPtr callback = Marshal.GetFunctionPointerForDelegate(SuspendDone);
                Osmosis.lw_suspend(callback, IntPtr.Zero);
            }
            catch
            {
                CompleteSuspendDeferral();
                return;
            }

            // The engine normally calls back quickly. Never hold the OS suspension past this fallback.
            Task.Delay(1200).ContinueWith(delegate { CompleteSuspendDeferral(); });
        }

        void OnResuming(object sender, object e)
        {
            Log.Write("app", "resuming");
            if (Osmosis.Initialized)
            {
                try { Osmosis.lw_resume(); } catch (Exception ex) { Log.Error("app", "lw_resume", ex); }
            }
            MainPage.NotifyResumed();
        }
    }
}
