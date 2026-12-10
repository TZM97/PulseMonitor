using System;
using System.Net.NetworkInformation;

namespace PulseMonitor
{
    public sealed class SystemNetwork
    {
        private long _lastRx;
        private long _lastTx;
        private bool _primed;
        public long TotalRx { get; private set; }
        public long TotalTx { get; private set; }

        public void Sample(double seconds, out double downRate, out double upRate)
        {
            if (seconds <= 0.05) seconds = 1;
            long rx = 0;
            long tx = 0;

            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (ni.Name.IndexOf("Loopback", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    try
                    {
                        var s = ni.GetIPStatistics();
                        rx += s.BytesReceived;
                        tx += s.BytesSent;
                    }
                    catch
                    {
                        try
                        {
                            var s4 = ni.GetIPv4Statistics();
                            rx += s4.BytesReceived;
                            tx += s4.BytesSent;
                        }
                        catch { }
                    }
                }
            }
            catch { }

            if (!_primed)
            {
                _primed = true;
                _lastRx = rx;
                _lastTx = tx;
                downRate = 0;
                upRate = 0;
                return;
            }

            long drx = rx - _lastRx;
            long dtx = tx - _lastTx;
            if (drx < 0) drx = 0;
            if (dtx < 0) dtx = 0;
            _lastRx = rx;
            _lastTx = tx;
            TotalRx += drx;
            TotalTx += dtx;
            downRate = drx / seconds;
            upRate = dtx / seconds;
        }
    }
}
