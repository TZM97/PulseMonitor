using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PulseMonitor
{
    public sealed class GpuSample
    {
        public double Percent;
        public double MemoryUsed;
        public double MemoryTotal;
        public string Name;
        public Dictionary<int, double> Processes = new Dictionary<int, double>();
    }

    public sealed class GpuCounter : IDisposable
    {
        private static readonly Regex EngineRegex = new Regex(
            @"^pid_(\d+)_luid_0x([0-9a-fA-F]+)_0x([0-9a-fA-F]+)_phys_(\d+)_eng_(\d+)_engtype_([a-zA-Z0-9_]+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex MemRegex = new Regex(
            @"^luid_0x([0-9a-fA-F]+)_0x([0-9a-fA-F]+)_phys_(\d+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly object _sync = new object();
        private readonly Dictionary<string, PerformanceCounter> _engines = new Dictionary<string, PerformanceCounter>();
        private readonly Dictionary<string, PerformanceCounter> _adapterMemory = new Dictionary<string, PerformanceCounter>();
        private DateTime _lastRefresh = DateTime.MinValue;
        private string _gpuName = "图形处理器";
        private double _totalVram;
        private bool _disposed;

        public GpuCounter()
        {
            DiscoverAdapters();
        }

        public GpuSample Sample()
        {
            var sample = new GpuSample();
            sample.Name = _gpuName;
            sample.MemoryTotal = _totalVram;

            lock (_sync)
            {
                if ((DateTime.UtcNow - _lastRefresh).TotalSeconds >= 4)
                {
                    RefreshEngineCounters();
                    RefreshMemoryCounters();
                    _lastRefresh = DateTime.UtcNow;
                }

                var engineSums = new Dictionary<string, double>();
                var processSums = new Dictionary<int, double>();
                var dead = new List<string>();

                foreach (var pair in _engines)
                {
                    double value;
                    try { value = pair.Value.NextValue(); }
                    catch { dead.Add(pair.Key); continue; }
                    if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0) continue;

                    var m = EngineRegex.Match(pair.Key);
                    if (!m.Success) continue;
                    int pid;
                    if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid)) continue;

                    string luid = m.Groups[2].Value + ":" + m.Groups[3].Value;
                    string engineKey = luid + ":" + m.Groups[4].Value + ":" + m.Groups[5].Value;
                    double existing;
                    engineSums.TryGetValue(engineKey, out existing);
                    engineSums[engineKey] = existing + value;

                    double pv;
                    processSums.TryGetValue(pid, out pv);
                    processSums[pid] = pv + value;
                }

                foreach (var key in dead)
                {
                    try { _engines[key].Dispose(); }
                    catch { }
                    _engines.Remove(key);
                }

                double max = 0;
                foreach (double v in engineSums.Values) if (v > max) max = v;
                sample.Percent = Clamp(max, 0, 100);
                foreach (var pair in processSums) sample.Processes[pair.Key] = Clamp(pair.Value, 0, 100);

                double mem = 0;
                dead.Clear();
                foreach (var pair in _adapterMemory)
                {
                    double value;
                    try { value = pair.Value.NextValue(); }
                    catch { dead.Add(pair.Key); continue; }
                    if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0) continue;
                    mem += value;
                }
                foreach (var key in dead)
                {
                    try { _adapterMemory[key].Dispose(); }
                    catch { }
                    _adapterMemory.Remove(key);
                }
                sample.MemoryUsed = Math.Max(0, mem);
                if (_totalVram > 0) sample.MemoryUsed = Math.Min(sample.MemoryUsed, _totalVram);
            }

            return sample;
        }

        private void RefreshEngineCounters()
        {
            string[] names;
            try
            {
                var category = new PerformanceCounterCategory("GPU Engine");
                names = category.GetInstanceNames();
            }
            catch
            {
                names = new string[0];
            }

            var current = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            var remove = new List<string>();
            foreach (string key in _engines.Keys) if (!current.Contains(key)) remove.Add(key);
            foreach (string key in remove)
            {
                try { _engines[key].Dispose(); }
                catch { }
                _engines.Remove(key);
            }

            foreach (string name in names)
            {
                if (_engines.ContainsKey(name)) continue;
                try
                {
                    var counter = new PerformanceCounter("GPU Engine", "Utilization Percentage", name, true);
                    counter.NextValue();
                    _engines[name] = counter;
                }
                catch { }
            }
        }

        private void RefreshMemoryCounters()
        {
            string[] names;
            try
            {
                var category = new PerformanceCounterCategory("GPU Adapter Memory");
                names = category.GetInstanceNames();
            }
            catch
            {
                names = new string[0];
            }

            var current = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            var remove = new List<string>();
            foreach (string key in _adapterMemory.Keys) if (!current.Contains(key)) remove.Add(key);
            foreach (string key in remove)
            {
                try { _adapterMemory[key].Dispose(); }
                catch { }
                _adapterMemory.Remove(key);
            }

            foreach (string name in names)
            {
                if (!MemRegex.IsMatch(name)) continue;
                if (_adapterMemory.ContainsKey(name)) continue;
                try
                {
                    var counter = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", name, true);
                    counter.NextValue();
                    _adapterMemory[name] = counter;
                }
                catch { }
            }
        }

        private void DiscoverAdapters()
        {
            string bestName = null;
            double bestMemory = 0;
            double total = 0;
            int count = 0;

            try
            {
                Guid iid = new Guid("770AAE78-F26F-4DBA-A829-253C83D1B387");
                IntPtr factoryPtr;
                int hr = Native.CreateDXGIFactory1(ref iid, out factoryPtr);
                if (hr == 0 && factoryPtr != IntPtr.Zero)
                {
                    var factory = (Native.IDXGIFactory1)Marshal.GetObjectForIUnknown(factoryPtr);
                    try
                    {
                        for (uint i = 0; ; i++)
                        {
                            Native.IDXGIAdapter1 adapter;
                            if (factory.EnumAdapters1(i, out adapter) != 0 || adapter == null) break;
                            try
                            {
                                Native.DXGI_ADAPTER_DESC1 desc;
                                if (adapter.GetDesc1(out desc) == 0)
                                {
                                    bool software = (desc.Flags & 2) != 0;
                                    if (!software)
                                    {
                                        double vram = 0;
                                        try { vram = (double)desc.DedicatedVideoMemory.ToUInt64(); }
                                        catch { }
                                        total += vram;
                                        count++;
                                        if (bestName == null || vram > bestMemory)
                                        {
                                            bestName = CleanName(desc.Description);
                                            bestMemory = vram;
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                try { Marshal.ReleaseComObject(adapter); }
                                catch { }
                            }
                        }
                    }
                    finally
                    {
                        try { Marshal.ReleaseComObject(factory); }
                        catch { }
                        try { Marshal.Release(factoryPtr); }
                        catch { }
                    }
                }
            }
            catch { }

            if (bestName == null)
            {
                try
                {
                    using (var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController"))
                    {
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            string name = Convert.ToString(mo["Name"]);
                            if (string.IsNullOrEmpty(name)) continue;
                            if (name.IndexOf("Microsoft Basic", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            double ram = 0;
                            try { ram = Convert.ToDouble(mo["AdapterRAM"], CultureInfo.InvariantCulture); }
                            catch { }
                            total += ram;
                            count++;
                            if (bestName == null || ram > bestMemory)
                            {
                                bestName = CleanName(name);
                                bestMemory = ram;
                            }
                        }
                    }
                }
                catch { }
            }

            if (bestName == null) bestName = "图形处理器";
            if (count > 1) bestName += "  +" + (count - 1);
            _gpuName = bestName;
            _totalVram = total;
        }

        private static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "图形处理器";
            return name.Trim();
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
            lock (_sync)
            {
                foreach (var c in _engines.Values) { try { c.Dispose(); } catch { } }
                foreach (var c in _adapterMemory.Values) { try { c.Dispose(); } catch { } }
                _engines.Clear();
                _adapterMemory.Clear();
            }
        }
    }
}
