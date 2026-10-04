using System;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>巨大三角形の深度計算を改善順に比較する検証専用段階です。</summary>
    public enum DepthVerificationStage
    {
        VertexWarpRasterDepth = 0,
        FragmentDepthRatioBefore53d04f8d = 1,
        HomogeneousRecovery53d04f8d = 2,
        PositiveRadialScaleCurrent = 3,
    }

    /// <summary>
    /// D04で比べる写像の条件です。写像は Smooth Log（S = 1）だけなので、Radial の有無の2つです
    /// （旧: 線形半径 R と S の組み合わせ。2026-10-04 に曲線の選択を製品から消しました）。
    /// </summary>
    public enum DepthVerificationCurveCondition
    {
        LinearIdentity = 0,
        RadialSmoothLog = 1,
    }

    /// <summary>Scene Viewで再現可能な観察位置です。</summary>
    public enum DepthVerificationViewPreset
    {
        Reference = 0,
        Front = 1,
        Side = 2,
        Oblique = 3,
    }

    /// <summary>自動検証で保存するシーン単位の計測値です。</summary>
    [Serializable]
    public sealed class DepthVerificationSceneResult
    {
        public string sceneId;
        public string scenePath;
        public string stage;
        public string curveCondition;
        public int subdivisions;
        public int triangleCount;
        public int targetPixels;
        public int redPixels;
        public int greenPixels;
        public int bluePixels;
        public int cyanPixels;
        public string referenceImage;
        public string observerImage;
        public string note;
    }

    /// <summary>同じRun IDに画像と数値を束ねる検証レポートです。</summary>
    [Serializable]
    public sealed class DepthVerificationReport
    {
        public string runId;
        public string generatedUtc;
        public string unityVersion;
        public string graphicsDevice;
        public string gitRevision;
        public DepthVerificationSceneResult[] scenes;
    }
}
