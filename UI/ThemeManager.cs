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
        public SolidColorBrush CardHoverBorder { get; set; }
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
                // Slate — calm layered charcoal with readable contrast, no pure black
                Color baseColor = Color.FromRgb(26, 27, 31);
                return new PebblePalette
                {
                    IsDark = true,
                    SurfaceBase = baseColor,
                    SurfaceBrush = Freeze(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
                    ShadowBrush = Freeze(Color.FromArgb(56, 0, 0, 0)),
                    BorderBrush = Freeze(Color.FromArgb(230, 50, 55, 65)),
                    CardHoverBorder = Freeze(Color.FromArgb(235, 72, 80, 96)),
                    DividerBrush = Freeze(Color.FromArgb(165, 44, 49, 58)),
                    HoverBrush = Freeze(Color.FromRgb(45, 49, 58)),
                    TrackBrush = Freeze(Color.FromRgb(44, 48, 57)),
                    TextPrimary = Freeze(Color.FromRgb(237, 239, 243)),
                    TextSecondary = Freeze(Color.FromRgb(176, 183, 194)),
                    TextMuted = Freeze(Color.FromRgb(139, 147, 162)),
                    Accent = Freeze(Color.FromRgb(123, 176, 255)),
                    AccentTint = Freeze(Color.FromArgb(30, 123, 176, 255)),
                    DotGood = Freeze(Color.FromRgb(110, 204, 142)),
                    DotWarn = Freeze(Color.FromRgb(244, 196, 92)),
                    DotAlert = Freeze(Color.FromRgb(240, 122, 114)),
                    WarnTint = Freeze(Color.FromArgb(32, 244, 196, 92)),
                    AlertTint = Freeze(Color.FromArgb(32, 240, 122, 114)),
                    CodeText = Freeze(Color.FromRgb(184, 170, 250)),
                    CodeTint = Freeze(Color.FromArgb(30, 184, 170, 250)),
                    UrlText = Freeze(Color.FromRgb(108, 202, 218)),
                    UrlTint = Freeze(Color.FromArgb(28, 108, 202, 218)),
                    PillBg = Freeze(Color.FromRgb(35, 38, 45)),
                    InputBg = Freeze(Color.FromRgb(21, 23, 27)),
                    InputBorder = Freeze(Color.FromRgb(54, 59, 70))
                };
            }
            else
            {
                // Paper — warm off-white editorial surface with soft layered contrast, no harsh pure-white slabs
                Color baseColor = Color.FromRgb(248, 248, 246);
                return new PebblePalette
                {
                    IsDark = false,
                    SurfaceBase = baseColor,
                    SurfaceBrush = Freeze(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
                    ShadowBrush = Freeze(Color.FromArgb(22, 0, 0, 0)),
                    BorderBrush = Freeze(Color.FromArgb(235, 216, 220, 228)),
                    CardHoverBorder = Freeze(Color.FromArgb(240, 184, 192, 206)),
                    DividerBrush = Freeze(Color.FromArgb(200, 226, 230, 236)),
                    HoverBrush = Freeze(Color.FromRgb(231, 234, 240)),
                    TrackBrush = Freeze(Color.FromRgb(225, 229, 236)),
                    TextPrimary = Freeze(Color.FromRgb(24, 28, 34)),
                    TextSecondary = Freeze(Color.FromRgb(78, 85, 99)),
                    TextMuted = Freeze(Color.FromRgb(104, 112, 126)),
                    Accent = Freeze(Color.FromRgb(24, 102, 216)),
                    AccentTint = Freeze(Color.FromArgb(20, 24, 102, 216)),
                    DotGood = Freeze(Color.FromRgb(24, 132, 60)),
                    DotWarn = Freeze(Color.FromRgb(186, 102, 0)),
                    DotAlert = Freeze(Color.FromRgb(204, 42, 34)),
                    WarnTint = Freeze(Color.FromArgb(22, 208, 120, 0)),
                    AlertTint = Freeze(Color.FromArgb(20, 204, 42, 34)),
                    CodeText = Freeze(Color.FromRgb(94, 58, 182)),
                    CodeTint = Freeze(Color.FromArgb(18, 94, 58, 182)),
                    UrlText = Freeze(Color.FromRgb(12, 112, 134)),
                    UrlTint = Freeze(Color.FromArgb(18, 12, 112, 134)),
                    PillBg = Freeze(Color.FromRgb(239, 241, 245)),
                    InputBg = Freeze(Color.FromRgb(253, 253, 252)),
                    InputBorder = Freeze(Color.FromRgb(207, 212, 222))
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
