using System;
using System.Windows;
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
        public SolidColorBrush BorderBrush { get; set; }
        public SolidColorBrush DividerBrush { get; set; }
        public SolidColorBrush HoverBrush { get; set; }
        public SolidColorBrush TrackBrush { get; set; }
        public SolidColorBrush TextPrimary { get; set; }
        public SolidColorBrush TextSecondary { get; set; }
        public SolidColorBrush TextMuted { get; set; }
        public SolidColorBrush Accent { get; set; }
        public SolidColorBrush DotGood { get; set; }
        public SolidColorBrush DotWarn { get; set; }
        public SolidColorBrush DotAlert { get; set; }
        public SolidColorBrush PillBg { get; set; }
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
                Color baseColor = Color.FromRgb(30, 31, 34);
                return new PebblePalette
                {
                    IsDark = true,
                    SurfaceBase = baseColor,
                    SurfaceBrush = Freeze(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
                    BorderBrush = Freeze(Color.FromArgb(220, 52, 55, 62)),
                    DividerBrush = Freeze(Color.FromArgb(140, 48, 51, 58)),
                    HoverBrush = Freeze(Color.FromRgb(44, 47, 54)),
                    TrackBrush = Freeze(Color.FromRgb(45, 48, 56)),
                    TextPrimary = Freeze(Color.FromRgb(232, 234, 237)),
                    TextSecondary = Freeze(Color.FromRgb(168, 173, 180)),
                    TextMuted = Freeze(Color.FromRgb(122, 128, 136)),
                    Accent = Freeze(Color.FromRgb(138, 180, 248)),
                    DotGood = Freeze(Color.FromRgb(129, 201, 149)),
                    DotWarn = Freeze(Color.FromRgb(253, 214, 99)),
                    DotAlert = Freeze(Color.FromRgb(242, 139, 130)),
                    PillBg = Freeze(Color.FromRgb(40, 42, 48))
                };
            }
            else
            {
                Color baseColor = Color.FromRgb(252, 252, 250);
                return new PebblePalette
                {
                    IsDark = false,
                    SurfaceBase = baseColor,
                    SurfaceBrush = Freeze(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
                    BorderBrush = Freeze(Color.FromArgb(230, 222, 226, 232)),
                    DividerBrush = Freeze(Color.FromArgb(180, 232, 235, 240)),
                    HoverBrush = Freeze(Color.FromRgb(241, 243, 244)),
                    TrackBrush = Freeze(Color.FromRgb(232, 235, 240)),
                    TextPrimary = Freeze(Color.FromRgb(31, 31, 31)),
                    TextSecondary = Freeze(Color.FromRgb(95, 99, 104)),
                    TextMuted = Freeze(Color.FromRgb(128, 134, 139)),
                    Accent = Freeze(Color.FromRgb(26, 115, 232)),
                    DotGood = Freeze(Color.FromRgb(30, 142, 62)),
                    DotWarn = Freeze(Color.FromRgb(227, 116, 0)),
                    DotAlert = Freeze(Color.FromRgb(217, 48, 37)),
                    PillBg = Freeze(Color.FromRgb(241, 243, 246))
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
