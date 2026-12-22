using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Devices.Geolocation;
using Windows.Foundation;
using Windows.Storage;
using Windows.System;
using Windows.UI;
using Windows.UI.Notifications;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace NuXe
{
    public sealed partial class MainPage
    {
        // ---- sharing ----
        DataTransferManager shareManager;
        string pendingShareText = "";
        string pendingShareUrl = "";

        void HandleShare(EngineEvent ev)
        {
            pendingShareText = ev.Text ?? "";
            pendingShareUrl = ev.Text2 ?? "";
            try
            {
                if (shareManager == null)
                {
                    shareManager = DataTransferManager.GetForCurrentView();
                    shareManager.DataRequested += OnShareDataRequested;
                }
                DataTransferManager.ShowShareUI();
            }
            catch { }
        }

        void OnShareDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
        {
            try
            {
                DataPackage data = args.Request.Data;
                data.Properties.Title = "Share";
                string text = pendingShareText ?? "";
                string url = pendingShareUrl ?? "";
                if (!string.IsNullOrEmpty(url) && Uri.IsWellFormedUriString(url, UriKind.Absolute))
                {
                    data.SetWebLink(new Uri(url));
                }
                if (!string.IsNullOrEmpty(text))
                {
                    data.SetText(text);
                }
                if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(url))
                {
                    data.SetText("Shared from X");
                }
            }
            catch { }
        }

        // ---- clipboard ----
        void HandleClipboard(EngineEvent ev)
        {
            string text = ev.Text ?? "";
            if (text.Length == 0) return;
            bool copied = false;
            try
            {
                var package = new DataPackage();
                package.SetText(text);
                Clipboard.SetContent(package);
                copied = true;
            }
            catch { copied = false; }
            if (!copied)
            {
                var t = ShowCopyFallbackAsync(text);
            }
        }

        bool TryCopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            try
            {
                var package = new DataPackage();
                package.SetText(text);
                Clipboard.SetContent(package);
                return true;
            }
            catch { return false; }
        }

        async Task ShowCopyFallbackAsync(string text)
        {
            await dialogGate.WaitAsync();
            try
            {
                var box = new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 200 };
                var dialog = new ContentDialog
                {
                    Title = "Copy text",
                    Content = box,
                    CloseButtonText = "Done"
                };
                try { await dialog.ShowAsync(); } catch { }
            }
            finally
            {
                dialogGate.Release();
            }
        }

        // ---- notifications ----
        readonly Dictionary<string, ToastNotification> activeToasts = new Dictionary<string, ToastNotification>();

        string ToastKey(IntPtr view, int id)
        {
            return view.ToInt64().ToString("X", CultureInfo.InvariantCulture) + ":" + id.ToString(CultureInfo.InvariantCulture);
        }

        void HandleNotification(ViewHost host, EngineEvent ev)
        {
            if (host == null) return;
            string key = ToastKey(host.View, ev.Id);
            if (ev.Number == 0)
            {
                ToastNotification old;
                if (activeToasts.TryGetValue(key, out old))
                {
                    activeToasts.Remove(key);
                    try { ToastNotificationManager.CreateToastNotifier().Hide(old); } catch { }
                }
                return;
            }
            try
            {
                ToastContentKind content = BuildToast(ev.Text, ev.Text2, null, null);
                ToastNotification toast = content.Toast;
                IntPtr view = host.View;
                int id = ev.Id;
                toast.Activated += (s, a) =>
                {
                    uiActions.Enqueue(() =>
                    {
                        if (hosts.ContainsKey(view))
                        {
                            try { Osmosis.lw_notification_clicked(view, id); } catch { }
                        }
                    });
                };
                ToastNotificationManager.CreateToastNotifier().Show(toast);
                activeToasts[key] = toast;
            }
            catch { }
        }

        sealed class ToastContentKind
        {
            public ToastNotification Toast;
        }

        ToastContentKind BuildToast(string title, string body, string openFilePath, Action customActivated)
        {
            var xml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
            var texts = xml.GetElementsByTagName("text");
            string safeTitle = string.IsNullOrEmpty(title) ? "X" : title;
            while (texts.Length > 0 && texts[0].HasChildNodes) texts[0].RemoveChild(texts[0].FirstChild);
            if (texts.Length > 0)
            {
                texts[0].AppendChild(xml.CreateTextNode(safeTitle));
            }
            if (texts.Length > 1)
            {
                while (texts[1].HasChildNodes) texts[1].RemoveChild(texts[1].FirstChild);
                texts[1].AppendChild(xml.CreateTextNode(body ?? ""));
            }
            var toast = new ToastNotification(xml);
            if (!string.IsNullOrEmpty(openFilePath))
            {
                string path = openFilePath;
                toast.Activated += async (s, a) =>
                {
                    try
                    {
                        StorageFile file = await StorageFile.GetFileFromPathAsync(path);
                        await Launcher.LaunchFileAsync(file);
                    }
                    catch { }
                };
            }
            if (customActivated != null)
            {
                toast.Activated += (s, a) => customActivated();
            }
            return new ToastContentKind { Toast = toast };
        }

        void ShowTransientMessage(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            ShowToastText("nuXe", message, null);
        }

        void ShowToastText(string title, string body, string openFilePath)
        {
            try
            {
                var content = BuildToast(title, body, openFilePath, null);
                ToastNotificationManager.CreateToastNotifier().Show(content.Toast);
            }
            catch { }
        }

        // ---- geolocation ----
        Geolocator geolocator;
        bool geolocationHigh;
        int geolocationWant;

        void HandleGeolocationRequest(EngineEvent ev)
        {
            int mode = (int)ev.Number;
            if (mode == 0)
            {
                geolocationWant = 0;
                StopGeolocation();
                return;
            }
            int want = mode == 2 ? 2 : 1;
            geolocationWant = want;
            bool high = want == 2;
            if (geolocator != null && geolocationHigh == high) return;
            StartGeolocationAsync(high);
        }

        async void StartGeolocationAsync(bool high)
        {
            StopGeolocation();
            try
            {
                GeolocationAccessStatus access = await Geolocator.RequestAccessAsync();
                if (geolocationWant == 0) return;
                if (access != GeolocationAccessStatus.Allowed)
                {
                    try { Osmosis.lw_geolocation_error(1); } catch { }
                    return;
                }
                var g = new Geolocator();
                try { g.DesiredAccuracyInMeters = high ? 10u : 500u; } catch { }
                try { g.ReportInterval = 1000; } catch { }
                g.PositionChanged += OnGeoPositionChanged;
                g.StatusChanged += OnGeoStatusChanged;
                geolocator = g;
                geolocationHigh = high;
                try
                {
                    Geoposition pos = await g.GetGeolocationAsync();
                    if (geolocator == g) ReportGeoposition(pos);
                }
                catch { }
            }
            catch
            {
                try { Osmosis.lw_geolocation_error(1); } catch { }
            }
        }

        void StopGeolocation()
        {
            Geolocator g = geolocator;
            geolocator = null;
            if (g == null) return;
            try { g.PositionChanged -= OnGeoPositionChanged; } catch { }
            try { g.StatusChanged -= OnGeoStatusChanged; } catch { }
        }

        void OnGeoPositionChanged(Geolocator sender, PositionChangedEventArgs args)
        {
            try { ReportGeoposition(args.Position); } catch { }
        }

        void OnGeoStatusChanged(Geolocator sender, StatusChangedEventArgs args)
        {
            try
            {
                if (args.Status == PositionStatus.Disabled || args.Status == PositionStatus.NotAvailable)
                {
                    Osmosis.lw_geolocation_error(1);
                }
                else if (args.Status == PositionStatus.NoData)
                {
                    Osmosis.lw_geolocation_error(2);
                }
            }
            catch { }
        }

        void ReportGeoposition(Geoposition position)
        {
            if (position == null || position.Coordinate == null || position.Coordinate.Point == null) return;
            try
            {
                var p = position.Coordinate.Point.Position;
                double altitude = double.NaN;
                double altitudeAccuracy = double.NaN;
                double heading = double.NaN;
                double speed = double.NaN;
                try { altitude = p.Altitude; } catch { }
                try { altitudeAccuracy = position.Coordinate.AltitudeAccuracy; } catch { }
                try { heading = position.Coordinate.Heading; } catch { }
                try { speed = position.Coordinate.Speed; } catch { }
                Osmosis.lw_geolocation_update(p.Latitude, p.Longitude, position.Coordinate.Accuracy, altitude, altitudeAccuracy, heading, speed);
            }
            catch { }
        }

        // ---- context menu ----
        void HandleContextMenu(ViewHost host, EngineEvent ev)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            string link = ev.Text ?? "";
            string image = ev.Text2 ?? "";
            string text = ev.HasField ? (ev.FieldText ?? "") : "";
            var flyout = new MenuFlyout();
            bool any = false;

            if (!string.IsNullOrEmpty(link))
            {
                string target = link;
                flyout.Items.Add(MakeMenuItem("Open link", () =>
                {
                    if (IsXDomainUrl(target)) { try { Osmosis.lw_view_load_url(host.View, target); } catch { } }
                    else OpenExternalUrl(target);
                }));
                flyout.Items.Add(MakeMenuItem("Copy link", () => { if (!TryCopyText(target)) { var t = ShowCopyFallbackAsync(target); } }));
                flyout.Items.Add(MakeMenuItem("Share link", () => HandleShare(new EngineEvent { Text = "", Text2 = target })));
                any = true;
            }
            if (!string.IsNullOrEmpty(image))
            {
                string img = image;
                flyout.Items.Add(MakeMenuItem("Save image", () =>
                {
                    try { Osmosis.lw_view_download(host.View, img); } catch { }
                }));
                flyout.Items.Add(MakeMenuItem("Open image", () =>
                {
                    if (IsXDomainUrl(img)) { try { Osmosis.lw_view_load_url(host.View, img); } catch { } }
                    else OpenExternalUrl(img);
                }));
                flyout.Items.Add(MakeMenuItem("Copy image address", () => { if (!TryCopyText(img)) { var t = ShowCopyFallbackAsync(img); } }));
                any = true;
            }
            if (!string.IsNullOrEmpty(text))
            {
                string txt = text;
                flyout.Items.Add(MakeMenuItem("Copy text", () => { if (!TryCopyText(txt)) { var t = ShowCopyFallbackAsync(txt); } }));
                flyout.Items.Add(MakeMenuItem("Share text", () => HandleShare(new EngineEvent { Text = txt, Text2 = host.Url ?? "" })));
                any = true;
            }
            if (!any)
            {
                string addr = host.Url ?? "";
                if (!string.IsNullOrEmpty(addr))
                {
                    flyout.Items.Add(MakeMenuItem("Copy page address", () => { if (!TryCopyText(addr)) { var t = ShowCopyFallbackAsync(addr); } }));
                    flyout.Items.Add(MakeMenuItem("Share page", () => HandleShare(new EngineEvent { Text = "", Text2 = addr })));
                    any = true;
                }
            }
            if (!any) return;

            double x = ev.FieldX + Math.Max(0, ev.FieldW) * 0.5;
            double y = ev.FieldY + Math.Max(0, ev.FieldH) * 0.5;
            if (x < 8) x = 8;
            if (y < 8) y = 8;
            double maxX = Math.Max(8, Root.ActualWidth - 8);
            double maxY = Math.Max(8, Root.ActualHeight - 8);
            if (x > maxX) x = maxX;
            if (y > maxY) y = maxY;
            try { flyout.ShowAt(Root, new Point(x, y)); } catch { }
        }

        static MenuFlyoutItem MakeMenuItem(string label, Action action)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (s, a) => { try { action(); } catch { } };
            return item;
        }

        // ---- fullscreen ----
        void HandleFullscreen(ViewHost host, EngineEvent ev)
        {
            if (host == null) return;
            host.Fullscreen = ev.Number == 1;
            if (host.Fullscreen) HideStatusBar();
        }

        // ---- downloads ----
        readonly Dictionary<int, string> downloadUrls = new Dictionary<int, string>();

        void HandleDownload(EngineEvent ev)
        {
            try
            {
                if (ev.Number >= 0) downloadUrls[ev.Id] = ev.Text ?? "";
            }
            catch { }
        }

        void HandleDownloadFinished(EngineEvent ev)
        {
            string url;
            downloadUrls.TryGetValue(ev.Id, out url);
            downloadUrls.Remove(ev.Id);
            string path = ev.Text ?? "";
            if (ev.Number == 0 && !string.IsNullOrEmpty(path))
            {
                string name = path;
                try { name = System.IO.Path.GetFileName(path); } catch { }
                ShowToastText("Download complete", name, path);
            }
            else if (ev.Number == 1)
            {
                ShowToastText("Download failed", string.IsNullOrEmpty(ev.Text2) ? "The file could not be saved." : ev.Text2, null);
            }
        }
    }
}
