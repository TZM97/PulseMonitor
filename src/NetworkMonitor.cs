using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace PulseMonitor
{
    public sealed class NetTotals
    {
        public long Rx;
        public long Tx;
    }

    public sealed class NetworkMonitor : IDisposable
    {
        private sealed class Counter
        {
            public long Rx;
            public long Tx;
        }

        private readonly ConcurrentDictionary<int, Counter> _counters = new ConcurrentDictionary<int, Counter>();
        private TraceEventSession _session;
        private Thread _thread;
        private volatile bool _active;
        private volatile string _error;
        private bool _disposed;

        public bool IsActive { get { return _active; } }
        public string Error { get { return _error; } }

        public void Start()
        {
            try
            {
                string sessionName = "PulseMonitor-" + Process.GetCurrentProcess().Id + "-" + DateTime.UtcNow.Ticks.ToString();
                _session = new TraceEventSession(sessionName, TraceEventSessionOptions.Create);
                _session.BufferSizeMB = 16;
                bool ok = _session.EnableKernelProvider(
                    KernelTraceEventParser.Keywords.NetworkTCPIP,
                    KernelTraceEventParser.Keywords.None);
                if (!ok)
                {
                    _error = "ETW 内核会话启动失败";
                    return;
                }

                var kernel = _session.Source.Kernel;
                kernel.TcpIpSend += OnTcpSend;
                kernel.TcpIpRecv += OnTcpRecv;
                kernel.TcpIpSendIPV6 += OnTcpSendV6;
                kernel.TcpIpRecvIPV6 += OnTcpRecvV6;
                kernel.UdpIpSend += OnUdpSend;
                kernel.UdpIpRecv += OnUdpRecv;
                kernel.UdpIpSendIPV6 += OnUdpSendV6;
                kernel.UdpIpRecvIPV6 += OnUdpRecvV6;

                _thread = new Thread(ProcessLoop);
                _thread.IsBackground = true;
                _thread.Name = "PulseMonitor.ETW";
                _thread.Start();
                _active = true;
            }
            catch (Exception ex)
            {
                _error = FriendlyError(ex);
                _active = false;
                try { if (_session != null) _session.Dispose(); }
                catch { }
                _session = null;
            }
        }

        private void ProcessLoop()
        {
            try
            {
                if (_session != null) _session.Source.Process();
            }
            catch (Exception ex)
            {
                if (!_disposed)
                {
                    _error = FriendlyError(ex);
                    _active = false;
                }
            }
        }

        private static string FriendlyError(Exception ex)
        {
            if (ex is UnauthorizedAccessException) return "需要管理员权限才能读取每程序流量";
            var inner = ex.InnerException;
            if (inner is UnauthorizedAccessException) return "需要管理员权限才能读取每程序流量";
            string msg = ex.Message;
            if (string.IsNullOrEmpty(msg)) msg = ex.GetType().Name;
            return msg;
        }

        private void Add(int pid, long rx, long tx)
        {
            if (pid <= 0 || (rx <= 0 && tx <= 0)) return;
            var counter = _counters.GetOrAdd(pid, NewCounter);
            if (rx > 0) Interlocked.Add(ref counter.Rx, rx);
            if (tx > 0) Interlocked.Add(ref counter.Tx, tx);
        }

        private static Counter NewCounter(int pid)
        {
            return new Counter();
        }

        private void OnTcpSend(TcpIpSendTraceData data) { Add(data.ProcessID, 0, data.size); }
        private void OnTcpRecv(TcpIpTraceData data) { Add(data.ProcessID, data.size, 0); }
        private void OnTcpSendV6(TcpIpV6SendTraceData data) { Add(data.ProcessID, 0, data.size); }
        private void OnTcpRecvV6(TcpIpV6TraceData data) { Add(data.ProcessID, data.size, 0); }
        private void OnUdpSend(UdpIpTraceData data) { Add(data.ProcessID, 0, data.size); }
        private void OnUdpRecv(UdpIpTraceData data) { Add(data.ProcessID, data.size, 0); }
        private void OnUdpSendV6(UpdIpV6TraceData data) { Add(data.ProcessID, 0, data.size); }
        private void OnUdpRecvV6(UpdIpV6TraceData data) { Add(data.ProcessID, data.size, 0); }

        public Dictionary<int, NetTotals> GetSnapshot()
        {
            var result = new Dictionary<int, NetTotals>();
            foreach (var pair in _counters)
            {
                result[pair.Key] = new NetTotals { Rx = pair.Value.Rx, Tx = pair.Value.Tx };
            }
            return result;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _active = false;
            try
            {
                if (_session != null) _session.Dispose();
            }
            catch { }
            try
            {
                if (_thread != null && _thread.IsAlive) _thread.Join(1500);
            }
            catch { }
            _session = null;
        }
    }
}
