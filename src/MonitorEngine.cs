using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace PulseMonitor
{
    public sealed class MonitorEngine : IDisposable
    {
        private sealed class CpuState
        {
            public TimeSpan Total;
            public DateTime At;
        }

        private readonly GpuCounter _gpu;
        private readonly SystemNetwork _network;
        private readonly NetworkMonitor _etw;
        private readonly PeripheralMonitor _peripherals;
        private readonly NetworkTotalsStore _totals;
        private readonly object _sync = new object();
        private readonly Dictionary<int, CpuState> _cpuStates = new Dictionary<int, CpuState>();
        private readonly Dictionary<int, NetTotals> _lastNet = new Dictionary<int, NetTotals>();
        private readonly Dictionary<int, string> _pathCache = new Dictionary<int, string>();

        private Thread _thread;
        private volatile bool _stop;
        private DateTime _lastSample = DateTime.MinValue;
        private ulong _lastIdle;
        private ulong _lastKernel;
        private ulong _lastUser;
        private bool _cpuPrimed;
        private bool _disposed;
        private bool _elevated;
        private string _osName = "Windows";
        private string _cpuName = "处理器";
        private string _cpuFrequency = "";
        private bool _systemInfoLoaded;
        private GpuSample _gpuCache;
        private DateTime _gpuTime = DateTime.MinValue;
        private List<ProcessSample> _processCache;
        private DateTime _processTime = DateTime.MinValue;
        private DateTime _lastTotalsSave = DateTime.MinValue;

        public bool IsElevated { get { return _elevated; } }

        public event Action<SystemSnapshot> Updated;

        public MonitorEngine()
        {
            _elevated = CheckElevated();
            _gpu = new GpuCounter();
            _totals = new NetworkTotalsStore();
            _network = new SystemNetwork();
            _etw = new NetworkMonitor();
            _peripherals = new PeripheralMonitor();
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "PulseMonitor.Engine";
            _thread.Start();
        }

        private void Loop()
        {
            try { _etw.Start(); }
            catch { }

            while (!_stop)
            {
                var watch = Stopwatch.StartNew();
                SystemSnapshot snapshot = null;
                try { snapshot = Sample(); }
                catch { }
                if (snapshot != null)
                {
                    var handler = Updated;
                    if (handler != null)
                    {
                        try { handler(snapshot); }
                        catch { }
                    }
                }
                int wait = 1000 - (int)watch.ElapsedMilliseconds;
                if (wait < 50) wait = 50;
                for (int i = 0; i < wait / 50 && !_stop; i++) Thread.Sleep(50);
            }
        }

        private SystemSnapshot Sample()
        {
            var now = DateTime.UtcNow;
            double elapsed = _lastSample == DateTime.MinValue ? 1.0 : (now - _lastSample).TotalSeconds;
            if (elapsed <= 0.05) elapsed = 1.0;
            _lastSample = now;

            if (!_systemInfoLoaded) LoadSystemInfo();

            double cpu = ReadSystemCpu();
            double ramUsed, ramTotal, ramPercent;
            Native.GetMemory(out ramUsed, out ramTotal, out ramPercent);
            bool gpuUpdated = _gpuCache == null || (now - _gpuTime).TotalSeconds >= 2.0;
            if (gpuUpdated)
            {
                _gpuCache = _gpu.Sample();
                _gpuTime = now;
            }
            var gpu = _gpuCache;

            double down, up;
            _network.Sample(elapsed, out down, out up);
            var etwTotals = _etw.IsActive ? _etw.GetSnapshot() : null;

            bool processesUpdated = _processCache == null || (now - _processTime).TotalSeconds >= 2.0;
            if (processesUpdated)
            {
                double processElapsed = _processTime == DateTime.MinValue ? 1.0 : (now - _processTime).TotalSeconds;
                _processCache = ReadProcesses(processElapsed, ramTotal, gpu, etwTotals);
                _processTime = now;
            }
            var processes = _processCache;
            var peripherals = ReadPeripherals();

            var snap = new SystemSnapshot();
            snap.CpuPercent = Clamp(cpu, 0, 100);
            snap.GpuPercent = Clamp(gpu.Percent, 0, 100);
            snap.RamPercent = Clamp(ramPercent, 0, 100);
            snap.RamUsed = ramUsed;
            snap.RamTotal = ramTotal;
            snap.GpuMemUsed = gpu.MemoryUsed;
            snap.GpuMemTotal = gpu.MemoryTotal;
            snap.GpuName = gpu.Name;
            snap.DownRate = down;
            snap.UpRate = up;
            snap.SessionDown = _network.TotalRx;
            snap.SessionUp = _network.TotalTx;
            snap.TotalDown = _network.TotalRx + _totals.Down;
            snap.TotalUp = _network.TotalTx + _totals.Up;

            if ((now - _lastTotalsSave).TotalSeconds >= 30)
            {
                _totals.Save(snap.TotalDown, snap.TotalUp);
                _lastTotalsSave = now;
            }
            snap.CpuName = _cpuName;
            snap.CpuFrequency = _cpuFrequency;
            snap.OsName = _osName;
            snap.Uptime = FormatUptime(Native.GetTickCount64());
            snap.Processes = processes;
            snap.ProcessCount = processes.Count;
            snap.ProcessesUpdated = processesUpdated;
            snap.Keyboard = peripherals[0];
            snap.Mouse = peripherals[1];
            snap.NetworkActive = _etw.IsActive;
            snap.NetworkError = _etw.Error;
            snap.IsElevated = _elevated;
            return snap;
        }

        private List<ProcessSample> ReadProcesses(double elapsed, double totalRam, GpuSample gpu, Dictionary<int, NetTotals> etw)
        {
            var result = new List<ProcessSample>();
            var seen = new HashSet<int>();
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return result; }

            foreach (var p in all)
            {
                try
                {
                    int pid = p.Id;
                    if (pid == 0) { }
                    seen.Add(pid);

                    string name = null;
                    try { name = p.ProcessName; } catch { }
                    if (string.IsNullOrEmpty(name)) name = "PID " + pid;

                    bool denied = false;
                    TimeSpan totalCpu = TimeSpan.Zero;
                    try { totalCpu = p.TotalProcessorTime; } catch { denied = true; }

                    long memory = 0;
                    try { memory = p.WorkingSet64; } catch { denied = true; }

                    double cpu = 0;
                    CpuState state;
                    if (_cpuStates.TryGetValue(pid, out state))
                    {
                        double seconds = (DateTime.UtcNow - state.At).TotalSeconds;
                        if (seconds > 0.02)
                        {
                            double delta = (totalCpu - state.Total).TotalMilliseconds / 1000.0;
                            cpu = delta / (seconds * Environment.ProcessorCount) * 100.0;
                        }
                    }
                    else
                    {
                        state = new CpuState();
                        _cpuStates[pid] = state;
                    }
                    state.Total = totalCpu;
                    state.At = DateTime.UtcNow;

                    double gpuPercent = 0;
                    if (gpu != null && gpu.Processes.Count > 0) gpu.Processes.TryGetValue(pid, out gpuPercent);

                    var s = new ProcessSample();
                    s.Pid = pid;
                    s.Name = name;
                    s.Cpu = Clamp(cpu, 0, 100);
                    s.Gpu = Clamp(gpuPercent, 0, 100);
                    s.MemoryBytes = memory;
                    s.MemoryPercent = totalRam > 0 ? memory / totalRam * 100.0 : 0;
                    s.Status = pid == 0 ? "系统" : (denied ? "受限" : "运行中");
                    s.AccessDenied = denied;
                    s.NetworkValid = _etw.IsActive;

                    string imagePath;
                    if (!_pathCache.TryGetValue(pid, out imagePath))
                    {
                        imagePath = Native.TryGetProcessPath(pid);
                        _pathCache[pid] = imagePath;
                    }
                    s.Path = imagePath;

                    if (etw != null)
                    {
                        NetTotals current;
                        if (etw.TryGetValue(pid, out current))
                        {
                            NetTotals previous;
                            if (_lastNet.TryGetValue(pid, out previous))
                            {
                                long drx = current.Rx - previous.Rx;
                                long dtx = current.Tx - previous.Tx;
                                if (drx < 0) drx = 0;
                                if (dtx < 0) dtx = 0;
                                s.DownRate = drx / elapsed;
                                s.UpRate = dtx / elapsed;
                            }
                            _lastNet[pid] = new NetTotals { Rx = current.Rx, Tx = current.Tx };
                        }
                    }

                    result.Add(s);
                }
                catch { }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }

            if (_cpuStates.Count > 512)
            {
                var remove = new List<int>();
                foreach (int pid in _cpuStates.Keys) if (!seen.Contains(pid)) remove.Add(pid);
                foreach (int pid in remove) _cpuStates.Remove(pid);
            }
            if (_lastNet.Count > 512)
            {
                var remove = new List<int>();
                foreach (int pid in _lastNet.Keys) if (!seen.Contains(pid)) remove.Add(pid);
                foreach (int pid in remove) _lastNet.Remove(pid);
            }
            if (_pathCache.Count > 512)
            {
                var remove = new List<int>();
                foreach (int pid in _pathCache.Keys) if (!seen.Contains(pid)) remove.Add(pid);
                foreach (int pid in remove) _pathCache.Remove(pid);
            }
            return result;
        }

        private List<PeripheralInfo> ReadPeripherals()
        {
            var result = new List<PeripheralInfo>();
            PeripheralInfo keyboard = null;
            PeripheralInfo mouse = null;
            try
            {
                foreach (var reading in _peripherals.GetReadings())
                {
                    if (reading == null) continue;
                    var info = new PeripheralInfo(reading.Kind, reading.Kind == "键盘" ? "\uE765" : "\uE962",
                        reading.Name, reading.Connection, reading.ConnectionDetail,
                        reading.HasBattery, reading.BatteryPercent, reading.Status);
                    if (reading.Kind == "键盘") keyboard = info;
                    else mouse = info;
                }
            }
            catch { }

            if (keyboard == null) keyboard = new PeripheralInfo("键盘", "\uE765");
            if (mouse == null) mouse = new PeripheralInfo("鼠标", "\uE962");
            result.Add(keyboard);
            result.Add(mouse);
            return result;
        }

        private double ReadSystemCpu()
        {
            Native.FILETIME idle, kernel, user;
            if (!Native.GetSystemTimes(out idle, out kernel, out user)) return 0;
            ulong i = Native.FileTimeToUInt64(idle);
            ulong k = Native.FileTimeToUInt64(kernel);
            ulong u = Native.FileTimeToUInt64(user);
            if (!_cpuPrimed)
            {
                _cpuPrimed = true;
                _lastIdle = i;
                _lastKernel = k;
                _lastUser = u;
                return 0;
            }
            ulong di = i - _lastIdle;
            ulong dk = k - _lastKernel;
            ulong du = u - _lastUser;
            _lastIdle = i;
            _lastKernel = k;
            _lastUser = u;
            ulong total = dk + du;
            if (total == 0) return 0;
            double busy = (double)(total - di) / total * 100.0;
            return busy;
        }

        private void LoadSystemInfo()
        {
            _systemInfoLoaded = true;
            try
            {
                string product = Convert.ToString(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName", "Windows"));
                string display = Convert.ToString(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", ""));
                string build = Convert.ToString(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", ""));
                string ubr = Convert.ToString(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", ""));
                if (!string.IsNullOrEmpty(product) && product.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase))
                    product = product.Substring(10);
                if (!string.IsNullOrEmpty(display)) product += " " + display;
                if (!string.IsNullOrEmpty(build)) product += " (" + build + (string.IsNullOrEmpty(ubr) ? "" : "." + ubr) + ")";
                _osName = product;
            }
            catch { }

            try
            {
                _cpuName = Convert.ToString(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "处理器")).Trim();
                object mhz = Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null);
                if (mhz != null)
                {
                    double m = Convert.ToDouble(mhz, CultureInfo.InvariantCulture);
                    _cpuFrequency = (m / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " GHz";
                }
            }
            catch { }
        }

        private static string FormatUptime(ulong ms)
        {
            long totalMinutes = (long)(ms / 60000);
            long days = totalMinutes / 1440;
            long hours = (totalMinutes % 1440) / 60;
            long minutes = totalMinutes % 60;
            if (days > 0) return days + " 天 " + hours + " 小时";
            if (hours > 0) return hours + " 小时 " + minutes + " 分";
            return minutes + " 分钟";
        }

        private static bool CheckElevated()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static double Clamp(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stop = true;
            try { _etw.Dispose(); } catch { }
            try { _peripherals.Dispose(); } catch { }
            try { if (_thread != null && _thread.IsAlive) _thread.Join(2000); } catch { }
            try { _totals.Save(_network.TotalRx + _totals.Down, _network.TotalTx + _totals.Up); } catch { }
            try { _gpu.Dispose(); } catch { }
        }
    }
}
