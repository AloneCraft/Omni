using System;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using ScaleSpace.Render;
using Unity.Mathematics;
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
        private const string DisableCullingKey="Omni.Debug.DisableCulling";

        /// <summary>全表示トグルのUI要素名です。テストから引くために公開しています。</summary>
        internal const string DisableCullingToggleName="omni-debug-disable-culling";

        /// <summary>不変条件クリアボタンのUI要素名です。テストから引くために公開しています。</summary>
        internal const string InvariantClearButtonName="omni-debug-invariant-clear";

        private static readonly Plane[] s_FrustumPlanes=new Plane[6];

        static OmniDebugOverlay()
        {
            LogicalPhysicalSafety.Mode=(LogicalPhysicalSafetyMode)SessionState.GetInt(
                ModeKey,(int)LogicalPhysicalSafetyMode.Auto);
            LogicalPhysicalSafety.Limit=SessionState.GetFloat(
                LimitKey,LogicalPhysicalSafety.DefaultLimit);
            OmniCullingDebug.DisableCulling=SessionState.GetBool(DisableCullingKey,false);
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
            var disableCullingToggle=new Toggle("カリング全オフ（全表示）")
            {
                name=DisableCullingToggleName,
                value=OmniCullingDebug.DisableCulling,
                tooltip="ONでOmni由来のカリングと非表示を全てfail-openへ倒し、すべて表示します。\n"+
                    "シェルカリング、cullingMatrix、Editor境界、互換性非表示が対象です。\n"+
                    "有限描画プロキシは維持します（隠す仕組みではなく描く仕組みのため）。\n"+
                    "セッション限定です。Editorを再起動すると必ずOFFへ戻ります。",
            };
            var disableCullingWarning=new Label(
                "カリング全オフ中：本来の見え方ではありません");
            disableCullingWarning.style.color=new Color(1.0f,0.55f,0.2f);
            disableCullingWarning.style.whiteSpace=WhiteSpace.Normal;
            var selectedLabel=new Label();
            var countLabel=new Label();
            var rangeLabel=new Label();
            var warpModeLabel=new Label();
            var eyeOverrideLabel=new Label();
            var invariantLabel=new Label();
            var invariantClearButton=new Button
            {
                name=InvariantClearButtonName,
                text="不変条件の記録をクリア",
                tooltip="ラッチした破れの記録と、初回ログの抑制状態を消去します。",
            };
            var breakdownLabel=new Label();
            var unsupportedLabel=new Label();
            var materialLabel=new Label(
                "材質は自動生成しません。Omni Managerの「マテリアル」「シェーダー」で明示生成・適用します。\n「ベイク」は既存のNear/Mid/Far最適化です。");
            materialLabel.style.whiteSpace=WhiteSpace.Normal;
            breakdownLabel.style.whiteSpace=WhiteSpace.Normal;
            warpModeLabel.style.whiteSpace=WhiteSpace.Normal;
            eyeOverrideLabel.style.whiteSpace=WhiteSpace.Normal;
            selectedLabel.style.whiteSpace=WhiteSpace.Normal;
            rangeLabel.style.whiteSpace=WhiteSpace.Normal;
            unsupportedLabel.style.whiteSpace=WhiteSpace.Normal;
            invariantLabel.style.whiteSpace=WhiteSpace.Normal;

            root.Add(modeField);
            root.Add(limitField);
            root.Add(disableCullingToggle);
            root.Add(disableCullingWarning);
            root.Add(selectedLabel);
            root.Add(countLabel);
            root.Add(rangeLabel);
            root.Add(warpModeLabel);
            root.Add(eyeOverrideLabel);
            root.Add(invariantLabel);
            root.Add(invariantClearButton);
            root.Add(breakdownLabel);
            root.Add(unsupportedLabel);
            root.Add(materialLabel);

            void ApplySettings()
            {
                SessionState.SetInt(ModeKey,(int)LogicalPhysicalSafety.Mode);
                SessionState.SetFloat(LimitKey,LogicalPhysicalSafety.Limit);
                SessionState.SetBool(DisableCullingKey,OmniCullingDebug.DisableCulling);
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
            disableCullingToggle.RegisterValueChangedCallback(change =>
            {
                OmniCullingDebug.DisableCulling=change.newValue;
                ApplySettings();
            });

            void Refresh()
            {
                modeField.SetValueWithoutNotify(LogicalPhysicalSafety.Mode);
                limitField.SetValueWithoutNotify(LogicalPhysicalSafety.Limit);
                disableCullingToggle.SetValueWithoutNotify(OmniCullingDebug.DisableCulling);
                if(OmniCullingDebug.DisableCulling)
                {
                    disableCullingWarning.style.display=DisplayStyle.Flex;
                }
                else
                {
                    disableCullingWarning.style.display=DisplayStyle.None;
                }

                countLabel.text=$"Bounds上書き: {LogicalRenderProxyRegistry.ProxyCount}  未対応: {LogicalRenderProxyRegistry.UnsupportedCount}";
                rangeLabel.text=BuildCullingRange();
                warpModeLabel.text=BuildWarpMode();
                eyeOverrideLabel.text=BuildEyeOverride();
                invariantLabel.text=BuildInvariants();
                breakdownLabel.text=BuildHiddenBreakdown();
                selectedLabel.text=BuildSelectedReason();
                unsupportedLabel.text=BuildUnsupportedDescription();
            }

            invariantClearButton.clicked += () =>
            {
                OmniInvariantMonitor.Clear();
                Refresh();
            };

            Refresh();
            IVisualElementScheduledItem tick=root.schedule.Execute(Refresh).Every(250);
            root.RegisterCallback<DetachFromPanelEvent>(_ => tick.Pause());
            root.RegisterCallback<AttachToPanelEvent>(_ => tick.Resume());
            return root;
        }

        /// <summary>
        /// 直近フレームに実際へ適用されたワープ経路と、恒等（ワープなし）を選んだ理由です。
        /// <para>
        /// 「互換性非表示」が跳ね上がる原因はほぼ恒等分岐なので、非表示内訳のすぐ上に置き、
        /// 原因と結果を並べて読めるようにしています。恒等分岐は
        /// <c>RadialGlobalRenderSystem.ApplyLogicalMaterialCompatibility</c> が
        /// LogicalTransform配下のRadial対応マテリアルを丸ごと隠すため、
        /// 「大小を問わず全部消えた」という見え方になります。
        /// </para>
        /// </summary>
        private static string BuildWarpMode()
        {
            SceneView sceneView=SceneView.lastActiveSceneView;
            if(sceneView==null||sceneView.camera==null)
            {
                return "ワープ経路: Scene Viewなし";
            }

            if(!OmniCullingDebug.TryGetLastFrameWarpMode(
                sceneView.camera,out OmniWarpMode mode))
            {
                return "ワープ経路: 記録なし（このカメラはまだ描画されていません）";
            }

            if(!mode.Identity)
            {
                return "ワープ経路: 対数（Radial）";
            }

            string reason;
            if(!mode.WarpEnabled)
            {
                reason="ワープ一時停止中（WarpEnabled=false）。"+
                    "UIから戻す手段は無く、ドメインリロードで復帰します";
            }
            else if(!mode.HasDriver)
            {
                reason="ワープ元ドライバ未解決（基準カメラが「シーンビュー(標準)」か、"+
                    "選んだカメラに有効なRadialCameraが無い）";
            }
            else if(mode.Orthographic)
            {
                reason="平行投影";
            }
            else
            {
                reason="不明（3条件はいずれも成立していません）";
            }

            return "ワープ経路: 恒等（ワープなし）\n  原因: "+reason;
        }

        /// <summary>
        /// 直近フレームに目（<c>camera.worldToCameraMatrix</c>）をワープ中心基準へ上書きしたかどうかと、
        /// 上書き後の目とワープ中心の距離です。
        /// <para>
        /// 自己中心（シーンビュー(対数)）・自身がドライバのときは常に「なし」になるはずです。
        /// もし変形が残っているのにこの行が0mを示していれば、原因は目の上書きではなく
        /// 別の既知問題（per-vertexワープの異方性によるfolding）です。
        /// </para>
        /// </summary>
        private static string BuildEyeOverride()
        {
            SceneView sceneView=SceneView.lastActiveSceneView;
            if(sceneView==null||sceneView.camera==null)
            {
                return "目の上書き: Scene Viewなし";
            }

            if(!OmniCullingDebug.TryGetLastFrameEyeOverride(
                sceneView.camera,out OmniEyeOverride eyeOverride))
            {
                return "目の上書き: 記録なし（このカメラはまだ描画されていません）";
            }

            if(!eyeOverride.Applied)
            {
                return "目の上書き: なし（目＝ワープ中心）";
            }

            float distance=eyeOverride.Distance;
            string warning=distance>0.001f?"  ⚠ この距離だけシルエットが変形します":string.Empty;
            return $"目の上書き: 適用中 / 目−中心 = {distance:G4}m"+warning;
        }

        /// <summary>
        /// <see cref="OmniInvariantMonitor"/>が検出した不変条件の破れです。
        /// </summary>
        /// <remarks>
        /// <b>破れは初回のスナップショットごとラッチされるため、ここは「今このフレームの値」
        /// ではありません。</b>「RMBドラッグ中だけ症状が出て、離すと消えて二度と再現しない」
        /// 種類の不具合を捕まえるのがこの欄の存在理由です（実機で確認済み）。
        /// </remarks>
        private static string BuildInvariants()
        {
            var builder=new System.Text.StringBuilder();
            int kinds=OmniInvariantMonitor.ViolationKindCount;
            if(kinds<=0)
            {
                builder.Append("不変条件: 破れなし");
            }
            else
            {
                builder.Append($"不変条件: ⚠ 破れ {kinds}種類");
            }

            foreach(OmniInvariantId id in Enum.GetValues(typeof(OmniInvariantId)))
            {
                string name=OmniInvariantMonitor.GetDisplayName(id);
                if(OmniInvariantMonitor.TryGetViolation(id,out OmniInvariantViolation violation))
                {
                    builder.Append($"\n  ⚠ {name}: {violation.Count}回");
                    builder.Append($"\n     初回 frame={violation.FirstFrame} / {violation.FirstDetail}");
                    builder.Append($"\n     {violation.FirstContext}");
                    continue;
                }

                if(!OmniInvariantMonitor.TryGetLastResult(id,out OmniInvariantResult result))
                {
                    builder.Append($"\n  ・{name}: 未評価");
                    continue;
                }

                if(result.Skipped)
                {
                    builder.Append($"\n  ・{name}: OK（{result.Detail}）");
                }
                else
                {
                    builder.Append($"\n  ・{name}: OK");
                }
            }

            return builder.ToString();
        }

        /// <summary>直近フレームに各層が非表示にした件数です。</summary>
        private static string BuildHiddenBreakdown()
        {
            var builder=new System.Text.StringBuilder("直近フレームの非表示:");
            int total=0;
            for(int i=0;i<OmniCullingDebug.LayerCount;i++)
            {
                var layer=(OmniHideLayer)i;
                int count=OmniCullingDebug.GetLastFrameCount(layer);
                total+=count;
                builder.Append($"\n  {OmniCullingDebug.GetLayerDisplayName(layer)}: {count}");
            }

            if(total==0)
            {
                return "直近フレームの非表示: なし";
            }

            return builder.ToString();
        }

        private static string BuildSelectedReason()
        {
            GameObject selected=Selection.activeGameObject;
            if(selected==null)
            {
                return "選択対象: なし";
            }

            Renderer[] renderers=selected.GetComponentsInChildren<Renderer>(true);
            Renderer target=null;
            string route="判定待ち";
            string reason=string.Empty;
            for(int i=0;i<renderers.Length;i++)
            {
                if(renderers[i]==null)
                {
                    continue;
                }

                target??=renderers[i];
                if(LogicalRenderProxyRegistry.TryGetLastResult(
                    renderers[i],out LogicalPhysicalSafetyResult result))
                {
                    target=renderers[i];
                    if(result.IsSafe)
                    {
                        route="元Renderer";
                    }
                    else
                    {
                        route="元Renderer（カリングBounds上書き）";
                    }

                    reason=result.Reason;
                    break;
                }
            }

            if(target==null)
            {
                return $"選択対象: {selected.name}\nRendererなし";
            }

            var builder=new System.Text.StringBuilder($"選択対象: {target.name}\n経路: {route}");
            if(!string.IsNullOrEmpty(reason))
            {
                builder.Append($"\n理由: {reason}");
            }

            if(OmniCullingDebug.TryGetLastFrameLayer(target,out OmniHideLayer layer))
            {
                builder.Append($"\n非表示層: {OmniCullingDebug.GetLayerDisplayName(layer)}");
            }
            else
            {
                builder.Append("\n非表示層: なし");
            }

            builder.Append($"\n錐台判定: {DescribeCullingVolumeTest(target)}");
            builder.Append($"\n{DescribeSelectedDistance(target)}");
            if(LogicalRenderProxyRegistry.TryGetProxyDiagnostics(
                target,out LogicalRenderProxyDiagnostics proxy))
            {
                builder.Append($"\n{DescribeProxy(in proxy)}");
            }

            return builder.ToString();
        }

        /// <summary>
        /// プロキシ経路の対象について、プロキシが実際に描かれ得る状態かを返します。
        /// プロキシは常に描画カメラの至近にいることだけが存在意義なので、位置と同期フレームが要点です。
        /// </summary>
        private static string DescribeProxy(in LogicalRenderProxyDiagnostics proxy)
        {
            if(proxy.Unsupported)
            {
                return "カリングBounds: 未対応として隔離中（描画されません）";
            }

            if(!proxy.BoundsOverridden)
            {
                return "カリングBounds: 上書きなし（安全域内なのでUnity標準のまま）";
            }

            int currentFrame=Time.renderedFrameCount;
            string sync;
            if(proxy.LastSynchronizedFrame>=currentFrame-1)
            {
                sync="同期: 今フレーム";
            }
            else
            {
                sync=$"同期: {currentFrame-proxy.LastSynchronizedFrame}フレーム前（止まっています）";
            }

            string position="位置不明";
            SceneView sceneView=SceneView.lastActiveSceneView;
            if(sceneView!=null&&sceneView.camera!=null)
            {
                float distance=Vector3.Distance(
                    proxy.CullingBoundsCenter,sceneView.camera.transform.position);
                position=$"カメラから {distance:G4}m";
            }

            return $"カリングBounds: 上書き中\n  {sync} / 中心は{position}";
        }

        /// <summary>
        /// 選択対象のScene Viewカメラからの実距離と、対数カーブで写した描画深度を返します。
        /// カリング範囲（実距離）と並べて読むことで、「実距離がカリング範囲の外」なのか
        /// 「描画深度がnear/farの外」なのかが一目で決まります。
        /// </summary>
        private static string DescribeSelectedDistance(Renderer renderer)
        {
            SceneView sceneView=SceneView.lastActiveSceneView;
            if(sceneView==null||sceneView.camera==null)
            {
                return "実距離: Scene Viewなし";
            }

            // 有限プロキシ判定で既に計算済みの物理AABB（Float Originを差し引いた値）を再利用します。
            // Renderer.boundsは中立化されたTransformでは意味を持たないため使えません。
            if(!LogicalRenderProxyRegistry.TryGetLastResult(
                renderer,out LogicalPhysicalSafetyResult result))
            {
                return "実距離: 判定待ち";
            }

            double3 center=(result.Minimum+result.Maximum)*0.5;
            Vector3 cameraPosition=sceneView.camera.transform.position;
            double dx=center.x-cameraPosition.x;
            double dy=center.y-cameraPosition.y;
            double dz=center.z-cameraPosition.z;
            double distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            if(!double.IsFinite(distance))
            {
                return "実距離: 判定不能（非有限）";
            }

            OmniViewState state=OmniViewStateRegistry.GetOrCreate(sceneView);
            if(state==null)
            {
                return $"実距離: {distance:G6}m（描画深度は不明）";
            }

            RadialSettings settings=LogicalWarpCameraSelection.ResolveSceneViewCurve(state);
            if(!settings.TryMapDistance(distance,out double depth))
            {
                return $"実距離: {distance:G6}m（描画深度へ写せません）";
            }

            return $"実距離: {distance:G6}m（描画深度 {depth:G6}）";
        }

        /// <summary>
        /// 直近フレームに実際へ適用されたカリング範囲を数値で返します。
        /// <para>
        /// Scene Viewは<c>cameraDistance</c>に応じて描画near/farを自動で変えます。
        /// 第1層はそのnear/farを実距離へ逆写像するため、カメラを遠ざけただけで実距離側の
        /// 下限が跳ね上がり、手前を丸ごと刈り尽くすことが起こり得ます。この行はそれを直接読むためのものです。
        /// </para>
        /// </summary>
        private static string BuildCullingRange()
        {
            SceneView sceneView=SceneView.lastActiveSceneView;
            if(sceneView==null||sceneView.camera==null)
            {
                return "カリング範囲: Scene Viewなし";
            }

            if(!OmniCullingDebug.TryGetLastFrameCullingRange(
                sceneView.camera,out OmniCullingRange range))
            {
                return "カリング範囲: 第1層は未使用";
            }

            string text=
                $"カリング範囲: 描画 near {range.RenderNear:G4} / far {range.RenderFar:G4}"+
                $"\n  → 実距離 {range.CullNear:G4} 〜 {range.CullFar:G4}";
            if(range.UnmapFailed)
            {
                text+="\n  逆写像に失敗し、実質カリング無しへ倒しています";
            }

            return text;
        }

        /// <summary>
        /// 直近フレームに実際へ適用されたカリング行列（<see cref="OmniCullingDebug"/> の記録）に対して、
        /// 選択Rendererの実空間Boundsが内外どちらだったかを判定します。第1層は「何が落ちたか」を
        /// 列挙できませんが、対象が1つなら確定的に答えられます。
        /// <para>
        /// <see cref="Camera.cullingMatrix"/> を直接読んではいけません。Scene Viewカメラの上書きは
        /// endCameraRenderingで毎フレーム解除されるため、ポーリング時に読めるのは標準の錐台だけで、
        /// 遠方の対象が常に「外」と出ます。
        /// </para>
        /// </summary>
        private static string DescribeCullingVolumeTest(Renderer renderer)
        {
            SceneView sceneView=SceneView.lastActiveSceneView;
            if(sceneView==null||sceneView.camera==null)
            {
                return "Scene Viewなし";
            }

            if(renderer.forceRenderingOff)
            {
                return "判定対象外（forceRenderingOffで既に非表示）";
            }

            if(!OmniCullingDebug.TryGetLastFrameCullingMatrix(
                sceneView.camera,out Matrix4x4 cullingMatrix,out string source))
            {
                return "記録なし（このカメラはまだ描画されていません）";
            }

            Bounds bounds=renderer.bounds;
            if(!IsFinite(bounds.center)||!IsFinite(bounds.extents))
            {
                return $"判定不能（Boundsが非有限） / 出所: {source}";
            }

            GeometryUtility.CalculateFrustumPlanes(cullingMatrix,s_FrustumPlanes);
            if(GeometryUtility.TestPlanesAABB(s_FrustumPlanes,bounds))
            {
                return $"内（このカリング行列では落ちていない） / 出所: {source}";
            }

            return $"外（このカリング行列の外にいる） / 出所: {source}";
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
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
