using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace PulseMonitor
{
    /// <summary>
    /// Light / dark palettes for the macOS-inspired shell. The light palette lives in
    /// MainWindow.xaml; switching simply swaps the brush resources at runtime, so every
    /// DynamicResource reference updates without rebuilding the window.
    /// </summary>
    internal sealed class ThemeManager
    {
        internal static readonly string[] Keys = new string[]
        {
            "WindowBg", "AuroraBlue", "AuroraPurple", "WindowBorder",
            "CardBg", "CardBgAlt", "CardBorder", "Hairline",
            "TextPrimary", "TextSecondary", "TextTertiary", "TextQuaternary",
            "Accent", "AccentSoft", "Purple", "PurpleSoft", "Teal", "TealSoft",
            "Green", "GreenSoft", "Orange", "OrangeSoft", "Red", "RedSoft", "Pink", "PinkSoft",
            "FieldBg", "FieldBorder", "Hover", "Selected", "RingTrack", "ChipBg",
            "ToolbarIcon", "ToolbarHover", "TrafficRing", "TableHeaderText", "ScrollThumb",
            "WarningBg", "WarningBorder", "WarningText",
            "BadgeOkBg", "BadgeOkBorder", "BadgeOkText",
            "BadgeWarnBg", "BadgeWarnBorder", "BadgeWarnText",
            "StatusOk", "StatusWarn"
        };

        private readonly Window _window;
        private readonly Dictionary<string, object> _light = new Dictionary<string, object>();
        private static readonly Dictionary<string, object> Dark = BuildDark();

        public bool IsDark { get; private set; }

        public ThemeManager(Window window)
        {
            _window = window;
            foreach (string key in Keys)
            {
                _light[key] = window.Resources[key];
            }
        }

        public void Apply(bool dark)
        {
            IsDark = dark;
            foreach (string key in Keys)
            {
                object value = dark ? Dark[key] : _light[key];
                if (value != null) _window.Resources[key] = value;
            }
        }

        // ------------------------------------------------------------ preferences

        private static string PreferencePath
        {
            get { return Path.Combine(NetworkTotalsStore.ResolveDirectory(), "theme.txt"); }
        }

        public static bool? LoadPreference()
        {
            try
            {
                string path = PreferencePath;
                if (!File.Exists(path)) return null;
                string text = File.ReadAllText(path).Trim();
                if (string.Equals(text, "dark", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(text, "light", StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch { }
            return null;
        }

        public static void SavePreference(bool dark)
        {
            try
            {
                File.WriteAllText(PreferencePath, dark ? "dark" : "light");
            }
            catch { }
        }

        public static bool? CommandLineTheme()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 1; i < args.Length; i++)
                {
                    string arg = args[i].TrimStart('-', '/').ToLowerInvariant();
                    if (arg == "dark") return true;
                    if (arg == "light") return false;
                    if (arg == "theme" && i + 1 < args.Length)
                    {
                        string value = args[i + 1].ToLowerInvariant();
                        if (value == "dark") return true;
                        if (value == "light") return false;
                    }
                }
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------ dark palette

        private static Dictionary<string, object> BuildDark()
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal);
            d["WindowBg"] = Linear("#181B22", "#0E1015");
            d["AuroraBlue"] = Radial(Color.FromArgb(0x40, 0x0A, 0x84, 0xFF), Color.FromArgb(0x00, 0x0A, 0x84, 0xFF));
            d["AuroraPurple"] = Radial(Color.FromArgb(0x33, 0xAF, 0x52, 0xDE), Color.FromArgb(0x00, 0xAF, 0x52, 0xDE));
            d["WindowBorder"] = Solid("#2B2F39");
            d["CardBg"] = Solid("#1B1E26");
            d["CardBgAlt"] = Solid("#232730");
            d["CardBorder"] = Solid("#2D323C");
            d["Hairline"] = Solid("#292D36");
            d["TextPrimary"] = Solid("#F4F5F7");
            d["TextSecondary"] = Solid("#A6AAB4");
            d["TextTertiary"] = Solid("#7E828D");
            d["TextQuaternary"] = Solid("#5E626C");
            d["Accent"] = Solid("#0A84FF");
            d["AccentSoft"] = Solid("#182C46");
            d["Purple"] = Solid("#BF7AF0");
            d["PurpleSoft"] = Solid("#2C2039");
            d["Teal"] = Solid("#4CC9DE");
            d["TealSoft"] = Solid("#173039");
            d["Green"] = Solid("#30D158");
            d["GreenSoft"] = Solid("#17301F");
            d["Orange"] = Solid("#FFB340");
            d["OrangeSoft"] = Solid("#362817");
            d["Red"] = Solid("#FF6961");
            d["RedSoft"] = Solid("#3A1D1C");
            d["Pink"] = Solid("#FF6482");
            d["PinkSoft"] = Solid("#3A1D24");
            d["FieldBg"] = Solid("#23262E");
            d["FieldBorder"] = Solid("#323640");
            d["Hover"] = Solid("#252932");
            d["Selected"] = Solid("#1C2B44");
            d["RingTrack"] = Solid("#2A2E38");
            d["ChipBg"] = Solid("#262A33");
            d["ToolbarIcon"] = Solid("#A0A4AE");
            d["ToolbarHover"] = Solid("#2A2E38");
            d["TrafficRing"] = Solid("#40FFFFFF");
            d["TableHeaderText"] = Solid("#858A96");
            d["ScrollThumb"] = Solid("#3B404C");
            d["WarningBg"] = Solid("#322917");
            d["WarningBorder"] = Solid("#5B4724");
            d["WarningText"] = Solid("#F3D08C");
            d["BadgeOkBg"] = Solid("#172C1E");
            d["BadgeOkBorder"] = Solid("#2B5137");
            d["BadgeOkText"] = Solid("#7FE3BC");
            d["BadgeWarnBg"] = Solid("#322917");
            d["BadgeWarnBorder"] = Solid("#5B4724");
            d["BadgeWarnText"] = Solid("#F3D08C");
            d["StatusOk"] = Solid("#30D158");
            d["StatusWarn"] = Solid("#FFB340");
            return d;
        }

        private static Brush Solid(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static Brush Linear(string from, string to)
        {
            var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from),
                (Color)ColorConverter.ConvertFromString(to), new Point(0, 0), new Point(1, 1));
            brush.Freeze();
            return brush;
        }

        private static Brush Radial(Color inner, Color outer)
        {
            var brush = new RadialGradientBrush(inner, outer);
            brush.GradientOrigin = new Point(0.5, 0.5);
            brush.Center = new Point(0.5, 0.5);
            brush.RadiusX = 0.5;
            brush.RadiusY = 0.5;
            brush.Freeze();
            return brush;
        }
    }
}
