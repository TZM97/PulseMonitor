using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;

namespace PulseMonitor
{
    public sealed class ProcessSample
    {
        public int Pid;
        public string Name;
        public double Cpu;
        public double Gpu;
        public long MemoryBytes;
        public double MemoryPercent;
        public double DownRate;
        public double UpRate;
        public string Path;
        public string Status;
        public bool AccessDenied;
        public bool NetworkValid;
    }

    public sealed class ProcessRow : INotifyPropertyChanged
    {
        private static readonly Brush[] Palette = new Brush[]
        {
            Frozen("#0A84FF"), Frozen("#AF52DE"), Frozen("#30B0C7"), Frozen("#34C759"),
            Frozen("#FF9F0A"), Frozen("#FF375F"), Frozen("#FF2D55"), Frozen("#5E5CE6")
        };
        private static readonly Brush StatusRunning = Frozen("#34C759");
        private static readonly Brush StatusLimited = Frozen("#FF9F0A");
        private static readonly Brush StatusSystem = Frozen("#8E8E93");

        private double _cpu;
        private double _gpu;
        private long _memoryBytes;
        private double _memoryPercent;
        private double _down;
        private double _up;
        private string _status;
        private bool _hasNet;
        private ImageSource _icon;
        private bool _iconLoaded;

        public int Pid { get; private set; }
        public string Name { get; private set; }
        public string Initial { get; private set; }
        public Brush IconBrush { get; private set; }
        public string Path { get; private set; }

        /// <summary>
        /// The executable's real logo. Loaded lazily the first time a row is shown,
        /// so first paint stays quick even with a few hundred processes.
        /// </summary>
        public ImageSource Icon
        {
            get
            {
                EnsureIcon();
                return _icon;
            }
        }

        public bool HasIcon
        {
            get
            {
                EnsureIcon();
                return _icon != null;
            }
        }

        public double Cpu { get { return _cpu; } }
        public double Gpu { get { return _gpu; } }
        public long MemoryBytes { get { return _memoryBytes; } }
        public double MemoryMB { get { return _memoryBytes / 1048576.0; } }
        public double MemoryPercent { get { return _memoryPercent; } }
        public double DownRate { get { return _down; } }
        public double UpRate { get { return _up; } }
        public string Status { get { return _status; } }
        public bool HasNetworkData { get { return _hasNet; } }

        public string CpuText { get { return _cpu.ToString("0.0", CultureInfo.InvariantCulture) + "%"; } }
        public string GpuText { get { return _gpu.ToString("0.0", CultureInfo.InvariantCulture) + "%"; } }
        public string MemoryText { get { return _memoryBytes <= 0 ? "—" : (_memoryBytes / 1048576.0).ToString("N0", CultureInfo.CurrentCulture) + " MB"; } }
        public string MemoryPercentText { get { return _memoryPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%"; } }
        public string DownText { get { return _hasNet ? RateFormatter.Format(_down) : "—"; } }
        public string UpText { get { return _hasNet ? RateFormatter.Format(_up) : "—"; } }
        public Brush StatusBrush
        {
            get
            {
                if (_status == "受限") return StatusLimited;
                if (_status == "系统") return StatusSystem;
                return StatusRunning;
            }
        }

        public ProcessRow(int pid, string name)
        {
            Pid = pid;
            Name = string.IsNullOrEmpty(name) ? "未知进程" : name;
            Initial = Name.Length > 0 ? Name.Substring(0, 1).ToUpperInvariant() : "?";
            int hash = 0;
            for (int i = 0; i < Name.Length; i++) hash = unchecked(hash * 31 + Name[i]);
            IconBrush = Palette[Math.Abs(hash) % Palette.Length];
            _status = "运行中";
        }

        public void Update(ProcessSample s)
        {
            double cpu = Clamp(s.Cpu, 0, 100);
            double gpu = Clamp(s.Gpu, 0, 100);
            long memory = Math.Max(0, s.MemoryBytes);
            double memPct = Clamp(s.MemoryPercent, 0, 100);
            double down = Math.Max(0, s.DownRate);
            double up = Math.Max(0, s.UpRate);
            string status = s.Status ?? "运行中";

            if (Math.Abs(cpu - _cpu) > 0.001)
            {
                _cpu = cpu;
                OnPropertyChanged("Cpu");
                OnPropertyChanged("CpuText");
            }
            if (Math.Abs(gpu - _gpu) > 0.001)
            {
                _gpu = gpu;
                OnPropertyChanged("Gpu");
                OnPropertyChanged("GpuText");
            }
            if (memory != _memoryBytes)
            {
                _memoryBytes = memory;
                OnPropertyChanged("MemoryBytes");
                OnPropertyChanged("MemoryMB");
                OnPropertyChanged("MemoryText");
            }
            if (Math.Abs(memPct - _memoryPercent) > 0.001)
            {
                _memoryPercent = memPct;
                OnPropertyChanged("MemoryPercent");
                OnPropertyChanged("MemoryPercentText");
            }
            if (Math.Abs(down - _down) > 0.5)
            {
                _down = down;
                OnPropertyChanged("DownRate");
                OnPropertyChanged("DownText");
            }
            if (Math.Abs(up - _up) > 0.5)
            {
                _up = up;
                OnPropertyChanged("UpRate");
                OnPropertyChanged("UpText");
            }
            if (_hasNet != s.NetworkValid)
            {
                _hasNet = s.NetworkValid;
                OnPropertyChanged("HasNetworkData");
                OnPropertyChanged("DownText");
                OnPropertyChanged("UpText");
            }
            if (_status != status)
            {
                _status = status;
                OnPropertyChanged("Status");
                OnPropertyChanged("StatusBrush");
            }
            if (Path != s.Path)
            {
                Path = s.Path;
                _icon = null;
                _iconLoaded = false;
                OnPropertyChanged("Path");
                OnPropertyChanged("Icon");
                OnPropertyChanged("HasIcon");
            }
        }

        private void EnsureIcon()
        {
            if (_iconLoaded || string.IsNullOrEmpty(Path)) return;
            _iconLoaded = true;
            _icon = AppIcons.GetIcon(Path);
        }

        private static double Clamp(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static Brush Frozen(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    public sealed class PeripheralInfo : INotifyPropertyChanged
    {
        private string _name;
        private string _connection;
        private string _connectionDetail;
        private int _batteryPercent;
        private bool _hasBattery;
        private string _statusText;
        private string _batteryText;
        private Brush _batteryBrush;
        private bool _detected;

        public string Kind { get; private set; }
        public string Glyph { get; private set; }
        public bool Detected { get { return _detected; } }
        public bool HasBattery { get { return _hasBattery; } }
        public string Name { get { return _name; } }
        public string Connection { get { return _connection; } }
        public string ConnectionDetail { get { return _connectionDetail; } }
        public int BatteryPercent { get { return _batteryPercent; } }
        public string BatteryText { get { return _batteryText; } }
        public string StatusText { get { return _statusText; } }
        public Brush BatteryBrush { get { return _batteryBrush; } }
        public Brush ConnectionBrush
        {
            get
            {
                if (_connection == "蓝牙") return Frozen("#0A84FF");
                if (_connection == "USB 无线") return Frozen("#34C759");
                if (_connection == "未检测到") return Frozen("#8E8E93");
                return Frozen("#6E6E73");
            }
        }

        public PeripheralInfo(string kind, string glyph)
        {
            Kind = kind;
            Glyph = glyph;
            _name = "未检测到";
            _connection = "未检测到";
            _connectionDetail = "";
            _batteryText = "—";
            _statusText = "等待设备";
            _batteryBrush = Frozen("#8E8E93");
            _detected = false;
        }

        public PeripheralInfo(string kind, string glyph, string name, string connection,
            string connectionDetail, bool hasBattery, int batteryPercent, string statusText)
        {
            Kind = kind;
            Glyph = glyph;
            _name = name;
            _connection = connection;
            _connectionDetail = connectionDetail;
            _hasBattery = hasBattery;
            _batteryPercent = Clamp(batteryPercent, 0, 100);
            _batteryText = hasBattery ? _batteryPercent + "%" : "—";
            _statusText = statusText;
            _batteryBrush = BatteryColor(_batteryPercent, hasBattery);
            _detected = true;
        }

        public void Update(PeripheralInfo other)
        {
            _name = other._name;
            _connection = other._connection;
            _connectionDetail = other._connectionDetail;
            _hasBattery = other._hasBattery;
            _batteryPercent = other._batteryPercent;
            _batteryText = other._batteryText;
            _statusText = other._statusText;
            _batteryBrush = other._batteryBrush;
            _detected = other._detected;
            OnPropertyChanged("Name");
            OnPropertyChanged("Connection");
            OnPropertyChanged("ConnectionDetail");
            OnPropertyChanged("ConnectionBrush");
            OnPropertyChanged("HasBattery");
            OnPropertyChanged("BatteryPercent");
            OnPropertyChanged("BatteryText");
            OnPropertyChanged("BatteryBrush");
            OnPropertyChanged("StatusText");
            OnPropertyChanged("Detected");
        }

        private static Brush BatteryColor(int percent, bool has)
        {
            if (!has) return Frozen("#8E8E93");
            if (percent <= 15) return Frozen("#FF453A");
            if (percent <= 35) return Frozen("#FF9F0A");
            return Frozen("#34C759");
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static Brush Frozen(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    public sealed class SystemSnapshot
    {
        public double CpuPercent;
        public double GpuPercent;
        public double RamPercent;
        public double RamUsed;
        public double RamTotal;
        public double GpuMemUsed;
        public double GpuMemTotal;
        public double DownRate;
        public double UpRate;
        public long TotalDown;
        public long TotalUp;
        public long SessionDown;
        public long SessionUp;
        public string GpuName;
        public string CpuName;
        public string CpuFrequency;
        public string OsName;
        public string Uptime;
        public List<ProcessSample> Processes;
        public PeripheralInfo Keyboard;
        public PeripheralInfo Mouse;
        public bool NetworkActive;
        public string NetworkError;
        public bool IsElevated;
        public int ProcessCount;
        public bool ProcessesUpdated;
    }

    public static class RateFormatter
    {
        public static string Format(double bytesPerSecond)
        {
            if (double.IsNaN(bytesPerSecond) || bytesPerSecond < 0.5) return "—";
            double v = bytesPerSecond;
            if (v >= 1073741824.0) return (v / 1073741824.0).ToString(v >= 10 ? "0.0" : "0.00", CultureInfo.InvariantCulture) + " GB/s";
            if (v >= 1048576.0) return (v / 1048576.0).ToString(v >= 10 ? "0.0" : "0.00", CultureInfo.InvariantCulture) + " MB/s";
            if (v >= 1024.0) return (v / 1024.0).ToString(v >= 10 ? "0.0" : "0.00", CultureInfo.InvariantCulture) + " KB/s";
            return v.ToString("0", CultureInfo.InvariantCulture) + " B/s";
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes >= 1073741824L) return (bytes / 1073741824.0).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            if (bytes >= 1048576L) return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }
    }
}
