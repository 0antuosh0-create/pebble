using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pebble.UI
{
    public static class WeatherIconHelper
    {
        private static readonly Geometry MoonGeom = FreezeGeom("M14.5,4.2 C10.3,4.2 7,7.5 7,11.7 C7,15.9 10.3,19.2 14.5,19.2 C16.3,19.2 18,18.6 19.3,17.5 C16.2,17.3 13.7,14.8 13.7,11.7 C13.7,8.6 16.2,6.1 19.3,5.9 C18,4.8 16.3,4.2 14.5,4.2 Z");
        private static readonly Geometry CloudGeom = FreezeGeom("M7.5,17 L17.5,17 C19.4,17 21,15.4 21,13.5 C21,11.7 19.6,10.2 17.9,10.0 C17.3,7.7 15.2,6 12.7,6 C9.8,6 7.5,8.2 7.3,11.0 C5.4,11.2 4,12.8 4,14.7 C4,16.0 5.5,17 7.5,17 Z");
        private static readonly Geometry BoltGeom = FreezeGeom("M12.5,14 L9.5,18.5 L12,18.5 L11,22 L15,17 L12.5,17 Z");

        private static readonly Brush SunBrush = FreezeBrush(249, 171, 0);
        private static readonly Brush SunGlowBrush = FreezeBrush(42, 249, 171, 0);
        private static readonly Brush MoonLightBrush = FreezeBrush(92, 133, 214);
        private static readonly Brush MoonDarkBrush = FreezeBrush(138, 180, 248);
        private static readonly Brush CloudLightBrush = FreezeBrush(154, 160, 166);
        private static readonly Brush CloudDarkBrush = FreezeBrush(218, 222, 228);
        private static readonly Brush CloudSoftLightBrush = FreezeBrush(189, 193, 198);
        private static readonly Brush CloudSoftDarkBrush = FreezeBrush(185, 192, 200);
        private static readonly Brush RainLightBrush = FreezeBrush(66, 133, 244);
        private static readonly Brush RainDarkBrush = FreezeBrush(138, 180, 248);

        private static Geometry FreezeGeom(string data)
        {
            Geometry g = Geometry.Parse(data);
            g.Freeze();
            return g;
        }

        private static Brush FreezeBrush(byte r, byte g, byte b)
        {
            SolidColorBrush sb = new SolidColorBrush(Color.FromRgb(r, g, b));
            sb.Freeze();
            return sb;
        }

        private static Brush FreezeBrush(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush sb = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            sb.Freeze();
            return sb;
        }

        public static UIElement BuildIcon(int wmoCode, bool isDay, bool isDark, double size)
        {
            Canvas canvas = new Canvas
            {
                Width = 24,
                Height = 24
            };

            Brush moonBrush = isDark ? MoonDarkBrush : MoonLightBrush;
            Brush cloudBrush = isDark ? CloudDarkBrush : CloudLightBrush;
            Brush cloudSoftBrush = isDark ? CloudSoftDarkBrush : CloudSoftLightBrush;
            Brush rainBrush = isDark ? RainDarkBrush : RainLightBrush;

            if (wmoCode == 0 || wmoCode == 1)
            {
                if (isDay)
                {
                    Ellipse glow = new Ellipse { Width = 18, Height = 18, Fill = SunGlowBrush };
                    Canvas.SetLeft(glow, 3);
                    Canvas.SetTop(glow, 3);
                    canvas.Children.Add(glow);

                    Ellipse core = new Ellipse { Width = 12, Height = 12, Fill = SunBrush };
                    Canvas.SetLeft(core, 6);
                    Canvas.SetTop(core, 6);
                    canvas.Children.Add(core);
                }
                else
                {
                    canvas.Children.Add(new Path { Fill = moonBrush, Data = MoonGeom });
                }
            }
            else if (wmoCode == 2)
            {
                if (isDay)
                {
                    Ellipse sun = new Ellipse { Width = 10, Height = 10, Fill = SunBrush };
                    Canvas.SetLeft(sun, 11);
                    Canvas.SetTop(sun, 3.5);
                    canvas.Children.Add(sun);
                }
                else
                {
                    Ellipse moon = new Ellipse { Width = 9, Height = 9, Fill = moonBrush };
                    Canvas.SetLeft(moon, 12);
                    Canvas.SetTop(moon, 4);
                    canvas.Children.Add(moon);
                }
                canvas.Children.Add(CreateCloudPath(cloudBrush, 0, 2));
            }
            else if (wmoCode == 3)
            {
                canvas.Children.Add(CreateCloudPath(cloudSoftBrush, 2, -1));
                canvas.Children.Add(CreateCloudPath(cloudBrush, -1, 2));
            }
            else if (wmoCode == 45 || wmoCode == 48)
            {
                canvas.Children.Add(CreateCloudPath(cloudSoftBrush, 0, -1));
                for (int i = 0; i < 2; i++)
                {
                    Rectangle line = new Rectangle
                    {
                        Width = 14,
                        Height = 2,
                        RadiusX = 1,
                        RadiusY = 1,
                        Fill = cloudBrush
                    };
                    Canvas.SetLeft(line, 5);
                    Canvas.SetTop(line, 16 + i * 3.5);
                    canvas.Children.Add(line);
                }
            }
            else if ((wmoCode >= 51 && wmoCode <= 67) || (wmoCode >= 80 && wmoCode <= 82))
            {
                canvas.Children.Add(CreateCloudPath(cloudBrush, 0, -2));
                AddDrop(canvas, rainBrush, 8, 16.5);
                AddDrop(canvas, rainBrush, 12.5, 17.5);
                AddDrop(canvas, rainBrush, 17, 16.5);
            }
            else if ((wmoCode >= 71 && wmoCode <= 77) || wmoCode == 85 || wmoCode == 86)
            {
                canvas.Children.Add(CreateCloudPath(cloudBrush, 0, -2));
                AddFlake(canvas, rainBrush, 7.5, 17);
                AddFlake(canvas, rainBrush, 12, 18.5);
                AddFlake(canvas, rainBrush, 16.5, 17);
            }
            else if (wmoCode >= 95)
            {
                canvas.Children.Add(CreateCloudPath(cloudBrush, 0, -2));
                canvas.Children.Add(new Path { Fill = SunBrush, Data = BoltGeom });
            }
            else
            {
                canvas.Children.Add(CreateCloudPath(cloudBrush, 0, 1));
            }

            return new Viewbox
            {
                Width = size,
                Height = size,
                Child = canvas
            };
        }

        private static Path CreateCloudPath(Brush fill, double dx, double dy)
        {
            Path cloud = new Path
            {
                Fill = fill,
                Data = CloudGeom
            };
            if (dx != 0 || dy != 0)
            {
                cloud.RenderTransform = new TranslateTransform(dx, dy);
            }
            return cloud;
        }

        private static void AddDrop(Canvas canvas, Brush fill, double x, double y)
        {
            Rectangle drop = new Rectangle
            {
                Width = 2,
                Height = 4.5,
                RadiusX = 1,
                RadiusY = 1,
                Fill = fill,
                RenderTransform = new RotateTransform(18)
            };
            Canvas.SetLeft(drop, x);
            Canvas.SetTop(drop, y);
            canvas.Children.Add(drop);
        }

        private static void AddFlake(Canvas canvas, Brush fill, double x, double y)
        {
            Ellipse flake = new Ellipse
            {
                Width = 2.6,
                Height = 2.6,
                Fill = fill
            };
            Canvas.SetLeft(flake, x);
            Canvas.SetTop(flake, y);
            canvas.Children.Add(flake);
        }
    }
}
