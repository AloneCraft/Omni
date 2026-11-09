using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Omni.NativeDraw.Generation
{
    // Same representation as the acceptance runner: UTF-8 relative path, NUL, raw file SHA-256.
    public static class GrassPackageDigest
    {
        public static string Compute(string root) => Compute(root, null);

        // 試験では列挙後にファイルを追加し、内容一覧の競合を再現する。
        internal static string Compute(string root, Action afterEnumeration)
        {
            string full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            // Unity's Windows Mono may otherwise fail on package paths beyond MAX_PATH.
            if (Path.DirectorySeparatorChar == '\\' && !full.StartsWith(@"\\?\", StringComparison.Ordinal))
                full = full.StartsWith(@"\\", StringComparison.Ordinal)
                    ? @"\\?\UNC\" + full.Substring(2)
                    : @"\\?\" + full;
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException(full);
            var files = EnumerateFiles(full);
            afterEnumeration?.Invoke();
            using (var digest = SHA256.Create())
            {
                files.Sort(ComparePaths);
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
                if (!new HashSet<string>(files, StringComparer.Ordinal).SetEquals(EnumerateFiles(full)))
                    throw new IOException("Package file inventory changed during inspection.");
                digest.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return BitConverter.ToString(digest.Hash).Replace("-", "").ToLowerInvariant();
            }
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
                    throw new InvalidOperationException("Package path crosses a reparse point: " + directory);
                foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Package contains a reparse point: " + entry);
                    if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                    else files.Add(entry.Substring(root.Length + 1).Replace('\\', '/'));
                }
            }
            return files;
        }

        // pathlib's WindowsPath ordering compares case-insensitive path components, not the entire
        // slash-delimited string: "Editor/File" sorts before the sibling "Editor.meta".
        private static int ComparePaths(string left, string right)
        {
            string[] a = left.Split('/');
            string[] b = right.Split('/');
            for (int index = 0; index < Math.Min(a.Length, b.Length); index++)
            {
                int compare = StringComparer.Ordinal.Compare(a[index].ToLowerInvariant(), b[index].ToLowerInvariant());
                if (compare != 0) return compare;
            }
            int length = a.Length.CompareTo(b.Length);
            return length != 0 ? length : StringComparer.Ordinal.Compare(left, right);
        }
    }
}
