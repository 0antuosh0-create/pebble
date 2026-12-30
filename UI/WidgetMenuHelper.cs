using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;
using Pebble.Interop;
using Pebble.Models;
using Pebble.Services;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaPen = System.Windows.Media.Pen;
using DrawColor = System.Drawing.Color;

namespace Pebble.UI
{
    public sealed class WidgetMenuCallbacks
    {
        public Action ToggleExpanded { get; set; }
        public Action ToggleClickThrough { get; set; }
        public Action<WindowLayerMode> SetLayerMode { get; set; }
        public Action<ThemePreference> SetTheme { get; set; }
        public Action<AwakeModePreference> SetAwakeMode { get; set; }
        public Action<int> SetAwakeDuration { get; set; }
        public Action RefreshNow { get; set; }
        public Action ResetPosition { get; set; }
        public Action OpenSettings { get; set; }
        public Action ExitApp { get; set; }
    }

    public static class WidgetMenuHelper
    {
        private const string IconExpandGeom = "M4,8 L10,14 L16,8";
        private const string IconCollapseGeom = "M4,13 L10,7 L16,13";
        private const string IconCursorGeom = "M4,3 L14,10.5 L9.5,11.5 L11.5,16.5 L9.5,17.2 L7.5,12.2 L4.5,14.5 Z";
        private const string IconRefreshGeom = "M16,8 A6,6 0 1,1 14.3,4.2 M16,3 L16,7 L12,7";
        private const string IconResetPosGeom = "M14,4 L17,4 L17,7 M17,4 L11,10 M9,5 L5,5 L5,15 L15,15 L15,11";
        private const string IconSettingsGeom = "M10,7 A3,3 0 1,0 10,13 A3,3 0 1,0 10,7 M10,2.5 L10,4.5 M10,15.5 L10,17.5 M2.5,10 L4.5,10 M15.5,10 L17.5,10 M4.7,4.7 L6.1,6.1 M13.9,13.9 L15.3,15.3 M15.3,4.7 L13.9,6.1 M6.1,13.9 L4.7,15.3";
        private const string IconExitGeom = "M10,3 L10,10 M6.2,5.3 A6,6 0 1,0 13.8,5.3";

        public static ContextMenu BuildWidgetMenu(
            AppSettings settings,
            PebblePalette palette,
            UIElement placementTarget,
            bool anchorToButton,
            string expandHotkeyLabel,
            WidgetMenuCallbacks callbacks)
        {
            ContextMenu menu = new ContextMenu
            {
                Background = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HasDropShadow = false,
                SnapsToDevicePixels = true
            };

            if (anchorToButton && placementTarget != null)
            {
                menu.PlacementTarget = placementTarget;
                menu.Placement = PlacementMode.Bottom;
                FrameworkElement fe = placementTarget as FrameworkElement;
                double btnW = fe != null ? fe.ActualWidth : 24.0;
                menu.HorizontalOffset = Math.Round(btnW - 256.0);
                menu.VerticalOffset = 6.0;
            }
            else
            {
                menu.Placement = PlacementMode.MousePoint;
            }

            StackPanel rootStack = new StackPanel
            {
                Orientation = Orientation.Vertical
            };

            // Primary mode + click-through actions
            rootStack.Children.Add(CreateActionRow(
                menu,
                palette,
                settings.IsExpanded ? IconCollapseGeom : IconExpandGeom,
                settings.IsExpanded ? "Compact View" : "Expand Widget",
                expandHotkeyLabel,
                false,
                false,
                callbacks.ToggleExpanded));

            rootStack.Children.Add(CreateClickThroughRow(
                menu,
                palette,
                settings.ClickThrough,
                callbacks.ToggleClickThrough));

            rootStack.Children.Add(CreateDivider(palette));

            // 1-click Layer segmented selector
            rootStack.Children.Add(CreateSegmentLabel("PLACEMENT", palette));
            UniformGrid layerGrid = new UniformGrid { Columns = 3 };
            layerGrid.Children.Add(CreateSegmentButton(
                menu, palette, "Desktop",
                settings.LayerMode == WindowLayerMode.Desktop,
                delegate { if (callbacks.SetLayerMode != null) callbacks.SetLayerMode(WindowLayerMode.Desktop); }));
            layerGrid.Children.Add(CreateSegmentButton(
                menu, palette, "Float",
                settings.LayerMode == WindowLayerMode.Floating,
                delegate { if (callbacks.SetLayerMode != null) callbacks.SetLayerMode(WindowLayerMode.Floating); }));
            layerGrid.Children.Add(CreateSegmentButton(
                menu, palette, "Top",
                settings.LayerMode == WindowLayerMode.AlwaysOnTop,
                delegate { if (callbacks.SetLayerMode != null) callbacks.SetLayerMode(WindowLayerMode.AlwaysOnTop); }));
            rootStack.Children.Add(CreateSegmentBorder(palette, layerGrid, new Thickness(2, 0, 2, 7)));

            // 1-click Theme segmented selector
            rootStack.Children.Add(CreateSegmentLabel("THEME", palette));
            UniformGrid themeGrid = new UniformGrid { Columns = 3 };
            themeGrid.Children.Add(CreateSegmentButton(
                menu, palette, "Auto",
                settings.Theme == ThemePreference.System,
                delegate { if (callbacks.SetTheme != null) callbacks.SetTheme(ThemePreference.System); }));
            themeGrid.Children.Add(CreateSegmentButton(
                menu, palette, "Paper",
                settings.Theme == ThemePreference.Light,
                delegate { if (callbacks.SetTheme != null) callbacks.SetTheme(ThemePreference.Light); }));
            themeGrid.Children.Add(CreateSegmentButton(
                menu, palette, "Slate",
                settings.Theme == ThemePreference.Dark,
                delegate { if (callbacks.SetTheme != null) callbacks.SetTheme(ThemePreference.Dark); }));
            rootStack.Children.Add(CreateSegmentBorder(palette, themeGrid, new Thickness(2, 0, 2, 7)));

            // 1-click Stay Awake (Caffeine) segmented selector + auto-off duration
            rootStack.Children.Add(CreateSegmentLabel("STAY AWAKE", palette));
            UniformGrid awakeGrid = new UniformGrid { Columns = 3 };
            awakeGrid.Children.Add(CreateSegmentButton(
                menu, palette, "Off",
                settings.AwakeMode == AwakeModePreference.Off,
                delegate { if (callbacks.SetAwakeMode != null) callbacks.SetAwakeMode(AwakeModePreference.Off); }));
            awakeGrid.Children.Add(CreateSegmentButton(
                menu, palette, "Display",
                settings.AwakeMode == AwakeModePreference.KeepDisplayAwake,
                delegate { if (callbacks.SetAwakeMode != null) callbacks.SetAwakeMode(AwakeModePreference.KeepDisplayAwake); }));
            awakeGrid.Children.Add(CreateSegmentButton(
                menu, palette, "System",
                settings.AwakeMode == AwakeModePreference.KeepSystemAwake,
                delegate { if (callbacks.SetAwakeMode != null) callbacks.SetAwakeMode(AwakeModePreference.KeepSystemAwake); }));
            rootStack.Children.Add(CreateSegmentBorder(palette, awakeGrid, new Thickness(2, 0, 2, 4)));

            UniformGrid durGrid = new UniformGrid { Columns = 4 };
            durGrid.Children.Add(CreateSegmentButton(
                menu, palette, "30m",
                settings.AwakeDurationMinutes == 30,
                delegate { if (callbacks.SetAwakeDuration != null) callbacks.SetAwakeDuration(30); }));
            durGrid.Children.Add(CreateSegmentButton(
                menu, palette, "1h",
                settings.AwakeDurationMinutes == 60,
                delegate { if (callbacks.SetAwakeDuration != null) callbacks.SetAwakeDuration(60); }));
            durGrid.Children.Add(CreateSegmentButton(
                menu, palette, "2h",
                settings.AwakeDurationMinutes == 120,
                delegate { if (callbacks.SetAwakeDuration != null) callbacks.SetAwakeDuration(120); }));
            durGrid.Children.Add(CreateSegmentButton(
                menu, palette, "∞",
                settings.AwakeDurationMinutes == 0,
                delegate { if (callbacks.SetAwakeDuration != null) callbacks.SetAwakeDuration(0); }));
            rootStack.Children.Add(CreateSegmentBorder(palette, durGrid, new Thickness(2, 0, 2, 2)));

            rootStack.Children.Add(CreateDivider(palette));

            // Utility actions
            rootStack.Children.Add(CreateActionRow(
                menu, palette, IconRefreshGeom, "Refresh Now", string.Empty, false, false, callbacks.RefreshNow));

            rootStack.Children.Add(CreateActionRow(
                menu, palette, IconResetPosGeom, "Reset Position", "Ctrl+Alt+R", false, false, callbacks.ResetPosition));

            rootStack.Children.Add(CreateActionRow(
                menu, palette, IconSettingsGeom, "Settings…", string.Empty, false, false, callbacks.OpenSettings));

            rootStack.Children.Add(CreateDivider(palette));

            rootStack.Children.Add(CreateActionRow(
                menu, palette, IconExitGeom, "Exit Pebble", string.Empty, false, true, callbacks.ExitApp));

            menu.Tag = rootStack;
            menu.Template = BuildMenuControlTemplate(palette, 248.0);
            return menu;
        }

        public static ContextMenu BuildAudioDeviceMenu(
            List<AudioOutputDeviceItem> devices,
            PebblePalette palette,
            UIElement placementTarget,
            Action<string> onSelectDevice)
        {
            ContextMenu menu = new ContextMenu
            {
                Background = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HasDropShadow = false,
                SnapsToDevicePixels = true
            };

            if (placementTarget != null)
            {
                menu.PlacementTarget = placementTarget;
                menu.Placement = PlacementMode.Bottom;
                menu.VerticalOffset = 4.0;
            }
            else
            {
                menu.Placement = PlacementMode.MousePoint;
            }

            StackPanel stack = new StackPanel { Orientation = Orientation.Vertical };
            stack.Children.Add(CreateSegmentLabel("AUDIO OUTPUT", palette));

            if (devices == null || devices.Count == 0)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "No active playback devices found.",
                    FontSize = 11,
                    Foreground = palette.TextMuted,
                    Margin = new Thickness(8, 4, 8, 4)
                });
            }
            else
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    AudioOutputDeviceItem dev = devices[i];
                    string capturedId = dev.Id;
                    stack.Children.Add(CreateActionRow(
                        menu,
                        palette,
                        dev.IsDefault ? "M4,10 L8,14 L16,6" : "M3,9 L7,9 L12,5 L12,19 L7,15 L3,15 Z",
                        dev.Name,
                        dev.IsDefault ? "Active" : string.Empty,
                        dev.IsDefault,
                        false,
                        delegate { if (onSelectDevice != null) onSelectDevice(capturedId); }));
                }
            }

            menu.Tag = stack;
            menu.Template = BuildMenuControlTemplate(palette, 256.0);
            return menu;
        }

        private static ControlTemplate BuildMenuControlTemplate(PebblePalette palette, double width)
        {
            ControlTemplate template = new ControlTemplate(typeof(ContextMenu));

            FrameworkElementFactory outerGrid = new FrameworkElementFactory(typeof(Grid));
            outerGrid.SetValue(FrameworkElement.MarginProperty, new Thickness(10));

            MediaColor baseCol = palette.SurfaceBase;
            SolidColorBrush cardBg = new SolidColorBrush(MediaColor.FromArgb(248, baseCol.R, baseCol.G, baseCol.B));
            cardBg.Freeze();

            DropShadowEffect shadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 18,
                ShadowDepth = 4,
                Direction = 270,
                Opacity = palette.IsDark ? 0.50 : 0.18
            };
            shadow.Freeze();

            FrameworkElementFactory cardBorder = new FrameworkElementFactory(typeof(Border));
            cardBorder.SetValue(FrameworkElement.WidthProperty, width);
            cardBorder.SetValue(Border.BackgroundProperty, cardBg);
            cardBorder.SetValue(Border.BorderBrushProperty, palette.BorderBrush);
            cardBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            cardBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
            cardBorder.SetValue(Border.PaddingProperty, new Thickness(7));
            cardBorder.SetValue(UIElement.EffectProperty, shadow);

            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetBinding(
                ContentPresenter.ContentProperty,
                new Binding("Tag") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });

            cardBorder.AppendChild(presenter);
            outerGrid.AppendChild(cardBorder);
            template.VisualTree = outerGrid;
            return template;
        }

        private static Button CreateActionRow(
            ContextMenu menu,
            PebblePalette palette,
            string iconGeom,
            string label,
            string shortcutText,
            bool isHighlighted,
            bool isDanger,
            Action handler)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Path icon = new Path
            {
                Width = 12,
                Height = 12,
                Stretch = Stretch.Uniform,
                Stroke = isDanger ? palette.DotAlert : (isHighlighted ? palette.Accent : palette.TextSecondary),
                StrokeThickness = 1.65,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Data = Geometry.Parse(iconGeom),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(icon, 0);
            row.Children.Add(icon);

            TextBlock title = new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = isHighlighted ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isDanger ? palette.DotAlert : palette.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 1);
            row.Children.Add(title);

            if (!string.IsNullOrEmpty(shortcutText))
            {
                TextBlock kbd = new TextBlock
                {
                    Text = shortcutText,
                    FontSize = 10.5,
                    Foreground = palette.TextMuted,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                Grid.SetColumn(kbd, 2);
                row.Children.Add(kbd);
            }

            Button btn = CreateRowButton(palette, row, isDanger);
            btn.Click += delegate
            {
                menu.IsOpen = false;
                if (handler != null) handler();
            };
            return btn;
        }

        private static Button CreateClickThroughRow(
            ContextMenu menu,
            PebblePalette palette,
            bool isActive,
            Action handler)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Path icon = new Path
            {
                Width = 12,
                Height = 12,
                Stretch = Stretch.Uniform,
                Stroke = isActive ? palette.Accent : palette.TextSecondary,
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Data = Geometry.Parse(IconCursorGeom),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(icon, 0);
            row.Children.Add(icon);

            TextBlock title = new TextBlock
            {
                Text = "Click-Through",
                FontSize = 12,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = palette.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 1);
            row.Children.Add(title);

            StackPanel rightSide = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };

            if (isActive)
            {
                Border badge = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 5, 0),
                    Background = palette.PillBg,
                    BorderThickness = new Thickness(1),
                    BorderBrush = palette.Accent
                };
                badge.Child = new TextBlock
                {
                    Text = "ON",
                    FontSize = 9,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = palette.Accent
                };
                rightSide.Children.Add(badge);
            }

            rightSide.Children.Add(new TextBlock
            {
                Text = "Ctrl+Shift+P",
                FontSize = 10.5,
                Foreground = palette.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(rightSide, 2);
            row.Children.Add(rightSide);

            Button btn = CreateRowButton(palette, row, false);
            btn.Click += delegate
            {
                menu.IsOpen = false;
                if (handler != null) handler();
            };
            return btn;
        }

        private static Button CreateRowButton(PebblePalette palette, UIElement content, bool isDanger)
        {
            SolidColorBrush hoverBg = isDanger
                ? FreezeBrush(palette.IsDark ? MediaColor.FromArgb(42, 242, 139, 130) : MediaColor.FromArgb(28, 217, 48, 37))
                : palette.HoverBrush;

            Style btnStyle = new Style(typeof(Button));
            ControlTemplate tpl = new ControlTemplate(typeof(Button));

            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "RowBd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            bd.SetValue(Border.BackgroundProperty, MediaBrushes.Transparent);
            bd.SetValue(Border.PaddingProperty, new Thickness(9, 7, 9, 7));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            over.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "RowBd"));
            tpl.Triggers.Add(over);

            Trigger pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.78, "RowBd"));
            tpl.Triggers.Add(pressed);

            btnStyle.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            return new Button
            {
                Style = btnStyle,
                Content = content,
                Cursor = Cursors.Hand,
                Focusable = false,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 1, 0, 1)
            };
        }

        private static UIElement CreateSegmentLabel(string text, PebblePalette palette)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = palette.TextMuted,
                Margin = new Thickness(8, 2, 8, 4)
            };
        }

        private static UIElement CreateSegmentBorder(PebblePalette palette, UniformGrid grid, Thickness margin)
        {
            return new Border
            {
                Background = palette.TrackBrush,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(2),
                Margin = margin,
                Child = grid
            };
        }

        private static Button CreateSegmentButton(
            ContextMenu menu,
            PebblePalette palette,
            string text,
            bool isSelected,
            Action handler)
        {
            SolidColorBrush activeBg = FreezeBrush(palette.IsDark
                ? MediaColor.FromRgb(54, 58, 66)
                : MediaColor.FromRgb(255, 255, 255));
            SolidColorBrush hoverBg = FreezeBrush(palette.IsDark
                ? MediaColor.FromArgb(140, 62, 66, 75)
                : MediaColor.FromArgb(180, 248, 249, 251));

            Style st = new Style(typeof(Button));
            ControlTemplate tpl = new ControlTemplate(typeof(Button));

            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "SegBd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            bd.SetValue(Border.PaddingProperty, new Thickness(4, 5, 4, 5));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.BackgroundProperty, isSelected ? (MediaBrush)activeBg : MediaBrushes.Transparent);
            bd.SetValue(Border.BorderBrushProperty, isSelected ? (MediaBrush)palette.Accent : MediaBrushes.Transparent);

            FrameworkElementFactory tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetValue(TextBlock.TextProperty, text);
            tb.SetValue(TextBlock.FontSizeProperty, 11.0);
            tb.SetValue(TextBlock.FontWeightProperty, isSelected ? FontWeights.SemiBold : FontWeights.Normal);
            tb.SetValue(TextBlock.ForegroundProperty, isSelected ? palette.TextPrimary : palette.TextSecondary);
            tb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            tb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            bd.AppendChild(tb);
            tpl.VisualTree = bd;

            if (!isSelected)
            {
                Trigger over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
                over.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "SegBd"));
                tpl.Triggers.Add(over);
            }

            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Button btn = new Button
            {
                Style = st,
                Cursor = Cursors.Hand,
                Focusable = false,
                Margin = new Thickness(1, 0, 1, 0)
            };
            btn.Click += delegate
            {
                menu.IsOpen = false;
                if (handler != null) handler();
            };
            return btn;
        }

        private static UIElement CreateDivider(PebblePalette palette)
        {
            return new System.Windows.Shapes.Rectangle
            {
                Height = 1,
                Fill = palette.DividerBrush,
                Margin = new Thickness(6, 5, 6, 5)
            };
        }

        private static SolidColorBrush FreezeBrush(MediaColor col)
        {
            SolidColorBrush b = new SolidColorBrush(col);
            b.Freeze();
            return b;
        }

        public static void ApplyTrayMenuTheme(Forms.ContextMenuStrip menu, PebblePalette palette)
        {
            if (menu == null || palette == null) return;

            bool dark = palette.IsDark;
            DrawColor bg = dark ? DrawColor.FromArgb(30, 31, 34) : DrawColor.FromArgb(252, 252, 250);
            DrawColor fg = dark ? DrawColor.FromArgb(232, 234, 237) : DrawColor.FromArgb(31, 31, 31);

            menu.BackColor = bg;
            menu.ForeColor = fg;
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            menu.Font = new Font("Segoe UI", 9.5f);
            menu.Padding = new Forms.Padding(4, 6, 4, 6);
            menu.Renderer = new ThemedTrayRenderer(palette);

            foreach (Forms.ToolStripItem item in menu.Items)
            {
                ApplyTrayItemColors(item, bg, fg);
            }

            menu.Opened += delegate
            {
                ApplyRoundedWin11Frame(menu, dark);
            };
        }

        private static void ApplyTrayItemColors(Forms.ToolStripItem item, DrawColor bg, DrawColor fg)
        {
            item.BackColor = bg;
            item.ForeColor = fg;
            item.Padding = new Forms.Padding(4, 4, 8, 4);
            Forms.ToolStripDropDownItem dd = item as Forms.ToolStripDropDownItem;
            if (dd != null && dd.DropDownItems != null)
            {
                dd.DropDown.BackColor = bg;
                dd.DropDown.ForeColor = fg;
                foreach (Forms.ToolStripItem child in dd.DropDownItems)
                {
                    ApplyTrayItemColors(child, bg, fg);
                }
            }
        }

        private static void ApplyRoundedWin11Frame(Forms.ToolStripDropDown dd, bool dark)
        {
            try
            {
                IntPtr hwnd = dd.Handle;
                if (hwnd == IntPtr.Zero) return;
                int darkFlag = dark ? 1 : 0;
                NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref darkFlag, sizeof(int));
                int cornerPref = 2; // DWMWCP_ROUND on Windows 11
                NativeMethods.DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));
            }
            catch
            {
            }
        }

        private sealed class ThemedTrayColorTable : Forms.ProfessionalColorTable
        {
            private readonly bool _dark;
            private readonly DrawColor _bg;
            private readonly DrawColor _hover;
            private readonly DrawColor _border;
            private readonly DrawColor _sep;
            private readonly DrawColor _accent;

            public ThemedTrayColorTable(PebblePalette p)
            {
                _dark = p.IsDark;
                _bg = _dark ? DrawColor.FromArgb(30, 31, 34) : DrawColor.FromArgb(252, 252, 250);
                _hover = _dark ? DrawColor.FromArgb(46, 50, 58) : DrawColor.FromArgb(238, 241, 245);
                _border = _dark ? DrawColor.FromArgb(56, 60, 68) : DrawColor.FromArgb(218, 222, 228);
                _sep = _dark ? DrawColor.FromArgb(50, 53, 60) : DrawColor.FromArgb(228, 231, 236);
                _accent = _dark ? DrawColor.FromArgb(138, 180, 248) : DrawColor.FromArgb(26, 115, 232);
            }

            public override DrawColor ToolStripDropDownBackground { get { return _bg; } }
            public override DrawColor ImageMarginGradientBegin { get { return _bg; } }
            public override DrawColor ImageMarginGradientMiddle { get { return _bg; } }
            public override DrawColor ImageMarginGradientEnd { get { return _bg; } }
            public override DrawColor MenuBorder { get { return _border; } }
            public override DrawColor MenuItemBorder { get { return _hover; } }
            public override DrawColor MenuItemSelected { get { return _hover; } }
            public override DrawColor MenuItemSelectedGradientBegin { get { return _hover; } }
            public override DrawColor MenuItemSelectedGradientEnd { get { return _hover; } }
            public override DrawColor SeparatorDark { get { return _sep; } }
            public override DrawColor SeparatorLight { get { return _sep; } }
            public override DrawColor CheckBackground { get { return DrawColor.Transparent; } }
            public override DrawColor CheckSelectedBackground { get { return DrawColor.Transparent; } }
            public override DrawColor CheckPressedBackground { get { return DrawColor.Transparent; } }
            public DrawColor AccentColor { get { return _accent; } }
            public DrawColor TextColor { get { return _dark ? DrawColor.FromArgb(232, 234, 237) : DrawColor.FromArgb(31, 31, 31); } }
            public DrawColor MutedColor { get { return _dark ? DrawColor.FromArgb(130, 136, 144) : DrawColor.FromArgb(115, 120, 126); } }
        }

        private sealed class ThemedTrayRenderer : Forms.ToolStripProfessionalRenderer
        {
            private readonly ThemedTrayColorTable _table;

            public ThemedTrayRenderer(PebblePalette palette)
                : this(new ThemedTrayColorTable(palette))
            {
            }

            private ThemedTrayRenderer(ThemedTrayColorTable table)
                : base(table)
            {
                _table = table;
                RoundedEdges = false;
            }

            protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected)
                {
                    using (SolidBrush b = new SolidBrush(_table.ToolStripDropDownBackground))
                    {
                        e.Graphics.FillRectangle(b, new System.Drawing.Rectangle(System.Drawing.Point.Empty, e.Item.Size));
                    }
                    return;
                }

                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                System.Drawing.Rectangle r = new System.Drawing.Rectangle(4, 1, Math.Max(4, e.Item.Width - 8), Math.Max(4, e.Item.Height - 2));
                using (GraphicsPath path = RoundedRect(r, 6))
                using (SolidBrush b = new SolidBrush(_table.MenuItemSelected))
                {
                    e.Graphics.FillPath(b, path);
                }
            }

            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
            {
                Forms.ToolStripMenuItem mi = e.Item as Forms.ToolStripMenuItem;
                bool isShortcut = mi != null && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) && e.Text == mi.ShortcutKeyDisplayString;
                e.TextColor = isShortcut ? _table.MutedColor : _table.TextColor;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
            {
                using (SolidBrush bg = new SolidBrush(_table.ToolStripDropDownBackground))
                {
                    e.Graphics.FillRectangle(bg, new System.Drawing.Rectangle(System.Drawing.Point.Empty, e.Item.Size));
                }
                int y = e.Item.Height / 2;
                using (System.Drawing.Pen p = new System.Drawing.Pen(_table.SeparatorDark, 1f))
                {
                    e.Graphics.DrawLine(p, 10, y, Math.Max(10, e.Item.Width - 10), y);
                }
            }

            protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int cx = e.ImageRectangle.X + e.ImageRectangle.Width / 2;
                int cy = e.ImageRectangle.Y + e.ImageRectangle.Height / 2;
                using (System.Drawing.Pen p = new System.Drawing.Pen(_table.AccentColor, 1.8f))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    e.Graphics.DrawLines(p, new System.Drawing.Point[]
                    {
                        new System.Drawing.Point(cx - 4, cy),
                        new System.Drawing.Point(cx - 1, cy + 3),
                        new System.Drawing.Point(cx + 4, cy - 3)
                    });
                }
            }

            protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = _table.MutedColor;
                base.OnRenderArrow(e);
            }

            private static GraphicsPath RoundedRect(System.Drawing.Rectangle bounds, int radius)
            {
                int d = radius * 2;
                GraphicsPath path = new GraphicsPath();
                path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
                path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
                path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
                path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
        }
    }
}
