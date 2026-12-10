using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace PulseMonitor
{
    /// <summary>
    /// Persists the all-time network totals so they survive application restarts.
    /// File format is deliberately simple (key=value) to avoid extra dependencies.
    /// </summary>
    public sealed class NetworkTotalsStore
    {
        private readonly object _sync = new object();
        private readonly string _path;
        private long _down;
        private long _up;

        public long Down { get { lock (_sync) return _down; } }
        public long Up { get { lock (_sync) return _up; } }
        public string Path { get { return _path; } }

        public NetworkTotalsStore()
        {
            _path = System.IO.Path.Combine(ResolveDirectory(), "network_totals.txt");
            Load();
        }

        public void Save(long down, long up)
        {
            if (down < 0) down = 0;
            if (up < 0) up = 0;
            lock (_sync)
            {
                // Keep _down/_up as the load-time baseline.  The caller always passes
                // baseline + current-session counters, so updating the baseline here
                // would double-count the running session on the next save.
                try
                {
                    string dir = System.IO.Path.GetDirectoryName(_path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    string tmp = _path + ".tmp";
                    var sb = new StringBuilder();
                    sb.AppendLine("# Pulse 网络累计流量（关闭程序后保留）");
                    sb.AppendLine("version=1");
                    sb.AppendLine("down=" + down.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("up=" + up.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("updated=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
                    if (File.Exists(_path)) File.Delete(_path);
                    File.Move(tmp, _path);
                }
                catch { }
            }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_path)) return;
                string[] lines = File.ReadAllLines(_path, Encoding.UTF8);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    long v;
                    if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) continue;
                    if (v < 0) v = 0;
                    if (string.Equals(key, "down", StringComparison.OrdinalIgnoreCase)) _down = v;
                    else if (string.Equals(key, "up", StringComparison.OrdinalIgnoreCase)) _up = v;
                }
            }
            catch { }
        }

        public static string ResolveDirectory()
        {
            try
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PulseData");
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PulseData");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }
    }
}
