using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>再生器から渡された tick ごとに左右の原画像を保存します。</summary>
    internal sealed class RenderComparisonRecording : IDisposable
    {
        [Serializable]
        internal sealed class Contract
        {
            public int firstTick, lastTick, width, height, warmupTicks, seed;
            public float fixedDeltaSeconds;
            public string replaySha256, inputSha256, unityRevision, urpSha256, route;

            internal Contract(int first, int last, int width, int height, int warmupTicks, int seed,
                float fixedDeltaSeconds, string replaySha256, string inputSha256, string unityRevision, string urpSha256)
            {
                firstTick = first;
                lastTick = last;
                this.width = width;
                this.height = height;
                this.warmupTicks = warmupTicks;
                this.seed = seed;
                this.fixedDeltaSeconds = fixedDeltaSeconds;
                this.replaySha256 = replaySha256;
                this.inputSha256 = inputSha256;
                this.unityRevision = unityRevision;
                this.urpSha256 = urpSha256;
                route = "same-editor-mesh";
            }

            internal Contract Copy() => (Contract)MemberwiseClone();
        }

        [Serializable]
        internal sealed class Frame
        {
            public int tick;
            public float physicalNear;
            public string logicalNear;
            public string simulationSha256, cameraSha256, png, pngSha256;
        }

        [Serializable]
        private sealed class Lane
        {
            public int schemaVersion = 1;
            public string lane, state = "recording", coreSha256, reason;
            public Contract contract;
            public List<Frame> frames = new();
        }

        private readonly Contract m_Contract;
        private readonly string m_Root;
        private readonly Lane m_Standard;
        private readonly Lane m_Radial;
        private bool m_Finished;

        internal RenderComparisonRecording(string runId, Contract contract, string coreSha256)
            : this(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "TestResults", "RenderComparison"),
                runId, contract, coreSha256)
        {
        }

        internal RenderComparisonRecording(string outputRoot, string runId, Contract contract, string coreSha256)
        {
            if (string.IsNullOrEmpty(runId) || !Regex.IsMatch(runId, @"\A[A-Za-z0-9_-]{1,80}\z") ||
                contract == null || contract.firstTick < 0 || contract.lastTick < contract.firstTick ||
                contract.lastTick == int.MaxValue || contract.warmupTicks < 0 ||
                contract.width <= 0 || contract.height <= 0 || !float.IsFinite(contract.fixedDeltaSeconds) ||
                contract.fixedDeltaSeconds <= 0f || string.IsNullOrWhiteSpace(contract.unityRevision) ||
                contract.route != "same-editor-mesh" || !IsHash(contract.replaySha256) ||
                !IsHash(contract.inputSha256) || !IsHash(contract.urpSha256) || !IsHash(coreSha256))
            {
                throw new ArgumentException("録画区間、環境、入力、候補 Core の識別情報を確認してください。");
            }
            m_Root = Path.Combine(outputRoot, runId);
            if (Directory.Exists(m_Root))
            {
                throw new IOException("同じ Run ID の録画が既に存在します。 " + m_Root);
            }
            Directory.CreateDirectory(m_Root);
            using (new FileStream(Path.Combine(m_Root, "recording.claim"), FileMode.CreateNew)) { }
            m_Contract = contract.Copy();
            m_Standard = NewLane("standard", null);
            m_Radial = NewLane("radial", coreSha256);
            WriteManifest(m_Standard);
            WriteManifest(m_Radial);
        }

        /// <summary>同じ状態のまま左右を同期描画し、取得後にその tick の原画像を確定します。</summary>
        internal void CaptureTick(int tick, Camera source, Omni.Logical.Scalar logicalNear, Func<string> readSimulationSha256)
        {
            try
            {
                EnsureNextTick(tick);
                if (source == null || readSimulationSha256 == null || Time.fixedDeltaTime != m_Contract.fixedDeltaSeconds)
                {
                    throw new InvalidOperationException("カメラ・シミュレーション状態または固定時間刻みを確認できません。");
                }
                string camera = CameraHash(source);
                string simulation = readSimulationSha256();
                void VerifyStable()
                {
                    if (source == null || CameraHash(source) != camera || readSimulationSha256() != simulation ||
                        Time.fixedDeltaTime != m_Contract.fixedDeltaSeconds)
                    {
                        throw new InvalidOperationException("撮影中にカメラまたはシミュレーション状態が変化しました。");
                    }
                }

                var pair = RenderComparisonCameraPair.Capture(
                    source, m_Contract.width, m_Contract.height, logicalNear, VerifyStable);
                SaveTick(tick, simulation, camera, source.nearClipPlane, logicalNear.ToString(), pair.Standard, pair.Radial);
            }
            catch (Exception exception)
            {
                Finish("aborted", exception.Message);
                throw;
            }
        }

        private void SaveTick(int tick, string simulation, string camera, float physicalNear, string logicalNear,
            byte[] standard, byte[] radial)
        {
            try
            {
                EnsureNextTick(tick);
                if (!IsHash(simulation) || !IsHash(camera) || !float.IsFinite(physicalNear) || physicalNear <= 0f ||
                    string.IsNullOrWhiteSpace(logicalNear) || standard == null || radial == null)
                {
                    throw new ArgumentException("tick の同期情報または左右の原画像がありません。");
                }
                SaveFrame(m_Standard, standard, tick, simulation, camera, physicalNear, logicalNear);
                SaveFrame(m_Radial, radial, tick, simulation, camera, physicalNear, logicalNear);
            }
            catch (Exception exception)
            {
                Finish("aborted", exception.Message);
                throw;
            }
        }

        internal void Complete()
        {
            int expected = m_Contract.lastTick - m_Contract.firstTick + 1;
            if (m_Finished || m_Standard.frames.Count != expected || m_Radial.frames.Count != expected)
            {
                Finish("aborted", "宣言した区間に未撮影の tick があります。");
                throw new InvalidOperationException("宣言した区間に未撮影の tick があります。");
            }
            Finish("complete", null);
        }

        public void Dispose() => Finish("aborted", "録画が中断されました。");

        private void EnsureNextTick(int tick)
        {
            if (m_Finished || tick > m_Contract.lastTick || tick != m_Contract.firstTick + m_Standard.frames.Count ||
                m_Standard.frames.Count != m_Radial.frames.Count)
            {
                throw new InvalidOperationException("撮影 tick が欠落または重複しています。");
            }
        }

        private Lane NewLane(string name, string coreSha256)
        {
            Directory.CreateDirectory(Path.Combine(m_Root, name));
            return new Lane { lane = name, coreSha256 = coreSha256, contract = m_Contract };
        }

        private void SaveFrame(Lane lane, byte[] png, int tick, string simulation, string camera, float physicalNear, string logicalNear)
        {
            string name = tick.ToString("D8", CultureInfo.InvariantCulture) + ".png";
            using (var stream = new FileStream(Path.Combine(m_Root, lane.lane, name), FileMode.CreateNew))
            {
                stream.Write(png, 0, png.Length);
            }
            lane.frames.Add(new Frame { tick = tick, simulationSha256 = simulation, cameraSha256 = camera,
                physicalNear = physicalNear, logicalNear = logicalNear, png = name, pngSha256 = Hash(png) });
        }

        private void Finish(string state, string reason)
        {
            if (m_Finished)
            {
                return;
            }
            m_Finished = true;
            m_Standard.state = m_Radial.state = state;
            m_Standard.reason = m_Radial.reason = reason;
            WriteManifest(m_Standard);
            WriteManifest(m_Radial);
        }

        private void WriteManifest(Lane lane)
        {
            string path = Path.Combine(m_Root, lane.lane, "recording.json");
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(lane, true));
            if (File.Exists(path))
            {
                File.Replace(temporary, path, null);
            }
            else
            {
                File.Move(temporary, path);
            }
        }

        private static string CameraHash(Camera camera)
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            Matrix4x4 view = camera.worldToCameraMatrix;
            Matrix4x4 projection = camera.projectionMatrix;
            for (int index = 0; index < 16; index++)
            {
                writer.Write(view[index]);
                writer.Write(projection[index]);
            }
            writer.Write(camera.nearClipPlane);
            writer.Write(camera.farClipPlane);
            writer.Write(camera.cullingMask);
            writer.Flush();
            return Hash(bytes.ToArray());
        }

        private static bool IsHash(string value) => value != null && Regex.IsMatch(value, @"\A[0-9a-f]{64}\z");

        private static string Hash(byte[] bytes)
        {
            using SHA256 sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}
