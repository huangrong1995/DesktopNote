using System;
using System.Collections.Generic;
using System.Text;

namespace DesktopNote.Markdown
{
    internal enum MdAlign { Left, Center, Right }

    internal abstract class MdBlock { }

    internal sealed class MdHeading : MdBlock
    {
        public int Level;
        public string Text;
    }

    internal sealed class MdParagraph : MdBlock
    {
        public string Text;
    }

    internal sealed class MdCodeBlock : MdBlock
    {
        public string Language;
        public string Code;
    }

    internal sealed class MdQuote : MdBlock
    {
        public readonly List<MdBlock> Children = new List<MdBlock>();
    }

    internal sealed class MdListItem
    {
        public int Level;
        public bool Ordered;
        public string Marker;   //number to render for ordered items ("1.", "2." ...)
        public bool IsTask;
        public bool Checked;
        public string Text;
    }

    internal sealed class MdListBlock : MdBlock
    {
        public readonly List<MdListItem> Items = new List<MdListItem>();
    }

    internal sealed class MdTable : MdBlock
    {
        public readonly List<string> Headers = new List<string>();
        public readonly List<MdAlign> Aligns = new List<MdAlign>();
        public readonly List<List<string>> Rows = new List<List<string>>();
    }

    internal sealed class MdRule : MdBlock { }

    /// <summary>
    /// A small, dependency free CommonMark-ish parser.
    /// Covers what a desktop note actually needs: headings, paragraphs, emphasis,
    /// code (inline + fenced), quotes, nested lists, task lists, tables, rules, links and images.
    /// </summary>
    internal static class MarkdownParser
    {
        public static List<MdBlock> Parse(string text)
        {
            var blocks = new List<MdBlock>();
            if (string.IsNullOrEmpty(text)) return blocks;

            var lines = Normalize(text).Split('\n');
            var i = 0;
            while (i < lines.Length) {
                var line = lines[i];
                if (IsBlank(line)) { i++; continue; }

                // fenced code block
                string fenceChar;
                int fenceLen;
                string lang;
                if (TryFence(line, out fenceChar, out fenceLen, out lang)) {
                    var sb = new StringBuilder();
                    i++;
                    while (i < lines.Length && !IsFenceEnd(lines[i], fenceChar, fenceLen)) {
                        sb.Append(lines[i]).Append('\n');
                        i++;
                    }
                    if (i < lines.Length) i++;  //consume closing fence
                    blocks.Add(new MdCodeBlock { Language = lang, Code = sb.ToString().TrimEnd('\n') });
                    continue;
                }

                // ATX heading
                int level;
                if (TryHeading(line, out level)) {
                    blocks.Add(new MdHeading { Level = level, Text = line.Trim().TrimStart('#').Trim() });
                    i++;
                    continue;
                }

                // horizontal rule
                if (IsRule(line)) {
                    blocks.Add(new MdRule());
                    i++;
                    continue;
                }

                // block quote: collect the run, strip one marker, parse recursively
                if (IsQuote(line)) {
                    var inner = new StringBuilder();
                    while (i < lines.Length && (IsQuote(lines[i]) || (inner.Length > 0 && !IsBlank(lines[i]) && !IsBlockStart(lines, i)))) {
                        var l = lines[i];
                        if (IsQuote(l)) {
                            l = l.TrimStart();
                            l = l.Substring(1);
                            if (l.StartsWith(" ")) l = l.Substring(1);
                        }
                        inner.Append(l).Append('\n');
                        i++;
                    }
                    var quote = new MdQuote();
                    quote.Children.AddRange(Parse(inner.ToString()));
                    if (quote.Children.Count == 0) quote.Children.Add(new MdParagraph { Text = "" });
                    blocks.Add(quote);
                    continue;
                }

                // table
                if (i + 1 < lines.Length && LooksLikeTableRow(line) && IsTableSeparator(lines[i + 1])) {
                    var table = new MdTable();
                    table.Headers.AddRange(SplitRow(line));
                    table.Aligns.AddRange(ParseAligns(lines[i + 1], table.Headers.Count));
                    i += 2;
                    while (i < lines.Length && !IsBlank(lines[i]) && LooksLikeTableRow(lines[i])) {
                        var cells = SplitRow(lines[i]);
                        while (cells.Count < table.Headers.Count) cells.Add("");
                        if (cells.Count > table.Headers.Count) cells.RemoveRange(table.Headers.Count, cells.Count - table.Headers.Count);
                        table.Rows.Add(cells);
                        i++;
                    }
                    blocks.Add(table);
                    continue;
                }

                // list
                if (IsListItem(line)) {
                    blocks.Add(ParseList(lines, ref i));
                    continue;
                }

                // paragraph: swallow lines until a blank line or another block starts
                var para = new StringBuilder();
                while (i < lines.Length && !IsBlank(lines[i])) {
                    if (para.Length > 0 && IsBlockStart(lines, i)) break;
                    if (para.Length > 0) para.Append('\n');
                    para.Append(lines[i].Trim());
                    i++;
                }
                blocks.Add(new MdParagraph { Text = para.ToString() });
            }

            return blocks;
        }

        private static string Normalize(string text)
        {
            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private static bool IsBlank(string line) => string.IsNullOrWhiteSpace(line);

        private static bool IsBlockStart(string[] lines, int i)
        {
            var line = lines[i];
            string fc; int fl; string lg;
            return TryFence(line, out fc, out fl, out lg)
                || TryHeading(line, out _)
                || IsRule(line)
                || IsQuote(line)
                || IsListItem(line)
                || (i + 1 < lines.Length && LooksLikeTableRow(line) && IsTableSeparator(lines[i + 1]));
        }

        #region fencing / headings / rules
        private static bool TryFence(string line, out string fenceChar, out int fenceLen, out string lang)
        {
            fenceChar = null; fenceLen = 0; lang = null;
            var t = line.TrimStart();
            if (t.Length < 3) return false;
            var c = t[0];
            if (c != '`' && c != '~') return false;
            var n = 0;
            while (n < t.Length && t[n] == c) n++;
            if (n < 3) return false;
            fenceChar = c.ToString();
            fenceLen = n;
            lang = t.Substring(n).Trim();
            if (c == '`' && lang.Contains("`")) return false;
            return true;
        }

        private static bool IsFenceEnd(string line, string fenceChar, int fenceLen)
        {
            var t = line.Trim();
            if (t.Length < fenceLen) return false;
            for (var i = 0; i < t.Length; i++) if (t[i] != fenceChar[0]) return false;
            return t.Length >= fenceLen;
        }

        private static bool TryHeading(string line, out int level)
        {
            level = 0;
            var t = line.TrimStart();
            if (t.Length == 0 || t[0] != '#') return false;
            while (level < t.Length && t[level] == '#') level++;
            if (level > 6) return false;
            if (level < t.Length && t[level] != ' ' && t[level] != '\t') return false;
            return true;
        }

        private static bool IsRule(string line)
        {
            var t = line.Trim();
            if (t.Length < 3) return false;
            var c = t[0];
            if (c != '-' && c != '*' && c != '_') return false;
            var count = 0;
            foreach (var ch in t) {
                if (ch == c) count++;
                else if (ch != ' ' && ch != '\t') return false;
            }
            return count >= 3;
        }

        private static bool IsQuote(string line) => line.TrimStart().StartsWith(">", StringComparison.Ordinal);
        #endregion

        #region lists
        //hand written notes (and text pasted from other apps) often use real bullet glyphs
        //instead of markdown markers, so those are accepted as unordered markers too
        private const string BulletGlyphs = "\u2022\u00B7\u25AA\u25E6\u2043\u2219\u25CF\u25CB\u2023\u25B8\u25BA";

        private static bool IsListItem(string line) => TryListMarker(line, out _, out _, out _);

        private static bool TryListMarker(string line, out int indent, out bool ordered, out string rest)
        {
            indent = 0; ordered = false; rest = null;
            var i = 0;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t')) { i += line[i] == '\t' ? 4 : 1; }
            if (i >= line.Length) return false;
            indent = i;
            var c = line[i];
            if (c == '-' || c == '*' || c == '+' || BulletGlyphs.IndexOf(c) >= 0) {
                //a lone marker on its own line is an empty item, used as a group separator
                if (i + 1 >= line.Length) { rest = string.Empty; return true; }
                if (line[i + 1] != ' ' && line[i + 1] != '\t') return false;
                rest = line.Substring(i + 1).Trim();
                return true;
            }
            var d = i;
            while (d < line.Length && char.IsDigit(line[d]) && d - i < 9) d++;
            if (d == i) return false;
            if (d >= line.Length) return false;
            if (line[d] != '.' && line[d] != ')') return false;
            if (d + 1 >= line.Length) { ordered = true; rest = string.Empty; return true; }
            if (line[d + 1] != ' ' && line[d + 1] != '\t') return false;
            ordered = true;
            rest = line.Substring(d + 1).Trim();
            return true;
        }

        private static MdListBlock ParseList(string[] lines, ref int i)
        {
            var list = new MdListBlock();
            var counters = new Dictionary<int, int>();
            int baseIndent = -1;

            while (i < lines.Length) {
                int indent; bool ordered; string rest;
                if (!TryListMarker(lines[i], out indent, out ordered, out rest)) {
                    //allow lazy continuation of the previous item's text
                    if (IsBlank(lines[i]) || list.Items.Count == 0) break;
                    if (IsBlockStart(lines, i)) break;
                    var prev = list.Items[list.Items.Count - 1];
                    prev.Text = (prev.Text + "\n" + lines[i].Trim()).TrimEnd();
                    i++;
                    continue;
                }

                if (baseIndent < 0) baseIndent = indent;
                var level = Math.Max(0, Math.Min(4, (indent - baseIndent) / 2));

                var item = new MdListItem {
                    Level = level,
                    Ordered = ordered,
                    Text = rest
                };

                //task list marker
                if (item.Text.StartsWith("[ ]")) { item.IsTask = true; item.Text = item.Text.Substring(3).Trim(); }
                else if (item.Text.StartsWith("[x]", StringComparison.OrdinalIgnoreCase) ||
                         item.Text.StartsWith("[X]", StringComparison.Ordinal)) {
                    item.IsTask = true; item.Checked = true; item.Text = item.Text.Substring(3).Trim();
                }

                if (ordered) {
                    if (!counters.ContainsKey(level)) counters[level] = 1;
                    item.Marker = counters[level] + ".";
                    counters[level] = counters[level] + 1;
                    foreach (var k in new List<int>(counters.Keys)) if (k > level) counters.Remove(k);
                }
                else {
                    item.Marker = "\u2022";
                    foreach (var k in new List<int>(counters.Keys)) if (k > level) counters.Remove(k);
                }

                list.Items.Add(item);
                i++;
            }

            return list;
        }
        #endregion

        #region tables
        private static bool LooksLikeTableRow(string line)
        {
            var t = line.Trim();
            return t.Length > 0 && t.Contains("|");
        }

        private static List<string> SplitRow(string line)
        {
            var t = line.Trim();
            if (t.StartsWith("|")) t = t.Substring(1);
            if (t.EndsWith("|") && !t.EndsWith("\\|")) t = t.Substring(0, t.Length - 1);

            var cells = new List<string>();
            var sb = new StringBuilder();
            for (var i = 0; i < t.Length; i++) {
                var c = t[i];
                if (c == '\\' && i + 1 < t.Length && t[i + 1] == '|') { sb.Append('|'); i++; continue; }
                if (c == '|') { cells.Add(sb.ToString().Trim()); sb.Clear(); continue; }
                sb.Append(c);
            }
            cells.Add(sb.ToString().Trim());
            return cells;
        }

        private static bool IsTableSeparator(string line)
        {
            var t = line.Trim();
            if (t.Length == 0 || !t.Contains("-")) return false;
            var cells = SplitRow(t);
            if (cells.Count == 0) return false;
            foreach (var c in cells) {
                var s = c.Trim().Trim(':').Trim();
                if (s.Length == 0 || s.Trim('-').Length > 0) return false;
            }
            return true;
        }

        private static List<MdAlign> ParseAligns(string line, int count)
        {
            var result = new List<MdAlign>();
            foreach (var c in SplitRow(line)) {
                var s = c.Trim();
                var left = s.StartsWith(":");
                var right = s.EndsWith(":");
                if (left && right) result.Add(MdAlign.Center);
                else if (right) result.Add(MdAlign.Right);
                else result.Add(MdAlign.Left);
            }
            while (result.Count < count) result.Add(MdAlign.Left);
            return result;
        }
        #endregion
    }
}
