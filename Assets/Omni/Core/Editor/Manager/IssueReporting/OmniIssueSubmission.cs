using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Omni.Editor.Manager.Issues
{
    /// <summary>確認画面で選んだ報告本文と添付だけを、Omni の受付へ引き渡します。</summary>
    internal sealed class OmniIssueSubmission
    {
        internal const string Endpoint = "https://reports.alonecraft.com/v1/reports";
        internal const string SupportAddress = "support@alonecraft.com";
        internal const int AttachmentLimit = 8 * 1024 * 1024;
        internal const int EnvironmentLimit = 128 * 1024;
        internal const int BodyLimit = 64 * 1024;
        private const string EnvironmentFile = "environment.json";
        private static readonly string[] comparisonFiles =
        {
            EnvironmentFile, "screenshots/Standard.png", "screenshots/Omni.png",
            "screenshots/Difference.png", "screenshots/CPU.png"
        };

        private readonly List<IMultipartFormSection> sections;
        internal string Receipt { get; }

        internal static IEnumerable<string> AvailableFiles(OmniIssueReport report) =>
            comparisonFiles.Where(name => (!report.IsSetupDiagnostic || name == EnvironmentFile) &&
                report.Contents.Contains(name));

        internal OmniIssueSubmission(OmniIssueReport report, IReadOnlyCollection<string> selected)
        {
            string kind = report.IsSetupDiagnostic ? "setup" : "comparison";
            byte[] body = Encoding.UTF8.GetBytes(report.IssueBody);
            using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            fingerprint.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(report.DirectoryPath) + "\0" + kind + "\0"));
            fingerprint.AppendData(Digest(body));
            sections = new List<IMultipartFormSection>();
            sections.Add(new MultipartFormDataSection("kind", kind));
            sections.Add(new MultipartFormDataSection("body", body, "text/plain; charset=utf-8"));
            foreach (string path in AvailableFiles(report).Where(selected.Contains))
            {
                byte[] bytes = report.GetFile(path);
                string type = path == EnvironmentFile ? "application/json" : "image/png";
                sections.Add(new MultipartFormFileSection("attachment", bytes, Path.GetFileName(path), type));
                fingerprint.AppendData(Encoding.UTF8.GetBytes(path + "\0"));
                fingerprint.AppendData(Digest(bytes));
            }
            // 同じ報告と添付からは、Editor 再起動後も同じ受付番号を作ります。
            Receipt = BitConverter.ToString(fingerprint.GetHashAndReset()).Replace("-", "").ToLowerInvariant();
            sections.Add(new MultipartFormDataSection("id", Receipt));
        }

        private static byte[] Digest(byte[] data)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(data);
        }

        internal UnityWebRequest CreateRequest()
        {
            UnityWebRequest request = UnityWebRequest.Post(Endpoint, sections);
            request.redirectLimit = 0;
            request.timeout = 35;
            return request;
        }

        internal static bool IsAccepted(long code, string json, string receipt)
        {
            if (code != 202 || string.IsNullOrEmpty(json)) return false;
            try
            {
                RelayReceipt result = JsonUtility.FromJson<RelayReceipt>(json);
                return result?.status == "accepted" && result.receipt == receipt;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        [Serializable]
        private sealed class RelayReceipt
        {
            public string status = "";
            public string receipt = "";
        }
    }
}
