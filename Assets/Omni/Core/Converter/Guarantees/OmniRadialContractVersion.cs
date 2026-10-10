using System;
using System.Collections.Generic;
using System.IO;
using Omni.Localization;

namespace Omni.Converter.Guarantees
{
    /// <summary>
    /// 生成物が include する本体の HLSL（Radial の約束）の版です。
    /// 本体のファイルは元と出力の指紋に入れず、ここだけに入れます。約束を変えたら、表の行は
    /// 「約束が変わった」として検査のみ合格に下がります。中身を変えずに意味だけ変えるときは <see cref="Epoch"/> を上げます。
    /// </summary>
    public static class OmniRadialContractVersion
    {
        public const int Epoch = 1;
        public const string RelativeDirectory = "Runtime/Sharders";

        public static bool TryCompute(out OmniFingerprint fp, out string error)
        {
            return TryCompute(OmniProductPaths.CombineAbsolute(RelativeDirectory), out fp, out error);
        }

        internal static bool TryCompute(string absoluteDirectory, out OmniFingerprint fp, out string error)
        {
            fp = null;
            error = null;
            if (string.IsNullOrEmpty(absoluteDirectory) || !Directory.Exists(absoluteDirectory))
            {
                error = OmniL10n.Tr("Fingerprint folder is missing: {0}", absoluteDirectory);
                return false;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(absoluteDirectory, "*.hlsl", SearchOption.AllDirectories);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = OmniL10n.Tr("Cannot read {0}: {1}", absoluteDirectory, exception.Message);
                return false;
            }

            string prefix = absoluteDirectory.Replace('\\', '/').TrimEnd('/') + "/";
            var entries = new List<OmniFingerprintEntry>();
            foreach (string file in files)
            {
                if (!string.Equals(Path.GetExtension(file), ".hlsl", StringComparison.OrdinalIgnoreCase)) continue;
                string full = file.Replace('\\', '/');
                if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    error = OmniL10n.Tr("File is outside its fingerprint root: {0}", file);
                    return false;
                }

                if (!OmniFingerprintText.TryHashFile(file, true, out string hash, out error)) return false;
                entries.Add(new OmniFingerprintEntry(OmniFingerprintEntryKind.File,
                    OmniLogicalKey.OmniPrefix + RelativeDirectory + "/" + full.Substring(prefix.Length), hash));
            }

            if (entries.Count == 0)
            {
                error = OmniL10n.Tr("Radial contract directory has no HLSL: {0}", absoluteDirectory);
                return false;
            }

            entries.Add(new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute,
                "epoch=" + Epoch.ToString(System.Globalization.CultureInfo.InvariantCulture), null));
            return OmniFingerprint.TryCompose("contract", "omni-sharders", entries, out fp, out error);
        }
    }
}
