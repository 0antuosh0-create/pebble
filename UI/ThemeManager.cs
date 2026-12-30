using System;
using System.Windows.Media;
using Microsoft.Win32;
using Pebble.Models;

namespace Pebble.UI
{
    public class PebblePalette
    {
        public bool IsDark { get; set; }
        public Color SurfaceBase { get; set; }
        public SolidColorBrush SurfaceBrush { get; set; }
        public SolidColorBrush ShadowBrush { get; set; }
        public SolidColorBrush BorderBrush { get; set; }
        public SolidColorBrush DividerBrush { get; set; }
        public SolidColorBrush HoverBrush { get; set; }
        public SolidColorBrush TrackBrush { get; set; }
        public SolidColorBrush TextPrimary { get; set; }
        public SolidColorBrush TextSecondary { get; set; }
        public SolidColorBrush TextMuted { get; set; }
        public SolidColorBrush Accent { get; set; }
        public SolidColorBrush AccentTint { get; set; }
        public SolidColorBrush DotGood { get; set; }
        public SolidColorBrush DotWarn { get; set; }
        public SolidColorBrush DotAlert { get; set; }
        public SolidColorBrush WarnTint { get; set; }
        public SolidColorBrush AlertTint { get; set; }
        public SolidColorBrush CodeText { get; set; }
        public SolidColorBrush CodeTint { get; set; }
        public SolidColorBrush UrlText { get; set; }
        public SolidColorBrush UrlTint { get; set; }
        public SolidColorBrush PillBg { get; set; }
        public SolidColorBrush InputBg { get; set; }
        public SolidColorBrush InputBorder { get; set; }
    }

    public static class ThemeManager
    {
        public static bool IsWindowsDarkMode()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val != null)
                        {
                            return Convert.ToInt32(val) == 0;
                        }
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        public static PebblePalette ResolvePalette(ThemePreference pref, double opacity)
        {
            bool dark;
            if (pref == ThemePreference.Dark)
            {
                dark = true;
            }
            else if (pref == ThemePreference.Light)
            {
                dark = false;
            }
            else
            {
                dark = IsWindowsDarkMode();
            }

            double clamped = Math.Max(0.50, Math.Min(1.0, opacity));
            byte alpha = (byte)Math.Round(clamped * 255.0);

            if (dark)
            {
                Color baseColor = Color.FromRgb(24, 25, 29);
                return new PebblePalette
                {
                    IsDark = true,
                    SurfaceBase = baseColor,
                    SurfaceBrush = Freeze(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
                    ShadowBrush = Freeze(Color.FromArgb(52, 0, 0, 0)),
                    BorderBrush = Freeze(Color.FromArgb(230, 48, 52, 60)),
                    DividerBrush = Freeze(Color.FromArgb(150, 44, 48, 56)),
                    HoverBrush = Freeze(Color.FromRgb(42, 46, 54)),
                    TrackBrush = Freeze(Color.FromRgb(42, 46, 54)),
                    TextPrimary = Freeze(Color.FromRgb(236, 238, 242)),
                    TextSecondary = Freeze(Color.FromRgb(166, 172, 182)),
                    TextMuted = Freeze(Color.FromRgb(120, 126, 138)),
                    Accent = Freeze(Color.FromRgb(118, 170, 248)),
                    AccentTint = Freeze(Color.FromArgb(34, 118, 170, 248)),
                    DotGood = Freeze(Color.FromRgb(110, 200, 140)),
                    DotWarn = Freeze(Color.FromRgb(244, 194, 86)),
                    DotAlert = Freeze(Color.FromRgb(238, 116, 108)),
                    WarnTint = Freeze(Color.FromArgb(34, 244, 194, 86)),
                    AlertTint = Freeze(Color.FromArgb(34, 238, 116, 108)),
                    CodeText = Freeze(Color.FromRgb(176, 162, 246)),
                    CodeTint = Freeze(Color.FromArgb(32, 176, 162, 246)),
                    UrlText = Freeze(Color.FromRgb(108, 198, 212)),
                    UrlTint = Freeze(Color.FromArgb(30, 108, 198, 212)),
                    PillBg = Freeze(Color.FromRgb(34, 37, 44)),
                    InputBg = Freeze(Color.FromRgb(20, 22, 26)),
                    InputBorder = Freeze(Color.FromRgb(54, 58, 68))
                };
            }
            else
            {
                Color baseColor = Color.FromRgb(251, 251, 250);
                return new PebblePalette
                {
                    IsDark = false,
                    SurfaceBase = baseColor,
                    SurfaceBrush = Freeze(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
                    ShadowBrush = Freeze(Color.FromArgb(20, 0, 0, 0)),
                    BorderBrush = Freeze(Color.FromArgb(235, 220, 224, 231)),
                    DividerBrush = Freeze(Color.FromArgb(190, 228, 232, 238)),
                    HoverBrush = Freeze(Color.FromRgb(238, 241, 245)),
                    TrackBrush = Freeze(Color.FromRgb(228, 232, 238)),
                    TextPrimary = Freeze(Color.FromRgb(26, 29, 34)),
                    TextSecondary = Freeze(Color.FromRgb(86, 92, 102)),
                    TextMuted = Freeze(Color.FromRgb(124, 130, 140)),
                    Accent = Freeze(Color.FromRgb(24, 104, 219)),
                    AccentTint = Freeze(Color.FromArgb(22, 24, 104, 219)),
                    DotGood = Freeze(Color.FromRgb(28, 136, 62)),
                    DotWarn = Freeze(Color.FromRgb(196, 104, 0)),
                    DotAlert = Freeze(Color.FromRgb(210, 44, 34)),
                    WarnTint = Freeze(Color.FromArgb(22, 216, 124, 0)),
                    AlertTint = Freeze(Color.FromArgb(20, 210, 44, 34)),
                    CodeText = Freeze(Color.FromRgb(98, 64, 186)),
                    CodeTint = Freeze(Color.FromArgb(20, 98, 64, 186)),
                    UrlText = Freeze(Color.FromRgb(14, 118, 140)),
                    UrlTint = Freeze(Color.FromArgb(20, 14, 118, 140)),
                    PillBg = Freeze(Color.FromRgb(242, 244, 247)),
                    InputBg = Freeze(Color.FromRgb(255, 255, 255)),
                    InputBorder = Freeze(Color.FromRgb(212, 216, 224))
                };
            }
        }

        private static SolidColorBrush Freeze(Color color)
        {
            SolidColorBrush b = new SolidColorBrush(color);
            b.Freeze();
            return b;
        }
    }
}
