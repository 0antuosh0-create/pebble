using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Pebble.Models;
using Pebble.Services;

namespace Pebble.UI
{
    public sealed class MediaSessionCardCallbacks
    {
        public Action<string> OnSelectPrimary;
        public Action<string> OnTogglePlayPause;
        public Action<string> OnSkipPrevious;
        public Action<string> OnSkipNext;
        public Action<string, TimeSpan> OnSeek;
    }

    public sealed class MediaSessionCardView
    {
        private static readonly Geometry NoteIconGeom = FreezePath("M12,3 L12,13.55 C11.41,13.21 10.73,13 10,13 C7.79,13 6,14.79 6,17 C6,19.21 7.79,21 10,21 C12.21,21 14,19.21 14,17 L14,7 L18,7 L18,3 L12,3 Z");
        private static readonly Geometry PlayGeom = FreezePath("M7,5 L18,12 L7,19 Z");
        private static readonly Geometry PauseGeom = FreezePath("M6,5 L10,5 L10,19 L6,19 Z M14,5 L18,5 L18,19 L14,19 Z");
        private static readonly Geometry PrevGeom = FreezePath("M6,5 L8,5 L8,19 L6,19 Z M9.5,12 L18,6 L18,18 Z");
        private static readonly Geometry NextGeom = FreezePath("M6,6 L14.5,12 L6,18 Z M16,5 L18,5 L18,19 L16,19 Z");

        public string SessionKey { get; private set; }
        public Border Root { get; private set; }

        private readonly Border _artBorder;
        private readonly Image _artImage;
        private readonly System.Windows.Shapes.Path _artPlaceholder;
        private readonly TextBlock _titleText;
        private readonly TextBlock _artistText;
        private readonly Ellipse _stateDot;
        private readonly TextBlock _metaText;
        private readonly Button _prevBtn;
        private readonly System.Windows.Shapes.Path _prevIcon;
        private readonly Button _playPauseBtn;
        private readonly System.Windows.Shapes.Path _playPauseIcon;
        private readonly Button _nextBtn;
        private readonly System.Windows.Shapes.Path _nextIcon;
        private readonly Border _seekHost;
        private readonly Border _seekTrack;
        private readonly Border _seekFill;
        private readonly ScaleTransform _seekScale;
        private readonly DockPanel _timeRow;
        private readonly TextBlock _elapsedText;
        private readonly TextBlock _remainingText;

        private string _lastThumbKey = string.Empty;
        private int _lastThumbLen = -1;
        private string _lastElapsed = string.Empty;
        private string _lastRemaining = string.Empty;
        private MediaSessionCardItem _latestCard;
        private PebblePalette _palette;
        private bool _isPrimary;
        private readonly MediaSessionCardCallbacks _callbacks;
        private static readonly ControlTemplate TransportBtnTemplate = CreateTransportBtnTemplate();

        private static ControlTemplate CreateTransportBtnTemplate()
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border), "Bg");
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new Binding("Tag") { RelativeSource = RelativeSource.TemplatedParent }, "Bg"));
            tpl.Triggers.Add(hover);

            Trigger pressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.68, "Bg"));
            tpl.Triggers.Add(pressed);

            Trigger disabled = new Trigger { Property = Button.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.44, "Bg"));
            tpl.Triggers.Add(disabled);

            return tpl;
        }

        private static Geometry FreezePath(string data)
        {
            Geometry g = Geometry.Parse(data);
            g.Freeze();
            return g;
        }

        public MediaSessionCardView(string sessionKey, MediaSessionCardCallbacks callbacks)
        {
            SessionKey = sessionKey;
            _callbacks = callbacks;

            Root = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 5),
                Cursor = Cursors.Hand
            };
            Root.MouseEnter += delegate
            {
                if (_palette != null && _latestCard != null && !_latestCard.IsPlaying)
                {
                    Root.BorderBrush = _palette.CardHoverBorder;
                }
            };
            Root.MouseLeave += delegate
            {
                if (_palette != null && _latestCard != null)
                {
                    Root.BorderBrush = _latestCard.IsPlaying
                        ? _palette.Accent
                        : (_isPrimary ? _palette.BorderBrush : _palette.DividerBrush);
                }
            };
            Root.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (_callbacks != null && _callbacks.OnSelectPrimary != null)
                {
                    _callbacks.OnSelectPrimary(SessionKey);
                }
            };

            StackPanel outer = new StackPanel();
            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Thumbnail / placeholder
            Grid artHost = new Grid { Width = 34, Height = 34 };
            _artImage = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
            _artPlaceholder = new System.Windows.Shapes.Path
            {
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform,
                Data = NoteIconGeom,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            artHost.Children.Add(_artPlaceholder);
            artHost.Children.Add(_artImage);

            _artBorder = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(0, 0, 8, 0),
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center,
                Child = artHost
            };
            Grid.SetColumn(_artBorder, 0);
            top.Children.Add(_artBorder);

            // Text stack
            StackPanel textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            _titleText = new TextBlock
            {
                FontSize = 11.2,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _artistText = new TextBlock
            {
                FontSize = 9.9,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0.5, 0, 0)
            };
            StackPanel metaRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1.5, 0, 0) };
            _stateDot = new Ellipse
            {
                Width = 4.5,
                Height = 4.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            _metaText = new TextBlock
            {
                FontSize = 9.2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            metaRow.Children.Add(_stateDot);
            metaRow.Children.Add(_metaText);

            textStack.Children.Add(_titleText);
            textStack.Children.Add(_artistText);
            textStack.Children.Add(metaRow);
            Grid.SetColumn(textStack, 1);
            top.Children.Add(textStack);

            // Independent per-session controls (Prev / Play-Pause / Next)
            StackPanel controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _prevIcon = new System.Windows.Shapes.Path { Width = 8.5, Height = 8.5, Stretch = Stretch.Uniform, Data = PrevGeom };
            _prevBtn = CreateTransportButton(_prevIcon, "Previous track", delegate
            {
                if (_callbacks != null && _callbacks.OnSkipPrevious != null) _callbacks.OnSkipPrevious(SessionKey);
            });

            _playPauseIcon = new System.Windows.Shapes.Path { Width = 9, Height = 10, Stretch = Stretch.Uniform, Data = PlayGeom };
            _playPauseBtn = CreateTransportButton(_playPauseIcon, "Play / Pause", delegate
            {
                if (_callbacks != null && _callbacks.OnTogglePlayPause != null) _callbacks.OnTogglePlayPause(SessionKey);
            });
            _playPauseBtn.Padding = new Thickness(7, 5, 7, 5);
            _playPauseBtn.Margin = new Thickness(2, 0, 2, 0);

            _nextIcon = new System.Windows.Shapes.Path { Width = 8.5, Height = 8.5, Stretch = Stretch.Uniform, Data = NextGeom };
            _nextBtn = CreateTransportButton(_nextIcon, "Next track", delegate
            {
                if (_callbacks != null && _callbacks.OnSkipNext != null) _callbacks.OnSkipNext(SessionKey);
            });

            controls.Children.Add(_prevBtn);
            controls.Children.Add(_playPauseBtn);
            controls.Children.Add(_nextBtn);
            Grid.SetColumn(controls, 2);
            top.Children.Add(controls);

            outer.Children.Add(top);

            // Compact seekable timeline bar (GPU-friendly ScaleTransform)
            _seekScale = new ScaleTransform(0.0, 1.0);
            _seekTrack = new Border { CornerRadius = new CornerRadius(1.5) };
            _seekFill = new Border
            {
                CornerRadius = new CornerRadius(1.5),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                RenderTransformOrigin = new Point(0, 0.5),
                RenderTransform = _seekScale
            };
            Grid seekGrid = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Center };
            seekGrid.Children.Add(_seekTrack);
            seekGrid.Children.Add(_seekFill);

            _seekHost = new Border
            {
                Height = 9,
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 4, 0, 0),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed,
                Child = seekGrid
            };
            _seekHost.MouseLeftButtonUp += SeekHost_MouseLeftButtonUp;
            outer.Children.Add(_seekHost);

            _timeRow = new DockPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 1.5, 0, 0) };
            _elapsedText = new TextBlock { FontSize = 8.9 };
            System.Windows.Documents.Typography.SetNumeralAlignment(_elapsedText, FontNumeralAlignment.Tabular);
            _remainingText = new TextBlock { FontSize = 8.9, HorizontalAlignment = HorizontalAlignment.Right };
            System.Windows.Documents.Typography.SetNumeralAlignment(_remainingText, FontNumeralAlignment.Tabular);
            DockPanel.SetDock(_remainingText, Dock.Right);
            _timeRow.Children.Add(_remainingText);
            _timeRow.Children.Add(_elapsedText);
            outer.Children.Add(_timeRow);

            Root.Child = outer;
        }

        private static Button CreateTransportButton(UIElement content, string tooltip, Action onClick)
        {
            Button btn = new Button
            {
                Content = content,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(5, 4, 5, 4),
                Cursor = Cursors.Hand,
                Focusable = false,
                Template = TransportBtnTemplate,
                ToolTip = tooltip
            };
            btn.Click += delegate(object sender, RoutedEventArgs e)
            {
                e.Handled = true;
                onClick();
            };
            return btn;
        }

        private void SeekHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_latestCard == null || !_latestCard.HasTimeline || !_latestCard.CanSeek)
            {
                return;
            }
            double w = Math.Max(1.0, _seekHost.ActualWidth);
            double ratio = Math.Max(0.0, Math.Min(1.0, e.GetPosition(_seekHost).X / w));
            TimeSpan total = _latestCard.EndTime - _latestCard.StartTime;
            TimeSpan target = _latestCard.StartTime + TimeSpan.FromSeconds(total.TotalSeconds * ratio);
            if (_callbacks != null && _callbacks.OnSeek != null)
            {
                _callbacks.OnSeek(SessionKey, target);
            }
        }

        public void Update(MediaSessionCardItem card, PebblePalette palette, bool isPrimary, bool showControls, bool showTimeline, bool showAlbumArt)
        {
            _latestCard = card;
            _palette = palette;
            _isPrimary = isPrimary;
            if (card == null || palette == null) return;

            _prevBtn.Tag = palette.HoverBrush;
            _playPauseBtn.Tag = palette.HoverBrush;
            _nextBtn.Tag = palette.HoverBrush;

            Root.Background = card.IsPlaying ? palette.AccentTint : palette.PillBg;
            Root.BorderBrush = card.IsPlaying
                ? palette.Accent
                : (isPrimary ? palette.BorderBrush : palette.DividerBrush);

            _artBorder.Background = palette.TrackBrush;
            _artPlaceholder.Fill = card.IsPlaying ? palette.Accent : palette.TextMuted;

            string displayTitle = !string.IsNullOrWhiteSpace(card.Title)
                ? card.Title
                : (card.IsLoading ? "Loading…" : (string.IsNullOrEmpty(card.DisplayName) ? "Media session" : card.DisplayName));
            if (!string.Equals(_titleText.Text, displayTitle, StringComparison.Ordinal))
            {
                _titleText.Text = displayTitle;
            }
            _titleText.Foreground = palette.TextPrimary;

            if (!string.IsNullOrWhiteSpace(card.Artist))
            {
                _artistText.Visibility = Visibility.Visible;
                if (!string.Equals(_artistText.Text, card.Artist, StringComparison.Ordinal))
                {
                    _artistText.Text = card.Artist;
                }
                _artistText.Foreground = palette.TextSecondary;
            }
            else
            {
                _artistText.Visibility = Visibility.Collapsed;
            }

            string stateWord;
            Brush dotBrush;
            switch (card.PlaybackState)
            {
                case MediaSessionState.Playing:
                    stateWord = "Playing";
                    dotBrush = palette.DotGood;
                    break;
                case MediaSessionState.Paused:
                    stateWord = "Paused";
                    dotBrush = palette.TextMuted;
                    break;
                case MediaSessionState.Stopped:
                    stateWord = "Stopped";
                    dotBrush = palette.TextMuted;
                    break;
                default:
                    stateWord = "Ready";
                    dotBrush = palette.TextMuted;
                    break;
            }
            _stateDot.Fill = dotBrush;
            string meta = string.IsNullOrEmpty(card.DisplayName) ? stateWord : (card.DisplayName + " · " + stateWord);
            if (!string.Equals(_metaText.Text, meta, StringComparison.Ordinal))
            {
                _metaText.Text = meta;
            }
            _metaText.Foreground = card.IsPlaying ? palette.DotGood : palette.TextMuted;

            Root.ToolTip = string.IsNullOrWhiteSpace(card.Artist)
                ? (displayTitle + " — " + meta)
                : (displayTitle + " · " + card.Artist + " — " + meta);

            // Transport controls strictly bound to this session's capabilities
            _prevBtn.Visibility = showControls ? Visibility.Visible : Visibility.Collapsed;
            _playPauseBtn.Visibility = showControls ? Visibility.Visible : Visibility.Collapsed;
            _nextBtn.Visibility = showControls ? Visibility.Visible : Visibility.Collapsed;

            _prevBtn.IsEnabled = card.CanSkipPrevious;
            _nextBtn.IsEnabled = card.CanSkipNext;
            _playPauseBtn.IsEnabled = card.CanPlayPause || card.CanPlay || card.CanPause || card.IsPlaying || card.PlaybackState == MediaSessionState.Paused;

            _prevIcon.Fill = card.CanSkipPrevious ? palette.TextSecondary : palette.TextMuted;
            _prevBtn.Opacity = card.CanSkipPrevious ? 1.0 : 0.48;
            _nextIcon.Fill = card.CanSkipNext ? palette.TextSecondary : palette.TextMuted;
            _nextBtn.Opacity = card.CanSkipNext ? 1.0 : 0.48;

            _playPauseIcon.Data = card.IsPlaying ? PauseGeom : PlayGeom;
            _playPauseIcon.Fill = card.IsPlaying ? palette.Accent : palette.TextPrimary;
            _playPauseBtn.Opacity = _playPauseBtn.IsEnabled ? 1.0 : 0.35;
            _playPauseBtn.ToolTip = card.IsPlaying
                ? ("Pause " + card.DisplayName)
                : ("Play " + card.DisplayName);
            _prevBtn.ToolTip = card.CanSkipPrevious
                ? ("Previous track in " + card.DisplayName)
                : ("Previous unavailable in " + card.DisplayName);
            _nextBtn.ToolTip = card.CanSkipNext
                ? ("Next track in " + card.DisplayName)
                : ("Next unavailable in " + card.DisplayName);

            // Album artwork (only decode when bytes or identity actually change)
            if (!showAlbumArt)
            {
                _artBorder.Visibility = Visibility.Collapsed;
            }
            else
            {
                _artBorder.Visibility = Visibility.Visible;
                string thumbKey = card.SessionKey + "|" + displayTitle + "|" + (card.Artist ?? string.Empty);
                int thumbLen = card.ThumbnailBytes != null ? card.ThumbnailBytes.Length : 0;
                if (!string.Equals(_lastThumbKey, thumbKey, StringComparison.Ordinal) || _lastThumbLen != thumbLen)
                {
                    _lastThumbKey = thumbKey;
                    _lastThumbLen = thumbLen;
                    if (thumbLen > 0)
                    {
                        try
                        {
                            using (MemoryStream ms = new MemoryStream(card.ThumbnailBytes))
                            {
                                BitmapImage bmp = new BitmapImage();
                                bmp.BeginInit();
                                bmp.CacheOption = BitmapCacheOption.OnLoad;
                                bmp.DecodePixelWidth = 68;
                                bmp.StreamSource = ms;
                                bmp.EndInit();
                                bmp.Freeze();
                                _artImage.Source = bmp;
                                _artImage.Visibility = Visibility.Visible;
                                _artPlaceholder.Visibility = Visibility.Collapsed;
                            }
                        }
                        catch
                        {
                            _artImage.Source = null;
                            _artImage.Visibility = Visibility.Collapsed;
                            _artPlaceholder.Visibility = Visibility.Visible;
                        }
                    }
                    else
                    {
                        _artImage.Source = null;
                        _artImage.Visibility = Visibility.Collapsed;
                        _artPlaceholder.Visibility = Visibility.Visible;
                    }
                }
            }

            // Timeline
            _seekTrack.Background = palette.TrackBrush;
            _seekFill.Background = card.IsPlaying ? palette.Accent : palette.TextMuted;
            _elapsedText.Foreground = palette.TextMuted;
            _remainingText.Foreground = palette.TextMuted;
            UpdateTimeline(showTimeline);
        }

        public void UpdateTimeline(bool showTimeline)
        {
            if (_latestCard == null || !showTimeline || !_latestCard.HasTimeline)
            {
                _seekHost.Visibility = Visibility.Collapsed;
                _timeRow.Visibility = Visibility.Collapsed;
                return;
            }

            TimeSpan total = _latestCard.EndTime - _latestCard.StartTime;
            if (total.TotalSeconds < 1.0)
            {
                _seekHost.Visibility = Visibility.Collapsed;
                _timeRow.Visibility = Visibility.Collapsed;
                return;
            }

            _seekHost.Visibility = Visibility.Visible;
            _seekHost.Cursor = _latestCard.CanSeek ? Cursors.Hand : Cursors.Arrow;
            _timeRow.Visibility = Visibility.Visible;

            TimeSpan live = MediaControlService.ComputeLivePosition(_latestCard);
            TimeSpan elapsed = live - _latestCard.StartTime;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            if (elapsed > total) elapsed = total;

            double ratio = Math.Max(0.0, Math.Min(1.0, elapsed.TotalSeconds / total.TotalSeconds));
            _seekScale.ScaleX = ratio;

            string eStr = FormatDuration(elapsed);
            if (!string.Equals(_lastElapsed, eStr, StringComparison.Ordinal))
            {
                _lastElapsed = eStr;
                _elapsedText.Text = eStr;
            }
            string rStr = "-" + FormatDuration(total - elapsed);
            if (!string.Equals(_lastRemaining, rStr, StringComparison.Ordinal))
            {
                _lastRemaining = rStr;
                _remainingText.Text = rStr;
            }
        }

        private static string FormatDuration(TimeSpan ts)
        {
            if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
            if (ts.TotalHours >= 1.0)
            {
                return string.Format("{0}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
            }
            return string.Format("{0}:{1:00}", (int)ts.TotalMinutes, ts.Seconds);
        }
    }
}
