using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace PulseMonitor
{
    public sealed class RingGauge : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            "Value", typeof(double), typeof(RingGauge),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
            "Accent", typeof(Brush), typeof(RingGauge),
            new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
            "Track", typeof(Brush), typeof(RingGauge),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x22, 0x2C, 0x3B)), FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
            "TextBrush", typeof(Brush), typeof(RingGauge),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ShowTextProperty = DependencyProperty.Register(
            "ShowText", typeof(bool), typeof(RingGauge),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Value
        {
            get { return (double)GetValue(ValueProperty); }
            set { SetValue(ValueProperty, value); }
        }

        public Brush Accent
        {
            get { return (Brush)GetValue(AccentProperty); }
            set { SetValue(AccentProperty, value); }
        }

        public Brush Track
        {
            get { return (Brush)GetValue(TrackProperty); }
            set { SetValue(TrackProperty, value); }
        }

        public Brush TextBrush
        {
            get { return (Brush)GetValue(TextBrushProperty); }
            set { SetValue(TextBrushProperty, value); }
        }

        public bool ShowText
        {
            get { return (bool)GetValue(ShowTextProperty); }
            set { SetValue(ShowTextProperty, value); }
        }

        public void AnimateTo(double value)
        {
            Value = Math.Max(0, Math.Min(100, value));
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 4 || h <= 4) return;

            double size = Math.Min(w, h);
            double thickness = Math.Max(4.0, size * 0.085);
            double radius = (size - thickness) / 2.0 - 1;
            Point center = new Point(w / 2.0, h / 2.0);
            var trackPen = new Pen(Track, thickness);
            trackPen.Freeze();
            dc.DrawEllipse(null, trackPen, center, radius, radius);

            double value = Math.Max(0, Math.Min(100, Value));
            if (value > 0.2)
            {
                double sweep = 360.0 * value / 100.0;
                var accentPen = new Pen(Accent, thickness);
                accentPen.StartLineCap = PenLineCap.Round;
                accentPen.EndLineCap = PenLineCap.Round;
                accentPen.Freeze();

                if (sweep >= 359.7)
                {
                    dc.DrawEllipse(null, accentPen, center, radius, radius);
                }
                else
                {
                    Point start = PointOnCircle(center, radius, -90);
                    Point end = PointOnCircle(center, radius, -90 + sweep);
                    var geometry = new StreamGeometry();
                    using (var ctx = geometry.Open())
                    {
                        ctx.BeginFigure(start, false, false);
                        ctx.ArcTo(end, new Size(radius, radius), 0, sweep > 180,
                            SweepDirection.Clockwise, true, false);
                    }
                    geometry.Freeze();
                    dc.DrawGeometry(null, accentPen, geometry);
                }
            }

            if (!ShowText) return;
            string text = Math.Round(value).ToString(CultureInfo.InvariantCulture) + "%";
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Brush textBrush = TextBrush ?? Brushes.White;
            var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), Math.Max(12, size * 0.25), textBrush, dpi);
            dc.DrawText(formatted, new Point(center.X - formatted.Width / 2.0, center.Y - formatted.Height / 2.0));
        }

        private static Point PointOnCircle(Point center, double radius, double angleDegrees)
        {
            double rad = angleDegrees * Math.PI / 180.0;
            return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
        }
    }

    public sealed class Sparkline : FrameworkElement
    {
        private readonly List<double> _values = new List<double>();
        private Brush _accent = Brushes.DeepSkyBlue;

        public Brush Accent
        {
            get { return _accent; }
            set { _accent = value ?? Brushes.DeepSkyBlue; InvalidateVisual(); }
        }

        public void SetValues(IList<double> values)
        {
            _values.Clear();
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++) _values.Add(values[i]);
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 2 || h <= 2 || _values.Count < 2) return;

            double min = double.MaxValue;
            double max = double.MinValue;
            for (int i = 0; i < _values.Count; i++)
            {
                double v = _values[i];
                if (v < min) min = v;
                if (v > max) max = v;
            }
            if (max - min < 0.0001) { max = min + 1; }
            double pad = 2;

            var points = new List<Point>(_values.Count);
            for (int i = 0; i < _values.Count; i++)
            {
                double x = i * w / (_values.Count - 1.0);
                double y = h - pad - (_values[i] - min) / (max - min) * (h - pad * 2);
                points.Add(new Point(x, y));
            }

            Color color = Colors.DeepSkyBlue;
            var solid = _accent as SolidColorBrush;
            if (solid != null) color = solid.Color;

            var fill = new LinearGradientBrush(
                Color.FromArgb(72, color.R, color.G, color.B),
                Color.FromArgb(0, color.R, color.G, color.B), 90);
            fill.Freeze();

            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(0, h), true, true);
                ctx.LineTo(points[0], true, false);
                for (int i = 1; i < points.Count; i++) ctx.LineTo(points[i], true, false);
                ctx.LineTo(new Point(w, h), true, false);
            }
            area.Freeze();
            dc.DrawGeometry(fill, null, area);

            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(points[0], false, false);
                for (int i = 1; i < points.Count; i++) ctx.LineTo(points[i], true, false);
            }
            line.Freeze();
            var pen = new Pen(_accent, 1.4);
            pen.LineJoin = PenLineJoin.Round;
            pen.Freeze();
            dc.DrawGeometry(null, pen, line);
        }
    }

    public sealed class UsageBar : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            "Value", typeof(double), typeof(UsageBar),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
            "Text", typeof(string), typeof(UsageBar),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
            "Accent", typeof(Brush), typeof(UsageBar),
            new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
            "Track", typeof(Brush), typeof(UsageBar),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x1A, 0x22, 0x30)), FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
            "TextBrush", typeof(Brush), typeof(UsageBar),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0xD8, 0xE1, 0xEF)), FrameworkPropertyMetadataOptions.AffectsRender));

        public double Value
        {
            get { return (double)GetValue(ValueProperty); }
            set { SetValue(ValueProperty, value); }
        }

        public string Text
        {
            get { return (string)GetValue(TextProperty); }
            set { SetValue(TextProperty, value); }
        }

        public Brush Accent
        {
            get { return (Brush)GetValue(AccentProperty); }
            set { SetValue(AccentProperty, value); }
        }

        public Brush Track
        {
            get { return (Brush)GetValue(TrackProperty); }
            set { SetValue(TrackProperty, value); }
        }

        public Brush TextBrush
        {
            get { return (Brush)GetValue(TextBrushProperty); }
            set { SetValue(TextBrushProperty, value); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 2 || h <= 2) return;

            double radius = h / 2.0;
            dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, w, h), radius, radius);

            double value = Math.Max(0, Math.Min(100, Value));
            if (value > 0)
            {
                double fillWidth = Math.Max(2.0, Math.Min(w, w * value / 100.0));
                var baseColor = Colors.DeepSkyBlue;
                var solid = Accent as SolidColorBrush;
                if (solid != null) baseColor = solid.Color;
                double fillRadius = Math.Min(radius, fillWidth / 2.0);
                var fillBrush = new SolidColorBrush(Color.FromArgb(46, baseColor.R, baseColor.G, baseColor.B));
                fillBrush.Freeze();
                dc.DrawRoundedRectangle(fillBrush, null, new Rect(0, 0, fillWidth, h), fillRadius, fillRadius);

                var lineBrush = new SolidColorBrush(Color.FromArgb(220, baseColor.R, baseColor.G, baseColor.B));
                lineBrush.Freeze();
                dc.DrawRoundedRectangle(lineBrush, null, new Rect(0, h - 2.4, fillWidth, 2.4), 1.2, 1.2);
            }

            string text = Text ?? "";
            if (text.Length == 0) return;
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), Math.Max(11, Math.Min(13.5, h * 0.58)), TextBrush, dpi);
            formatted.MaxTextWidth = Math.Max(4, w - 14);
            formatted.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(formatted, new Point(8, (h - formatted.Height) / 2.0));
        }
    }
}
