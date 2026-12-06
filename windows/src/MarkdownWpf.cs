using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LocalAI
{
    public static class MarkdownWpf
    {
        private static readonly Brush TextFg = new SolidColorBrush(Color.FromRgb(236, 236, 236));
        private static readonly Brush WhiteFg = new SolidColorBrush(Colors.White);
        private static readonly Brush MutedFg = new SolidColorBrush(Color.FromRgb(161, 161, 170));
        private static readonly Brush CodeInlineBg = new SolidColorBrush(Color.FromRgb(38, 38, 41));
        private static readonly Brush CodeBlockBg = new SolidColorBrush(Color.FromRgb(17, 17, 19));
        private static readonly Brush CodeBlockBorder = new SolidColorBrush(Color.FromRgb(43, 43, 47));
        private static readonly Brush CodeFg = new SolidColorBrush(Color.FromRgb(212, 212, 216));
        private static readonly Brush QuoteBorder = new SolidColorBrush(Color.FromRgb(63, 63, 70));
        private static readonly FontFamily MonoFont = new FontFamily("Consolas");

        public static void Render(StackPanel host, string raw)
        {
            host.Children.Clear();
            if (string.IsNullOrEmpty(raw)) return;

            var codeRegex = new Regex(@"```([\w-]*)\r?\n([\s\S]*?)```", RegexOptions.Compiled);
            int lastPos = 0;
            foreach (Match m in codeRegex.Matches(raw))
            {
                if (m.Index > lastPos)
                {
                    AddProseBlock(host, raw.Substring(lastPos, m.Index - lastPos));
                }
                AddCodeBlock(host, m.Groups[1].Value, m.Groups[2].Value.TrimEnd('\r', '\n'));
                lastPos = m.Index + m.Length;
            }
            if (lastPos < raw.Length)
            {
                AddProseBlock(host, raw.Substring(lastPos));
            }
        }

        private static void AddCodeBlock(StackPanel host, string lang, string code)
        {
            var outer = new Border
            {
                Background = CodeBlockBg,
                BorderBrush = CodeBlockBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(0, 6, 0, 8),
                Padding = new Thickness(12, 8, 12, 10)
            };

            var stack = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var lbl = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(lang) ? "code" : lang,
                Foreground = MutedFg,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(lbl, Dock.Left);

            var copyBtn = new Button
            {
                Content = "Копировать",
                Foreground = MutedFg,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 11.5,
                Cursor = System.Windows.Input.Cursors.Hand,
                Padding = new Thickness(6, 2, 6, 2)
            };
            DockPanel.SetDock(copyBtn, Dock.Right);
            copyBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                try
                {
                    Clipboard.SetText(code);
                    copyBtn.Content = "Скопировано";
                }
                catch { }
            };

            header.Children.Add(lbl);
            header.Children.Add(copyBtn);
            stack.Children.Add(header);

            var tb = new TextBox
            {
                Text = code,
                IsReadOnly = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = CodeFg,
                FontFamily = MonoFont,
                FontSize = 13,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            stack.Children.Add(tb);
            outer.Child = stack;
            host.Children.Add(outer);
        }

        private static void AddProseBlock(StackPanel host, string prose)
        {
            if (string.IsNullOrWhiteSpace(prose)) return;
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14.5,
                Foreground = TextFg
            };

            string[] lines = prose.Replace("\r\n", "\n").Split('\n');
            foreach (string lineRaw in lines)
            {
                string line = lineRaw;
                if (string.IsNullOrWhiteSpace(line)) continue;

                var p = new Paragraph { Margin = new Thickness(0, 2, 0, 6), LineHeight = 22 };
                if (line.StartsWith("### "))
                {
                    p.FontSize = 15.5;
                    p.FontWeight = FontWeights.SemiBold;
                    p.Foreground = WhiteFg;
                    p.Margin = new Thickness(0, 8, 0, 4);
                    AppendInlines(p.Inlines, line.Substring(4));
                }
                else if (line.StartsWith("## "))
                {
                    p.FontSize = 17;
                    p.FontWeight = FontWeights.SemiBold;
                    p.Foreground = WhiteFg;
                    p.Margin = new Thickness(0, 10, 0, 4);
                    AppendInlines(p.Inlines, line.Substring(3));
                }
                else if (line.StartsWith("# "))
                {
                    p.FontSize = 19;
                    p.FontWeight = FontWeights.Bold;
                    p.Foreground = WhiteFg;
                    p.Margin = new Thickness(0, 10, 0, 6);
                    AppendInlines(p.Inlines, line.Substring(2));
                }
                else if (line.StartsWith("> "))
                {
                    p.BorderBrush = QuoteBorder;
                    p.BorderThickness = new Thickness(3, 0, 0, 0);
                    p.Padding = new Thickness(10, 2, 0, 2);
                    p.Foreground = MutedFg;
                    AppendInlines(p.Inlines, line.Substring(2));
                }
                else if (Regex.IsMatch(line, @"^\s*[-*]\s+"))
                {
                    string body = Regex.Replace(line, @"^\s*[-*]\s+", "• ");
                    p.Margin = new Thickness(10, 2, 0, 4);
                    AppendInlines(p.Inlines, body);
                }
                else
                {
                    AppendInlines(p.Inlines, line);
                }
                doc.Blocks.Add(p);
            }

            var rtb = new RichTextBox
            {
                Document = doc,
                IsReadOnly = true,
                IsDocumentEnabled = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                FocusVisualStyle = null
            };
            host.Children.Add(rtb);
        }

        private static void AppendInlines(InlineCollection inlines, string text)
        {
            var tokenRx = new Regex(@"(`[^`]+`|\*\*[^*]+\*\*|\*[^*\n]+\*)", RegexOptions.Compiled);
            int pos = 0;
            foreach (Match m in tokenRx.Matches(text))
            {
                if (m.Index > pos)
                {
                    inlines.Add(new Run(text.Substring(pos, m.Index - pos)));
                }
                string v = m.Value;
                if (v.StartsWith("`") && v.EndsWith("`") && v.Length >= 2)
                {
                    inlines.Add(new Run(" " + v.Substring(1, v.Length - 2) + " ")
                    {
                        FontFamily = MonoFont,
                        FontSize = 13,
                        Background = CodeInlineBg,
                        Foreground = WhiteFg
                    });
                }
                else if (v.StartsWith("**") && v.EndsWith("**") && v.Length >= 4)
                {
                    inlines.Add(new Bold(new Run(v.Substring(2, v.Length - 4))) { Foreground = WhiteFg });
                }
                else if (v.StartsWith("*") && v.EndsWith("*") && v.Length >= 2)
                {
                    inlines.Add(new Italic(new Run(v.Substring(1, v.Length - 2))));
                }
                pos = m.Index + m.Length;
            }
            if (pos < text.Length)
            {
                inlines.Add(new Run(text.Substring(pos)));
            }
        }
    }
}
