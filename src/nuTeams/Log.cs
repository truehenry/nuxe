using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;
using Windows.Storage;

namespace NuTeams
{
    /// <summary>
    /// Small on-device diagnostic log written to LocalState\logs\nuTeams.log.
    /// Engine callbacks and UI code enqueue lines; the UI timer flushes them so the
    /// engine thread never blocks on storage. Fatal errors write synchronously.
    /// </summary>
    internal static class Log
    {
        const int MaxQueued = 4000;
        const long MaxFileBytes = 1024 * 1024;

        static readonly object gate = new object();
        static readonly ConcurrentQueue<string> queue = new ConcurrentQueue<string>();
        static string logDirectory;
        static string logPath;
        static bool ready;
        static int queued;
        static int dropped;

        public static string FilePath
        {
            get { return logPath ?? ""; }
        }

        public static void Init()
        {
            lock (gate)
            {
                if (ready) return;
                try
                {
                    string root = ApplicationData.Current.LocalFolder.Path;
                    logDirectory = Path.Combine(root, "logs");
                    Directory.CreateDirectory(logDirectory);
                    logPath = Path.Combine(logDirectory, "nuTeams.log");
                    try
                    {
                        var info = new FileInfo(logPath);
                        if (info.Exists && info.Length > MaxFileBytes)
                        {
                            string old = Path.Combine(logDirectory, "nuTeams.old.log");
                            try { if (File.Exists(old)) File.Delete(old); } catch { }
                            try { File.Move(logPath, old); } catch { }
                        }
                    }
                    catch { }
                    ready = true;
                }
                catch
                {
                    ready = false;
                }
            }
        }

        static string Line(string category, string message)
        {
            return "[" + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff") + "Z] [" + category + "] " + (message ?? "");
        }

        public static void Write(string category, string message)
        {
            try
            {
                string line = Line(category, message);
                System.Diagnostics.Debug.WriteLine(line);
                if (Interlocked.Increment(ref queued) > MaxQueued)
                {
                    Interlocked.Decrement(ref queued);
                    Interlocked.Increment(ref dropped);
                    return;
                }
                queue.Enqueue(line);
            }
            catch { }
        }

        /// <summary>Writes queued lines in batches; called from the UI timer.</summary>
        public static void Flush()
        {
            if (!ready) Init();
            if (!ready) return;
            try
            {
                StringBuilder sb = new StringBuilder();
                string line;
                int count = 0;
                while (count < 400 && queue.TryDequeue(out line))
                {
                    Interlocked.Decrement(ref queued);
                    sb.Append(line).Append("\r\n");
                    count++;
                }
                int lost = Interlocked.Exchange(ref dropped, 0);
                if (lost > 0)
                {
                    sb.Insert(0, Line("log", "dropped " + lost + " lines") + "\r\n");
                }
                if (sb.Length == 0) return;
                lock (gate)
                {
                    File.AppendAllText(logPath, sb.ToString(), Encoding.UTF8);
                }
            }
            catch { }
        }

        /// <summary>Synchronous write for fatal errors and startup milestones.</summary>
        public static void Immediate(string category, string message)
        {
            Init();
            try
            {
                string line = Line(category, message);
                System.Diagnostics.Debug.WriteLine(line);
                lock (gate)
                {
                    if (ready) File.AppendAllText(logPath, line + "\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }

        public static void Error(string category, string context, System.Exception ex)
        {
            if (ex == null)
            {
                Write(category, context);
                return;
            }
            Write(category, context + ": " + ex.GetType().FullName + ": " + ex.Message + "\r\n" + ex.StackTrace);
            System.Exception inner = ex.InnerException;
            int depth = 0;
            while (inner != null && depth < 4)
            {
                Write(category, " inner: " + inner.GetType().FullName + ": " + inner.Message + "\r\n" + inner.StackTrace);
                inner = inner.InnerException;
                depth++;
            }
        }

        public static string Trim(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (value.Length <= max) return value;
            return value.Substring(0, max) + "...";
        }
    }
}
