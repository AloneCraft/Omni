using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Omni.Converter
{
    /// <summary>UTF-8 テキストの統一された改行形式だけを識別し、内容を変えずに復元する。</summary>
    internal static class MaterialTextLineEndings
    {
        internal enum Style { Unknown, NoNewline, Lf, CrLf }

        internal static Style Detect(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            try { _ = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { return Style.Unknown; }
            bool lf = false, crlf = false;
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == 0) return Style.Unknown;
                if (bytes[i] == 13)
                {
                    if (i + 1 >= bytes.Length || bytes[i + 1] != 10) return Style.Unknown;
                    crlf = true;
                    i++;
                }
                else if (bytes[i] == 10) lf = true;
                if (lf && crlf) return Style.Unknown;
            }
            return crlf ? Style.CrLf : lf ? Style.Lf : Style.NoNewline;
        }

        /// <summary>内容が同じなら原本へ戻し、編集時は単一の改行形式だけを維持する。</summary>
        internal static bool TryRestoreOriginal(byte[] original, byte[] current, out byte[] restored)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            if (current == null) throw new ArgumentNullException(nameof(current));
            restored = null;
            if (!TryNormalize(original, out var originalLf) || !TryNormalize(current, out var currentLf)) return false;
            if (System.Linq.Enumerable.SequenceEqual(originalLf, currentLf) ||
                MatchesLegacyMaterialUpgrade(originalLf, currentLf))
            {
                restored = (byte[])original.Clone();
                return true;
            }
            return TryRestore(Detect(original), current, out restored);
        }

        // Unity 6000.6.8f1 が旧 Material の保存時に加える、既定値だけの形式変更。
        // 期待する新版を原本から組み立て、他の YAML 文書を含むファイル全体が一致する場合だけ認める。
        private static bool MatchesLegacyMaterialUpgrade(byte[] originalLf, byte[] currentLf)
        {
            string original = Encoding.UTF8.GetString(originalLf);
            if (!original.StartsWith("%YAML 1.1\n", StringComparison.Ordinal)) return false;
            string[] lines = original.Split('\n');
            const string document = "--- !u!21 &";
            int start = Array.FindIndex(lines, line => line.StartsWith(document, StringComparison.Ordinal));
            if (start < 0 || start + 3 >= lines.Length || lines[start + 1] != "Material:" ||
                lines[start + 2] != "  serializedVersion: 6" ||
                Array.FindIndex(lines, start + 1, line => line.StartsWith(document, StringComparison.Ordinal)) >= 0)
                return false;

            int end = Array.FindIndex(lines, start + 3, line => line.StartsWith("--- ", StringComparison.Ordinal));
            if (end < 0)
            {
                end = lines.Length;
                while (end > start + 3 && lines[end - 1].Length == 0) end--;
            }

            const string keywordPrefix = "  m_ShaderKeywords: ";
            int keywords = Array.FindIndex(lines, start + 3, end - start - 3,
                line => line.StartsWith(keywordPrefix, StringComparison.Ordinal));
            int properties = Array.IndexOf(lines, "  m_SavedProperties:", start + 3, end - start - 3);
            int floats = Array.IndexOf(lines, "    m_Floats:", start + 3, end - start - 3);
            if (keywords < 0 || properties <= keywords || floats <= properties) return false;
            string[] keywordValues = lines[keywords].Substring(keywordPrefix.Length).Split(' ');
            if (Array.Exists(keywordValues, string.IsNullOrEmpty)) return false;

            var expected = new List<string>(lines);
            expected.InsertRange(end, new[] { "  m_BuildTextureStacks: []", "  m_AllowLocking: 1" });
            expected.Insert(floats, "    m_Ints: []");
            expected.Insert(properties, "  m_LockedProperties: ");
            expected.RemoveAt(keywords);
            expected.InsertRange(keywords, new[] {
                "  m_Parent: {fileID: 0}", "  m_ModifiedSerializedProperties: 0", "  m_ValidKeywords:",
            });
            expected.InsertRange(keywords + 3, Array.ConvertAll(keywordValues, value => "  - " + value));
            expected.Insert(keywords + 3 + keywordValues.Length, "  m_InvalidKeywords: []");
            expected[start + 2] = "  serializedVersion: 8";
            return string.Equals(string.Join("\n", expected), Encoding.UTF8.GetString(currentLf),
                StringComparison.Ordinal);
        }

        private static bool TryNormalize(byte[] value, out byte[] normalized)
        {
            normalized = null;
            try { _ = new UTF8Encoding(false, true).GetString(value); }
            catch (DecoderFallbackException) { return false; }
            using (var output = new MemoryStream())
            {
                for (int i = 0; i < value.Length; i++)
                {
                    byte b = value[i];
                    if (b == 0) return false;
                    if (b == 13)
                    {
                        if (i + 1 >= value.Length || value[i + 1] != 10) return false;
                        continue;
                    }
                    output.WriteByte(b);
                }
                normalized = output.ToArray();
            }
            return true;
        }

        /// <summary>両方の形式が検証可能なときだけ変換する。現在の値や編集内容は変更しない。</summary>
        internal static bool TryRestore(Style original, byte[] current, out byte[] restored)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            restored = null;
            var currentStyle = Detect(current);
            if (original == Style.Unknown || !Enum.IsDefined(typeof(Style), original) || currentStyle == Style.Unknown)
                return false;
            if (original == Style.NoNewline || currentStyle == Style.NoNewline || original == currentStyle)
            {
                restored = (byte[])current.Clone();
                return true;
            }
            using (var output = new MemoryStream())
            {
                for (int i = 0; i < current.Length; i++)
                {
                    byte b = current[i];
                    if (b == 13 && currentStyle == Style.CrLf) continue;
                    if (b == 10 && original == Style.CrLf) output.WriteByte(13);
                    output.WriteByte(b);
                }
                restored = output.ToArray();
            }
            return true;
        }
    }
}
