using UnityEngine;

namespace Omni.Verification
{
    /// <summary>TerminalShadowIsolationの比較経路の列です。</summary>
    public enum TerminalShadowIsolationColumn
    {
        /// <summary>URP本来のShader。Scene BRGから外し、URPのRendererのまま描きます。</summary>
        UrpNative = 0,

        /// <summary>Radial Shaderのまま写像を恒等にします（<see cref="RadialIdentityWarp"/>、Legacyだけ）。</summary>
        RadialIdentityNative = 1,

        /// <summary>Radial対数をRendererごと（Legacy）に描きます。</summary>
        RadialLogNative = 2,

        /// <summary>Radial対数をScene BRGで描きます。</summary>
        RadialLogSceneBrg = 3,
    }

    /// <summary>
    /// TerminalShadowIsolationの1経路（被写体×列）です。影を落とす物（Caster）と影を受ける床（Receiver）を持ちます。
    /// </summary>
    /// <remarks>
    /// 保存するSceneは全経路とも元のMaterialを参照します。Radialの列は、使うときだけEditorがMaterialを
    /// Radial版へ差し替えます（保存しません）。撮影は経路の名前ではなく、この印で経路を探します。
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class TerminalShadowIsolationRoute : MonoBehaviour
    {
        [SerializeField] private string m_Subject;
        [SerializeField] private TerminalShadowIsolationColumn m_Column;
        [SerializeField] private MeshRenderer m_Receiver;
        [SerializeField] private Transform m_Caster;

        /// <summary>被写体の名前（例: Diffuse、Ball Materials）です。</summary>
        public string Subject => m_Subject;

        /// <summary>列です。</summary>
        public TerminalShadowIsolationColumn Column => m_Column;

        /// <summary>影を受ける床です。</summary>
        public MeshRenderer Receiver => m_Receiver;

        /// <summary>影を落とす物のRootです（そのRenderer自身、または子のRenderer）。</summary>
        public Transform Caster => m_Caster;

        /// <summary>MaterialをRadial版で描く列か。</summary>
        public bool UsesRadialMaterials => m_Column != TerminalShadowIsolationColumn.UrpNative;

        /// <summary>列の表示名です（経路のGameObject名に使います）。</summary>
        public static string ColumnLabel(TerminalShadowIsolationColumn column)
        {
            switch (column)
            {
                case TerminalShadowIsolationColumn.UrpNative:
                    return "URP Native";
                case TerminalShadowIsolationColumn.RadialIdentityNative:
                    return "Radial Identity Native";
                case TerminalShadowIsolationColumn.RadialLogNative:
                    return "Radial Log Native";
                default:
                    return "Radial Log Scene BRG";
            }
        }

        /// <summary>Scene Builderが経路を作るときに設定します。</summary>
        public void Configure(
            string subject,
            TerminalShadowIsolationColumn column,
            MeshRenderer receiver,
            Transform caster)
        {
            m_Subject = subject;
            m_Column = column;
            m_Receiver = receiver;
            m_Caster = caster;
        }
    }
}
