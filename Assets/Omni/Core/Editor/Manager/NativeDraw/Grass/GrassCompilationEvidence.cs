using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>import 後の新しい Tundra 成功が最後の C# エラーより後にあることを確認する。</summary>
    internal static class GrassCompilationEvidence
    {
        [Serializable]
        internal sealed class Checkpoint
        {
            public string LogPath;
            public long Offset;
            public string PrefixSha256;
            public bool AtLineBoundary;
        }

        internal static Checkpoint Capture(string logPath)
        {
            string fullPath = Path.GetFullPath(logPath);
            using (var file = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long length = file.Length;
                string hash = HashPrefix(file, length, out byte lastByte);
                return new Checkpoint { LogPath = fullPath, Offset = length, PrefixSha256 = hash,
                    AtLineBoundary = length == 0 || lastByte == (byte)'\n' };
            }
        }

        internal static void RequireSuccess(Checkpoint checkpoint, string logPath)
        {
            if (checkpoint == null || checkpoint.Offset < 0 || string.IsNullOrEmpty(checkpoint.PrefixSha256) ||
                !string.Equals(checkpoint.LogPath, Path.GetFullPath(logPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Grass compilation checkpoint is missing or belongs to another log.");
            using (var file = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length < checkpoint.Offset || HashPrefix(file, checkpoint.Offset, out _) != checkpoint.PrefixSha256)
                    throw new InvalidOperationException("Unity log was replaced or truncated after the Grass checkpoint.");
                using (var reader = new StreamReader(file, Encoding.UTF8, false, 4096, true))
                {
                    if (!checkpoint.AtLineBoundary) reader.ReadLine();
                    bool foundSuccess = false, errorAfterSuccess = false;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        int success = line.LastIndexOf("Tundra build success", StringComparison.Ordinal);
                        int error = line.LastIndexOf("error CS", StringComparison.Ordinal);
                        if (success >= 0) { foundSuccess = true; errorAfterSuccess = error > success; }
                        else if (error >= 0) errorAfterSuccess = true;
                    }
                    if (!foundSuccess || errorAfterSuccess)
                        throw new InvalidOperationException("No current Tundra success after the latest C# error.");
                }
            }
        }

        private static string HashPrefix(Stream stream, long length, out byte lastByte)
        {
            stream.Position = 0;
            var buffer = new byte[16384];
            long remaining = length;
            lastByte = 0;
            using (var sha = SHA256.Create())
            {
                while (remaining > 0)
                {
                    int count = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                    if (count == 0) throw new EndOfStreamException("Unity log changed while capturing compilation evidence.");
                    sha.TransformBlock(buffer, 0, count, buffer, 0);
                    lastByte = buffer[count - 1];
                    remaining -= count;
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
