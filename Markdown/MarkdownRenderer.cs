using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;

namespace DesktopNote.Markdown
{
    /// <summary>
    /// Colors and metrics derived from the current paper color, so one note style
    /// works on both light and dark papers without per-theme XAML.
    /// </summary>
    internal sealed class MdTheme
    {
        public double BaseSize = 13;
        public FontFamily TextFont = new FontFamily("Microsoft YaHei UI, Segoe UI, Arial");
        public FontFamily CodeFont = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
        public double MaxImageWidth = 240;
        public string BasePath;

        public bool IsDark;
        public Brush Ink;
        public Brush InkSoft;
        public Brush InkFaint;
        public Brush Divider;
        public Brush CodeBg;
        public Brush CodeBorder;
        public Brush TableHeaderBg;
        public Brush ZebraBg;
        public Brush Accent;
        public Brush AccentSoft;
        public Brush QuoteBar;
        public Brush HighlightBg;

        public static MdTheme FromPaper(Color paper, double baseSize, double maxImageWidth, string basePath)
        {
            var lum = (0.299 * paper.R + 0.587 * paper.G + 0.114 * paper.B) / 255d;
            var dark = lum < 0.45;

            var t = new MdTheme {
                BaseSize = baseSize,
                MaxImageWidth = maxImageWidth,
                BasePath = basePath,
                IsDark = dark,
            };

            if (dark) {
                t.Ink = Frozen("#FFEDEEF0");
                t.InkSoft = Frozen("#FFA3A9B2");
                t.InkFaint = Frozen("#FF7A818B");
                t.Divider = Frozen("#38FFFFFF");
                t.CodeBg = Frozen("#1AFFFFFF");
                t.CodeBorder = Frozen("#2EFFFFFF");
                t.TableHeaderBg = Frozen("#1FFFFFFF");
                t.ZebraBg = Frozen("#0CFFFFFF");
                t.Accent = Frozen("#FF8AB4FF");
                t.AccentSoft = Frozen("#338AB4FF");
                t.QuoteBar = Frozen("#668AB4FF");
                t.HighlightBg = Frozen("#5C8A6A00");
            }
            else {
                t.Ink = Frozen("#FF1F2328");
                t.InkSoft = Frozen("#FF6B7078");
                t.InkFaint = Frozen("#FF9AA0A8");
                t.Divider = Frozen("#24000000");
                t.CodeBg = Frozen("#0F000000");
                t.CodeBorder = Frozen("#1F000000");
                t.TableHeaderBg = Frozen("#12000000");
                t.ZebraBg = Frozen("#08000000");
                t.Accent = Frozen("#FF2563EB");
                t.AccentSoft = Frozen("#1F2563EB");
                t.QuoteBar = Frozen("#662563EB");
                t.HighlightBg = Frozen("#FFFFE58A");
            }
            return t;
        }

        private static Brush Frozen(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
    }

    internal struct MdStyle
    {
        public bool Bold, Italic, Strike, Highlight;

        public MdStyle(bool bold, bool italic, bool strike, bool highlight)
        {
            Bold = bold; Italic = italic; Strike = strike; Highlight = highlight;
        }

        public MdStyle WithBold(bool on) => new MdStyle(on || Bold, Italic, Strike, Highlight);
        public MdStyle WithItalic(bool on) => new MdStyle(Bold, on || Italic, Strike, Highlight);
        public MdStyle WithStrike(bool on) => new MdStyle(Bold, Italic, on || Strike, Highlight);
        public MdStyle WithHighlight(bool on) => new MdStyle(Bold, Italic, Strike, on || Highlight);
    }

    /// <summary>
    /// Renders parsed markdown blocks into a FlowDocument styled for a sticky note.
    /// </summary>
    internal static class MarkdownRenderer
    {
        public static FlowDocument Render(string markdown, MdTheme theme)
        {
            var doc = new FlowDocument {
                PagePadding = new Thickness(0),
                FontFamily = theme.TextFont,
                FontSize = theme.BaseSize,
                Foreground = theme.Ink,
                TextAlignment = TextAlignment.Left,
                ColumnWidth = double.PositiveInfinity,
            };

            var blocks = MarkdownParser.Parse(markdown ?? string.Empty);
            if (blocks.Count == 0) {
                doc.Blocks.Add(new Paragraph(new Run(string.Empty)));
                return doc;
            }

            var first = true;
            foreach (var b in blocks) {
                AddBlock(doc.Blocks, b, theme, first);
                first = false;
            }
            return doc;
        }

        #region blocks
        private static void AddBlock(BlockCollection target, MdBlock block, MdTheme t, bool first)
        {
            if (block is MdHeading) {
                var h = (MdHeading)block;
                var size = t.BaseSize * HeadingScale(h.Level);
                var p = new Paragraph {
                    FontSize = size,
                    FontWeight = h.Level >= 5 ? FontWeights.SemiBold : FontWeights.Bold,
                    Foreground = h.Level == 6 ? t.InkSoft : t.Ink,
                    Margin = new Thickness(0, first ? 0 : (h.Level <= 2 ? size * 0.6 : size * 0.42), 0, size * 0.3),
                    LineHeight = size * 1.3,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    KeepWithNext = true,
                };
                //the top level heading gets a rule under it, which anchors the whole note
                if (h.Level == 1) {
                    p.BorderBrush = t.Divider;
                    p.BorderThickness = new Thickness(0, 0, 0, 1);
                    p.Padding = new Thickness(0, 0, 0, size * 0.24);
                    p.Margin = new Thickness(0, first ? 0 : size * 0.6, 0, size * 0.42);
                }
                AddInlines(p.Inlines, h.Text, t, new MdStyle(false, false, false, false), 0);
                target.Add(p);
                return;
            }

            if (block is MdParagraph) {
                var para = (MdParagraph)block;
                var p = new Paragraph {
                    Margin = new Thickness(0, 0, 0, t.BaseSize * 0.7),
                    LineHeight = t.BaseSize * 1.6,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                };
                AddInlines(p.Inlines, para.Text, t, new MdStyle(false, false, false, false), 0);
                target.Add(p);
                return;
            }

            if (block is MdCodeBlock) {
                var code = (MdCodeBlock)block;
                var panel = new StackPanel();
                if (!string.IsNullOrWhiteSpace(code.Language)) {
                    panel.Children.Add(new TextBlock {
                        Text = code.Language.Trim().ToUpperInvariant(),
                        FontFamily = t.CodeFont,
                        FontSize = Math.Max(8, t.BaseSize - 4.5),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = t.Accent,
                        Margin = new Thickness(0, 0, 0, 5),
                    });
                }
                panel.Children.Add(new TextBlock {
                    Text = string.IsNullOrEmpty(code.Code) ? " " : code.Code,
                    FontFamily = t.CodeFont,
                    FontSize = t.BaseSize - 1,
                    Foreground = t.Ink,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = (t.BaseSize - 1) * 1.55,
                });

                var border = new Border {
                    Background = t.CodeBg,
                    BorderBrush = t.CodeBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(11, 8, 11, 9),
                    Child = panel,
                };
                target.Add(new BlockUIContainer(border) {
                    Margin = new Thickness(0, 0, 0, t.BaseSize * 0.75),
                });
                return;
            }

            if (block is MdQuote) {
                var quote = (MdQuote)block;
                var section = new Section {
                    BorderBrush = t.QuoteBar,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(11, 1, 0, 0),
                    Margin = new Thickness(0, 0, 0, t.BaseSize * 0.65),
                    Foreground = t.InkSoft,
                };
                var qFirst = true;
                foreach (var child in quote.Children) {
                    AddBlock(section.Blocks, child, t, qFirst);
                    qFirst = false;
                }
                target.Add(section);
                return;
            }

            if (block is MdListBlock) {
                foreach (var item in ((MdListBlock)block).Items) target.Add(BuildListItem(item, t));
                return;
            }

            if (block is MdTable) {
                target.Add(BuildTable((MdTable)block, t));
                return;
            }

            if (block is MdRule) {
                //a border on an empty paragraph is the reliable way to draw a full width line
                //inside a FlowDocument (a Border in BlockUIContainer measures to zero width)
                target.Add(new Paragraph {
                    Margin = new Thickness(0, t.BaseSize * 0.45, 0, t.BaseSize * 0.75),
                    BorderBrush = t.Divider,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    FontSize = 1,
                    LineHeight = 1,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                });
            }
        }

        private static double HeadingScale(int level)
        {
            switch (level) {
                case 1: return 1.62;
                case 2: return 1.38;
                case 3: return 1.18;
                case 4: return 1.06;
                case 5: return 1.0;
                default: return 0.94;
            }
        }

        private static Paragraph BuildListItem(MdListItem item, MdTheme t)
        {
            const double indent = 15d;

            //a marker with no text is how people separate groups in a plain note;
            //drawing a stray bullet for it only adds noise, so it becomes breathing room
            if (string.IsNullOrWhiteSpace(item.Text) && !item.IsTask) {
                return new Paragraph {
                    Margin = new Thickness(0, 0, 0, 3),
                    FontSize = t.BaseSize * 0.75,
                    LineHeight = t.BaseSize * 0.75,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                };
            }

            var p = new Paragraph {
                Margin = new Thickness(indent + item.Level * indent, 0, 0, 3),
                TextIndent = -indent,
                LineHeight = t.BaseSize * 1.58,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            };

            if (item.IsTask) {
                p.Inlines.Add(new Run(item.Checked ? "\u2611" : "\u2610") {
                    Foreground = item.Checked ? t.Accent : t.InkSoft,
                    FontSize = t.BaseSize + 1,
                });
                p.Inlines.Add(new Run("\u2002"));
            }
            else if (item.Ordered) {
                p.Inlines.Add(new Run(item.Marker + "\u2002") { Foreground = t.InkSoft });
            }
            else {
                p.Inlines.Add(new Run("\u2022\u2002") { Foreground = t.InkSoft });
            }

            AddInlines(p.Inlines, item.Text, t, new MdStyle(false, false, false, false), 0);
            return p;
        }

        private static Table BuildTable(MdTable md, MdTheme t)
        {
            var table = new Table {
                CellSpacing = 0,
                Margin = new Thickness(0, 0, 0, t.BaseSize * 0.8),
                BorderBrush = t.Divider,
                BorderThickness = new Thickness(1, 1, 0, 0),
            };

            var cols = Math.Max(1, md.Headers.Count);
            for (var i = 0; i < cols; i++) {
                table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            }

            var group = new TableRowGroup();
            table.RowGroups.Add(group);

            var header = new TableRow { Background = t.TableHeaderBg };
            group.Rows.Add(header);
            for (var i = 0; i < cols; i++) {
                var p = new Paragraph {
                    Margin = new Thickness(0),
                    FontSize = t.BaseSize - 0.5,
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = ToTextAlignment(AlignAt(md.Aligns, i)),
                    LineHeight = (t.BaseSize - 0.5) * 1.45,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                };
                AddInlines(p.Inlines, i < md.Headers.Count ? md.Headers[i] : string.Empty,
                    t, new MdStyle(false, false, false, false), 0);
                header.Cells.Add(TableCellFor(p, t));
            }

            var rowIndex = 0;
            foreach (var row in md.Rows) {
                var tr = new TableRow();
                //every other row gets a faint band, which keeps wide tables readable
                if (rowIndex++ % 2 == 1) tr.Background = t.ZebraBg;
                group.Rows.Add(tr);
                for (var i = 0; i < cols; i++) {
                    var p = new Paragraph {
                        Margin = new Thickness(0),
                        FontSize = t.BaseSize - 0.5,
                        TextAlignment = ToTextAlignment(AlignAt(md.Aligns, i)),
                        LineHeight = (t.BaseSize - 0.5) * 1.45,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    };
                    AddInlines(p.Inlines, i < row.Count ? row[i] : string.Empty,
                        t, new MdStyle(false, false, false, false), 0);
                    tr.Cells.Add(TableCellFor(p, t));
                }
            }

            return table;
        }

        private static TableCell TableCellFor(Paragraph p, MdTheme t)
        {
            return new TableCell(p) {
                Padding = new Thickness(8, 5, 8, 5),
                BorderBrush = t.Divider,
                BorderThickness = new Thickness(0, 0, 1, 1),
            };
        }

        private static MdAlign AlignAt(List<MdAlign> aligns, int index)
            => aligns != null && index < aligns.Count ? aligns[index] : MdAlign.Left;

        private static TextAlignment ToTextAlignment(MdAlign align)
        {
            switch (align) {
                case MdAlign.Center: return TextAlignment.Center;
                case MdAlign.Right: return TextAlignment.Right;
                default: return TextAlignment.Left;
            }
        }
        #endregion

        #region inlines
        private static void AddInlines(InlineCollection target, string s, MdTheme t, MdStyle st, int depth)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (depth > 8) { target.Add(MakeRun(s, st, t)); return; }

            var buf = new StringBuilder();
            var i = 0;
            while (i < s.Length) {
                var c = s[i];

                if (c == '\\' && i + 1 < s.Length && IsEscapable(s[i + 1])) {
                    buf.Append(s[i + 1]); i += 2; continue;
                }

                if (c == '`') {
                    var end = s.IndexOf('`', i + 1);
                    if (end > i + 1) {
                        Flush(target, buf, st, t);
                        target.Add(new Run(s.Substring(i + 1, end - i - 1)) {
                            FontFamily = t.CodeFont,
                            FontSize = t.BaseSize - 1,
                            Background = t.CodeBg,
                            Foreground = t.Ink,
                        });
                        i = end + 1;
                        continue;
                    }
                }

                if (c == '\n') {
                    Flush(target, buf, st, t);
                    target.Add(new LineBreak());
                    i++;
                    continue;
                }

                //a raw tab in a FlowDocument jumps to the next tab stop, which can push the
                //rest of the line onto a new row; four spaces keep the layout predictable
                if (c == '\t') {
                    buf.Append("    ");
                    i++;
                    continue;
                }

                if (c == '!' && i + 1 < s.Length && s[i + 1] == '[') {
                    var img = TryParseLink(s, i + 1);
                    if (img != null) {
                        Flush(target, buf, st, t);
                        AddImage(target, img, t);
                        i = img.EndIndex;
                        continue;
                    }
                }

                if (c == '[') {
                    var link = TryParseLink(s, i);
                    if (link != null) {
                        Flush(target, buf, st, t);
                        AddLink(target, link, t, st, depth);
                        i = link.EndIndex;
                        continue;
                    }
                }

                if (c == '<') {
                    var end = s.IndexOf('>', i + 1);
                    if (end > i + 1) {
                        var url = s.Substring(i + 1, end - i - 1);
                        if (LooksLikeUrl(url)) {
                            Flush(target, buf, st, t);
                            AddHyperlink(target, url, url, t, st);
                            i = end + 1;
                            continue;
                        }
                    }
                }

                if ((c == '*' || c == '_') && !st.Bold && !st.Italic) {
                    var n = (i + 1 < s.Length && s[i + 1] == c) ? 2 : 1;
                    var canOpen = i + n < s.Length && !char.IsWhiteSpace(s[i + n]);
                    if (canOpen) {
                        var close = FindClosing(s, i + n, c, n);
                        if (close > 0) {
                            Flush(target, buf, st, t);
                            var inner = s.Substring(i + n, close - i - n);
                            var next = n == 2 ? st.WithBold(true) : st.WithItalic(true);
                            AddInlines(target, inner, t, next, depth + 1);
                            i = close + n;
                            continue;
                        }
                    }
                }

                if (c == '~' && i + 1 < s.Length && s[i + 1] == '~') {
                    var close = s.IndexOf("~~", i + 2, StringComparison.Ordinal);
                    if (close > i + 2) {
                        Flush(target, buf, st, t);
                        AddInlines(target, s.Substring(i + 2, close - i - 2), t, st.WithStrike(true), depth + 1);
                        i = close + 2;
                        continue;
                    }
                }

                if (c == '=' && i + 1 < s.Length && s[i + 1] == '=') {
                    var close = s.IndexOf("==", i + 2, StringComparison.Ordinal);
                    if (close > i + 2) {
                        Flush(target, buf, st, t);
                        AddInlines(target, s.Substring(i + 2, close - i - 2), t, st.WithHighlight(true), depth + 1);
                        i = close + 2;
                        continue;
                    }
                }

                buf.Append(c);
                i++;
            }
            Flush(target, buf, st, t);
        }

        private static bool IsEscapable(char c)
            => "\\`*_{}[]()#+-.!>|~=<".IndexOf(c) >= 0;

        private static int FindClosing(string s, int start, char marker, int count)
        {
            for (var k = start; k < s.Length; k++) {
                if (s[k] != marker) continue;
                if (k + count > s.Length) return -1;
                if (count == 2 && s[k + 1] != marker) continue;
                if (count == 1 && k + 1 < s.Length && s[k + 1] == marker) { k++; continue; }
                if (k > start && char.IsWhiteSpace(s[k - 1])) continue;
                return k;
            }
            return -1;
        }

        private static void Flush(InlineCollection target, StringBuilder buf, MdStyle st, MdTheme t)
        {
            if (buf.Length == 0) return;
            target.Add(MakeRun(buf.ToString(), st, t));
            buf.Clear();
        }

        private static Run MakeRun(string text, MdStyle st, MdTheme t)
        {
            var r = new Run(text);
            if (st.Bold) r.FontWeight = FontWeights.SemiBold;
            if (st.Italic) r.FontStyle = FontStyles.Italic;
            if (st.Strike) r.TextDecorations = TextDecorations.Strikethrough;
            if (st.Highlight) r.Background = t.HighlightBg;
            return r;
        }

        private sealed class LinkInfo
        {
            public string Text;
            public string Url;
            public int EndIndex;
        }

        private static LinkInfo TryParseLink(string s, int open)
        {
            var close = open + 1;
            var depth = 0;
            for (; close < s.Length; close++) {
                if (s[close] == '[') depth++;
                else if (s[close] == ']') {
                    if (depth == 0) break;
                    depth--;
                }
            }
            if (close >= s.Length || close + 1 >= s.Length || s[close + 1] != '(') return null;

            var parenEnd = s.IndexOf(')', close + 2);
            if (parenEnd < 0) return null;

            var url = s.Substring(close + 2, parenEnd - close - 2).Trim();
            var space = url.IndexOfAny(new[] { ' ', '\t' });
            if (space > 0 && url.Length > space + 1) url = url.Substring(0, space);
            if (url.StartsWith("<") && url.EndsWith(">") && url.Length > 1) url = url.Substring(1, url.Length - 2);

            return new LinkInfo {
                Text = s.Substring(open + 1, close - open - 1),
                Url = url,
                EndIndex = parenEnd + 1,
            };
        }

        private static bool LooksLikeUrl(string s)
            => s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("www.", StringComparison.OrdinalIgnoreCase);

        private static void AddLink(InlineCollection target, LinkInfo link, MdTheme t, MdStyle st, int depth)
        {
            var hl = new Hyperlink {
                Foreground = t.Accent,
                TextDecorations = TextDecorations.Underline,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            if (LooksLikeUrl(link.Url)) {
                hl.NavigateUri = SafeUri(link.Url);
                if (hl.NavigateUri != null) hl.ToolTip = hl.NavigateUri.AbsoluteUri;
                hl.RequestNavigate += OnRequestNavigate;
            }
            AddInlines(hl.Inlines, link.Text, t, st, depth + 1);
            target.Add(hl);
        }

        private static void AddHyperlink(InlineCollection target, string text, string url, MdTheme t, MdStyle st)
        {
            var hl = new Hyperlink {
                Foreground = t.Accent,
                TextDecorations = TextDecorations.Underline,
                NavigateUri = SafeUri(url),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = url,
            };
            hl.RequestNavigate += OnRequestNavigate;
            hl.Inlines.Add(MakeRun(text, st, t));
            target.Add(hl);
        }

        private static Uri SafeUri(string url)
        {
            if (url.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) url = "http://" + url;
            Uri uri;
            return Uri.TryCreate(url, UriKind.Absolute, out uri) ? uri : null;
        }

        private static void OnRequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            e.Handled = true;
            try {
                var target = e.Uri != null ? e.Uri.AbsoluteUri : null;
                if (string.IsNullOrEmpty(target) && sender is Hyperlink) {
                    var uri = ((Hyperlink)sender).NavigateUri;
                    target = uri == null ? null : uri.AbsoluteUri;
                }
                if (string.IsNullOrEmpty(target)) return;
                Process.Start(target);
            }
            catch (Exception ex) {
                Debug.Print("Failed to open link: " + ex.Message);
            }
        }

        private static void AddImage(InlineCollection target, LinkInfo link, MdTheme t)
        {
            var image = TryLoadImage(link.Url, t);
            if (image == null) {
                target.Add(new Run(link.Text) { Foreground = t.InkSoft, FontStyle = FontStyles.Italic });
                return;
            }
            target.Add(new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Bottom });
        }

        private static Image TryLoadImage(string url, MdTheme t)
        {
            try {
                if (string.IsNullOrWhiteSpace(url)) return null;
                if (LooksLikeUrl(url)) return null;     //remote images are intentionally not fetched

                var path = url;
                if (!Path.IsPathRooted(path)) {
                    var baseDir = string.IsNullOrEmpty(t.BasePath) ? Environment.CurrentDirectory : t.BasePath;
                    path = Path.GetFullPath(Path.Combine(baseDir, path));
                }
                if (!File.Exists(path)) return null;

                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.DecodePixelWidth = 720;
                bi.EndInit();
                bi.Freeze();

                return new Image {
                    Source = bi,
                    Stretch = Stretch.Uniform,
                    MaxWidth = t.MaxImageWidth,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 2, 0, 2),
                };
            }
            catch {
                return null;
            }
        }
        #endregion
    }
}
