using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Omni.VersionedConversion
{
    /// <summary>解決済みパッケージの全ファイルを、パスと内容の両方で識別します。</summary>
    public static class PackageContentDigest
    {
        /// <remarks>
        /// 呼出し元は検査中にパッケージが変更されないよう共有読み取りを確保してください。
        /// 再解析ポイント、ファイルの変更、走査中の追加・削除は失敗として扱います。
        /// </remarks>
        public static string Compute(string root)
        {
            if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("Package root is missing.", nameof(root));
            string full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            full = ToLongPath(full);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException(full);
            List<string> files = EnumerateFiles(full);
            using (var digest = SHA256.Create())
            {
                foreach (string relative in files)
                {
                    byte[] name = Encoding.UTF8.GetBytes(relative + "\0");
                    digest.TransformBlock(name, 0, name.Length, null, 0);
                    string path = Path.Combine(full, relative.Replace('/', Path.DirectorySeparatorChar));
                    var before = new FileInfo(path);
                    long length = before.Length;
                    DateTime timestamp = before.LastWriteTimeUtc;
                    byte[] fileHash;
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var sha = SHA256.Create()) fileHash = sha.ComputeHash(stream);
                    var after = new FileInfo(path);
                    if (!after.Exists || after.Length != length || after.LastWriteTimeUtc != timestamp)
                        throw new IOException("Package file changed during inspection: " + relative);
                    digest.TransformBlock(fileHash, 0, fileHash.Length, null, 0);
                }
                List<string> afterFiles = EnumerateFiles(full);
                if (files.Count != afterFiles.Count) throw new IOException("Package files changed during inspection.");
                for (int i = 0; i < files.Count; i++)
                    if (!string.Equals(files[i], afterFiles[i], StringComparison.Ordinal))
                        throw new IOException("Package files changed during inspection.");
                digest.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return BitConverter.ToString(digest.Hash ?? throw new CryptographicException("Package digest was not finalized."))
                    .Replace("-", "").ToLowerInvariant();
            }
        }

        internal static string ToLongPath(string absolute)
        {
            if (Path.DirectorySeparatorChar != '\\' || absolute.StartsWith(@"\\?\", StringComparison.Ordinal)) return absolute;
            return absolute.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + absolute.Substring(2) : @"\\?\" + absolute;
        }

        private static List<string> EnumerateFiles(string root)
        {
            var pending = new Stack<string>();
            var files = new List<string>();
            pending.Push(root);
            while (pending.Count != 0)
            {
                string directory = pending.Pop();
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Package path is a reparse point: " + directory);
                foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    FileAttributes attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Package contains a reparse point: " + entry);
                    if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                    else files.Add(entry.Substring(root.Length + 1).Replace('\\', '/'));
                }
            }
            files.Sort(ComparePaths);
            return files;
        }

        private static int ComparePaths(string left, string right)
        {
            string[] a = left.Split('/');
            string[] b = right.Split('/');
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                int compare = StringComparer.Ordinal.Compare(a[i].ToLowerInvariant(), b[i].ToLowerInvariant());
                if (compare != 0) return compare;
            }
            int length = a.Length.CompareTo(b.Length);
            return length != 0 ? length : StringComparer.Ordinal.Compare(left, right);
        }
    }
}
