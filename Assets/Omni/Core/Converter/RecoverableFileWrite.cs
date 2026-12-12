using System;
using System.IO;

namespace Omni.Converter
{
    /// <summary>既存ファイルを排他中に検証し、書換え前のバイトを退避して更新する。</summary>
    internal static class RecoverableFileWrite
    {
        internal static string GetIoPath(string absolutePath)
        {
            // Unity Mono can report that a long Windows path exists and still reject its direct read or write.
            if (Path.DirectorySeparatorChar != '\\' || absolutePath.Length < 260 ||
                absolutePath.StartsWith(@"\\?\", StringComparison.Ordinal)) return absolutePath;
            return absolutePath.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + absolutePath.Substring(2) : @"\\?\" + absolutePath;
        }

        internal static void Replace(string path, byte[] expected, byte[] replacement, string backupPath, Guid assetId,
            Action<FileStream, byte[]> writeForTest = null)
        {
            if (expected == null) throw new ArgumentNullException(nameof(expected));
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            string target = Path.GetFullPath(path), backup = Path.GetFullPath(backupPath);
            if (string.Equals(target, backup, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Backup aliases target.");
            string targetIoPath = GetIoPath(target), backupIoPath = GetIoPath(backup);
            bool backupCreated = false, backupReady = false, removeBackup = false;
            try
            {
                using (var file = new FileStream(targetIoPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    if (file.Length != expected.Length || !Matches(file, expected))
                        throw new InvalidOperationException("Material changed since it was read; preserve current data.");
                    using (var saved = new FileStream(backupIoPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        backupCreated = true;
                        byte[] journal = RecoveryJournal.Encode(target, assetId, expected, replacement);
                        saved.Write(journal, 0, journal.Length);
                        saved.Flush(true);
                        backupReady = true;
                    }
                    try
                    {
                        file.Position = 0;
                        if (writeForTest == null) file.Write(replacement, 0, replacement.Length);
                        else writeForTest(file, replacement);
                        file.SetLength(replacement.Length);
                        file.Flush(true);
                        if (file.Length != replacement.Length || !Matches(file, replacement))
                            throw new IOException("Material write verification failed.");
                        removeBackup = true;
                    }
                    catch (Exception error)
                    {
                        try
                        {
                            file.Position = 0;
                            file.Write(expected, 0, expected.Length);
                            file.SetLength(expected.Length);
                            file.Flush(true);
                            if (file.Length != expected.Length || !Matches(file, expected)) throw new IOException("Material rollback verification failed.");
                            removeBackup = true;
                        }
                        catch (Exception rollback) { throw new AggregateException("Material write and rollback failed; recovery backup is retained.", error, rollback); }
                        throw;
                    }
                }
            }
            finally
            {
                if (backupCreated && (!backupReady || removeBackup) && File.Exists(backupIoPath)) File.Delete(backupIoPath);
            }
        }

        private static bool Matches(FileStream file, byte[] expected)
        {
            file.Position = 0;
            var buffer = new byte[8192];
            int offset = 0, read;
            while ((read = file.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (offset + read > expected.Length) return false;
                for (int i = 0; i < read; i++) if (buffer[i] != expected[offset + i]) return false;
                offset += read;
            }
            return offset == expected.Length;
        }
    }
}
