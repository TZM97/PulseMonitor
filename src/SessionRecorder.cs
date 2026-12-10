using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PulseMonitor
{
    public sealed class SessionRecorder
    {
        private sealed class Row
        {
            public DateTime Time;
            public double Cpu;
            public double Gpu;
            public double Ram;
            public double Down;
            public double Up;
            public long TotalDown;
            public long TotalUp;
            public int Processes;
        }

        private readonly List<Row> _rows = new List<Row>();
        private readonly DateTime _start = DateTime.Now;
        private SystemSnapshot _last;
        private DateTime _lastRowTime = DateTime.MinValue;

        public void Add(SystemSnapshot snapshot)
        {
            if (snapshot == null) return;
            _last = snapshot;
            if (_rows.Count == 0 && snapshot.CpuPercent <= 0.01 && snapshot.GpuPercent <= 0.01) return;
            if (_lastRowTime != DateTime.MinValue && (DateTime.Now - _lastRowTime).TotalSeconds < 1.0) return;
            _lastRowTime = DateTime.Now;

            var row = new Row();
            row.Time = DateTime.Now;
            row.Cpu = snapshot.CpuPercent;
            row.Gpu = snapshot.GpuPercent;
            row.Ram = snapshot.RamPercent;
            row.Down = snapshot.DownRate;
            row.Up = snapshot.UpRate;
            row.TotalDown = snapshot.TotalDown;
            row.TotalUp = snapshot.TotalUp;
            row.Processes = snapshot.ProcessCount;
            _rows.Add(row);
        }

        public string Save()
        {
            string dir = ResolveDirectory();
            string stamp = _start.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string csvPath = Path.Combine(dir, "session_" + stamp + ".csv");
            string summaryPath = Path.Combine(dir, "session_" + stamp + ".txt");

            var utf8 = new UTF8Encoding(true);
            using (var writer = new StreamWriter(csvPath, false, utf8))
            {
                writer.WriteLine("时间,CPU占用%,GPU占用%,内存占用%,下载B/s,上传B/s,累计下载Bytes,累计上传Bytes,进程数");
                for (int i = 0; i < _rows.Count; i++)
                {
                    var r = _rows[i];
                    writer.WriteLine(string.Join(",",
                        r.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                        r.Cpu.ToString("0.0", CultureInfo.InvariantCulture),
                        r.Gpu.ToString("0.0", CultureInfo.InvariantCulture),
                        r.Ram.ToString("0.0", CultureInfo.InvariantCulture),
                        r.Down.ToString("0", CultureInfo.InvariantCulture),
                        r.Up.ToString("0", CultureInfo.InvariantCulture),
                        r.TotalDown.ToString(CultureInfo.InvariantCulture),
                        r.TotalUp.ToString(CultureInfo.InvariantCulture),
                        r.Processes.ToString(CultureInfo.InvariantCulture)));
                }
            }

            string summary = BuildSummary(csvPath);
            File.WriteAllText(summaryPath, summary, utf8);
            try { File.WriteAllText(Path.Combine(dir, "latest_session.txt"), summary, utf8); }
            catch { }
            return summaryPath;
        }

        private string BuildSummary(string csvPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Pulse 性能监视器 · 会话记录");
            sb.AppendLine("========================================");
            sb.AppendLine("开始时间 : " + _start.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture));
            sb.AppendLine("结束时间 : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture));
            sb.AppendLine("记录点数 : " + _rows.Count.ToString(CultureInfo.CurrentCulture));
            // Only the file name is recorded: the previous full path exposed the
            // local user name and folder layout when a summary was shared.
            sb.AppendLine("数据文件 : " + Path.GetFileName(csvPath) + "（与本摘要同目录）");
            sb.AppendLine();

            if (_rows.Count > 0)
            {
                double cpuSum = 0, gpuSum = 0, ramSum = 0;
                double cpuMax = 0, gpuMax = 0, ramMax = 0;
                for (int i = 0; i < _rows.Count; i++)
                {
                    var r = _rows[i];
                    cpuSum += r.Cpu; gpuSum += r.Gpu; ramSum += r.Ram;
                    if (r.Cpu > cpuMax) cpuMax = r.Cpu;
                    if (r.Gpu > gpuMax) gpuMax = r.Gpu;
                    if (r.Ram > ramMax) ramMax = r.Ram;
                }
                sb.AppendLine(string.Format(CultureInfo.CurrentCulture,
                    "CPU  平均 {0:0.0}% / 峰值 {1:0.0}%", cpuSum / _rows.Count, cpuMax));
                sb.AppendLine(string.Format(CultureInfo.CurrentCulture,
                    "GPU  平均 {0:0.0}% / 峰值 {1:0.0}%", gpuSum / _rows.Count, gpuMax));
                sb.AppendLine(string.Format(CultureInfo.CurrentCulture,
                    "内存 平均 {0:0.0}% / 峰值 {1:0.0}%", ramSum / _rows.Count, ramMax));
            }

            if (_last != null)
            {
                sb.AppendLine();
                sb.AppendLine("累计下载 : " + RateFormatter.FormatBytes(_last.TotalDown) + "  （含历史记录）");
                sb.AppendLine("累计上传 : " + RateFormatter.FormatBytes(_last.TotalUp) + "  （含历史记录）");
                sb.AppendLine("本次下载 : " + RateFormatter.FormatBytes(_last.SessionDown));
                sb.AppendLine("本次上传 : " + RateFormatter.FormatBytes(_last.SessionUp));
                sb.AppendLine("系统信息 : " + _last.OsName);
                sb.AppendLine("处理器   : " + _last.CpuName);
                sb.AppendLine("显卡     : " + _last.GpuName);
                sb.AppendLine("运行时间 : " + _last.Uptime);
                sb.AppendLine();

                var top = _last.Processes == null
                    ? new List<ProcessSample>()
                    : new List<ProcessSample>(_last.Processes);
                top.Sort(delegate(ProcessSample a, ProcessSample b) { return b.MemoryBytes.CompareTo(a.MemoryBytes); });
                sb.AppendLine("内存占用前 15 的进程：");
                sb.AppendLine("名称\tPID\tCPU%\t内存");
                int count = Math.Min(15, top.Count);
                for (int i = 0; i < count; i++)
                {
                    var p = top[i];
                    sb.AppendLine(string.Format(CultureInfo.CurrentCulture,
                        "{0}\t{1}\t{2:0.0}\t{3}",
                        p.Name, p.Pid, p.Cpu, RateFormatter.FormatBytes(p.MemoryBytes)));
                }

                top.Sort(delegate(ProcessSample a, ProcessSample b) { return b.Cpu.CompareTo(a.Cpu); });
                sb.AppendLine();
                sb.AppendLine("CPU 占用前 10 的进程：");
                sb.AppendLine("名称\tPID\tCPU%\tGPU%");
                count = Math.Min(10, top.Count);
                for (int i = 0; i < count; i++)
                {
                    var p = top[i];
                    sb.AppendLine(string.Format(CultureInfo.CurrentCulture,
                        "{0}\t{1}\t{2:0.0}\t{3:0.0}",
                        p.Name, p.Pid, p.Cpu, p.Gpu));
                }
            }

            sb.AppendLine();
            sb.AppendLine("提示：CSV 可用 Excel / WPS 直接打开。");
            return sb.ToString();
        }

        private static string ResolveDirectory()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string dir = Path.Combine(baseDir, "PulseData");
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PulseData");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }
    }
}
