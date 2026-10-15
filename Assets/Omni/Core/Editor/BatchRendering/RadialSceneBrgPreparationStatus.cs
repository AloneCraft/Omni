using System;
using System.Collections.Generic;
using Omni.BatchRendering;

namespace Omni.Editor.BatchRendering
{
    /// <summary>Scene BRG sidecar準備が止まった段階です。</summary>
    public enum RadialSceneBrgPreparationStage
    {
        /// <summary>失敗していません。</summary>
        None,

        /// <summary>ロード済みSceneまたはBuild対象SceneのMaterial収集です。</summary>
        CollectMaterials,

        /// <summary>生成先フォルダーとEditor用Manifestの読込み・作成です。</summary>
        LoadManifest,

        /// <summary>Renderer上のMaterialを永続Authoring Materialへ戻す段階です。</summary>
        ResolveAuthoringMaterial,

        /// <summary>
        /// BRGより先に必要なRadial基礎Shaderの検証・生成です（Radial Materialの写しは作りません）。
        /// 段階の名前は、Omni Managerの表示とテストが参照するので変えていません。
        /// </summary>
        PrepareRadialMaterial,

        /// <summary>sidecarの元になるRadial Shaderの解決です。</summary>
        ResolveBrgShader,

        /// <summary>Radial ShaderからBRG専用Shader本文を作る変換です。</summary>
        ConvertBrgShader,

        /// <summary>生成したBRG ShaderのImportです。</summary>
        ImportBrgShader,

        /// <summary>sidecar Materialの作成・更新です。</summary>
        WriteSidecar,

        /// <summary>保存後の依存Hash確定とManifest更新です。</summary>
        FinalizeManifest,

        /// <summary>URP Render Objects overrideとScene BRGの互換性検査です。</summary>
        RenderObjectsCompatibility
    }

    /// <summary>準備を開始した契機です。</summary>
    public enum RadialSceneBrgPreparationTrigger
    {
        /// <summary>Scene・Asset・Undo等の通知から集約した自動準備です。</summary>
        Automatic,

        /// <summary>Omni Managerからの明示的な再確認・再生成です。</summary>
        Manual,

        /// <summary>Build Settingsの有効Sceneを含む全体生成です。</summary>
        BuildScenes,

        /// <summary>外部検証コマンドからの同期準備です。</summary>
        Automation,

        /// <summary>Play開始直前の準備です。</summary>
        PlayMode
    }

    /// <summary>準備の対象範囲です。</summary>
    public enum RadialSceneBrgPreparationScope
    {
        /// <summary>現在ロード済みの通常Sceneだけです。</summary>
        LoadedScenes,

        /// <summary>Build Settingsの有効Sceneとロード済みSceneです。</summary>
        BuildSettingsAndLoadedScenes
    }

    /// <summary>ロード済みSceneのBRG描画準備を利用者へ示す分類です。</summary>
    public enum RadialSceneBrgReadiness
    {
        /// <summary>Legacy backendなので、描画にsidecarを必要としません。</summary>
        NotRequiredLegacy,

        /// <summary>このEditorセッションではまだ準備結果がありません。</summary>
        NotChecked,

        /// <summary>準備を予約済み、または実行中です。</summary>
        Preparing,

        /// <summary>直近の準備が成功しました。</summary>
        Ready,

        /// <summary>
        /// 直近の準備が失敗しています。Scene BRGは準備が成功するまで再構築・Rendererの引き継ぎ・
        /// 常駐データ更新を止めます（Fail Closed）。以前に準備済みの常駐描画は残り得ます。
        /// </summary>
        Failed
    }

    /// <summary>sidecar準備の失敗内容です。原因のMaterial、Shader、段階、影響先を保持します。</summary>
    public sealed class RadialSceneBrgPreparationFailure
    {
        /// <summary>失敗内容を作成します。</summary>
        /// <param name="stage">失敗した段階。</param>
        /// <param name="sourceMaterialPath">元Materialのasset path。特定できない場合は空文字列。</param>
        /// <param name="sourceShaderName">元MaterialのShader名。特定できない場合は空文字列。</param>
        /// <param name="brgBaseShaderPath">BRG変換の入力にしたRadial Shaderのpath。未解決なら空文字列。</param>
        /// <param name="reason">生成器が返した理由。</param>
        /// <param name="affectedRenderers">影響するRendererの表示名（上限あり）。</param>
        /// <param name="affectedRendererTotal">上限前の影響Renderer総数。</param>
        public RadialSceneBrgPreparationFailure(
            RadialSceneBrgPreparationStage stage,
            string sourceMaterialPath,
            string sourceShaderName,
            string brgBaseShaderPath,
            string reason,
            IReadOnlyList<string> affectedRenderers,
            int affectedRendererTotal)
        {
            Stage = stage;
            SourceMaterialPath = sourceMaterialPath ?? string.Empty;
            SourceShaderName = sourceShaderName ?? string.Empty;
            BrgBaseShaderPath = brgBaseShaderPath ?? string.Empty;
            Reason = reason ?? string.Empty;
            AffectedRenderers = affectedRenderers ?? Array.Empty<string>();
            AffectedRendererTotal = Math.Max(affectedRendererTotal, AffectedRenderers.Count);
        }

        /// <summary>失敗した段階です。</summary>
        public RadialSceneBrgPreparationStage Stage { get; }

        /// <summary>元Materialのasset pathです。</summary>
        public string SourceMaterialPath { get; }

        /// <summary>元MaterialのShader名です。</summary>
        public string SourceShaderName { get; }

        /// <summary>BRG変換の入力にしたRadial Shaderのpathです。</summary>
        public string BrgBaseShaderPath { get; }

        /// <summary>生成器が返した理由です。</summary>
        public string Reason { get; }

        /// <summary>影響するロード済みSceneのRenderer（上限あり）です。</summary>
        public IReadOnlyList<string> AffectedRenderers { get; }

        /// <summary>上限前の影響Renderer総数です。</summary>
        public int AffectedRendererTotal { get; }

        /// <summary>Consoleと自動化応答へ出す1行表現です。</summary>
        public override string ToString()
        {
            var builder = new System.Text.StringBuilder();
            builder.Append("stage=").Append(Stage).Append(';');
            if (!string.IsNullOrEmpty(SourceMaterialPath))
            {
                builder.Append(" material=").Append(SourceMaterialPath).Append(';');
            }

            if (!string.IsNullOrEmpty(SourceShaderName))
            {
                builder.Append(" shader=").Append(SourceShaderName).Append(';');
            }

            if (!string.IsNullOrEmpty(BrgBaseShaderPath))
            {
                builder.Append(" brgBase=").Append(BrgBaseShaderPath).Append(';');
            }

            builder.Append(" affectedRenderers=").Append(AffectedRendererTotal)
                .Append("; reason=").Append(Reason);
            return builder.ToString();
        }
    }

    /// <summary>1回のsidecar準備の結果です。</summary>
    public sealed class RadialSceneBrgPreparationReport
    {
        /// <summary>結果を作成します。</summary>
        public RadialSceneBrgPreparationReport(
            int sequence,
            DateTime completedAtUtc,
            RadialSceneBrgPreparationTrigger trigger,
            RadialSceneBrgPreparationScope scope,
            RadialSceneBatchBackendMode backendMode,
            IReadOnlyList<string> scenes,
            int requiredMaterials,
            int updatedSidecars,
            RadialSceneBrgPreparationFailure failure)
        {
            Sequence = sequence;
            CompletedAtUtc = completedAtUtc;
            Trigger = trigger;
            Scope = scope;
            BackendMode = backendMode;
            Scenes = scenes ?? Array.Empty<string>();
            RequiredMaterials = requiredMaterials;
            UpdatedSidecars = updatedSidecars;
            Failure = failure;
        }

        /// <summary>このEditorセッション内の単調増加番号です。</summary>
        public int Sequence { get; }

        /// <summary>完了時刻（UTC）です。</summary>
        public DateTime CompletedAtUtc { get; }

        /// <summary>開始契機です。</summary>
        public RadialSceneBrgPreparationTrigger Trigger { get; }

        /// <summary>対象範囲です。</summary>
        public RadialSceneBrgPreparationScope Scope { get; }

        /// <summary>準備時点のScene Mesh backendです。</summary>
        public RadialSceneBatchBackendMode BackendMode { get; }

        /// <summary>対象にしたロード済みSceneです。</summary>
        public IReadOnlyList<string> Scenes { get; }

        /// <summary>sidecarが必要な元Material数です。失敗時は判明した分だけです。</summary>
        public int RequiredMaterials { get; }

        /// <summary>今回作成・更新したsidecar数です。</summary>
        public int UpdatedSidecars { get; }

        /// <summary>失敗内容です。成功時はnullです。</summary>
        public RadialSceneBrgPreparationFailure Failure { get; }

        /// <summary>準備が成功したかどうかです。</summary>
        public bool Succeeded => Failure == null;
    }

    /// <summary>準備状態を利用者向けの分類へ変換します。</summary>
    public static class RadialSceneBrgPreparationStatus
    {
        /// <summary>
        /// backend、準備中フラグ、直近結果から分類します。Legacyでは結果に関わらず不要とし、
        /// 失敗を成功や準備中へ読み替えません。
        /// </summary>
        /// <param name="backendMode">現在のScene Mesh backend。</param>
        /// <param name="preparing">準備を予約済みまたは実行中ならtrue。</param>
        /// <param name="lastReport">直近結果。未実行ならnull。</param>
        public static RadialSceneBrgReadiness Classify(
            RadialSceneBatchBackendMode backendMode,
            bool preparing,
            RadialSceneBrgPreparationReport lastReport)
        {
            if (backendMode == RadialSceneBatchBackendMode.Legacy)
            {
                return RadialSceneBrgReadiness.NotRequiredLegacy;
            }

            if (preparing)
            {
                return RadialSceneBrgReadiness.Preparing;
            }

            if (lastReport == null)
            {
                return RadialSceneBrgReadiness.NotChecked;
            }

            if (lastReport.Succeeded)
            {
                return RadialSceneBrgReadiness.Ready;
            }

            return RadialSceneBrgReadiness.Failed;
        }
    }
}
