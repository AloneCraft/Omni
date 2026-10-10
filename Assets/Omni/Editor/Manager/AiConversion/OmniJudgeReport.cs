using System;
using System.Collections.Generic;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>判定の段（J1〜J6／G1〜G5）ごとの結果です。</summary>
    [Serializable]
    public sealed class OmniJudgeStage
    {
        public string id;
        public bool ok;
        public string detail;
    }

    /// <summary>変換器が各 Pass に何をしたか（OmniShaderPatcher の診断を構造にしたもの）です。</summary>
    [Serializable]
    public sealed class OmniJudgePass
    {
        public int subShader;
        public string pass;
        public string lightMode;
        public string outcome;
        public string detail;
    }

    /// <summary>生成に成功しても黙ってワープされない書き方の検出結果です（J3）。</summary>
    [Serializable]
    public sealed class OmniJudgeSilentHit
    {
        public string file;
        public int line;
        public string pattern;
        public string pass;

        /// <summary>この検出箇所の指紋（承認の記録に使う）。</summary>
        public string fingerprint;

        /// <summary>利用者が「この検出は誤り」と承認済みか。</summary>
        public bool approved;
    }

    /// <summary>生成物のコンパイルエラー（J6／G4）です。</summary>
    [Serializable]
    public sealed class OmniJudgeCompileMessage
    {
        public string pass;
        public string stage;
        public string message;
        public int line;
    }

    /// <summary>自作 Shader 1 本の機械判定の結果です。judge.json にそのまま保存します。</summary>
    [Serializable]
    public sealed class OmniJudgeReport
    {
        public const string SchemaId = "omni.judge/1";
        public const string KindShaderLab = "shaderlab";
        public const string KindGraph = "graph";

        public string schema = SchemaId;
        public string source;
        public string kind;
        public string sourceFingerprint;
        public string outputFingerprint;
        public bool passed;
        public string firstFailure;
        public List<OmniJudgeStage> stages = new List<OmniJudgeStage>();
        public List<OmniJudgePass> passes = new List<OmniJudgePass>();
        public List<OmniJudgeSilentHit> silent = new List<OmniJudgeSilentHit>();
        public List<OmniJudgeCompileMessage> compile = new List<OmniJudgeCompileMessage>();
    }
}
