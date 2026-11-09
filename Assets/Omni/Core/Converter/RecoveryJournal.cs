using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Omni.Converter
{
    /// <summary>復旧対象と退避データを結び付け、破損や不完全な記録を拒否する。</summary>
    internal static class RecoveryJournal
    {
        internal sealed class Record { internal string Target; internal Guid AssetId; internal byte[] Original; internal byte[] ReplacementHash; }
        private const int Magic = 0x314A4D4F;
        private const int Footer = 0x454E444F;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static byte[] Encode(string target, Guid assetId, byte[] original, byte[] replacement)
        {
            if (assetId == Guid.Empty || original == null || replacement == null) throw new InvalidOperationException("Recovery identity is unavailable.");
            string full = Path.GetFullPath(target);
            byte[] path = Utf8.GetBytes(full);
            if (path.Length == 0 || path.Length > 32768) throw new InvalidOperationException("Recovery path is invalid.");
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write(Magic); writer.Write(path.Length); writer.Write(path); writer.Write(assetId.ToByteArray());
            writer.Write(original.Length); writer.Write(Hash(original)); writer.Write(Hash(replacement)); writer.Write(original); writer.Write(Footer);
            writer.Flush();
            byte[] payload = stream.ToArray();
            stream.Write(Hash(payload), 0, 32);
            return stream.ToArray();
        }

        internal static Record Decode(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            try
            {
                if (bytes.Length < 32) throw new InvalidDataException("Recovery record is truncated.");
                var payload = new byte[bytes.Length - 32];
                var checksum = new byte[32];
                Array.Copy(bytes, payload, payload.Length);
                Array.Copy(bytes, payload.Length, checksum, 0, checksum.Length);
                if (!System.Linq.Enumerable.SequenceEqual(checksum, Hash(payload))) throw new InvalidDataException("Recovery record checksum is invalid.");
                using var stream = new MemoryStream(payload, false);
                using var reader = new BinaryReader(stream, Utf8, true);
                if (reader.ReadInt32() != Magic) throw new InvalidDataException("Recovery header is invalid.");
                int pathLength = reader.ReadInt32();
                if (pathLength <= 0 || pathLength > 32768 || pathLength > stream.Length - stream.Position) throw new InvalidDataException("Recovery path is invalid.");
                string target = Utf8.GetString(reader.ReadBytes(pathLength));
                if (!Path.IsPathRooted(target) || target.IndexOf('\0') >= 0 || Path.GetFullPath(target) != target) throw new InvalidDataException("Recovery target is invalid.");
                byte[] id = reader.ReadBytes(16); if (id.Length != 16) throw new InvalidDataException("Recovery identity is truncated.");
                var assetId = new Guid(id); if (assetId == Guid.Empty) throw new InvalidDataException("Recovery identity is empty.");
                int length = reader.ReadInt32();
                if (length < 0 || (long)length + 68 != stream.Length - stream.Position) throw new InvalidDataException("Recovery length is invalid.");
                byte[] expectedHash = reader.ReadBytes(32), replacementHash = reader.ReadBytes(32), original = reader.ReadBytes(length);
                if (reader.ReadInt32() != Footer || !System.Linq.Enumerable.SequenceEqual(expectedHash, Hash(original)))
                    throw new InvalidDataException("Recovery data is corrupt.");
                return new Record { Target = target, AssetId = assetId, Original = original, ReplacementHash = replacementHash };
            }
            catch (EndOfStreamException error) { throw new InvalidDataException("Recovery record is truncated.", error); }
            catch (DecoderFallbackException error) { throw new InvalidDataException("Recovery path encoding is invalid.", error); }
        }

        internal enum RecoveryState { IdentityMismatch, OriginalIntact, ReplacementComplete, NeedsReview }

        /// <summary>現在の対象を確認するだけで、復旧データや対象には書き込まない。</summary>
        internal static RecoveryState Classify(Record record, string currentTarget, Guid currentAssetId, byte[] current)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (currentAssetId == Guid.Empty || currentAssetId != record.AssetId ||
                !string.Equals(Path.GetFullPath(currentTarget), record.Target, StringComparison.OrdinalIgnoreCase))
                return RecoveryState.IdentityMismatch;
            if (System.Linq.Enumerable.SequenceEqual(current, record.Original)) return RecoveryState.OriginalIntact;
            if (System.Linq.Enumerable.SequenceEqual(Hash(current), record.ReplacementHash)) return RecoveryState.ReplacementComplete;
            return RecoveryState.NeedsReview;
        }

        private static byte[] Hash(byte[] bytes) { using var sha = SHA256.Create(); return sha.ComputeHash(bytes); }
    }
}
