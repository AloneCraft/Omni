using Omni.Editor.SceneViewLogical;
using ScaleSpace.Render;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 有限描画プロキシの状態をScene View単位で確認・上書きする、セッション限定の診断Overlayです。
    /// </summary>
    [UnityEditor.Overlays.OverlayAttribute(
        typeof(SceneView),"Omni.DebugOverlay","Omni Debug",true)]
    public sealed class OmniDebugOverlay : UnityEditor.Overlays.Overlay
    {
        private const string ModeKey="Omni.Debug.ProxyMode";
        private const string LimitKey="Omni.Debug.ProxyLimit";

        static OmniDebugOverlay()
        {
            LogicalPhysicalSafety.Mode=(LogicalPhysicalSafetyMode)SessionState.GetInt(
                ModeKey,(int)LogicalPhysicalSafetyMode.Auto);
            LogicalPhysicalSafety.Limit=SessionState.GetFloat(
                LimitKey,LogicalPhysicalSafety.DefaultLimit);
        }

        public override VisualElement CreatePanelContent()
        {
            var root=new VisualElement();
            root.style.minWidth=260.0f;
            root.style.paddingTop=4.0f;
            root.style.paddingRight=4.0f;
            root.style.paddingBottom=4.0f;
            root.style.paddingLeft=4.0f;

            var modeField=new EnumField("描画経路",LogicalPhysicalSafety.Mode)
            {
                tooltip="Autoは全AABBが安全域内の対象だけ元Rendererを使います。常にプロキシは安全域内も有限描画プロキシを使います。",
            };
            var limitField=new FloatField("安全域 (m)")
            {
                value=LogicalPhysicalSafety.Limit,
                tooltip="MeshアセットBoundsを含む全AABBの±しきい値です。ヒステリシスはありません。",
            };
            var selectedLabel=new Label();
            var countLabel=new Label();
            var unsupportedLabel=new Label();
            var materialLabel=new Label(
                "材質は自動生成しません。Omni Managerの「マテリアル」「シェーダー」で明示生成・適用します。\n「ベイク」は既存のNear/Mid/Far最適化です。");
            materialLabel.style.whiteSpace=WhiteSpace.Normal;
            unsupportedLabel.style.whiteSpace=WhiteSpace.Normal;

            root.Add(modeField);
            root.Add(limitField);
            root.Add(selectedLabel);
            root.Add(countLabel);
            root.Add(unsupportedLabel);
            root.Add(materialLabel);

            void ApplySettings()
            {
                SessionState.SetInt(ModeKey,(int)LogicalPhysicalSafety.Mode);
                SessionState.SetFloat(LimitKey,LogicalPhysicalSafety.Limit);
                RadialGlobalRenderSystem.MarkDirty();
                SceneView.RepaintAll();
            }

            modeField.RegisterValueChangedCallback(change =>
            {
                LogicalPhysicalSafety.Mode=(LogicalPhysicalSafetyMode)change.newValue;
                ApplySettings();
            });
            limitField.RegisterValueChangedCallback(change =>
            {
                LogicalPhysicalSafety.Limit=change.newValue;
                limitField.SetValueWithoutNotify(LogicalPhysicalSafety.Limit);
                ApplySettings();
            });

            void Refresh()
            {
                modeField.SetValueWithoutNotify(LogicalPhysicalSafety.Mode);
                limitField.SetValueWithoutNotify(LogicalPhysicalSafety.Limit);
                countLabel.text=$"有限プロキシ: {LogicalRenderProxyRegistry.ProxyCount}  未対応: {LogicalRenderProxyRegistry.UnsupportedCount}";
                selectedLabel.text=BuildSelectedReason();
                unsupportedLabel.text=BuildUnsupportedDescription();
            }

            Refresh();
            IVisualElementScheduledItem tick=root.schedule.Execute(Refresh).Every(250);
            root.RegisterCallback<DetachFromPanelEvent>(_ => tick.Pause());
            root.RegisterCallback<AttachToPanelEvent>(_ => tick.Resume());
            return root;
        }

        private static string BuildSelectedReason()
        {
            GameObject selected=Selection.activeGameObject;
            if(selected==null)
            {
                return "選択対象: なし";
            }

            Renderer[] renderers=selected.GetComponentsInChildren<Renderer>(true);
            for(int i=0;i<renderers.Length;i++)
            {
                if(LogicalRenderProxyRegistry.TryGetLastResult(
                    renderers[i],out LogicalPhysicalSafetyResult result))
                {
                    string route="有限プロキシ";
                    if(result.IsSafe)
                    {
                        route="元Renderer";
                    }
                    return $"選択対象: {renderers[i].name}\n経路: {route}\n理由: {result.Reason}";
                }
            }

            return $"選択対象: {selected.name}\n判定待ち";
        }

        private static string BuildUnsupportedDescription()
        {
            if(LogicalRenderProxyRegistry.UnsupportedDescriptions.Count==0)
            {
                return "未対応Renderer／Material: なし";
            }

            return "未対応Renderer／Material:\n"+
                string.Join("\n",LogicalRenderProxyRegistry.UnsupportedDescriptions);
        }
    }
}
