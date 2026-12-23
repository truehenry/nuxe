using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace NuXe
{
    // Development-only runtime switches fetched from a local HTTP server so the
    // login page freeze can be diagnosed on the device without rebuilding.
    // If the server is unreachable, all defaults preserve normal behaviour.
    internal static class DebugConfig
    {
        const string ConfigUrl = "http://192.168.1.100:8765/nuxe.json";

        public static bool Loaded;
        public static string StartUrl = "";
        public static bool EnableDiag = true;
        public static bool EnableTheme = true;
        public static bool EnableViewport = true;
        public static bool EnableProbe = true;
        public static bool EnableTrace = true;
        public static bool EnableScroll = true;
        public static bool EnablePing = false;
        public static int DiagDelaySec = 2;
        public static string FontMode = "";
        public static bool BlockGsi = false;
        public static string ExtraCss = "";
        public static string ExtraJs = "";
        public static string TypeText = "";
        public static bool AutoEnter = false;

        static string GetString(JsonObject o, string key, string fallback)
        {
            try
            {
                IJsonValue v;
                if (o.TryGetValue(key, out v) && v.ValueType == JsonValueType.String) return v.GetString();
            }
            catch { }
            return fallback;
        }

        static bool GetBool(JsonObject o, string key, bool fallback)
        {
            try
            {
                IJsonValue v;
                if (o.TryGetValue(key, out v))
                {
                    if (v.ValueType == JsonValueType.Boolean) return v.GetBoolean();
                    if (v.ValueType == JsonValueType.Number) return v.GetNumber() != 0;
                    if (v.ValueType == JsonValueType.String)
                    {
                        string s = v.GetString().ToLowerInvariant();
                        return s == "1" || s == "true" || s == "yes" || s == "on";
                    }
                }
            }
            catch { }
            return fallback;
        }

        static int GetInt(JsonObject o, string key, int fallback)
        {
            try
            {
                IJsonValue v;
                if (o.TryGetValue(key, out v) && v.ValueType == JsonValueType.Number) return (int)v.GetNumber();
            }
            catch { }
            return fallback;
        }

        static Task loadTask;

        public static Task LoadAsync()
        {
            if (loadTask == null) loadTask = LoadCoreAsync();
            return loadTask;
        }

        static async Task LoadCoreAsync()
        {
            Loaded = true;
            string url = ConfigUrl + "?t=" + DateTime.UtcNow.Ticks.ToString();
            try
            {
                var filter = new Windows.Web.Http.Filters.HttpBaseProtocolFilter();
                filter.UseProxy = false;
                filter.CacheControl.ReadBehavior = Windows.Web.Http.Filters.HttpCacheReadBehavior.NoCache;
                var http = new HttpClient(filter);
                var cts = new CancellationTokenSource();
                cts.CancelAfter(3000);
                string text = await http.GetStringAsync(new Uri(url)).AsTask(cts.Token);
                try { http.Dispose(); } catch { }
                Log.Immediate("cfg", "fetched " + url + " bytes=" + (text == null ? 0 : text.Length));
                var o = JsonObject.Parse(text);
                StartUrl = GetString(o, "startUrl", StartUrl);
                EnableDiag = GetBool(o, "diag", EnableDiag);
                EnableTheme = GetBool(o, "theme", EnableTheme);
                EnableViewport = GetBool(o, "viewport", EnableViewport);
                EnableProbe = GetBool(o, "probe", EnableProbe);
                EnableTrace = GetBool(o, "trace", EnableTrace);
                EnableScroll = GetBool(o, "scroll", EnableScroll);
                EnablePing = GetBool(o, "ping", EnablePing);
                DiagDelaySec = Math.Max(0, GetInt(o, "diagDelaySec", DiagDelaySec));
                FontMode = GetString(o, "fontMode", FontMode);
                BlockGsi = GetBool(o, "blockGsi", BlockGsi);
                ExtraCss = GetString(o, "extraCss", ExtraCss);
                ExtraJs = GetString(o, "extraJs", ExtraJs);
                TypeText = GetString(o, "typeText", TypeText);
                AutoEnter = GetBool(o, "autoEnter", AutoEnter);
            }
            catch (Exception ex)
            {
                Log.Immediate("cfg", "fetch failed: " + ex.GetType().Name + ": " + ex.Message + " hr=" + ex.HResult + (ex.InnerException != null ? " inner=" + ex.InnerException.GetType().Name + ":" + ex.InnerException.Message : ""));
            }
            Log.Immediate("cfg", "startUrl=" + (string.IsNullOrEmpty(StartUrl) ? "(default)" : StartUrl) +
                " diag=" + EnableDiag + " theme=" + EnableTheme + " viewport=" + EnableViewport +
                " probe=" + EnableProbe + " trace=" + EnableTrace + " scroll=" + EnableScroll + " ping=" + EnablePing +
                " diagDelaySec=" + DiagDelaySec + " fontMode=" + (string.IsNullOrEmpty(FontMode) ? "(default)" : FontMode) +
                " blockGsi=" + BlockGsi + " extraCss=" + (string.IsNullOrEmpty(ExtraCss) ? 0 : ExtraCss.Length) +
                " extraJs=" + (string.IsNullOrEmpty(ExtraJs) ? 0 : ExtraJs.Length) +
                " typeText=" + (string.IsNullOrEmpty(TypeText) ? "(none)" : TypeText.Length.ToString()) +
                " autoEnter=" + AutoEnter);
        }
    }
}
