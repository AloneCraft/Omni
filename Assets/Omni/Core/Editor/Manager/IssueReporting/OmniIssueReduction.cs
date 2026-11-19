using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Omni.Editor.Manager.Issues
{
    /// <summary>報告機能が生成した平坦なシーンから、指定した Cube とその構成要素だけを除きます。</summary>
    internal static class OmniIssueReduction
    {
        private static readonly Regex Header = new(@"^--- !u!(\d+) &(\d+)\r?$", RegexOptions.Multiline);
        private static readonly Regex Component = new(@"^  - component: \{fileID: (\d+)\}\r?$", RegexOptions.Multiline);
        private static readonly Regex Root = new(@"^  - \{fileID: (\d+)\}\r?\n", RegexOptions.Multiline);

        internal static byte[] Remove(byte[] original, long[] removed)
        {
            if (removed == null || removed.Length == 0) return original;
            string yaml = Encoding.UTF8.GetString(original);
            var headers = Header.Matches(yaml).Cast<Match>().ToArray();
            if (headers.Length == 0) throw new FormatException("Unity テキストシーンが必要です。");
            var requested = new HashSet<long>(removed);
            var objects = new HashSet<long>();
            var blocks = new List<(string kind, long id, string text)>();
            for (int i = 0; i < headers.Length; i++)
            {
                var h = headers[i];
                string block = yaml.Substring(h.Index, (i + 1 < headers.Length ? headers[i + 1].Index : yaml.Length) - h.Index);
                long id = long.Parse(h.Groups[2].Value);
                string kind = h.Groups[1].Value;
                blocks.Add((kind, id, block));
                if (kind != "1" || !requested.Remove(id)) continue;
                if (!Regex.IsMatch(block, @"^  m_Name: Candidate\r?$", RegexOptions.Multiline))
                    throw new FormatException("選択候補以外のオブジェクトは除去できません。");
                objects.Add(id);
                foreach (Match component in Component.Matches(block)) objects.Add(long.Parse(component.Groups[1].Value));
            }
            if (requested.Count != 0) throw new FormatException("シーン内に除去対象がありません。");
            var output = new StringBuilder(yaml.Substring(0, headers[0].Index));
            foreach (var block in blocks)
            {
                if (objects.Contains(block.id)) continue;
                output.Append(block.kind == "1660057539" ? Root.Replace(block.text,
                    m => objects.Contains(long.Parse(m.Groups[1].Value)) ? "" : m.Value) : block.text);
            }
            return Encoding.UTF8.GetBytes(output.ToString());
        }
    }
}
