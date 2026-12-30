using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Pebble.UI
{
    public static class MarkdownNoteRenderer
    {
        public static void Render(
            StackPanel host,
            string markdown,
            PebblePalette palette,
            Action<int> onToggleChecklistLine)
        {
            host.Children.Clear();
            if (palette == null) return;

            if (string.IsNullOrWhiteSpace(markdown))
            {
                host.Children.Add(new TextBlock
                {
                    Text = "Empty note — switch to Edit to start writing.",
                    FontSize = 10.5,
                    FontStyle = FontStyles.Italic,
                    Foreground = palette.TextMuted,
                    Margin = new Thickness(2, 4, 2, 4)
                });
                return;
            }

            string[] lines = markdown.Replace("\r\n", "\n").Split('\n');
            bool inCodeBlock = false;
            System.Text.StringBuilder codeBuf = null;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.TrimStart();

                if (trimmed.StartsWith("```"))
                {
                    if (!inCodeBlock)
                    {
                        inCodeBlock = true;
                        codeBuf = new System.Text.StringBuilder();
                    }
                    else
                    {
                        AddCodeBlock(host, codeBuf != null ? codeBuf.ToString() : string.Empty, palette);
                        inCodeBlock = false;
                        codeBuf = null;
                    }
                    continue;
                }

                if (inCodeBlock)
                {
                    if (codeBuf.Length > 0) codeBuf.Append('\n');
                    codeBuf.Append(line);
                    continue;
                }

                if (trimmed.Length == 0)
                {
                    host.Children.Add(new Border { Height = 5 });
                    continue;
                }

                // Headings
                if (trimmed.StartsWith("### "))
                {
                    host.Children.Add(CreateHeading(trimmed.Substring(4), 11.2, palette.TextPrimary, 5, 2));
                    continue;
                }
                if (trimmed.StartsWith("## "))
                {
                    host.Children.Add(CreateHeading(trimmed.Substring(3), 12.2, palette.TextPrimary, 6, 2));
                    continue;
                }
                if (trimmed.StartsWith("# "))
                {
                    host.Children.Add(CreateHeading(trimmed.Substring(2), 13.5, palette.TextPrimary, 6, 3));
                    continue;
                }

                // Interactive checklists
                if (trimmed.StartsWith("- [ ] ") || trimmed.StartsWith("* [ ] "))
                {
                    AddChecklistRow(host, i, false, trimmed.Substring(6), palette, onToggleChecklistLine);
                    continue;
                }
                if (trimmed.StartsWith("- [x] ", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("* [x] ", StringComparison.OrdinalIgnoreCase))
                {
                    AddChecklistRow(host, i, true, trimmed.Substring(6), palette, onToggleChecklistLine);
                    continue;
                }

                // Bullet lists
                if (trimmed.StartsWith("- ") || trimmed.StartsWith("* "))
                {
                    DockPanel row = new DockPanel { Margin = new Thickness(4, 1, 0, 1) };
                    TextBlock bullet = new TextBlock
                    {
                        Text = "•",
                        FontSize = 11,
                        Foreground = palette.Accent,
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Top
                    };
                    DockPanel.SetDock(bullet, Dock.Left);
                    row.Children.Add(bullet);
                    row.Children.Add(CreateRichParagraph(trimmed.Substring(2), 10.8, palette, false));
                    host.Children.Add(row);
                    continue;
                }

                // Regular paragraph
                TextBlock para = CreateRichParagraph(trimmed, 10.8, palette, false);
                para.Margin = new Thickness(0, 1, 0, 1);
                host.Children.Add(para);
            }

            if (inCodeBlock && codeBuf != null && codeBuf.Length > 0)
            {
                AddCodeBlock(host, codeBuf.ToString(), palette);
            }
        }

        private static TextBlock CreateHeading(string text, double size, Brush fg, double top, double bottom)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = FontWeights.SemiBold,
                Foreground = fg,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, top, 0, bottom)
            };
        }

        private static void AddChecklistRow(
            StackPanel host,
            int lineIndex,
            bool isChecked,
            string text,
            PebblePalette palette,
            Action<int> onToggle)
        {
            int capturedLine = lineIndex;
            CheckBox cb = new CheckBox
            {
                IsChecked = isChecked,
                Margin = new Thickness(2, 1.5, 0, 1.5),
                Cursor = Cursors.Hand,
                VerticalContentAlignment = VerticalAlignment.Top,
                Content = CreateRichParagraph(text, 10.8, palette, isChecked)
            };
            cb.Click += delegate
            {
                if (onToggle != null)
                {
                    onToggle(capturedLine);
                }
            };
            host.Children.Add(cb);
        }

        private static void AddCodeBlock(StackPanel host, string code, PebblePalette palette)
        {
            Border bd = new Border
            {
                Background = palette.CodeTint,
                BorderBrush = palette.DividerBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 5, 7, 5),
                Margin = new Thickness(0, 3, 0, 4)
            };
            bd.Child = new TextBlock
            {
                Text = code,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
                FontSize = 10,
                Foreground = palette.CodeText,
                TextWrapping = TextWrapping.Wrap
            };
            host.Children.Add(bd);
        }

        private static TextBlock CreateRichParagraph(string line, double fontSize, PebblePalette palette, bool strikethrough)
        {
            TextBlock tb = new TextBlock
            {
                FontSize = fontSize,
                Foreground = strikethrough ? palette.TextMuted : palette.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = fontSize * 1.42
            };
            if (strikethrough)
            {
                tb.TextDecorations = TextDecorations.Strikethrough;
            }

            int pos = 0;
            while (pos < line.Length)
            {
                int nextCode = line.IndexOf('`', pos);
                int nextBold = line.IndexOf("**", pos, StringComparison.Ordinal);

                int next = -1;
                int mode = 0; // 1 = code, 2 = bold
                if (nextCode >= 0 && (nextBold < 0 || nextCode < nextBold))
                {
                    next = nextCode;
                    mode = 1;
                }
                else if (nextBold >= 0)
                {
                    next = nextBold;
                    mode = 2;
                }

                if (next < 0)
                {
                    tb.Inlines.Add(new Run(line.Substring(pos)));
                    break;
                }

                if (next > pos)
                {
                    tb.Inlines.Add(new Run(line.Substring(pos, next - pos)));
                }

                if (mode == 1)
                {
                    int end = line.IndexOf('`', next + 1);
                    if (end > next)
                    {
                        Run codeRun = new Run(line.Substring(next + 1, end - next - 1));
                        codeRun.FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
                        codeRun.FontSize = fontSize - 0.6;
                        codeRun.Foreground = palette.CodeText;
                        codeRun.Background = palette.CodeTint;
                        tb.Inlines.Add(codeRun);
                        pos = end + 1;
                    }
                    else
                    {
                        tb.Inlines.Add(new Run("`"));
                        pos = next + 1;
                    }
                }
                else
                {
                    int end = line.IndexOf("**", next + 2, StringComparison.Ordinal);
                    if (end > next + 1)
                    {
                        Run boldRun = new Run(line.Substring(next + 2, end - next - 2));
                        boldRun.FontWeight = FontWeights.SemiBold;
                        tb.Inlines.Add(boldRun);
                        pos = end + 2;
                    }
                    else
                    {
                        tb.Inlines.Add(new Run("**"));
                        pos = next + 2;
                    }
                }
            }

            return tb;
        }
    }
}
