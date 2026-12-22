using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace NuXe
{
    sealed partial class App : Application
    {
        static readonly Osmosis.SuspendedCallback SuspendDone = OnSuspendDone;
        static SuspendingDeferral suspendDeferral;
        static int suspendCompleted;

        public App()
        {
            InitializeComponent();
            Suspending += OnSuspending;
            Resuming += OnResuming;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            if (e.PrelaunchActivated)
            {
                return;
            }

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
            SuspendingDeferral deferral = e.SuspendingOperation.GetDeferral();
            if (!Osmosis.Initialized)
            {
                deferral.Complete();
                return;
            }

            suspendDeferral = deferral;
            suspendCompleted = 0;
            try { MainPage.NotifySuspending(); } catch { }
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
            if (Osmosis.Initialized)
            {
                try { Osmosis.lw_resume(); } catch { }
            }
            MainPage.NotifyResumed();
        }
    }
}
