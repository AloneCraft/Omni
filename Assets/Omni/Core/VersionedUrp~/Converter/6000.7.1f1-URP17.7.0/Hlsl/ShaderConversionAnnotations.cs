using System;
using System.Collections.Generic;
using System.Text;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>書き換えには手を加えず、出力行と元の削除行の由来を生成の終端まで保持します。</summary>
    internal sealed class ShaderConversionAnnotations
    {
        /// <summary>まだ配布していない変更の版です。配布する版が決まったら、使う側を版の番号へ替えて作り直します。</summary>
        internal const string Unreleased = "Unreleased";
        internal const string RelativeIncludes = "Resolve includes from the converted asset's location.";
        private const string AddedMarker = " // Added in Omni ";
        private const string RemovedMarker = " // Removed in Omni ";

        private sealed class Line
        {
            internal string Text;
            internal string Ending;
            internal string Added;
            internal bool Original = true;
            internal readonly List<(string Text, string Label)> Removed = new List<(string, string)>();
        }

        private List<Line> lines;
        private readonly List<(string Text, string Label)> endRemovals = new List<(string, string)>();
        private string current;

        internal ShaderConversionAnnotations(string source)
        {
            lines = new List<Line>();
            var removed = new List<(string Text, string Label)>();
            var original = new StringBuilder(source.Length);
            bool inBlock = false;
            char quote = '\0';
            bool continued = false;
            foreach (Line line in ReadLines(source))
            {
                int comment = ScanComments(line.Text, ref inBlock, ref quote);
                if (!continued && comment >= 0)
                {
                    string code = line.Text.Substring(0, comment);
                    int removal = line.Text.LastIndexOf(RemovedMarker, StringComparison.Ordinal);
                    if (code.Trim().Length == 0 && removal > comment &&
                        line.Text.IndexOf("// ", comment, StringComparison.Ordinal) == comment)
                    {
                        removed.Add((code + line.Text.Substring(comment + 3, removal - comment - 3),
                            line.Text.Substring(removal + 4)));
                        continue;
                    }
                    int addition = line.Text.LastIndexOf(AddedMarker, StringComparison.Ordinal);
                    if (addition >= comment - 1 && addition >= 0 && addition > 0)
                    {
                        line.Added = line.Text.Substring(addition + 4);
                        line.Text = line.Text.Substring(0, addition);
                        line.Original = false;
                    }
                }
                continued = line.Text.TrimEnd().EndsWith("\\", StringComparison.Ordinal);
                line.Removed.AddRange(removed);
                removed.Clear();
                lines.Add(line);
                original.Append(line.Text).Append(line.Ending);
            }
            endRemovals.AddRange(removed);
            current = original.ToString();
        }

        internal string Source => current;

        internal void DescribeAddedLine(string code, string version, string reason)
        {
            foreach (Line line in lines)
                if (line.Added != null && line.Text.Trim() == code)
                    line.Added = "Added in Omni " + version + ": " + reason;
        }

        internal void DescribeRemovedLine(string code, string version, string reason)
        {
            foreach (Line line in lines)
                DescribeRemovals(line.Removed);
            DescribeRemovals(endRemovals);

            void DescribeRemovals(List<(string Text, string Label)> removals)
            {
                for (int i = 0; i < removals.Count; i++)
                    if (removals[i].Text.Trim() == code)
                        removals[i] = (removals[i].Text, "Removed in Omni " + version + ": " + reason);
            }
        }
        internal string Track(string output, string version, string reason)
        {
            if (output == null || output == current) return output;
            var next = ReadLines(output);
            var matches = new List<(int Before, int After)>();
            Match(lines, 0, lines.Count, next, 0, next.Count, matches);
            matches.Add((lines.Count, next.Count));
            var removed = new List<(string Text, string Label)>();
            string addition = "Added in Omni " + version + ": " + reason;
            string deletion = "Removed in Omni " + version + ": " + reason;
            int oldIndex = 0;
            int newIndex = 0;
            foreach (var match in matches)
            {
                // 末尾にあった削除は、新規の末尾行より前に置きます。
                while (oldIndex < match.Before)
                {
                    Line old = lines[oldIndex++];
                    removed.AddRange(old.Removed);
                    if (old.Original && IsCode(old.Text))
                        removed.Add((old.Text, deletion));
                }
                if (match.Before == lines.Count)
                {
                    removed.AddRange(endRemovals);
                    endRemovals.Clear();
                }
                while (newIndex < match.After)
                {
                    Line line = next[newIndex++];
                    line.Original = false;
                    if (IsCode(line.Text)) line.Added = addition;
                    line.Removed.AddRange(removed);
                    removed.Clear();
                }
                if (match.After == next.Count) break;
                Line previous = lines[oldIndex++];
                Line retained = next[newIndex++];
                retained.Original = previous.Original;
                retained.Added = previous.Added;
                retained.Removed.AddRange(removed);
                retained.Removed.AddRange(previous.Removed);
                removed.Clear();
            }
            endRemovals.AddRange(removed);
            current = output;
            lines = next;
            return output;
        }

        internal string Render()
        {
            var before = new StringBuilder[lines.Count + 1];
            var inline = new bool[lines.Count];
            string ending = lines.Find(line => line.Ending.Length > 0)?.Ending ?? "\n";
            bool inBlock = false;
            char quote = '\0';
            int safeStart = 0;
            bool continued = false;
            for (int index = 0; index < lines.Count; index++)
            {
                Line line = lines[index];
                if (!inBlock && quote == '\0' && !continued)
                    safeStart = index;
                bool startsInside = inBlock || quote != '\0' || continued;
                ScanComments(line.Text, ref inBlock, ref quote);
                continued = line.Text.TrimEnd().EndsWith("\\", StringComparison.Ordinal);
                foreach (var removal in line.Removed)
                    AppendNote(before, safeStart, AsRemovedLine(removal), ending);
                if (line.Added == null) continue;
                inline[index] = !startsInside && !inBlock && quote == '\0' && !continued;
                if (!inline[index])
                    AppendNote(before, safeStart, Indentation(lines[safeStart].Text) + "// " + line.Added, ending);
            }
            foreach (var removal in endRemovals)
                AppendNote(before, inBlock || quote != '\0' || continued ? safeStart : lines.Count, AsRemovedLine(removal), ending);

            var result = new StringBuilder(current.Length);
            for (int index = 0; index < lines.Count; index++)
            {
                if (before[index] != null) result.Append(before[index]);
                Line line = lines[index];
                result.Append(line.Text);
                if (inline[index]) result.Append(" // ").Append(line.Added);
                result.Append(line.Ending);
            }
            if (before[lines.Count] != null)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Ending.Length == 0)
                    result.Append(ending);
                result.Append(before[lines.Count]);
            }
            return result.ToString();
        }

        private static string AsRemovedLine((string Text, string Label) removal) =>
            Indentation(removal.Text) + "// " + removal.Text.TrimStart() + " // " + removal.Label;

        private static void AppendNote(StringBuilder[] notes, int index, string value, string ending)
        {
            if (notes[index] == null) notes[index] = new StringBuilder();
            notes[index].Append(value).Append(ending);
        }

        private static string Indentation(string line) => line.Substring(0, line.Length - line.TrimStart().Length);

        private static bool IsCode(string line)
        {
            string text = line.TrimStart();
            return text.Length != 0 && !text.StartsWith("//", StringComparison.Ordinal) &&
                !text.StartsWith("/*", StringComparison.Ordinal) && !text.StartsWith("* ", StringComparison.Ordinal);
        }

        private static int ScanComments(string text, ref bool inBlock, ref char quote)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char value = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (inBlock)
                {
                    if (value == '*' && next == '/') { inBlock = false; i++; }
                }
                else if (quote != '\0')
                {
                    if (value == '\\') i++;
                    else if (value == quote) quote = '\0';
                }
                else if (value == '"' || value == '\'') quote = value;
                else if (value == '/' && next == '/') return i;
                else if (value == '/' && next == '*') { inBlock = true; i++; }
            }
            return -1;
        }

        private static List<Line> ReadLines(string value)
        {
            var result = new List<Line>();
            for (int start = 0; start < value.Length;)
            {
                int end = start;
                while (end < value.Length && value[end] != '\r' && value[end] != '\n') end++;
                int next = end;
                if (next < value.Length && value[next++] == '\r' && next < value.Length && value[next] == '\n')
                    next++;
                result.Add(new Line { Text = value.Substring(start, end - start), Ending = value.Substring(end, next - end) });
                start = next;
            }
            return result;
        }

        // 共通の先頭と末尾を先に確定し、残った区間だけを線形メモリの LCS で照合します。
        private static void Match(List<Line> old, int start, int end, List<Line> next, int from, int to,
            List<(int Before, int After)> matches)
        {
            while (start < end && from < to && old[start].Text == next[from].Text)
                matches.Add((start++, from++));
            int suffix = 0;
            while (start < end && from < to && old[end - 1].Text == next[to - 1].Text)
            {
                end--;
                to--;
                suffix++;
            }
            if (start + 1 == end)
            {
                for (int i = from; i < to; i++)
                    if (old[start].Text == next[i].Text) { matches.Add((start, i)); break; }
            }
            else if (start < end && from < to)
            {
                int middle = start + (end - start) / 2;
                int split = FindSplit(old, start, middle, end, next, from, to);
                Match(old, start, middle, next, from, split, matches);
                Match(old, middle, end, next, split, to, matches);
            }
            for (int i = 0; i < suffix; i++)
                matches.Add((end + i, to + i));
        }

        private static int FindSplit(List<Line> old, int start, int middle, int end, List<Line> next, int from, int to)
        {
            int width = to - from;
            var front = new int[width + 1];
            var back = new int[width + 1];
            for (int i = start; i < middle; i++)
            {
                int diagonal = 0;
                for (int j = 1; j <= width; j++)
                {
                    int previous = front[j];
                    front[j] = old[i].Text == next[from + j - 1].Text ? diagonal + 1 : Math.Max(front[j - 1], previous);
                    diagonal = previous;
                }
            }
            for (int i = end - 1; i >= middle; i--)
            {
                int diagonal = 0;
                for (int j = width - 1; j >= 0; j--)
                {
                    int previous = back[j];
                    back[j] = old[i].Text == next[from + j].Text ? diagonal + 1 : Math.Max(back[j + 1], previous);
                    diagonal = previous;
                }
            }
            int best = -1;
            int split = 0;
            for (int j = 0; j <= width; j++)
                if (front[j] + back[j] > best) { best = front[j] + back[j]; split = j; }
            return from + split;
        }
    }
}
