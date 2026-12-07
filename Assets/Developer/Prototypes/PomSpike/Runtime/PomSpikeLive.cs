using System.Collections.Generic;
using System.Text;
using Omni;
using Omni.BatchRendering;
using UnityEngine;

namespace PomSpike
{
    /// <summary>
    /// Play 中の確認用UI(IMGUI)。POMの層数・方式・目の高さ・Radialの有無を切り替え、FPS・フレーム時間・GPU時間を表示します。
    /// 「層数スイープ」は層数を順に変えて、各 2 秒の平均フレーム時間を表にします。
    /// </summary>
    [ExecuteAlways]
    public sealed class PomSpikeLive : MonoBehaviour
    {
        static readonly int[] SweepSteps = { 8, 16, 32, 64, 128, 256, 512 };
        static readonly string[] ModeNames = { "平面のまま", "POM 色のみ", "POM 色+深度", "実メッシュ(参照)" };
        static readonly string[] RadialNames = { "Radial 無効", "Radial M=1", "Radial M=1000" };

        public Camera cam;
        public MeshRenderer quad;
        public MeshRenderer patch;

        int m_Mode = 2;
        int m_Radial = 2;
        float m_Steps = 64f;
        float m_Height = 1.7f;
        float m_Speed = 0.3f;
        float m_LookAhead = 8f;
        bool m_Walk = true;
        float m_Z;
        float m_X;
        float m_WalkT;

        float m_AvgMs = 16f;
        float m_GpuMs;
        readonly FrameTiming[] m_Timings = new FrameTiming[1];

        bool m_Sweeping;
        int m_SweepIndex;
        float m_SweepTime;
        float m_SweepSum;
        int m_SweepFrames;
        float m_SweepGpuSum;
        int m_SweepGpuFrames;
        readonly List<string> m_SweepRows = new List<string>();
        Material m_Pom;
        Material m_Mesh;
        GUIStyle m_Box;

        void OnEnable()
        {
            if (!Application.isPlaying) return;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            // Scene BRG は材質の複製を描き、Material.SetFloat に追従しない。Legacyへ固定する。
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            if (quad != null) m_Pom = quad.material;
            if (patch != null) m_Mesh = patch.material;
            if (quad != null) quad.sharedMaterial = m_Pom;
            if (patch != null) patch.sharedMaterial = m_Mesh;
            Apply();
        }

        void Apply()
        {
            if (cam == null || m_Pom == null) return;
            var rc = RadialCamera.GetOrAdd(cam);
            rc.enabled = m_Radial > 0;
            if (m_Radial > 0) rc.SetViewScale(m_Radial == 1 ? 1f : 1000f);

            bool mesh = m_Mode == 3;
            if (quad != null) quad.enabled = !mesh;
            if (patch != null) patch.enabled = mesh;
            m_Pom.SetFloat("_PomMode", Mathf.Min(m_Mode, 2));
            m_Pom.SetFloat("_PomClipSide", 0); m_Pom.SetFloat("_PomXMax", 2.1f);
            m_Pom.SetFloat("_PomSteps", Mathf.Round(m_Steps)); m_Pom.SetFloat("_PomDebug", 0);
            if (m_Mesh != null)
            {
                m_Mesh.SetFloat("_PomMode", 0); m_Mesh.SetFloat("_PomClipSide", 0);
                m_Mesh.SetFloat("_PomXMax", 2.1f); m_Mesh.SetFloat("_PomDebug", 0);
            }
        }

        void Update()
        {
            if (!Application.isPlaying || cam == null) return;
            float dt = Time.unscaledDeltaTime;
            m_AvgMs = Mathf.Lerp(m_AvgMs, dt * 1000f, 0.05f);
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, m_Timings) > 0 && m_Timings[0].gpuFrameTime > 0)
                m_GpuMs = Mathf.Lerp(m_GpuMs, (float)m_Timings[0].gpuFrameTime, 0.05f);

            if (m_Walk)
            {
                m_WalkT += dt;
                m_Z += m_Speed * dt;
                if (m_Z > 12f) m_Z = 0f;
                m_X = 0.6f * Mathf.Sin(m_WalkT * 0.3f);
            }
            var eye = new Vector3(m_X, m_Height, m_Z);
            var target = new Vector3(0.3f * Mathf.Sin(m_WalkT * 0.13f), 0f, m_Z + m_LookAhead);
            cam.transform.position = eye;
            cam.transform.rotation = Quaternion.LookRotation(target - eye, Vector3.up);

            if (m_Sweeping) StepSweep(dt);
        }

        void StartSweep()
        {
            m_Sweeping = true; m_SweepIndex = 0; m_SweepTime = 0; m_SweepSum = 0; m_SweepFrames = 0;
            m_SweepGpuSum = 0; m_SweepGpuFrames = 0;
            m_SweepRows.Clear();
            m_Steps = SweepSteps[0];
            Apply();
        }

        void StepSweep(float dt)
        {
            m_SweepTime += dt;
            if (m_SweepTime < 0.5f) return; // 切替直後の0.5秒は捨てる
            m_SweepSum += dt * 1000f; m_SweepFrames++;
            if (m_Timings[0].gpuFrameTime > 0) { m_SweepGpuSum += (float)m_Timings[0].gpuFrameTime; m_SweepGpuFrames++; }
            if (m_SweepTime < 2.5f) return;
            float ms = m_SweepSum / Mathf.Max(1, m_SweepFrames);
            string gpu = m_SweepGpuFrames > 0 ? (m_SweepGpuSum / m_SweepGpuFrames).ToString("F2") : "-";
            m_SweepRows.Add($"{SweepSteps[m_SweepIndex],4} 層  {ms,6:F2} ms  {1000f / ms,6:F0} fps  GPU {gpu} ms");
            m_SweepIndex++;
            m_SweepTime = 0; m_SweepSum = 0; m_SweepFrames = 0; m_SweepGpuSum = 0; m_SweepGpuFrames = 0;
            if (m_SweepIndex >= SweepSteps.Length) { m_Sweeping = false; return; }
            m_Steps = SweepSteps[m_SweepIndex];
            Apply();
        }

        void OnGUI()
        {
            if (!Application.isPlaying) return;
            if (m_Box == null) m_Box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14 };
            float s = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1));
            GUILayout.BeginArea(new Rect(10, 10, 360, 700), m_Box);
            GUILayout.Label($"<b>FPS {1000f / Mathf.Max(0.01f, m_AvgMs):F0}   フレーム {m_AvgMs:F2} ms   GPU {(m_GpuMs > 0 ? m_GpuMs.ToString("F2") : "-")} ms</b>   {Screen.width}x{Screen.height}");
            GUILayout.Label("方式");
            int mode = GUILayout.SelectionGrid(m_Mode, ModeNames, 2);
            GUILayout.Label("Radial");
            int radial = GUILayout.SelectionGrid(m_Radial, RadialNames, 3);
            GUILayout.Label($"POM 層数(最大): {Mathf.Round(m_Steps)}");
            float steps = GUILayout.HorizontalSlider(m_Steps, 4f, 512f);
            GUILayout.Label($"目の高さ: {m_Height:F2} m   見る先: {m_LookAhead:F1} m");
            m_Height = GUILayout.HorizontalSlider(m_Height, 0.1f, 3f);
            m_LookAhead = GUILayout.HorizontalSlider(m_LookAhead, 2f, 30f);
            m_Walk = GUILayout.Toggle(m_Walk, "自動で前進");
            GUILayout.Label($"前進の速さ: {m_Speed:F2} m/s");
            m_Speed = GUILayout.HorizontalSlider(m_Speed, 0f, 3f);
            if (GUILayout.Button(m_Sweeping ? "スイープ中…" : "層数スイープ(各2秒)") && !m_Sweeping) StartSweep();
            if (m_SweepRows.Count > 0)
            {
                var sb = new StringBuilder();
                foreach (var r in m_SweepRows) sb.AppendLine(r);
                GUILayout.Label(sb.ToString());
            }
            GUILayout.EndArea();
            bool changed = mode != m_Mode || radial != m_Radial;
            if (!m_Sweeping && !Mathf.Approximately(steps, m_Steps)) { m_Steps = steps; changed = true; }
            m_Mode = mode; m_Radial = radial;
            if (changed) Apply();
        }
    }
}
