using System;
using System.IO;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>選択Shaderの診断、オフライン文書、AI修正promptを一つの画面にまとめます。</summary>
    public sealed class OmniShaderDiagnosticWindow:EditorWindow
    {
        private enum DiagnosticKind
        {
            Verified,
            ManualConversionPossible,
            OmniFeatureMissing,
            AnalysisFailure,
            CompilationFailure,
        }

        [Serializable]
        private sealed class DiagnosticRecord
        {
            public string kind;
            public string assetPath;
            public string shaderName;
            public string report;
            public string aiPrompt;
        }

        private Vector2 m_Scroll;
        private DiagnosticRecord m_Record;

        public static void ShowWindow()
        {
            var window=GetWindow<OmniShaderDiagnosticWindow>();
            window.titleContent=new GUIContent("Omni Shader Diagnostic");
            window.minSize=new Vector2(620f,420f);
            window.Refresh();
            window.Show();
        }

        private void OnSelectionChange()
        {
            this.Refresh();
            this.Repaint();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Shader Compatibility Diagnostic",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "選択中のShaderまたはMaterialを解析します。外部送信は行いません。",
                MessageType.Info);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("Refresh"))
                {
                    this.Refresh();
                }
                if(GUILayout.Button("Open Offline Guide"))
                {
                    UnityEngine.Object guide=AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(
                        OmniProductPaths.Combine("Documentation/ShaderAndMaterialWorkflow.md"));
                    AssetDatabase.OpenAsset(guide);
                }
                if(GUILayout.Button("Open Known Behaviours"))
                {
                    OmniKnownBehaviorsGuide.Open();
                }
                EditorGUI.BeginDisabledGroup(this.m_Record==null);
                if(GUILayout.Button("Export Report"))
                {
                    this.Export();
                }
                if(GUILayout.Button("Copy Japanese AI Prompt"))
                {
                    EditorGUIUtility.systemCopyBuffer=this.m_Record.aiPrompt;
                }
                EditorGUI.EndDisabledGroup();
            }

            if(this.m_Record==null)
            {
                EditorGUILayout.HelpBox("Project上のShaderまたはMaterialを選択してください。",MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField("Status",this.m_Record.kind);
            EditorGUILayout.LabelField("Asset",this.m_Record.assetPath);
            this.m_Scroll=EditorGUILayout.BeginScrollView(this.m_Scroll);
            EditorGUILayout.LabelField("Diagnostic",EditorStyles.boldLabel);
            EditorGUILayout.TextArea(this.m_Record.report,GUILayout.ExpandHeight(true));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("AI prompt preview",EditorStyles.boldLabel);
            EditorGUILayout.TextArea(this.m_Record.aiPrompt,GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        private void Refresh()
        {
            Shader shader=Selection.activeObject as Shader;
            if(shader==null&&Selection.activeObject is Material material)
            {
                shader=material.shader;
            }
            if(shader==null)
            {
                this.m_Record=null;
                return;
            }

            string path=AssetDatabase.GetAssetPath(shader);
            DiagnosticKind kind;
            string report;
            if(OmniShaderCatalogResolver.TryResolve(shader,out Shader mapped,out string catalogReason))
            {
                kind=DiagnosticKind.Verified;
                report="URP標準Shaderの変換物として検証済みです。\nMapped Shader: "+
                    AssetDatabase.GetAssetPath(mapped);
            }
            else if(ShaderUtil.ShaderHasError(shader))
            {
                kind=DiagnosticKind.CompilationFailure;
                report="元Shaderにコンパイルエラーがあります。Omni変換前に修正してください。";
            }
            else if(path.StartsWith(
                        "Packages/com.unity.render-pipelines.universal/",
                        StringComparison.OrdinalIgnoreCase))
            {
                kind=DiagnosticKind.OmniFeatureMissing;
                report=catalogReason;
            }
            else if(!File.Exists(Path.GetFullPath(path)))
            {
                kind=DiagnosticKind.AnalysisFailure;
                report="解析可能なShaderLab/Shader Graphソースが見つかりません: "+path;
            }
            else if(OmniShaderPipelineValidator.TryValidateAllPaths(
                        new[] { path },out string validationReport))
            {
                kind=DiagnosticKind.ManualConversionPossible;
                report="自動変換の事前条件を満たします。対数レンダリングへの切替時に生成し、描画契約を再検証します。\n"+
                    validationReport;
            }
            else
            {
                kind=DiagnosticKind.ManualConversionPossible;
                report="自動変換範囲外です。手動対応版として修正・検証・登録できます。\n"+
                    validationReport;
            }

            string prompt=BuildPrompt(shader,path,kind,report);
            this.m_Record=new DiagnosticRecord
            {
                kind=kind.ToString(),
                assetPath=path,
                shaderName=shader.name,
                report=report,
                aiPrompt=prompt,
            };
        }

        private static string BuildPrompt(
            Shader shader,string path,DiagnosticKind kind,string report)
        {
            var builder=new StringBuilder();
            builder.AppendLine("次のUnity ShaderをOmniのRadial描画契約へ適合させてください。");
            builder.AppendLine("対象Shader: "+shader.name);
            builder.AppendLine("対象ファイル: "+path);
            builder.AppendLine("診断分類: "+kind);
            builder.AppendLine("診断内容:");
            builder.AppendLine(report);
            builder.AppendLine();
            builder.AppendLine("実在する公開include（プロジェクトルート基準）:");
            builder.AppendLine("- " + OmniProductPaths.Combine("Runtime/Sharders/RadialWarpNode.hlsl（Shader Graph Custom Function）"));
            builder.AppendLine("- " + OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl（ShaderLab/HLSL共通packet）"));
            builder.AppendLine("- " + OmniProductPaths.Combine("Runtime/Sharders/RadialVertexHooks.hlsl（RadialInject.hlslの後でinclude）"));
            builder.AppendLine("- " + OmniProductPaths.Combine("Runtime/Sharders/RadialObjectMotionVectors.hlsl（MotionVectors専用）"));
            builder.AppendLine("Shader Graphで使用できる実在関数: RadialKeepObjectPosition_float、RadialGetLogicalViewDirection_float、RadialPreserveEmission_float、RadialPreserveDecalAlpha_float。");
            builder.AppendLine();
            builder.AppendLine("Forward、Depth、DepthNormals、ShadowCaster、MotionVectors、Picking、Meta、カスタムPassを個別に確認してください。ShadowとMetaへ描画Cameraの変換を機械的に追加しないでください。相対includeを維持し、UsePass、Fallback、Dependency、CustomEditorを確認してください。");
            builder.AppendLine("変更を許可する範囲は対象Shaderと、そのShaderから直接参照されるユーザー所有HLSLだけです。Packages配下、" + OmniProductPaths.Root + "配下、他のMaterialやSceneは変更しないでください。外部送信やAPIキーは不要です。");
            return builder.ToString();
        }

        private void Export()
        {
            const string folder="Assets/Radial/Diagnostics";
            EnsureFolder(folder);
            string safeName=string.IsNullOrEmpty(this.m_Record.shaderName)
                ?"Shader"
                :this.m_Record.shaderName.Replace('/','_').Replace(' ','_');
            string path=folder+"/"+safeName+".omni-shader-diagnostic.json";
            File.WriteAllText(
                Path.GetFullPath(path),JsonUtility.ToJson(this.m_Record,true)+"\n",
                new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path);
            Selection.activeObject=AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
        }

        private static void EnsureFolder(string path)
        {
            string[] parts=path.Split('/');
            string current=parts[0];
            for(int index=1;index<parts.Length;index++)
            {
                string next=current+"/"+parts[index];
                if(!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current,parts[index]);
                }
                current=next;
            }
        }
    }
}
