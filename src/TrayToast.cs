using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace PulseMonitor
{
    /// <summary>
    /// Small, non-activating notice near the notification area. It replaces the
    /// legacy tray balloon, which Windows 10/11 silently drops for applications
    /// that have no Start-menu shortcut (and therefore no AppUserModelID).
    /// </summary>
    internal static class TrayToast
    {
        private static Window _current;

        public static void Show(string title, string body, Brush background, Brush borderBrush,
            Brush titleBrush, Brush bodyBrush, Action onClick)
        {
            Close();

            var titleBlock = new TextBlock();
            titleBlock.Text = title;
            titleBlock.FontSize = 12.5;
            titleBlock.FontWeight = FontWeights.SemiBold;
            titleBlock.Foreground = titleBrush;

            var bodyBlock = new TextBlock();
            bodyBlock.Text = body;
            bodyBlock.FontSize = 11.5;
            bodyBlock.Foreground = bodyBrush;
            bodyBlock.TextWrapping = TextWrapping.Wrap;
            bodyBlock.LineHeight = 18;
            bodyBlock.Margin = new Thickness(0, 4, 0, 0);

            var stack = new StackPanel();
            stack.Children.Add(titleBlock);
            stack.Children.Add(bodyBlock);

            var shadow = new DropShadowEffect();
            shadow.BlurRadius = 18;
            shadow.ShadowDepth = 3;
            shadow.Direction = 270;
            shadow.Opacity = 0.28;
            shadow.Color = Colors.Black;

            var card = new Border();
            card.Background = background;
            card.BorderBrush = borderBrush;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(12);
            card.Padding = new Thickness(15, 12, 15, 13);
            card.MaxWidth = 368;
            card.Child = stack;
            card.Effect = shadow;
            card.Cursor = System.Windows.Input.Cursors.Hand;

            // Extra margin gives the drop shadow room; the window itself is transparent.
            var host = new Grid();
            host.Margin = new Thickness(16);
            host.Children.Add(card);

            var window = new Window();
            window.WindowStyle = WindowStyle.None;
            window.AllowsTransparency = true;
            window.Background = Brushes.Transparent;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.Topmost = true;
            window.ResizeMode = ResizeMode.NoResize;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.Content = host;
            window.Opacity = 0;

            var timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(6);
            timer.Tick += delegate
            {
                timer.Stop();
                FadeOut(window);
            };

            window.MouseEnter += delegate { timer.Stop(); };
            window.MouseLeave += delegate
            {
                timer.Stop();
                timer.Start();
            };
            window.MouseLeftButtonUp += delegate
            {
                timer.Stop();
                try
                {
                    if (onClick != null) onClick();
                }
                catch { }
                Close();
            };
            window.Loaded += delegate
            {
                Place(window);
                var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180));
                window.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                timer.Start();
            };
            window.SizeChanged += delegate { Place(window); };
            window.Closed += delegate { timer.Stop(); };

            _current = window;
            window.Show();
        }

        public static void Close()
        {
            Window window = _current;
            _current = null;
            if (window == null) return;
            try { window.Close(); }
            catch { }
        }

        private static void Place(Window window)
        {
            try
            {
                Rect area = SystemParameters.WorkArea;
                double left = area.Right - window.ActualWidth - 8;
                double top = area.Bottom - window.ActualHeight - 8;
                if (left < area.Left) left = area.Left;
                if (top < area.Top) top = area.Top;
                window.Left = left;
                window.Top = top;
            }
            catch { }
        }

        private static void FadeOut(Window window)
        {
            try
            {
                var fade = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(260));
                fade.Completed += delegate
                {
                    if (ReferenceEquals(_current, window)) _current = null;
                    try { window.Close(); }
                    catch { }
                };
                window.BeginAnimation(UIElement.OpacityProperty, fade);
            }
            catch { }
        }
    }
}
