using System;
using System.IO;

namespace Omni.NativeDraw.Generation
{
    /// <summary>Grass の復元情報を、既存ファイルを途中で切り詰めずに保存する。</summary>
    public static class GrassManifestPersistence
    {
        /// <summary>新規作成または既存 manifest の置換を同一ディレクトリーで行う。</summary>
        public static void Save(string path, byte[] bytes, bool createNew, Action beforeCommit = null)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            string target = Path.GetFullPath(path);
            string staging = target + ".omni-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }
                beforeCommit?.Invoke();
                if (createNew) File.Move(staging, target);
                else File.Replace(staging, target, null);
            }
            finally
            {
                if (File.Exists(staging)) File.Delete(staging);
            }
        }
    }
}
