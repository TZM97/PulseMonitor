using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace PulseMonitor
{
    public sealed class PeripheralReading
    {
        public string Kind;
        public string Name;
        public string Connection;
        public string ConnectionDetail;
        public bool HasBattery;
        public int BatteryPercent;
        public string Status;
        public int Score;
    }

    public sealed class PeripheralMonitor
    {
        private sealed class Candidate
        {
            public string Kind;
            public string DeviceId;
            public string Name;
            public ushort Vid;
            public ushort Pid;
            public bool Bluetooth;
            public bool Ps2;
            public bool Virtual;
            public List<string> HidIds = new List<string>();
        }

        private sealed class BatteryReading
        {
            public int Level;
            public string Status;
            public string Source;
        }

        private static readonly Regex VidPidRegex = new Regex(
            @"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Guid BatteryPropertyGuid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5");
        private const uint BatteryPropertyId = 2;

        private readonly object _sync = new object();
        private readonly List<PeripheralReading> _cache = new List<PeripheralReading>();
        private Thread _worker;
        private volatile bool _stop;
        private bool _started;

        public List<PeripheralReading> GetReadings()
        {
            EnsureStarted();
            lock (_sync)
            {
                return new List<PeripheralReading>(_cache);
            }
        }

        private void EnsureStarted()
        {
            lock (_sync)
            {
                if (_started) return;
                _started = true;
                _worker = new Thread(WorkerLoop);
                _worker.IsBackground = true;
                _worker.Name = "PulseMonitor.Peripherals";
                _worker.Start();
            }
        }

        private void WorkerLoop()
        {
            while (!_stop)
            {
                List<PeripheralReading> fresh = null;
                try { fresh = BuildReadings(); }
                catch { }
                if (fresh != null)
                {
                    lock (_sync)
                    {
                        _cache.Clear();
                        _cache.AddRange(fresh);
                    }
                }
                for (int i = 0; i < 600 && !_stop; i++) Thread.Sleep(50);
            }
        }

        public void Dispose()
        {
            _stop = true;
            try { if (_worker != null && _worker.IsAlive) _worker.Join(1000); } catch { }
        }

        private List<PeripheralReading> BuildReadings()
        {
            var candidates = new List<Candidate>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT DeviceID, Name, PNPClass FROM Win32_PnPEntity WHERE PNPClass='Keyboard' OR PNPClass='Mouse'"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        string id = Convert.ToString(mo["DeviceID"]);
                        string name = Convert.ToString(mo["Name"]);
                        string cls = Convert.ToString(mo["PNPClass"]);
                        if (string.IsNullOrEmpty(id)) continue;
                        if (id.IndexOf("RDP", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                        var c = new Candidate();
                        c.Kind = string.Equals(cls, "Mouse", StringComparison.OrdinalIgnoreCase) ? "鼠标" : "键盘";
                        c.DeviceId = id;
                        c.Name = name;
                        c.Bluetooth = id.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase) ||
                                      id.StartsWith("BTHLE", StringComparison.OrdinalIgnoreCase) ||
                                      id.IndexOf("\\BTH", StringComparison.OrdinalIgnoreCase) >= 0;
                        c.Ps2 = id.StartsWith("ACPI", StringComparison.OrdinalIgnoreCase);
                        c.Virtual = id.IndexOf("LGHUB", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    id.IndexOf("VIRTUAL", StringComparison.OrdinalIgnoreCase) >= 0;

                        var m = VidPidRegex.Match(id);
                        if (m.Success)
                        {
                            ushort.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c.Vid);
                            ushort.TryParse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c.Pid);
                        }
                        candidates.Add(c);
                    }
                }
            }
            catch { }

            // Attach sibling HID collections (especially the vendor-defined HID++ interface).
            var byVidPid = new Dictionary<string, List<Candidate>>();
            foreach (var c in candidates)
            {
                string key = c.Kind + ":" + c.Vid.ToString("X4") + ":" + c.Pid.ToString("X4");
                List<Candidate> list;
                if (!byVidPid.TryGetValue(key, out list))
                {
                    list = new List<Candidate>();
                    byVidPid[key] = list;
                }
                list.Add(c);
            }

            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT DeviceID FROM Win32_PnPEntity WHERE PNPClass='HIDClass'"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        string id = Convert.ToString(mo["DeviceID"]);
                        if (string.IsNullOrEmpty(id)) continue;
                        var m = VidPidRegex.Match(id);
                        if (!m.Success) continue;
                        ushort vid, pid;
                        if (!ushort.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vid)) continue;
                        if (!ushort.TryParse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out pid)) continue;
                        foreach (var list in byVidPid.Values)
                        {
                            if (list.Count == 0) continue;
                            if (list[0].Vid == vid && list[0].Pid == pid && id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase))
                            {
                                list[0].HidIds.Add(id);
                            }
                        }
                    }
                }
            }
            catch { }

            var bestKeyboard = new List<PeripheralReading>();
            var bestMouse = new List<PeripheralReading>();

            foreach (var list in byVidPid.Values)
            {
                if (list.Count == 0) continue;
                var c = list[0];
                if (c.Virtual) continue;
                var reading = ProbeCandidate(c);
                if (reading == null) continue;
                if (reading.Kind == "键盘") bestKeyboard.Add(reading);
                else bestMouse.Add(reading);
            }

            var result = new List<PeripheralReading>();
            var kb = PickBest(bestKeyboard, "键盘", "\uE765");
            var ms = PickBest(bestMouse, "鼠标", "\uE962");
            if (kb != null) result.Add(kb);
            if (ms != null) result.Add(ms);
            return result;
        }

        private static PeripheralReading PickBest(List<PeripheralReading> list, string kind, string unused)
        {
            if (list.Count == 0) return null;
            list.Sort(delegate(PeripheralReading a, PeripheralReading b) { return b.Score.CompareTo(a.Score); });
            return list[0];
        }

        private PeripheralReading ProbeCandidate(Candidate c)
        {
            BatteryReading battery = null;

            // Windows exposes battery for many Bluetooth peripherals through a PnP property.
            if (c.Bluetooth)
            {
                int level = ReadBatteryProperty(c.DeviceId);
                if (level >= 0)
                {
                    battery = new BatteryReading();
                    battery.Level = level;
                    battery.Status = level <= 15 ? "电量告急" : (level <= 35 ? "电量偏低" : "电量良好");
                    battery.Source = "Windows 蓝牙电量";
                }
            }

            // Logitech HID++ 2.0 (covers Lightspeed / Unifying receivers).
            if (battery == null && c.Vid == 0x046D && c.HidIds.Count > 0)
            {
                battery = ReadLogitechBattery(c.HidIds);
            }

            if (battery == null && c.Bluetooth)
            {
                // Bluetooth battery may be exposed on the parent node.
                int level = ReadBatteryProperty(c.DeviceId);
                if (level >= 0)
                {
                    battery = new BatteryReading();
                    battery.Level = level;
                    battery.Status = "蓝牙电量";
                    battery.Source = "Windows 蓝牙电量";
                }
            }

            var r = new PeripheralReading();
            r.Kind = c.Kind;
            r.Name = DisplayName(c);
            r.HasBattery = battery != null;
            if (battery != null)
            {
                r.BatteryPercent = Clamp(battery.Level, 0, 100);
                r.Status = battery.Status;
                r.Connection = c.Bluetooth ? "蓝牙" : "USB 无线";
                r.ConnectionDetail = c.Bluetooth ? "蓝牙无线连接" : "2.4 GHz USB 接收器";
                r.Score = 100;
            }
            else if (c.Bluetooth)
            {
                r.Connection = "蓝牙";
                r.ConnectionDetail = "蓝牙无线连接";
                r.Status = "电量不可用";
                r.Score = 40;
            }
            else if (c.Ps2)
            {
                r.Connection = "PS/2 有线";
                r.ConnectionDetail = "PS/2 接口";
                r.Status = "有线连接";
                r.Score = 10;
            }
            else
            {
                bool wireless = IsKnownWireless(c.Vid, c.Pid);
                r.Connection = wireless ? "USB 无线" : "USB 有线";
                r.ConnectionDetail = wireless ? "2.4 GHz USB 接收器" : "USB 数据连接";
                r.Status = wireless ? "电量不可用" : "有线连接";
                r.Score = wireless ? 35 : 20;
            }

            r.Score += Math.Min(5, c.HidIds.Count);
            if (c.Kind == "键盘" && c.Vid == 0x046D &&
                (c.Pid == 0xC092 || c.Pid == 0xC094 || c.Pid == 0xC096))
                r.Score -= 25;
            return r;
        }

        private static bool IsKnownWireless(ushort vid, ushort pid)
        {
            if (vid == 0x046D)
            {
                switch (pid)
                {
                    case 0xC52B:
                    case 0xC531:
                    case 0xC532:
                    case 0xC534:
                    case 0xC537:
                    case 0xC539:
                    case 0xC53F:
                    case 0xC547:
                    case 0xC548:
                    case 0xC549:
                    case 0xC54D:
                        return true;
                }
            }
            return false;
        }

        private static string DisplayName(Candidate c)
        {
            if (c.Vid == 0x046D && c.Pid == 0xC092)
                return c.Kind == "鼠标" ? "罗技 G 系列鼠标" : "罗技键盘";
            if (c.Vid == 0x046D)
                return c.Kind == "鼠标" ? "罗技鼠标" : "罗技键盘";
            if (c.Vid == 0x24AE)
                return c.Kind == "鼠标" ? "雷柏游戏鼠标" : "雷柏游戏键盘";
            if (c.Vid == 0x045E)
                return c.Kind == "鼠标" ? "微软鼠标" : "微软键盘";
            if (!string.IsNullOrEmpty(c.Name) &&
                c.Name.IndexOf("HID", StringComparison.OrdinalIgnoreCase) < 0 &&
                c.Name.IndexOf("符合", StringComparison.OrdinalIgnoreCase) < 0)
                return c.Name;
            return c.Kind == "鼠标" ? "USB 鼠标" : "USB 键盘";
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        // ---------------- Windows Bluetooth battery property ----------------

        private static int ReadBatteryProperty(string deviceId)
        {
            uint devInst;
            if (Native.CM_Locate_DevNodeW(out devInst, deviceId, Native.CM_LOCATE_DEVNODE_NORMAL) != Native.CR_SUCCESS) return -1;

            for (int depth = 0; depth < 5 && devInst != 0; depth++)
            {
                int value = GetDevNodeBattery(devInst);
                if (value >= 0) return value;
                uint parent;
                if (Native.CM_Get_Parent(out parent, devInst, 0) != Native.CR_SUCCESS) break;
                if (parent == devInst || parent == 0) break;
                devInst = parent;
            }
            return -1;
        }

        private static int GetDevNodeBattery(uint devInst)
        {
            var key = new Native.DEVPROPKEY();
            key.fmtid = BatteryPropertyGuid;
            key.pid = BatteryPropertyId;
            uint type = 0;
            uint size = 256;
            byte[] buffer = new byte[size];
            int cr = Native.CM_Get_DevNode_PropertyW(devInst, ref key, out type, buffer, ref size, 0);
            if (cr != Native.CR_SUCCESS || type == 0 || type == 1) return -1;

            try
            {
                if (type == 3) return buffer[0];
                if (type == 4) return BitConverter.ToUInt16(buffer, 0);
                if (type == 5) return (int)BitConverter.ToUInt32(buffer, 0);
                if (type == 6) return (int)BitConverter.ToUInt64(buffer, 0);
                if (type == 7)
                {
                    string s = Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(size, (uint)buffer.Length)).TrimEnd('\0');
                    int v;
                    if (int.TryParse(s, out v)) return v;
                }
            }
            catch { }
            return -1;
        }

        // ---------------- Logitech HID++ 2.0 ----------------

        private static BatteryReading ReadLogitechBattery(List<string> hidIds)
        {
            var candidates = new List<HidSession>();
            try
            {
                foreach (string id in hidIds)
                {
                    var session = HidSession.Open(id);
                    if (session == null) continue;
                    if (session.UsagePage == 0xFF00 && session.OutputLength >= 7)
                    {
                        candidates.Add(session);
                    }
                    else
                    {
                        session.Dispose();
                    }
                }
                if (candidates.Count == 0) return null;
                candidates.Sort(delegate(HidSession a, HidSession b) { return b.OutputLength.CompareTo(a.OutputLength); });

                foreach (var session in candidates)
                {
                    byte rid = session.OutputLength >= 20 ? (byte)0x11 : (byte)0x10;
                    session.Drain();
                    foreach (byte index in new byte[] { 1, 2, 3, 4, 0xFF })
                    {
                        var battery = ProbeLogitechIndex(session, rid, index);
                        if (battery != null) return battery;
                    }
                }
            }
            catch { }
            finally
            {
                foreach (var c in candidates)
                {
                    try { c.Dispose(); } catch { }
                }
            }
            return null;
        }

        private static BatteryReading ProbeLogitechIndex(HidSession session, byte rid, byte index)
        {
            int feature = GetFeatureIndex(session, rid, index, 0x1000);
            if (feature == -2) return null;
            if (feature > 0)
            {
                byte[] reply = Call(session, rid, index, (byte)feature, 0x00, null, 90);
                if (reply != null && reply.Length >= 7)
                {
                    int level = reply[4];
                    int status = reply[6];
                    if (status == 3) level = 100;
                    if (level <= 100)
                    {
                        var b = new BatteryReading();
                        b.Level = level;
                        b.Status = LogitechStatus(status, level);
                        b.Source = "Logitech HID++ 0x1000";
                        return b;
                    }
                }
            }

            feature = GetFeatureIndex(session, rid, index, 0x1004);
            if (feature == -2) return null;
            if (feature > 0)
            {
                byte[] reply = Call(session, rid, index, (byte)feature, 0x00, null, 90);
                if (reply != null && reply.Length >= 6)
                {
                    int level = reply[4];
                    int status = reply[5];
                    if (level <= 100)
                    {
                        var b = new BatteryReading();
                        b.Level = level;
                        b.Status = LogitechStatus(status, level);
                        b.Source = "Logitech HID++ 0x1004";
                        return b;
                    }
                }
            }

            feature = GetFeatureIndex(session, rid, index, 0x1001);
            if (feature == -2) return null;
            if (feature > 0)
            {
                byte[] reply = Call(session, rid, index, (byte)feature, 0x00, null, 90);
                if (reply != null && reply.Length >= 6)
                {
                    int mv = (reply[4] << 8) | reply[5];
                    if (mv >= 2000 && mv <= 5000)
                    {
                        var b = new BatteryReading();
                        b.Level = EstimateBattery(mv);
                        b.Status = "电压估算";
                        b.Source = "Logitech HID++ 0x1001";
                        return b;
                    }
                }
            }
            return null;
        }

        private static string LogitechStatus(int status, int level)
        {
            if (status == 3) return "已充满";
            if (status == 1 || status == 2 || status == 4) return "充电中";
            if (status == 5) return "电池异常";
            if (status == 6) return "温度异常";
            if (status == 7) return "充电异常";
            if (level <= 15) return "电量告急";
            if (level <= 35) return "电量偏低";
            return "电量良好";
        }

        private static int EstimateBattery(int mv)
        {
            int[] volts = new int[] { 4186, 4067, 3989, 3922, 3859, 3811, 3778, 3751, 3717, 3671, 3646, 3579, 3500 };
            int[] pct = new int[] { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 5, 2, 0 };
            if (mv >= volts[0]) return 100;
            if (mv <= volts[volts.Length - 1]) return 0;
            for (int i = 0; i < volts.Length - 1; i++)
            {
                if (mv <= volts[i] && mv >= volts[i + 1])
                {
                    double ratio = (double)(mv - volts[i + 1]) / (volts[i] - volts[i + 1]);
                    return (int)Math.Round(pct[i + 1] + ratio * (pct[i] - pct[i + 1]));
                }
            }
            return 0;
        }

        private static int GetFeatureIndex(HidSession session, byte rid, byte index, int featureId)
        {
            byte[] reply = Call(session, rid, index, 0x00, 0x00,
                new byte[] { (byte)(featureId >> 8), (byte)(featureId & 0xFF) }, 80);
            if (reply == null || reply.Length < 4) return -2;
            if (reply[2] == 0xFF) return -1;
            if (reply.Length > 4 && reply[4] > 0 && reply[4] < 0xFF) return reply[4];
            return -1;
        }

        private static byte[] Call(HidSession session, byte rid, byte index, byte feature, byte function, byte[] parameters, int timeoutMs)
        {
            int len = rid == 0x11 ? 20 : 7;
            byte[] request = new byte[len];
            request[0] = rid;
            request[1] = index;
            request[2] = feature;
            request[3] = (byte)(((function & 0x0F) << 4) | 0x01);
            if (parameters != null)
            {
                for (int i = 0; i < parameters.Length && i + 4 < len; i++) request[i + 4] = parameters[i];
            }
            if (!session.Write(request)) return null;

            for (int attempt = 0; attempt < 2; attempt++)
            {
                byte[] response = session.Read(64, timeoutMs);
                if (response == null || response.Length < 4) return null;
                if (response[0] != rid || response[1] != index) continue;
                if (response[2] == 0xFF) return response;
                if (response[2] != feature) continue;
                if (((response[3] >> 4) & 0x0F) != (function & 0x0F)) continue;
                return response;
            }
            return null;
        }

        private sealed class HidSession : IDisposable
        {
            public IntPtr Handle;
            public IntPtr EventHandle;
            public ushort UsagePage;
            public ushort OutputLength;
            private bool _disposed;

            public static HidSession Open(string deviceId)
            {
                try
                {
                    Guid hidGuid;
                    Native.HidD_GetHidGuid(out hidGuid);
                    string path = "\\\\?\\" + deviceId.ToLowerInvariant().Replace('\\', '#') + "#{" + hidGuid.ToString() + "}";
                    IntPtr h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE,
                        Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING,
                        Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
                    if (h == new IntPtr(-1)) return null;

                    IntPtr pp;
                    if (!Native.HidD_GetPreparsedData(h, out pp))
                    {
                        Native.CloseHandle(h);
                        return null;
                    }
                    var caps = new Native.HIDP_CAPS();
                    Native.HidP_GetCaps(pp, ref caps);
                    Native.HidD_FreePreparsedData(pp);

                    var s = new HidSession();
                    s.Handle = h;
                    s.EventHandle = Native.CreateEvent(IntPtr.Zero, true, false, null);
                    s.UsagePage = caps.UsagePage;
                    s.OutputLength = caps.OutputReportByteLength;
                    if (s.EventHandle == IntPtr.Zero)
                    {
                        s.Dispose();
                        return null;
                    }
                    return s;
                }
                catch { return null; }
            }

            public bool Write(byte[] data)
            {
                var ov = new Native.OVERLAPPED();
                ov.hEvent = EventHandle;
                IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.OVERLAPPED)));
                try
                {
                    Marshal.StructureToPtr(ov, p, false);
                    int written;
                    bool ok = Native.WriteFile(Handle, data, data.Length, out written, p);
                    if (ok) return true;
                    int err = Marshal.GetLastWin32Error();
                    if (err != Native.ERROR_IO_PENDING) return false;
                    uint wait = Native.WaitForSingleObject(EventHandle, 250);
                    if (wait != Native.WAIT_OBJECT_0)
                    {
                        Native.CancelIoEx(Handle, p);
                        return false;
                    }
                    int transferred;
                    Native.GetOverlappedResult(Handle, p, out transferred, false);
                    return true;
                }
                finally
                {
                    Native.ResetEvent(EventHandle);
                    Marshal.FreeHGlobal(p);
                }
            }

            public byte[] Read(int size, int timeoutMs)
            {
                var ov = new Native.OVERLAPPED();
                ov.hEvent = EventHandle;
                IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.OVERLAPPED)));
                try
                {
                    Marshal.StructureToPtr(ov, p, false);
                    byte[] buffer = new byte[size];
                    int read;
                    bool ok = Native.ReadFile(Handle, buffer, size, out read, p);
                    if (ok)
                    {
                        if (read <= 0) return null;
                        byte[] direct = new byte[read];
                        Array.Copy(buffer, direct, read);
                        return direct;
                    }
                    int err = Marshal.GetLastWin32Error();
                    if (err != Native.ERROR_IO_PENDING) return null;
                    uint wait = Native.WaitForSingleObject(EventHandle, (uint)timeoutMs);
                    if (wait != Native.WAIT_OBJECT_0)
                    {
                        Native.CancelIoEx(Handle, p);
                        return null;
                    }
                    int transferred;
                    Native.GetOverlappedResult(Handle, p, out transferred, false);
                    if (transferred <= 0) return null;
                    byte[] result = new byte[transferred];
                    Array.Copy(buffer, result, transferred);
                    return result;
                }
                finally
                {
                    Native.ResetEvent(EventHandle);
                    Marshal.FreeHGlobal(p);
                }
            }

            public void Drain()
            {
                for (int i = 0; i < 3; i++)
                {
                    byte[] data = Read(64, 5);
                    if (data == null) break;
                }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (Handle != IntPtr.Zero) Native.CloseHandle(Handle);
                if (EventHandle != IntPtr.Zero) Native.CloseHandle(EventHandle);
                Handle = IntPtr.Zero;
                EventHandle = IntPtr.Zero;
            }
        }
    }
}
