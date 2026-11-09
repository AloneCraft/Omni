using System;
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

        /// <summary>内容が同じなら混在改行も原本どおりに戻し、編集時は単一形式だけ維持する。</summary>
        internal static bool TryRestoreOriginal(byte[] original, byte[] current, out byte[] restored)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            if (current == null) throw new ArgumentNullException(nameof(current));
            restored = null;
            if (!TryNormalize(original, out var originalLf) || !TryNormalize(current, out var currentLf)) return false;
            if (System.Linq.Enumerable.SequenceEqual(originalLf, currentLf))
            {
                restored = (byte[])original.Clone();
                return true;
            }
            return TryRestore(Detect(original), current, out restored);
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
