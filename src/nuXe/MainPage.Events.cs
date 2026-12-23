using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using Windows.UI.Notifications;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace NuXe
{
    public sealed partial class MainPage
    {
        readonly SemaphoreSlim dialogGate = new SemaphoreSlim(1, 1);
        readonly Dictionary<int, ContentDialog> activePickers = new Dictionary<int, ContentDialog>();
        readonly HashSet<int> pickerClosedByPage = new HashSet<int>();

        static readonly Dictionary<string, string[]> MimeExtensions = new Dictionary<string, string[]> {
            { "image/jpeg", new[] { ".jpg", ".jpeg" } },
            { "image/jpg", new[] { ".jpg", ".jpeg" } },
            { "image/png", new[] { ".png" } },
            { "image/gif", new[] { ".gif" } },
            { "image/webp", new[] { ".webp" } },
            { "image/bmp", new[] { ".bmp" } },
            { "image/tiff", new[] { ".tif", ".tiff" } },
            { "image/heic", new[] { ".heic" } },
            { "image/heif", new[] { ".heif" } },
            { "image/avif", new[] { ".avif" } },
            { "image/svg+xml", new[] { ".svg" } },
            { "video/mp4", new[] { ".mp4", ".m4v" } },
            { "video/quicktime", new[] { ".mov" } },
            { "video/x-msvideo", new[] { ".avi" } },
            { "video/x-matroska", new[] { ".mkv" } },
            { "video/webm", new[] { ".webm" } },
            { "video/3gpp", new[] { ".3gp" } },
            { "audio/mpeg", new[] { ".mp3" } },
            { "audio/mp4", new[] { ".m4a", ".aac" } },
            { "audio/wav", new[] { ".wav" } },
            { "audio/x-wav", new[] { ".wav" } },
            { "audio/ogg", new[] { ".ogg" } },
            { "audio/flac", new[] { ".flac" } },
            { "application/pdf", new[] { ".pdf" } },
            { "application/zip", new[] { ".zip" } },
            { "text/plain", new[] { ".txt" } },
            { "text/csv", new[] { ".csv" } },
            { "text/html", new[] { ".html", ".htm" } },
            { "application/json", new[] { ".json" } }
        };

        static List<string> BuildExtensions(string accept, out bool hasImages, out bool hasVideos, out bool wildcard)
        {
            var result = new List<string>();
            var seen = new HashSet<string>();
            hasImages = false; hasVideos = false; wildcard = false;
            Action<string> add = ext =>
            {
                if (string.IsNullOrEmpty(ext)) return;
                if (!ext.StartsWith(".")) ext = "." + ext;
                ext = ext.ToLowerInvariant();
                if (seen.Add(ext)) result.Add(ext);
            };
            string[] tokens = (accept ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in tokens)
            {
                string t = raw.Trim().ToLowerInvariant();
                if (t.Length == 0) continue;
                if (t == "*" || t == "*/*") { wildcard = true; continue; }
                if (t.StartsWith(".")) { add(t); if (t == ".heic" || t == ".heif") hasImages = true; continue; }
                if (t.StartsWith("image/"))
                {
                    hasImages = true;
                    if (t == "image/*") { add(".jpg"); add(".jpeg"); add(".png"); add(".gif"); add(".webp"); add(".bmp"); add(".tif"); add(".tiff"); add(".heic"); add(".heif"); add(".avif"); }
                    else { string[] exts; if (MimeExtensions.TryGetValue(t, out exts)) foreach (var ext in exts) add(ext); }
                    continue;
                }
                if (t.StartsWith("video/"))
                {
                    hasVideos = true;
                    if (t == "video/*") { add(".mp4"); add(".m4v"); add(".mov"); add(".avi"); add(".mkv"); add(".wmv"); add(".webm"); add(".3gp"); }
                    else { string[] exts; if (MimeExtensions.TryGetValue(t, out exts)) foreach (var ext in exts) add(ext); }
                    continue;
                }
                if (t.StartsWith("audio/"))
                {
                    if (t == "audio/*") { add(".mp3"); add(".wav"); add(".m4a"); add(".aac"); add(".wma"); add(".ogg"); add(".flac"); }
                    else { string[] exts; if (MimeExtensions.TryGetValue(t, out exts)) foreach (var ext in exts) add(ext); }
                    continue;
                }
                if (t.StartsWith("text/"))
                {
                    if (t == "text/*") { add(".txt"); add(".csv"); add(".html"); add(".htm"); add(".css"); add(".js"); add(".json"); add(".xml"); add(".md"); }
                    else { string[] exts; if (MimeExtensions.TryGetValue(t, out exts)) foreach (var ext in exts) add(ext); }
                    continue;
                }
                string[] mapped;
                if (MimeExtensions.TryGetValue(t, out mapped)) foreach (var ext in mapped) add(ext);
            }
            if (result.Count == 0 && !wildcard) wildcard = true;
            return result;
        }

        async Task HandleFileChooserAsync(ViewHost host, int id, string accept, bool multiple)
        {
            try
            {
                bool hasImages, hasVideos, wildcard;
                var extensions = BuildExtensions(accept, out hasImages, out hasVideos, out wildcard);
                var picker = new FileOpenPicker();
                if (hasImages) picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
                else if (hasVideos) picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;
                else picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                if (wildcard)
                {
                    picker.FileTypeFilter.Add("*");
                }
                else
                {
                    foreach (var ext in extensions)
                    {
                        try { picker.FileTypeFilter.Add(ext); } catch { }
                    }
                }
                if (picker.FileTypeFilter.Count == 0) picker.FileTypeFilter.Add("*");
                var files = new List<StorageFile>();
                if (multiple)
                {
                    var picked = await picker.PickMultipleFilesAsync();
                    if (picked != null) files.AddRange(picked);
                }
                else
                {
                    var picked = await picker.PickSingleFileAsync();
                    if (picked != null) files.Add(picked);
                }
                if (files.Count == 0)
                {
                    ReplyFileChooser(host, id, null);
                    return;
                }
                var pickedFolder = await ApplicationData.Current.LocalFolder.CreateFolderAsync("picked", CreationCollisionOption.OpenIfExists);
                var paths = new List<string>();
                foreach (var file in files)
                {
                    try
                    {
                        string name = string.IsNullOrEmpty(file.Name) ? "picked" : file.Name;
                        var dest = await file.CopyAsync(pickedFolder, name, NameCollisionOption.GenerateUniqueName);
                        paths.Add(dest.Path);
                    }
                    catch { }
                }
                ReplyFileChooser(host, id, paths);
            }
            catch
            {
                ReplyFileChooser(host, id, null);
            }
        }

        void ReplyFileChooser(ViewHost host, int id, IList<string> paths)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            int count = paths == null ? 0 : paths.Count;
            if (count == 0)
            {
                try { Osmosis.lw_file_chooser_reply(host.View, id, IntPtr.Zero, 0); } catch { }
                return;
            }
            IntPtr array = Marshal.AllocHGlobal(IntPtr.Size * count);
            var strings = new IntPtr[count];
            try
            {
                for (int i = 0; i < count; i++)
                {
                    strings[i] = Marshal.StringToHGlobalUni(paths[i]);
                    Marshal.WriteIntPtr(array, i * IntPtr.Size, strings[i]);
                }
                Osmosis.lw_file_chooser_reply(host.View, id, array, count);
            }
            catch { }
            finally
            {
                for (int i = 0; i < count; i++) if (strings[i] != IntPtr.Zero) Marshal.FreeHGlobal(strings[i]);
                Marshal.FreeHGlobal(array);
            }
        }

        async void HandleDialog(ViewHost host, EngineEvent ev)
        {
            await dialogGate.WaitAsync();
            try
            {
                if (host == null || host.View == IntPtr.Zero || !hosts.ContainsKey(host.View)) return;
                int kind = (int)ev.Number;
                var dialog = new ContentDialog();
                TextBox promptBox = null;
                if (kind == Osmosis.LW_DIALOG_ALERT)
                {
                    dialog.Title = "X";
                    dialog.Content = new TextBlock { Text = ev.Text, TextWrapping = TextWrapping.Wrap };
                    dialog.CloseButtonText = "OK";
                }
                else if (kind == Osmosis.LW_DIALOG_CONFIRM)
                {
                    dialog.Title = "X";
                    dialog.Content = new TextBlock { Text = ev.Text, TextWrapping = TextWrapping.Wrap };
                    dialog.PrimaryButtonText = "OK";
                    dialog.SecondaryButtonText = "Cancel";
                }
                else if (kind == Osmosis.LW_DIALOG_PROMPT)
                {
                    dialog.Title = "X";
                    var stack = new StackPanel();
                    stack.Children.Add(new TextBlock { Text = ev.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
                    promptBox = new TextBox { Text = ev.Text2 ?? "" };
                    stack.Children.Add(promptBox);
                    dialog.Content = stack;
                    dialog.PrimaryButtonText = "OK";
                    dialog.SecondaryButtonText = "Cancel";
                }
                else
                {
                    dialog.Title = "Leave page?";
                    dialog.Content = new TextBlock { Text = "Changes you made may not be saved.", TextWrapping = TextWrapping.Wrap };
                    dialog.PrimaryButtonText = "Leave";
                    dialog.SecondaryButtonText = "Stay";
                }
                ContentDialogResult result = ContentDialogResult.None;
                try { result = await dialog.ShowAsync(); } catch { }
                if (host.View == IntPtr.Zero || !hosts.ContainsKey(host.View)) return;
                bool accepted = false;
                string value = null;
                if (kind == Osmosis.LW_DIALOG_ALERT)
                {
                    accepted = true;
                }
                else if (kind == Osmosis.LW_DIALOG_PROMPT)
                {
                    accepted = result == ContentDialogResult.Primary;
                    if (accepted) value = promptBox != null ? (promptBox.Text ?? "") : "";
                }
                else
                {
                    accepted = result == ContentDialogResult.Primary;
                }
                try { Osmosis.lw_dialog_reply(host.View, ev.Id, accepted ? 1 : 0, value); } catch { }
            }
            catch { }
            finally
            {
                dialogGate.Release();
            }
        }

        static string StripZeroWidth(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Trim('\r', '\n');
        }

        async void HandlePicker(ViewHost host, EngineEvent ev)
        {
            int kind = (int)ev.Number;
            if (kind == Osmosis.LW_PICKER_CLOSE)
            {
                pickerClosedByPage.Add(ev.Id);
                ContentDialog open;
                if (activePickers.TryGetValue(ev.Id, out open))
                {
                    try { open.Hide(); } catch { }
                }
                return;
            }
            await dialogGate.WaitAsync();
            string replyValue = null;
            bool sendReply = true;
            try
            {
                if (host == null || host.View == IntPtr.Zero || !hosts.ContainsKey(host.View)) return;
                if (pickerClosedByPage.Contains(ev.Id))
                {
                    pickerClosedByPage.Remove(ev.Id);
                    sendReply = false;
                    return;
                }
                if (kind == Osmosis.LW_PICKER_SELECT)
                {
                    string[] rawLines = (ev.Text ?? "").Replace("\r", "").Split('\n');
                    var items = new List<string>();
                    var lineIndexes = new List<int>();
                    var visibleByLine = new Dictionary<int, int>();
                    int selectedVisible = -1;
                    for (int i = 0; i < rawLines.Length; i++)
                    {
                        string line = rawLines[i];
                        if (line.Length == 0) continue;
                        char marker = line[0];
                        string label = line.Substring(1);
                        if (marker == '#')
                        {
                            items.Add("— " + label + " —");
                            lineIndexes.Add(-1);
                            visibleByLine[i] = items.Count - 1;
                        }
                        else if (marker == '-')
                        {
                            items.Add("────────");
                            lineIndexes.Add(-1);
                            visibleByLine[i] = items.Count - 1;
                        }
                        else if (marker == '!')
                        {
                            items.Add(label);
                            lineIndexes.Add(-2);
                            visibleByLine[i] = items.Count - 1;
                        }
                        else
                        {
                            items.Add(label);
                            lineIndexes.Add(i);
                            visibleByLine[i] = items.Count - 1;
                            if (marker == '*') selectedVisible = items.Count - 1;
                        }
                    }
                    var list = new ListView { SelectionMode = ListViewSelectionMode.Single, Height = 320 };
                    foreach (var item in items) list.Items.Add(item);
                    if (selectedVisible >= 0) list.SelectedIndex = selectedVisible;
                    else
                    {
                        // Pick the first selectable item as default.
                        for (int i = 0; i < lineIndexes.Count; i++)
                        {
                            if (lineIndexes[i] >= 0) { list.SelectedIndex = i; break; }
                        }
                    }
                    var dialog = new ContentDialog
                    {
                        Title = "Choose",
                        Content = list,
                        PrimaryButtonText = "Select",
                        CloseButtonText = "Cancel"
                    };
                    activePickers[ev.Id] = dialog;
                    ContentDialogResult result = ContentDialogResult.None;
                    try { result = await dialog.ShowAsync(); } catch { }
                    activePickers.Remove(ev.Id);
                    if (pickerClosedByPage.Remove(ev.Id))
                    {
                        sendReply = false;
                        return;
                    }
                    if (result == ContentDialogResult.Primary && list.SelectedIndex >= 0 && list.SelectedIndex < lineIndexes.Count)
                    {
                        int lineIndex = lineIndexes[list.SelectedIndex];
                        if (lineIndex >= 0) replyValue = lineIndex.ToString(CultureInfo.InvariantCulture);
                    }
                }
                else if (kind == Osmosis.LW_PICKER_DATE)
                {
                    string[] typeParts = (ev.Text ?? "").Replace("\r", "").Split('\n');
                    string inputType = typeParts.Length > 0 ? typeParts[0].Trim().ToLowerInvariant() : "date";
                    string value = typeParts.Length > 1 ? typeParts[1].Trim() : "";
                    var stack = new StackPanel();
                    DatePicker datePicker = null;
                    TimePicker timePicker = null;
                    DateTime parsedDate = DateTime.Now;
                    TimeSpan parsedTime = DateTime.Now.TimeOfDay;
                    if (inputType == "time")
                    {
                        TimeSpan ts;
                        if (TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out ts)) parsedTime = ts;
                        timePicker = new TimePicker { Time = parsedTime, ClockIdentifier = "24HourClock" };
                        stack.Children.Add(timePicker);
                    }
                    else
                    {
                        DateTime dt;
                        if (inputType == "month" && DateTime.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) parsedDate = dt;
                        else if (inputType == "datetime-local" && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) parsedDate = dt;
                        else if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) parsedDate = DateTime.Now;
                        if (inputType == "datetime-local")
                        {
                            // TryParse above may update dt; use it.
                            parsedDate = dt;
                            parsedTime = dt.TimeOfDay;
                        }
                        else
                        {
                            parsedDate = dt;
                        }
                        datePicker = new DatePicker
                        {
                            Date = new DateTimeOffset(parsedDate.Year, parsedDate.Month, parsedDate.Day, 12, 0, 0, TimeSpan.Zero),
                            MinYear = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero),
                            MaxYear = new DateTimeOffset(2100, 12, 31, 0, 0, 0, TimeSpan.Zero)
                        };
                        stack.Children.Add(datePicker);
                        if (inputType == "datetime-local")
                        {
                            timePicker = new TimePicker { Time = parsedTime, ClockIdentifier = "24HourClock" };
                            stack.Children.Add(timePicker);
                        }
                    }
                    var dialog = new ContentDialog
                    {
                        Title = "Choose date",
                        Content = stack,
                        PrimaryButtonText = "OK",
                        CloseButtonText = "Cancel"
                    };
                    activePickers[ev.Id] = dialog;
                    ContentDialogResult result = ContentDialogResult.None;
                    try { result = await dialog.ShowAsync(); } catch { }
                    activePickers.Remove(ev.Id);
                    if (pickerClosedByPage.Remove(ev.Id))
                    {
                        sendReply = false;
                        return;
                    }
                    if (result == ContentDialogResult.Primary)
                    {
                        DateTime chosenDate = datePicker != null ? datePicker.Date.DateTime.Date : DateTime.Now.Date;
                        TimeSpan chosenTime = timePicker != null ? timePicker.Time : TimeSpan.Zero;
                        if (inputType == "time")
                        {
                            replyValue = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", (int)chosenTime.TotalHours % 24, chosenTime.Minutes);
                        }
                        else if (inputType == "month")
                        {
                            replyValue = chosenDate.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                        }
                        else if (inputType == "week")
                        {
                            replyValue = FormatIsoWeek(chosenDate);
                        }
                        else if (inputType == "datetime-local")
                        {
                            replyValue = chosenDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T" + string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", (int)chosenTime.TotalHours % 24, chosenTime.Minutes);
                        }
                        else
                        {
                            replyValue = chosenDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        }
                    }
                }
                else if (kind == Osmosis.LW_PICKER_COLOR)
                {
                    string initial = string.IsNullOrEmpty(ev.Text) ? "#000000" : ev.Text.Trim();
                    var stack = new StackPanel();
                    var preview = new Border { Height = 48, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(ParseColor(initial, Colors.Black)), Margin = new Thickness(0, 0, 0, 10) };
                    var box = new TextBox { Text = initial, MaxLength = 7 };
                    box.TextChanged += (s, a) =>
                    {
                        preview.Background = new SolidColorBrush(ParseColor(box.Text, Colors.Black));
                    };
                    stack.Children.Add(preview);
                    stack.Children.Add(box);
                    string[] suggestions = (ev.Text2 ?? "").Replace("\r", "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    var dialog = new ContentDialog
                    {
                        Title = "Choose colour",
                        Content = stack,
                        PrimaryButtonText = "OK",
                        CloseButtonText = "Cancel"
                    };
                    if (suggestions.Length > 0)
                    {
                        var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                        int rows = (suggestions.Length + 4) / 5;
                        for (int r = 0; r < rows; r++)
                        {
                            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                        }
                        for (int c = 0; c < 5; c++)
                        {
                            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        }
                        for (int i = 0; i < suggestions.Length && i < 25; i++)
                        {
                            string hex = suggestions[i].Trim();
                            var swatch = new Button
                            {
                                Background = new SolidColorBrush(ParseColor(hex, Colors.Gray)),
                                Tag = hex,
                                Margin = new Thickness(2),
                                MinWidth = 32,
                                MinHeight = 32,
                                HorizontalAlignment = HorizontalAlignment.Stretch,
                                VerticalAlignment = VerticalAlignment.Stretch
                            };
                            swatch.Click += (s, a) =>
                            {
                                string chosen = (string)((Button)s).Tag;
                                box.Text = chosen;
                                replyValue = chosen;
                                try { dialog.Hide(); } catch { }
                            };
                            Grid.SetRow(swatch, i / 5);
                            Grid.SetColumn(swatch, i % 5);
                            grid.Children.Add(swatch);
                        }
                        stack.Children.Add(grid);
                    }
                    activePickers[ev.Id] = dialog;
                    ContentDialogResult result = ContentDialogResult.None;
                    try { result = await dialog.ShowAsync(); } catch { }
                    activePickers.Remove(ev.Id);
                    if (pickerClosedByPage.Remove(ev.Id))
                    {
                        sendReply = false;
                        return;
                    }
                    if (result == ContentDialogResult.Primary)
                    {
                        string hex = (box.Text ?? "").Trim();
                        if (IsHexColor(hex))
                        {
                            if (hex.Length == 4) hex = "#" + hex[1] + hex[1] + hex[2] + hex[2] + hex[3] + hex[3];
                            replyValue = hex.ToLowerInvariant();
                        }
                    }
                }
                else
                {
                    sendReply = false;
                }
            }
            catch
            {
                sendReply = false;
            }
            finally
            {
                dialogGate.Release();
            }
            if (sendReply && host != null && host.View != IntPtr.Zero && hosts.ContainsKey(host.View))
            {
                try { Osmosis.lw_picker_reply(host.View, ev.Id, replyValue); } catch { }
            }
        }

        static string FormatIsoWeek(DateTime date)
        {
            var day = (int)date.DayOfWeek;
            if (day == 0) day = 7;
            DateTime thursday = date.AddDays(4 - day);
            int year = thursday.Year;
            int jan1Day = (int)new DateTime(year, 1, 1).DayOfWeek;
            if (jan1Day == 0) jan1Day = 7;
            int firstThursday = jan1Day <= 4 ? 1 + (4 - jan1Day) : 1 + (7 - jan1Day) + 4;
            DateTime firstThuDate = new DateTime(year, 1, firstThursday);
            if (thursday < firstThuDate) thursday = thursday.AddDays(7);
            int week = ((thursday - firstThuDate).Days / 7) + 1;
            return year.ToString("0000", CultureInfo.InvariantCulture) + "-W" + week.ToString("00", CultureInfo.InvariantCulture);
        }

        async void HandlePassword(ViewHost host, EngineEvent ev)
        {
            await dialogGate.WaitAsync();
            try
            {
                if (host == null || host.View == IntPtr.Zero || !hosts.ContainsKey(host.View)) return;
                var stack = new StackPanel();
                string site = string.IsNullOrEmpty(ev.Text) ? "this server" : ev.Text;
                stack.Children.Add(new TextBlock { Text = "Sign in to " + site, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
                if (!string.IsNullOrEmpty(ev.Text2))
                {
                    stack.Children.Add(new TextBlock { Text = ev.Text2, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Colors.Gray), Margin = new Thickness(0, 0, 0, 8) });
                }
                if (ev.Number > 0)
                {
                    stack.Children.Add(new TextBlock { Text = "The previous sign-in attempt was refused.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
                }
                var user = new TextBox { Header = "User name" };
                var pass = new PasswordBox { Header = "Password" };
                stack.Children.Add(user);
                stack.Children.Add(pass);
                var dialog = new ContentDialog
                {
                    Title = "Sign in",
                    Content = stack,
                    PrimaryButtonText = "Sign in",
                    CloseButtonText = "Cancel"
                };
                ContentDialogResult result = ContentDialogResult.None;
                try { result = await dialog.ShowAsync(); } catch { }
                if (host.View == IntPtr.Zero || !hosts.ContainsKey(host.View)) return;
                if (result == ContentDialogResult.Primary)
                {
                    try { Osmosis.lw_password_reply(host.View, ev.Id, user.Text ?? "", pass.Password ?? ""); } catch { }
                }
                else
                {
                    try { Osmosis.lw_password_reply(host.View, ev.Id, null, null); } catch { }
                }
            }
            catch { }
            finally
            {
                dialogGate.Release();
            }
        }

        async void HandlePermission(ViewHost host, EngineEvent ev)
        {
            await dialogGate.WaitAsync();
            try
            {
                if (host == null || host.View == IntPtr.Zero || !hosts.ContainsKey(host.View)) return;
                string site = string.IsNullOrEmpty(ev.Text) ? "This site" : ev.Text;
                string question;
                if (ev.Number == Osmosis.LW_PERMISSION_GEOLOCATION)
                {
                    question = site + " wants to know your location.";
                }
                else
                {
                    question = site + " wants to send you notifications.";
                }
                var dialog = new ContentDialog
                {
                    Title = "Permission",
                    Content = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
                    PrimaryButtonText = "Allow",
                    CloseButtonText = "Don't allow"
                };
                ContentDialogResult result = ContentDialogResult.None;
                try { result = await dialog.ShowAsync(); } catch { }
                if (host.View == IntPtr.Zero || !hosts.ContainsKey(host.View)) return;
                int allowed = result == ContentDialogResult.Primary ? 1 : 0;
                try { Osmosis.lw_permission_reply(host.View, ev.Id, allowed); } catch { }
            }
            catch { }
            finally
            {
                dialogGate.Release();
            }
        }

        // ---- popup windows (window.open / sign-in flows) ----

        static bool IsXDomainUrl(string url)
        {
            try
            {
                var uri = new Uri(url);
                string host = uri.Host.ToLowerInvariant();
                return host == "x.com" || host.EndsWith(".x.com") || host == "twitter.com" || host.EndsWith(".twitter.com");
            }
            catch { return false; }
        }

        bool browserSignInPending;
        DateTime lastBrowserLaunch;

        static bool TryGoogleAccountUri(string url, out Uri uri)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == "https" &&
                uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) && uri.Host.Equals("accounts.google.com", StringComparison.OrdinalIgnoreCase);
        }

        async void OpenGoogleSignInInBrowser(Uri login)
        {
            if (browserSignInPending && (DateTime.UtcNow - lastBrowserLaunch).TotalSeconds < 2) return;
            lastBrowserLaunch = DateTime.UtcNow;
            browserSignInPending = true;
            // Preserve the URL supplied by X, including its OAuth parameters. Never log it.
            try
            {
                var options = new LauncherOptions { IgnoreAppUriHandlers = true };
                if (await Launcher.QueryUriSupportAsync(login, LaunchQuerySupportType.Uri) == LaunchQuerySupportStatus.Available &&
                    await Launcher.LaunchUriAsync(login, options))
                {
                    Log.Immediate("window", "Google sign-in launch accepted");
                    return;
                }
            }
            catch (Exception ex) { Log.Write("window", "Browser launch failed " + ex.HResult); }
            browserSignInPending = false;
            try
            {
                await new ContentDialog {
                    Title = "Couldn’t open the browser",
                    Content = "Windows could not open Google sign-in. Return to X and try again.",
                    PrimaryButtonText = "OK"
                }.ShowAsync();
            }
            catch (Exception ex) { Log.Write("window", "Browser prompt failed " + ex.HResult); }
        }

        void HandleNewWindow(ViewHost opener, EngineEvent ev)
        {
            string url = ev.Text ?? "";
            Log.Write("window", "new window number=" + ev.Number + " id=" + ev.Id + " opener=" + (opener == null ? "null" : (opener.IsPopup ? "popup" : "main")));
            Uri googleLogin;
            if (opener != null && IsXDomainUrl(opener.Url) && TryGoogleAccountUri(url, out googleLogin))
            {
                if (ev.Number == 1)
                    Osmosis.lw_window_reply(opener.View, ev.Id, IntPtr.Zero, 0, 0, 1f);
                OpenGoogleSignInInBrowser(googleLogin);
                return;
            }
            if (ev.Number == 0)
            {
                if (string.IsNullOrEmpty(url)) return;
                if (IsXDomainUrl(url))
                {
                    Log.Write("window", "same-view x url");
                    try { Osmosis.lw_view_load_url(opener.View, url); } catch (Exception ex) { Log.Error("window", "same-view load", ex); }
                }
                else
                {
                    Log.Write("window", "external url");
                    OpenExternalUrl(url);
                }
                return;
            }
            CreatePopup(opener, ev.Id, url);
        }

        void CreatePopup(ViewHost opener, int requestId, string url)
        {
            if (opener == null || opener.View == IntPtr.Zero)
            {
                Log.Write("window", "popup requested without opener");
                return;
            }
            double w = Root.ActualWidth > 1 ? Root.ActualWidth : Window.Current.Bounds.Width;
            double h = Root.ActualHeight > 1 ? Root.ActualHeight : Window.Current.Bounds.Height;

            var overlay = new Grid { Background = new SolidColorBrush(Colors.Black), ManipulationMode = ManipulationModes.None };
            var panel = new SwapChainPanel { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ManipulationMode = ManipulationModes.None };
            overlay.Children.Add(panel);
            PopupLayer.Children.Add(overlay);

            ViewHost top = popups.Count > 0 ? popups[popups.Count - 1] : main;
            if (top != null && top.View != IntPtr.Zero)
            {
                try { Osmosis.lw_view_set_visible(top.View, 0); } catch { }
            }

            IntPtr panelPtr = Marshal.GetIUnknownForObject(panel);
            IntPtr view;
            try
            {
                view = Osmosis.lw_window_reply(opener.View, requestId, panelPtr, Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)), displayScale);
            }
            finally
            {
                Marshal.Release(panelPtr);
            }
            Log.Write("window", "popup reply view=" + view + " size=" + Math.Round(w) + "x" + Math.Round(h));
            if (view == IntPtr.Zero)
            {
                try { PopupLayer.Children.Remove(overlay); } catch { }
                if (top != null && top.View != IntPtr.Zero)
                {
                    try { Osmosis.lw_view_set_visible(top.View, 1); } catch { }
                }
                if (!string.IsNullOrEmpty(url))
                {
                    if (IsXDomainUrl(url)) { try { Osmosis.lw_view_load_url(opener.View, url); } catch { } }
                    else OpenExternalUrl(url);
                }
                return;
            }

            var host = new ViewHost
            {
                View = view,
                Surface = panel,
                Overlay = overlay,
                IsPopup = true,
                AuthFlow = LooksLikeAuthUrl(url)
            };
            host.Input = new InputController(panel, () => host.View);
            hosts[view] = host;
            popups.Add(host);
            host.Input.Attach();
            try
            {
                Osmosis.lw_view_set_user_agent(view, MobileUserAgent);
                Osmosis.lw_view_set_visible(view, 1);
            }
            catch { }
        }

        void ClosePopup(ViewHost host)
        {
            if (host == null || !host.IsPopup) return;
            Log.Write("window", "close popup view=" + host.View + " authFlow=" + host.AuthFlow);
            if (!popups.Remove(host)) return;
            if (inputHost == host)
            {
                BlurInput();
                inputHost = null;
            }
            hosts.Remove(host.View);
            try { if (host.Input != null) host.Input.Dispose(); } catch { }
            try { if (host.Overlay != null) PopupLayer.Children.Remove(host.Overlay); } catch { }
            IntPtr old = host.View;
            host.View = IntPtr.Zero;
            try { Osmosis.lw_view_destroy(old); } catch { }

            if (popups.Count > 0)
            {
                ViewHost next = popups[popups.Count - 1];
                if (next.View != IntPtr.Zero)
                {
                    try { Osmosis.lw_view_set_visible(next.View, 1); } catch { }
                    next.ResizeAt = DateTime.UtcNow.AddMilliseconds(40);
                }
            }
            else if (main != null && main.View != IntPtr.Zero)
            {
                try { Osmosis.lw_view_set_visible(main.View, 1); } catch { }
                main.ResizeAt = DateTime.UtcNow.AddMilliseconds(40);
                if (host.AuthFlow)
                {
                    main.NeedProbe = true;
                    main.NextProbeAt = DateTime.UtcNow;
                    if (main.SignedOut)
                    {
                        try { Osmosis.lw_view_load_url(main.View, HomeUrl); } catch { }
                    }
                    if (splashActive && !splashRevealing && !revealFading)
                    {
                        splashStart = DateTime.UtcNow;
                    }
                }
            }
        }

        async void OpenExternalUrl(string url)
        {
            try
            {
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return;
                if (uri.Scheme != "http" && uri.Scheme != "https" && uri.Scheme != "mailto" && uri.Scheme != "tel")
                {
                    Log.Write("window", "Skipped unsupported external link");
                    return;
                }
                bool ok = await Launcher.LaunchUriAsync(uri);
                Log.Write("window", "external launch ok=" + ok);
            }
            catch (Exception ex)
            {
                Log.Error("window", "external launch", ex);
            }
        }
    }
}
