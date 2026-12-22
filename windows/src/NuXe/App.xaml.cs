using System.Threading;
using Microsoft.UI.Xaml;

namespace NuXe;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\nuXe.SingleInstance";
    private const string ActivateEventName = @"Local\nuXe.Activate";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activationCts;
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) =>
        {
            try
            {
                var logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "nuXe",
                    "logs");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(
                    Path.Combine(logDir, "nuXe.log"),
                    $"{DateTimeOffset.Now:O} Unhandled exception: {args.Exception}\r\n");
            }
            catch
            {
                // Logging must never mask the original failure.
            }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _instanceMutex = new Mutex(true, SingleInstanceMutexName, out var createdNew);

        if (!createdNew)
        {
            // Hand focus to the already-running instance, then exit quietly.
            _activateEvent.Set();
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Exit();
            return;
        }

        StartActivationListener();
        _window = new MainWindow();
        _window.Activate();
    }

    private void StartActivationListener()
    {
        _activationCts = new CancellationTokenSource();
        var token = _activationCts.Token;
        var listener = new Thread(() =>
        {
            try
            {
                var handles = new WaitHandle[] { _activateEvent!, token.WaitHandle };
                while (!token.IsCancellationRequested)
                {
                    var signaled = WaitHandle.WaitAny(handles);
                    if (signaled == 0)
                    {
                        _window?.DispatcherQueue.TryEnqueue(() => _window.BringToFront());
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (ObjectDisposedException)
            {
            }
        })
        {
            IsBackground = true,
            Name = "nuXe activation listener"
        };
        listener.Start();
    }
}
