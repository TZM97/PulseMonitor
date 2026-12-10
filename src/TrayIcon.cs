using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace PulseMonitor
{
    /// <summary>
    /// Notification-area icon for Pulse. It owns a tiny hidden window, so the icon
    /// keeps working (and the menu keeps responding) while the main window is hidden.
    /// Only plain Win32 is used: no Windows Forms dependency.
    /// </summary>
    internal sealed class TrayIcon : IDisposable
    {
        private const int WM_NULL = 0x0000;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_LBUTTONDBLCLK = 0x0203;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_CONTEXTMENU = 0x007B;

        private const int WM_TRAY_CALLBACK = 0x8000 + 17; // WM_APP + 17

        private const uint NIM_ADD = 0x00000000;
        private const uint NIM_MODIFY = 0x00000001;
        private const uint NIM_DELETE = 0x00000002;

        private const uint NIF_MESSAGE = 0x00000001;
        private const uint NIF_ICON = 0x00000002;
        private const uint NIF_TIP = 0x00000004;

        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private const int IDI_APPLICATION = 32512;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(string file, int index,
            IntPtr[] largeIcons, IntPtr[] smallIcons, uint count);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr icon);

        private readonly HwndSource _source;
        private readonly IntPtr _icon;
        private readonly bool _ownsIcon;
        private readonly uint _taskbarCreatedMessage;
        private readonly uint _activateMessage;
        private DispatcherTimer _retryTimer;
        private int _retries;
        private DateTime _lastMenuUtc = DateTime.MinValue;
        private bool _disposed;

        public event EventHandler Activated;
        public event EventHandler ContextMenuRequested;

        public TrayIcon()
        {
            var parameters = new HwndSourceParameters("PulseMonitorTrayWindow");
            parameters.WindowStyle = WS_POPUP;
            parameters.ExtendedWindowStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            parameters.Width = 0;
            parameters.Height = 0;
            parameters.PositionX = -32000;
            parameters.PositionY = -32000;
            _source = new HwndSource(parameters);
            _source.AddHook(WindowProc);

            _taskbarCreatedMessage = Native.RegisterWindowMessage("TaskbarCreated");
            _activateMessage = Native.RegisterWindowMessage("PulseMonitor.Activate");

            LoadApplicationIcon(out _icon, out _ownsIcon);
            AddIcon();
        }

        private void AddIcon()
        {
            try
            {
                var data = CreateData();
                data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
                data.szTip = "Pulse 性能监视器 · 左键打开，右键退出";
                if (Shell_NotifyIcon(NIM_ADD, ref data))
                {
                    StopRetry();
                    return;
                }
            }
            catch { }
            ScheduleRetry();
        }

        /// <summary>
        /// The shell can still be busy while Windows is logging on; keep retrying for
        /// about half a minute so the icon is never permanently missing.
        /// </summary>
        private void ScheduleRetry()
        {
            if (_disposed || _retries > 15) return;
            if (_retryTimer == null)
            {
                _retryTimer = new DispatcherTimer();
                _retryTimer.Interval = TimeSpan.FromSeconds(2);
                _retryTimer.Tick += delegate
                {
                    _retries++;
                    AddIcon();
                };
            }
            _retryTimer.Start();
        }

        private void StopRetry()
        {
            if (_retryTimer != null) _retryTimer.Stop();
        }

        private NOTIFYICONDATA CreateData()
        {
            var data = new NOTIFYICONDATA();
            data.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA));
            data.hWnd = _source.Handle;
            data.uID = 1;
            data.uCallbackMessage = WM_TRAY_CALLBACK;
            data.hIcon = _icon;
            data.guidItem = Guid.Empty;
            data.szTip = "";
            data.szInfo = "";
            data.szInfoTitle = "";
            return data;
        }

        private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (_taskbarCreatedMessage != 0 && (uint)message == _taskbarCreatedMessage)
            {
                // Explorer restarted: the shell dropped every tray icon, so add ours again.
                AddIcon();
                handled = true;
                return IntPtr.Zero;
            }

            if (_activateMessage != 0 && (uint)message == _activateMessage)
            {
                // A second copy of Pulse.exe started; bring this instance to the front.
                OnActivated();
                handled = true;
                return IntPtr.Zero;
            }

            if (message == WM_CONTEXTMENU)
            {
                // Keyboard-invoked menus arrive as a plain window message.
                ShowMenu(hwnd);
                handled = true;
                return IntPtr.Zero;
            }

            if (message == WM_TRAY_CALLBACK)
            {
                int notification = (int)(lParam.ToInt64() & 0xFFFF);
                if (notification == WM_LBUTTONUP || notification == WM_LBUTTONDBLCLK)
                {
                    OnActivated();
                    handled = true;
                }
                else if (notification == WM_RBUTTONUP || notification == WM_CONTEXTMENU)
                {
                    ShowMenu(hwnd);
                    handled = true;
                }
                return IntPtr.Zero;
            }

            return IntPtr.Zero;
        }

        private void ShowMenu(IntPtr hwnd)
        {
            // Windows can deliver both WM_RBUTTONUP and WM_CONTEXTMENU for one click.
            DateTime now = DateTime.UtcNow;
            if ((now - _lastMenuUtc).TotalMilliseconds < 400) return;
            _lastMenuUtc = now;

            Native.SetForegroundWindow(hwnd);
            var handler = ContextMenuRequested;
            if (handler != null) handler(this, EventArgs.Empty);
            // Asking the shell to deliver an empty message makes Windows close
            // the popup menu as soon as the user clicks somewhere else.
            Native.PostMessage(hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }

        private void OnActivated()
        {
            var handler = Activated;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private static void LoadApplicationIcon(out IntPtr icon, out bool ownsIcon)
        {
            icon = IntPtr.Zero;
            ownsIcon = false;
            try
            {
                var small = new IntPtr[1];
                if (ExtractIconEx(Assembly.GetExecutingAssembly().Location, 0, null, small, 1) > 0 &&
                    small[0] != IntPtr.Zero)
                {
                    icon = small[0];
                    ownsIcon = true;
                    return;
                }
            }
            catch { }

            try
            {
                IntPtr shared = LoadIcon(IntPtr.Zero, new IntPtr(IDI_APPLICATION));
                if (shared != IntPtr.Zero) icon = shared;
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopRetry();

            try
            {
                var data = CreateData();
                data.uFlags = NIF_ICON;
                Shell_NotifyIcon(NIM_DELETE, ref data);
            }
            catch { }

            try
            {
                _source.RemoveHook(WindowProc);
                _source.Dispose();
            }
            catch { }

            if (_ownsIcon && _icon != IntPtr.Zero)
            {
                try { DestroyIcon(_icon); } catch { }
            }
        }
    }
}
