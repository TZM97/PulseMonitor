using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PulseMonitor
{
    public sealed class MainWindow : INotifyPropertyChanged
    {
        private readonly Window _window;
        private readonly MonitorEngine _engine;
        private readonly ObservableCollection<ProcessRow> _rows = new ObservableCollection<ProcessRow>();
        private readonly Dictionary<int, ProcessRow> _rowMap = new Dictionary<int, ProcessRow>();
        private readonly ListCollectionView _view;
        private readonly List<double> _cpuHistory = new List<double>();
        private readonly List<double> _gpuHistory = new List<double>();
        private readonly List<double> _ramHistory = new List<double>();
        private readonly List<double> _netHistory = new List<double>();
        private readonly SessionRecorder _recorder = new SessionRecorder();

        private RingGauge _cpuRing;
        private RingGauge _gpuRing;
        private RingGauge _ramRing;
        private Sparkline _cpuSpark;
        private Sparkline _gpuSpark;
        private Sparkline _ramSpark;
        private Sparkline _netSpark;
        private DataGrid _grid;
        private TextBox _search;
        private TextBlock _searchPlaceholder;
        private Border _warning;
        private TextBlock _warningText;
        private Button _relaunch;
        private Button _pin;
        private Button _maximize;
        private Button _themeButton;
        private Ellipse _statusDot;
        private Ellipse _realtimeDot;
        private TextBlock _realtimeText;
        private TextBlock _statusLabel;
        private Border _adminBadge;
        private TextBlock _adminBadgeText;
        private TextBlock _adminBadgeIcon;
        private ThemeManager _theme;

        private string _searchText = "";
        private string _sortProperty = "MemoryMB";
        private ListSortDirection _sortDirection = ListSortDirection.Descending;
        private bool _closed;
        private bool _hidden;
        private bool _allowClose;
        private bool _trayHintShown;
        private TrayIcon _tray;

        private string _cpuPercentText = "0.0%";
        private string _gpuPercentText = "0.0%";
        private string _ramPercentText = "0.0%";
        private string _downloadText = "—";
        private string _uploadText = "—";
        private string _cpuDetail = "正在读取…";
        private string _gpuDetail = "正在读取…";
        private string _ramDetail = "正在读取…";
        private string _networkDetail = "累计 ↓ 0 B · ↑ 0 B";
        private string _networkTooltip = "累计流量会保存到 PulseData，下次启动继续累加";
        private string _totalDownText = "—";
        private string _totalUpText = "—";
        private string _processCountText = "0 个";
        private string _lastUpdatedText = "等待数据…";
        private string _osName = "Windows";
        private string _cpuName = "处理器";
        private string _gpuName = "图形处理器";
        private string _ramTotalText = "—";
        private string _uptime = "—";
        private PeripheralInfo _keyboard;
        private PeripheralInfo _mouse;

        public MainWindow()
        {
            _keyboard = new PeripheralInfo("键盘", "\uE765");
            _mouse = new PeripheralInfo("鼠标", "\uE962");
            _window = LoadWindow();
            FitToWorkArea();
            _window.Icon = LoadIcon();

            _theme = new ThemeManager(_window);
            bool darkTheme = ThemeManager.CommandLineTheme()
                ?? ThemeManager.LoadPreference()
                ?? false;
            _theme.Apply(darkTheme);

            _window.Closing += Window_Closing;
            _window.Loaded += Window_Loaded;
            _window.StateChanged += Window_StateChanged;
            _window.SourceInitialized += Window_SourceInitialized;

            try
            {
                _tray = new TrayIcon();
                _tray.Activated += Tray_Activated;
                _tray.ContextMenuRequested += Tray_ContextMenuRequested;
            }
            catch
            {
                // Without a tray icon the window must stay closable, otherwise the
                // hidden window could never be reached again.
                _tray = null;
            }

            _view = new ListCollectionView(_rows);
            _view.Filter = FilterProcess;
            _view.SortDescriptions.Add(new SortDescription("MemoryMB", ListSortDirection.Descending));
            _window.DataContext = this;

            BindControls();
            _engine = new MonitorEngine();
            _engine.Updated += Engine_Updated;
        }

        public Window Window { get { return _window; } }
        public ICollectionView ProcessesView { get { return _view; } }

        public string CpuPercentText { get { return _cpuPercentText; } }
        public string TotalDownText { get { return _totalDownText; } }
        public string TotalUpText { get { return _totalUpText; } }
        public string GpuPercentText { get { return _gpuPercentText; } }
        public string RamPercentText { get { return _ramPercentText; } }
        public string DownloadText { get { return _downloadText; } }
        public string UploadText { get { return _uploadText; } }
        public string CpuDetail { get { return _cpuDetail; } }
        public string GpuDetail { get { return _gpuDetail; } }
        public string RamDetail { get { return _ramDetail; } }
        public string NetworkDetail { get { return _networkDetail; } }
        public string NetworkTooltip { get { return _networkTooltip; } }
        public string ProcessCountText { get { return _processCountText; } }
        public string LastUpdatedText { get { return _lastUpdatedText; } }
        public string OsName { get { return _osName; } }
        public string CpuName { get { return _cpuName; } }
        public string GpuName { get { return _gpuName; } }
        public string RamTotalText { get { return _ramTotalText; } }
        public string Uptime { get { return _uptime; } }
        public PeripheralInfo Keyboard { get { return _keyboard; } }
        public PeripheralInfo Mouse { get { return _mouse; } }

        private static Window LoadWindow()
        {
            var assembly = Assembly.GetExecutingAssembly();
            using (var stream = assembly.GetManifestResourceStream("PulseMonitor.MainWindow.xaml"))
            {
                if (stream == null) throw new InvalidOperationException("找不到界面资源");
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string xaml = reader.ReadToEnd();
                    return (Window)XamlReader.Parse(xaml);
                }
            }
        }

        private void FitToWorkArea()
        {
            try
            {
                Rect area = SystemParameters.WorkArea;
                double targetWidth = Math.Min(1680.0, Math.Max(1100.0, area.Width * 0.94));
                double targetHeight = Math.Min(980.0, Math.Max(660.0, area.Height * 0.94));
                _window.Width = Math.Min(targetWidth, area.Width - 16);
                _window.Height = Math.Min(targetHeight, area.Height - 16);
                _window.Left = area.Left + (area.Width - _window.Width) / 2.0;
                _window.Top = area.Top + (area.Height - _window.Height) / 2.0;
            }
            catch { }
        }

        private static ImageSource LoadIcon()
        {
            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                using (var stream = assembly.GetManifestResourceStream("PulseMonitor.pulse.ico"))
                {
                    if (stream == null) return null;
                    return BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                }
            }
            catch { return null; }
        }

        private void BindControls()
        {
            _cpuRing = (RingGauge)_window.FindName("CpuRing");
            _gpuRing = (RingGauge)_window.FindName("GpuRing");
            _ramRing = (RingGauge)_window.FindName("RamRing");
            _cpuSpark = (Sparkline)_window.FindName("CpuSpark");
            _gpuSpark = (Sparkline)_window.FindName("GpuSpark");
            _ramSpark = (Sparkline)_window.FindName("RamSpark");
            _netSpark = (Sparkline)_window.FindName("NetSpark");
            _grid = (DataGrid)_window.FindName("ProcessGrid");
            _search = (TextBox)_window.FindName("SearchBox");
            _searchPlaceholder = (TextBlock)_window.FindName("SearchPlaceholder");
            _warning = (Border)_window.FindName("WarningBanner");
            _warningText = (TextBlock)_window.FindName("WarningText");
            _relaunch = (Button)_window.FindName("RelaunchButton");
            _pin = (Button)_window.FindName("PinButton");
            _maximize = (Button)_window.FindName("MaximizeButton");
            _statusDot = (Ellipse)_window.FindName("StatusDot");
            _realtimeDot = (Ellipse)_window.FindName("RealtimeDot");
            _realtimeText = (TextBlock)_window.FindName("RealtimeText");
            _statusLabel = (TextBlock)_window.FindName("StatusLabel");
            _adminBadge = (Border)_window.FindName("AdminBadge");
            _adminBadgeText = (TextBlock)_window.FindName("AdminBadgeText");
            _adminBadgeIcon = (TextBlock)_window.FindName("AdminBadgeIcon");
            _themeButton = (Button)_window.FindName("ThemeButton");

            _search.TextChanged += Search_TextChanged;
            _grid.Sorting += Grid_Sorting;
            _relaunch.Click += Relaunch_Click;

            ((Button)_window.FindName("MinimizeButton")).Click += delegate { _window.WindowState = WindowState.Minimized; };
            ((Button)_window.FindName("MaximizeButton")).Click += delegate { ToggleMaximize(); };
            ((Button)_window.FindName("CloseButton")).Click += delegate { _window.Close(); };
            _pin.Click += delegate { TogglePin(); };
            _themeButton.Click += delegate { ToggleTheme(); };
            UpdateThemeButton();
            _pin.SetResourceReference(Control.ForegroundProperty, "ToolbarIcon");
            ((Grid)_window.FindName("TitleBar")).MouseLeftButtonDown += TitleBar_MouseLeftButtonDown;
            _window.KeyDown += Window_KeyDown;
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.T && (System.Windows.Input.Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                ToggleTheme();
                e.Handled = true;
            }
        }

        private void ToggleTheme()
        {
            _theme.Apply(!_theme.IsDark);
            UpdateThemeButton();
            ThemeManager.SavePreference(_theme.IsDark);
        }

        private void UpdateThemeButton()
        {
            if (_themeButton == null) return;
            _themeButton.Content = _theme.IsDark ? "\uE706" : "\uE708";
            _themeButton.ToolTip = (_theme.IsDark ? "切换到浅色外观" : "切换到深色外观") + " (Ctrl+T)";
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _engine.Start();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!_allowClose && _tray != null)
            {
                // The title-bar X / Alt+F4 only hides the window: Pulse keeps sampling
                // in the background until "退出 Pulse" is picked from the tray menu.
                e.Cancel = true;
                HideToTray();
                return;
            }

            _closed = true;
            TrayToast.Close();
            if (_tray != null)
            {
                _tray.Dispose();
                _tray = null;
            }
            try { _recorder.Save(); }
            catch { }
            _engine.Dispose();
        }

        private void HideToTray()
        {
            if (_hidden) return;
            _hidden = true;

            _window.Hide();

            // Keep what has been recorded so far: if the machine is shut down later
            // the session is already on disk instead of dying with the process.
            try { _recorder.Save(); }
            catch { }

            if (!_trayHintShown)
            {
                _trayHintShown = true;
                ShowTrayHint();
            }
        }

        private void ShowTrayHint()
        {
            try
            {
                TrayToast.Show(
                    "Pulse 仍在后台运行",
                    "点击系统托盘中的 Pulse 图标可重新打开窗口；右键该图标并选择“退出 Pulse”可完全关闭。",
                    ResourceBrush("CardBg", Brushes.White),
                    ResourceBrush("CardBorder", Brushes.Gray),
                    ResourceBrush("TextPrimary", Brushes.Black),
                    ResourceBrush("TextSecondary", Brushes.DimGray),
                    ShowFromTray);
            }
            catch { }
        }

        private Brush ResourceBrush(string key, Brush fallback)
        {
            var brush = _window.Resources[key] as Brush;
            return brush ?? fallback;
        }

        private void ShowFromTray()
        {
            if (_closed || _window == null) return;
            try
            {
                TrayToast.Close();
                if (!_window.IsVisible) _window.Show();
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();

                var helper = new WindowInteropHelper(_window);
                if (helper.Handle != IntPtr.Zero) Native.SetForegroundWindow(helper.Handle);

                _hidden = false;
            }
            catch { }
        }

        private void ExitFromTray()
        {
            try
            {
                _allowClose = true;
                TrayToast.Close();
                if (_tray != null)
                {
                    _tray.Dispose();
                    _tray = null;
                }
                _window.Close();
            }
            catch { }
        }

        private void Tray_Activated(object sender, EventArgs e)
        {
            ShowFromTray();
        }

        private void Tray_ContextMenuRequested(object sender, EventArgs e)
        {
            if (_closed) return;
            try
            {
                ContextMenu menu = BuildTrayMenu();
                menu.IsOpen = true;
            }
            catch { }
        }

        private ContextMenu BuildTrayMenu()
        {
            // The popup lives outside the window, so it cannot see the window's
            // DynamicResource brushes: bake the current palette into the XAML.
            string xaml = string.Format(CultureInfo.InvariantCulture, TrayMenuXaml,
                HexResource("TextPrimary"), HexResource("CardBg"), HexResource("CardBorder"),
                HexResource("TextPrimary"), HexResource("Hover"), HexResource("Hairline"));

            var menu = (ContextMenu)XamlReader.Parse(xaml);

            // The shared separator style is not always resolved inside a popup, so
            // give the line its own template with the exact hairline colour.
            var separatorTemplate = new ControlTemplate(typeof(Separator));
            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(Border.HeightProperty, 1.0);
            line.SetValue(Border.MarginProperty, new Thickness(9, 4, 9, 4));
            line.SetValue(Border.BackgroundProperty, ResourceBrush("Hairline", Brushes.Gray));
            separatorTemplate.VisualTree = line;

            foreach (object entry in menu.Items)
            {
                var item = entry as MenuItem;
                if (item != null)
                {
                    if (item.Header is string && ((string)item.Header).IndexOf("退出", StringComparison.Ordinal) >= 0)
                        item.Click += delegate { ExitFromTray(); };
                    else
                        item.Click += delegate { ShowFromTray(); };
                    continue;
                }

                var separator = entry as Separator;
                if (separator != null) separator.Template = separatorTemplate;
            }

            return menu;
        }

        private string HexResource(string key)
        {
            var solid = _window.Resources[key] as SolidColorBrush;
            if (solid == null) return "#FF000000";
            Color c = solid.Color;
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}{3:X2}",
                c.A, c.R, c.G, c.B);
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (_maximize != null)
            {
                _maximize.ToolTip = _window.WindowState == WindowState.Maximized ? "还原窗口" : "最大化窗口";
                _maximize.Content = _window.WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            }
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            var source = PresentationSource.FromVisual(_window) as HwndSource;
            if (source != null) source.AddHook(WindowProc);
        }

        private static IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_GETMINMAXINFO)
                Native.ConstrainMaximizedWindow(hwnd, lParam);
            return IntPtr.Zero;
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }
            try { _window.DragMove(); }
            catch { }
        }

        private void ToggleMaximize()
        {
            _window.WindowState = _window.WindowState == WindowState.Maximized
                ? WindowState.Normal : WindowState.Maximized;
        }

        private void TogglePin()
        {
            _window.Topmost = !_window.Topmost;
            _pin.SetResourceReference(Control.ForegroundProperty, _window.Topmost ? "Accent" : "ToolbarIcon");
        }

        private void Relaunch_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.IsElevated) return;
            try
            {
                var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location);
                info.UseShellExecute = true;
                info.Verb = "runas";
                Process.Start(info);
                _window.Close();
            }
            catch { }
        }

        private void Engine_Updated(SystemSnapshot snapshot)
        {
            if (_closed || _window == null) return;
            _window.Dispatcher.BeginInvoke(new Action<SystemSnapshot>(ApplySnapshot), snapshot);
        }

        private void ApplySnapshot(SystemSnapshot s)
        {
            if (_closed) return;
            if (_hidden)
            {
                // Window is in the tray: keep the session log going, but skip every
                // UI update so a hidden window costs almost no CPU.
                _recorder.Add(s);
                return;
            }

            _recorder.Add(s);

            _cpuPercentText = s.CpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            _gpuPercentText = s.GpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            _ramPercentText = s.RamPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            _downloadText = RateFormatter.Format(s.DownRate);
            _uploadText = RateFormatter.Format(s.UpRate);
            _cpuDetail = Environment.ProcessorCount + " 线程" +
                (string.IsNullOrEmpty(s.CpuFrequency) ? "" : " · " + s.CpuFrequency);
            _gpuDetail = ShortGpuName(s.GpuName);
            if (s.GpuMemTotal > 0)
                _gpuDetail += " · 显存 " + FormatGB(s.GpuMemUsed) + "/" + FormatGB(s.GpuMemTotal) + " GB";
            _ramDetail = FormatGB(s.RamUsed) + " / " + FormatGB(s.RamTotal) + " GB 已用";
            _networkDetail = "累计 ↓ " + RateFormatter.FormatBytes(s.TotalDown) + " · ↑ " + RateFormatter.FormatBytes(s.TotalUp);
            _totalDownText = RateFormatter.FormatBytes(s.TotalDown);
            _totalUpText = RateFormatter.FormatBytes(s.TotalUp);
            _networkTooltip = "本次运行 ↓ " + RateFormatter.FormatBytes(s.SessionDown) +
                " · ↑ " + RateFormatter.FormatBytes(s.SessionUp) +
                "\n累计总量已保存到 PulseData\\network_totals.txt";
            _processCountText = s.ProcessCount + " 个";
            _lastUpdatedText = "最后更新 " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);
            _osName = s.OsName;
            _cpuName = s.CpuName;
            _gpuName = s.GpuName;
            _ramTotalText = FormatGB(s.RamTotal) + " GB";
            _uptime = s.Uptime;

            OnPropertyChanged("CpuPercentText");
            OnPropertyChanged("GpuPercentText");
            OnPropertyChanged("RamPercentText");
            OnPropertyChanged("DownloadText");
            OnPropertyChanged("UploadText");
            OnPropertyChanged("CpuDetail");
            OnPropertyChanged("GpuDetail");
            OnPropertyChanged("RamDetail");
            OnPropertyChanged("NetworkDetail");
            OnPropertyChanged("NetworkTooltip");
            OnPropertyChanged("TotalDownText");
            OnPropertyChanged("TotalUpText");
            OnPropertyChanged("ProcessCountText");
            OnPropertyChanged("LastUpdatedText");
            OnPropertyChanged("OsName");
            OnPropertyChanged("CpuName");
            OnPropertyChanged("GpuName");
            OnPropertyChanged("RamTotalText");
            OnPropertyChanged("Uptime");

            _cpuRing.AnimateTo(s.CpuPercent);
            _gpuRing.AnimateTo(s.GpuPercent);
            _ramRing.AnimateTo(s.RamPercent);
            AddHistory(_cpuHistory, s.CpuPercent);
            AddHistory(_gpuHistory, s.GpuPercent);
            AddHistory(_ramHistory, s.RamPercent);
            AddHistory(_netHistory, s.DownRate + s.UpRate);
            _cpuSpark.SetValues(_cpuHistory);
            _gpuSpark.SetValues(_gpuHistory);
            _ramSpark.SetValues(_ramHistory);
            _netSpark.SetValues(_netHistory);

            _keyboard = s.Keyboard ?? new PeripheralInfo("键盘", "\uE765");
            _mouse = s.Mouse ?? new PeripheralInfo("鼠标", "\uE962");
            OnPropertyChanged("Keyboard");
            OnPropertyChanged("Mouse");

            if (s.IsElevated)
            {
                _adminBadge.SetResourceReference(Border.BackgroundProperty, "BadgeOkBg");
                _adminBadge.SetResourceReference(Border.BorderBrushProperty, "BadgeOkBorder");
                _adminBadgeText.Text = "管理员";
                _adminBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "BadgeOkText");
                _adminBadgeIcon.SetResourceReference(TextBlock.ForegroundProperty, "BadgeOkText");
            }
            else
            {
                _adminBadge.SetResourceReference(Border.BackgroundProperty, "BadgeWarnBg");
                _adminBadge.SetResourceReference(Border.BorderBrushProperty, "BadgeWarnBorder");
                _adminBadgeText.Text = "基础模式";
                _adminBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "BadgeWarnText");
                _adminBadgeIcon.SetResourceReference(TextBlock.ForegroundProperty, "BadgeWarnText");
            }

            if (s.ProcessesUpdated) SyncProcesses(s.Processes);

            if (!s.NetworkActive)
            {
                _warning.Visibility = Visibility.Visible;
                _warningText.Text = string.IsNullOrEmpty(s.NetworkError)
                    ? "每程序流量需要管理员权限，当前仅显示系统总流量。"
                    : "每程序流量暂不可用：" + s.NetworkError;
                _relaunch.Visibility = s.IsElevated ? Visibility.Collapsed : Visibility.Visible;
                _statusDot.SetResourceReference(Shape.FillProperty, "StatusWarn");
                _realtimeDot.SetResourceReference(Shape.FillProperty, "StatusWarn");
                _realtimeText.Text = "基础";
                _statusLabel.Text = "基础监控";
            }
            else
            {
                _warning.Visibility = Visibility.Collapsed;
                _statusDot.SetResourceReference(Shape.FillProperty, "StatusOk");
                _realtimeDot.SetResourceReference(Shape.FillProperty, "StatusOk");
                _realtimeText.Text = "实时";
                _statusLabel.Text = "实时监控中";
            }
        }

        private void SyncProcesses(List<ProcessSample> samples)
        {
            if (samples == null) return;
            var incoming = new Dictionary<int, ProcessSample>(samples.Count);
            foreach (var s in samples) incoming[s.Pid] = s;

            var remove = new List<int>();
            foreach (var pair in _rowMap)
            {
                if (!incoming.ContainsKey(pair.Key)) remove.Add(pair.Key);
            }
            foreach (int pid in remove)
            {
                var row = _rowMap[pid];
                _rows.Remove(row);
                _rowMap.Remove(pid);
            }

            foreach (var s in samples)
            {
                ProcessRow row;
                if (!_rowMap.TryGetValue(s.Pid, out row))
                {
                    row = new ProcessRow(s.Pid, s.Name);
                    _rowMap[s.Pid] = row;
                    _rows.Add(row);
                }
                row.Update(s);
            }

            _view.Refresh();
        }

        private bool FilterProcess(object item)
        {
            var row = item as ProcessRow;
            if (row == null) return false;
            if (string.IsNullOrEmpty(_searchText)) return true;
            if (row.Name.IndexOf(_searchText, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
            return row.Pid.ToString(CultureInfo.InvariantCulture).IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            _searchText = _search.Text ?? "";
            _searchPlaceholder.Visibility = _searchText.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _view.Refresh();
        }

        private void Grid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            string property = e.Column.SortMemberPath;
            if (string.IsNullOrEmpty(property)) return;
            e.Handled = true;

            if (_sortProperty == property)
            {
                _sortDirection = _sortDirection == ListSortDirection.Ascending
                    ? ListSortDirection.Descending : ListSortDirection.Ascending;
            }
            else
            {
                _sortProperty = property;
                _sortDirection = property == "Name" ? ListSortDirection.Ascending : ListSortDirection.Descending;
            }

            _view.SortDescriptions.Clear();
            _view.SortDescriptions.Add(new SortDescription(_sortProperty, _sortDirection));
            foreach (var column in _grid.Columns) column.SortDirection = null;
            e.Column.SortDirection = _sortDirection;
            _view.Refresh();
        }

        private static void AddHistory(List<double> list, double value)
        {
            list.Add(value);
            while (list.Count > 45) list.RemoveAt(0);
        }

        private static string FormatGB(double bytes)
        {
            return (bytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string ShortGpuName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "图形处理器";
            return name.Replace("NVIDIA GeForce ", "").Replace("AMD Radeon ", "").Replace("Intel(R) ", "");
        }

        // Tray menu. {0} item text, {1} menu background, {2} menu border,
        // {3} item text, {4} hover background, {5} separator.
        private const string TrayMenuXaml = @"
<ContextMenu xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
             xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
             Placement='MousePoint'
             StaysOpen='False'
             HasDropShadow='False'
             SnapsToDevicePixels='True'
             UseLayoutRounding='True'
             FontFamily='Segoe UI, Microsoft YaHei UI'
             FontSize='12.5'
             Foreground='{3}'>
    <ContextMenu.Template>
        <ControlTemplate TargetType='ContextMenu'>
            <Grid Margin='12'>
                <Border Background='{1}' BorderBrush='{2}' BorderThickness='1'
                        CornerRadius='10' Padding='5' MinWidth='188'>
                    <Border.Effect>
                        <DropShadowEffect BlurRadius='14' ShadowDepth='2' Direction='270'
                                          Opacity='0.32' Color='#000000'/>
                    </Border.Effect>
                    <StackPanel IsItemsHost='True'/>
                </Border>
            </Grid>
        </ControlTemplate>
    </ContextMenu.Template>
    <ContextMenu.Resources>
        <Style TargetType='MenuItem'>
            <Setter Property='Foreground' Value='{3}'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='MenuItem'>
                        <Border x:Name='ItemBorder' Background='Transparent' CornerRadius='7' Padding='14,8'>
                            <ContentPresenter ContentSource='Header' RecognizesAccessKey='True'
                                              VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsHighlighted' Value='True'>
                                <Setter TargetName='ItemBorder' Property='Background' Value='{4}'/>
                            </Trigger>
                            <Trigger Property='IsEnabled' Value='False'>
                                <Setter Property='Opacity' Value='0.45'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style TargetType='Separator'>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Separator'>
                        <Border Height='1' Background='{5}' Margin='9,4'/>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </ContextMenu.Resources>
    <MenuItem Header='打开主界面'/>
    <Separator/>
    <MenuItem Header='退出 Pulse'/>
</ContextMenu>";

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
