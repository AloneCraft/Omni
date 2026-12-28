using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Cameraごとの一時投影を所有し、authoring側のNearと描画中のhardware nearを分離します。
    /// 適用値の計算や描画callbackの順序はGlobal側に残し、保存・適用・復元だけを扱います。
    /// </summary>
    internal static class RadialCameraProjectionOverrides
    {
        private static readonly HashSet<Camera> s_ProjectionOverridden = new();
        private static readonly Dictionary<Camera,float> s_ShadowCullingOverridden = new();
        private static readonly Dictionary<Camera,CameraProjectionState> s_ProjectionStates = new();

        /// <summary>影用に Camera の Far だけを戻したときも、カリング行列が使う距離を返します。</summary>
        internal static float GetCullingFar(Camera camera) =>
            s_ShadowCullingOverridden.TryGetValue(camera, out float far) ? far : camera.farClipPlane;

        /// <summary>
        /// 投影上書き前のカメラ状態です。Scene View描画後にnear/farと投影行列を
        /// 同じ値へ戻し、GUIViewが一時状態を参照しないようにします。
        /// </summary>
        private readonly struct CameraProjectionState
        {
            internal readonly float NearClipPlane;
            internal readonly float FarClipPlane;
            internal readonly Matrix4x4 ProjectionMatrix;
            internal readonly bool RestoreAutomaticProjection;
            internal readonly bool UseAutomaticProjectionDuringOverride;
            internal readonly bool UsePhysicalProperties;

            internal CameraProjectionState(Camera camera)
            {
                this.NearClipPlane=camera.nearClipPlane;
                this.FarClipPlane=camera.farClipPlane;
                this.ProjectionMatrix=camera.projectionMatrix;
                this.UsePhysicalProperties=camera.usePhysicalProperties;
                // Scene Viewはdockやoverlayの変更でaspectが変わります。保存行列を代入して
                // 戻すとcustom projectionとして固定され、軸ギズモを含む画面が伸びるため、
                // 描画後はUnityの自動投影へ所有権を戻します。
                bool hadAutomaticProjection=
                    this.UsePhysicalProperties||
                    camera.cameraType==CameraType.SceneView||
                    IsAutomaticProjection(camera,in this.ProjectionMatrix);
                this.RestoreAutomaticProjection=hadAutomaticProjection;
                // 巨大な物理位置で明示行列を代入すると、nativeのcustom projection経路が
                // 合成行列を逆変換して精度を失います。同じnear/farでも自動投影では正常なので、
                // Scene Viewを含め自動投影の所有権を保ち、clip値はReset後に同期します。
                this.UseAutomaticProjectionDuringOverride=hadAutomaticProjection;
            }
        }

        /// <summary>
        /// 物理モードは ResetProjectionMatrix で解除されるため、現在のモードから判定します。
        /// 非物理モードの明示投影は従来の行列比較で判定します。
        /// </summary>
        internal static bool HasAutomaticProjection(Camera camera)
        {
            if (s_ProjectionStates.TryGetValue(camera, out CameraProjectionState state))
            {
                return state.RestoreAutomaticProjection;
            }

            if (camera.usePhysicalProperties || s_ProjectionOverridden.Contains(camera))
            {
                return true;
            }

            Matrix4x4 currentProjection = camera.projectionMatrix;
            return IsAutomaticProjection(camera, in currentProjection);
        }

        private static bool IsAutomaticProjection(
            Camera camera,in Matrix4x4 currentProjection)
        {
            if(camera==null)
            {
                return false;
            }

            camera.ResetProjectionMatrix();
            Matrix4x4 automaticProjection=camera.projectionMatrix;
            bool isAutomatic=MatricesAreBitwiseEqual(
                in currentProjection,in automaticProjection);
            if(!isAutomatic)
            {
                camera.projectionMatrix=currentProjection;
            }

            return isAutomatic;
        }

        private static void RestoreAutomaticProjection(Camera camera, bool physical)
        {
            camera.ResetProjectionMatrix();
            if (physical)
            {
                camera.usePhysicalProperties = true;
            }
        }

        private static bool MatricesAreBitwiseEqual(
            in Matrix4x4 left,in Matrix4x4 right)
        {
            for(int index=0;index<16;index++)
            {
                if(BitConverter.SingleToInt32Bits(left[index])!=
                    BitConverter.SingleToInt32Bits(right[index]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// View Scaleの入力にはCameraに設定されたNearを使い、一時投影のhardware nearを戻しません。
        /// Camera別の既存復元状態を参照するため、A/B/A描画やoverride解除後も設定値を共有・保持しません。
        /// </summary>
        internal static float GetAuthoredNearClip(Camera camera)
        {
            if (camera==null)
            {
                return 0f;
            }
            return s_ProjectionStates.TryGetValue(camera,out CameraProjectionState state)
                ? state.NearClipPlane
                : camera.nearClipPlane;
        }

        internal static Vector4 GetAuthoredClipRange(Camera camera)
        {
            if (s_ProjectionStates.TryGetValue(camera, out CameraProjectionState state))
                return new Vector4(state.NearClipPlane, state.FarClipPlane, 0f, 0f);
            return new Vector4(camera.nearClipPlane, camera.farClipPlane, 0f, 0f);
        }

        /// <summary>
        /// near/farプロパティと投影行列を同じ一時状態へ揃えます。Unityのネイティブカリングが
        /// プロパティから復元する錐台と、URPが使う投影行列の範囲をGame/Scene Viewで一致させます。
        /// </summary>
        /// <summary>診断用: Scene View のカメラの描画の間に、最後に設定した near/far(comparison-status の sceneViewRenderClip)。</summary>
        internal static string LastSceneViewClip="none";

        internal static void ApplySynchronized(
            Camera camera,float near,float far,Matrix4x4 projection)
        {
            if (camera==null)
            {
                return;
            }

            if (camera.cameraType==CameraType.SceneView)
            {
                LastSceneViewClip=near.ToString("G4",System.Globalization.CultureInfo.InvariantCulture)+"/"+far.ToString("G4",System.Globalization.CultureInfo.InvariantCulture);
            }

            if (!s_ProjectionStates.TryGetValue(
                camera,out CameraProjectionState projectionState))
            {
                projectionState=new CameraProjectionState(camera);
                s_ProjectionStates.Add(camera,projectionState);
            }

            // Reset時にEditorがclip値を再適用しても、一時near/farはその後に書き込みます。
            // 行列の明示代入で同期を代替すると巨大Scene Viewのnative cullingが破綻します。
            if(projectionState.UseAutomaticProjectionDuringOverride)
            {
                RestoreAutomaticProjection(camera, projectionState.UsePhysicalProperties);
                camera.nearClipPlane=near;
                camera.farClipPlane=far;
            }
            else
            {
                camera.nearClipPlane=near;
                camera.farClipPlane=far;
                camera.projectionMatrix=projection;
            }
            s_ProjectionOverridden.Add(camera);
        }

        /// <summary>
        /// clip値を同期しない経路です。物理投影は明示行列で一時的に失うモードも、
        /// 非物理カメラの外部が設定した明示行列も、<see cref="Restore"/>で元へ戻せるよう常に保存します。
        /// </summary>
        internal static void ApplyMatrixOnly(Camera camera,Matrix4x4 projection)
        {
            if (!s_ProjectionStates.ContainsKey(camera))
            {
                s_ProjectionStates.Add(camera, new CameraProjectionState(camera));
            }
            camera.projectionMatrix=projection;
            s_ProjectionOverridden.Add(camera);
        }

        /// <summary>
        /// Keep Unity's automatic physical projection for native shadow setup,
        /// while publishing the existing mapped depth row for raster consumers.
        /// A containing physical frustum preserves every existing bounds producer.
        /// Other projection shapes keep the established mapped-camera path.
        /// </summary>
        internal static bool TryUsePhysicalShadowProjection(Camera camera,out Vector4 splitProjection,
            float mainShadowDistance=0f)
        {
            splitProjection=Vector4.zero;
            if(camera==null||camera.orthographic||camera.stereoEnabled)
            {
                return false;
            }

            Matrix4x4 mappedProjection=camera.projectionMatrix;
            bool hadState=s_ProjectionStates.TryGetValue(camera,out CameraProjectionState state);
            if(!hadState)
            {
                state=new CameraProjectionState(camera);
            }
            if(!state.UseAutomaticProjectionDuringOverride)
            {
                return false;
            }

            float mappedNear=camera.nearClipPlane;
            float mappedFar=camera.farClipPlane;
            bool mappedPhysical=camera.usePhysicalProperties;
            bool mappedIsAutomatic=mappedPhysical||IsAutomaticProjection(camera,in mappedProjection);
            Matrix4x4 mappedCulling=camera.cullingMatrix;
            bool accepted=false;
            try
            {
                camera.nearClipPlane=state.NearClipPlane;
                RestoreAutomaticProjection(camera, state.UsePhysicalProperties);
                Matrix4x4 physicalProjection=camera.projectionMatrix;
                bool contractOk=RadialSplitProjectionContract.TryCreate(
                    in physicalProjection,in mappedProjection,out RadialSplitProjectionContract contract);
                bool containsMapped=contractOk &&
                    (contract.PhysicalFrustumContainsMappedFrustum||(mappedIsAutomatic&&state.NearClipPlane<=mappedNear));
                bool preserveMappedNearCulling=contractOk && !containsMapped &&
                    camera.cameraType==CameraType.Game && mappedIsAutomatic && !camera.cullingMatrix.Equals(mappedCulling) &&
                    state.NearClipPlane>mappedNear && state.FarClipPlane>=mappedFar;
                if(!contractOk||
                    !(containsMapped||preserveMappedNearCulling)||
                    !RadialSplitProjectionContract.TryGetGpuDepthRow(
                        in physicalProjection,in mappedProjection,out Vector4 depthRow)||
                    !RadialSplitProjectionContract.TryPackGpuDepthRow(
                        in depthRow,physicalRaster:true,out splitProjection))
                {
                    return false;
                }

                if(!hadState)
                {
                    s_ProjectionStates.Add(camera,state);
                }
                s_ProjectionOverridden.Add(camera);
                if(preserveMappedNearCulling)
                {
                    camera.cullingMatrix=mappedCulling;
                    s_ShadowCullingOverridden[camera]=mappedFar;
                }
                else
                {
                    PreserveAuthoredShadowFar(camera,in state,mainShadowDistance,mappedIsAutomatic);
                }
                accepted=true;
                return true;
            }
            finally
            {
                if(!accepted)
                {
                    camera.nearClipPlane=mappedNear;
                    camera.farClipPlane=mappedFar;
                    if (mappedIsAutomatic)
                    {
                        RestoreAutomaticProjection(camera, mappedPhysical);
                    }
                    else
                    {
                        camera.projectionMatrix=mappedProjection;
                    }
                    splitProjection=Vector4.zero;
                }
            }
        }

        private static void PreserveAuthoredShadowFar(Camera camera,in CameraProjectionState state,
            float mainShadowDistance,bool mappedIsAutomatic)
        {
            float mappedFar = camera.farClipPlane;
            if(camera.cameraType!=CameraType.Game||state.UsePhysicalProperties||!mappedIsAutomatic||
                mainShadowDistance<=0f||mappedFar==state.FarClipPlane)
            {
                return;
            }

            Matrix4x4 culling = camera.cullingMatrix;
            // 有限でない行列は比べても一致せず、代入するとUnityがエラーにします。
            if(!RadialObserverCulling.IsFinite(culling)) return;

            if(mappedFar<state.FarClipPlane)
            {
                // Unity の方向光シャドウ行列は Camera Far の値も使います。
                // Far を戻しても URP の影距離が延びない範囲では、拡張したカメラ属性と元のカリング行列を併用できます。
                if(mainShadowDistance>mappedFar) return;
            }
            else
            {
                // Forward+ の追加ライトは拡張した Camera Far を使ってクラスタへ割り当てられます。
                float effectiveShadowDistance = Mathf.Min(mainShadowDistance,mappedFar);
                if(effectiveShadowDistance<state.FarClipPlane) return;
                if(!OmniCameraRenderingPath.UsesForwardPerObjectLights(camera)&&
                    (effectiveShadowDistance!=state.FarClipPlane||
                     (RadialGlobalRenderSystem.TryGetPositionalLightFarRequirement(camera,out float lightFar)&&
                      lightFar>state.FarClipPlane))) return;
            }

            // Keep the native visibility matrix and the existing mapped GPU depth row. The
            // automatic camera projection used to fit directional shadows gets the authored far.
            camera.farClipPlane=state.FarClipPlane;
            // 自動カリングの積和は C# の行列積と丸めが異なり得る。クリップ面に追従しない外部行列は保持する。
            if(camera.cullingMatrix.Equals(culling))
            {
                camera.farClipPlane=mappedFar;
                return;
            }
            camera.cullingMatrix=culling;
            s_ShadowCullingOverridden[camera] = mappedFar;
        }

        /// <summary>Unity Terrain の物理描画に必要な自動カリングを、影用の上書きから戻します。</summary>
        internal static bool HasContainingCullingOverride(Camera camera)
        {
            return s_ShadowCullingOverridden.TryGetValue(camera, out float mappedFar) &&
                mappedFar >= camera.farClipPlane;
        }

        internal static bool TryUseAuthoredCullingForNativeTerrain(Camera camera)
        {
            if (!s_ShadowCullingOverridden.TryGetValue(camera, out float mappedFar) || mappedFar >= camera.farClipPlane)
                return false;

            // 影処理が既定のカリング行列を保持している場合だけ、元の Far まで物理 Terrain を収集します。
            // 対数深度行は既に別に保持されており、GPU の論理範囲は変わりません。
            camera.ResetCullingMatrix();
            s_ShadowCullingOverridden.Remove(camera);
            return true;
        }

        internal static bool TryUseNativeTerrainGraphCulling(
            Camera camera, float requiredDepth, float logicalFar, float mainShadowDistance)
        {
            if (!s_ProjectionStates.TryGetValue(camera, out CameraProjectionState state) ||
                !float.IsFinite(requiredDepth) || requiredDepth <= 0f)
                return false;

            // Terrain selects LOD and submits patches in physical space. Its fragment shader
            // clips to the logical sphere while the mapped GPU projection remains intact.
            float far = Mathf.Max(camera.farClipPlane, state.FarClipPlane, requiredDepth * 1.001f);
            // URP Terrain Graph's distant BaseMap uses the physical camera projection.
            // Keep that pass at the logical eye-depth limit as well.
            if (logicalFar > 0f)
                far = Mathf.Min(far, logicalFar);
            if (Mathf.Min(mainShadowDistance, far) != Mathf.Min(mainShadowDistance, state.FarClipPlane) ||
                !RadialProjectionContract.TryCondition(camera.nearClipPlane, ref far) ||
                far < requiredDepth ||
                (s_ShadowCullingOverridden.TryGetValue(camera, out float mappedFar) && far < mappedFar))
                return false;

            if (camera.farClipPlane != far)
                camera.farClipPlane = far;
            camera.ResetCullingMatrix();
            s_ShadowCullingOverridden.Remove(camera);
            return true;
        }

        /// <summary>一時投影を解除し、上書き前のnear/far/投影行列へ戻します。</summary>
        internal static void Restore(Camera camera)
        {
            if (!s_ProjectionOverridden.Remove(camera))
            {
                return;
            }

            if (camera != null)
            {
                if(s_ShadowCullingOverridden.Remove(camera))
                {
                    camera.ResetCullingMatrix();
                }
                if (s_ProjectionStates.TryGetValue(camera,out CameraProjectionState state))
                {
                    s_ProjectionStates.Remove(camera);
                    camera.nearClipPlane=state.NearClipPlane;
                    camera.farClipPlane=state.FarClipPlane;
                    if (state.RestoreAutomaticProjection)
                    {
                        RestoreAutomaticProjection(camera, state.UsePhysicalProperties);
                    }
                    else
                    {
                        // Game/Preview Cameraのcustom projectionは外部systemの正本なので保持します。
                        camera.projectionMatrix=state.ProjectionMatrix;
                    }
                }
                else
                {
                    camera.ResetProjectionMatrix();
                }
            }
            else
            {
                s_ShadowCullingOverridden.Remove(camera);
                s_ProjectionStates.Remove(camera);
            }
        }

        /// <summary>全Cameraの投影を復元し、破棄済みCameraに残る保存状態も解放します。</summary>
        internal static void RestoreAll()
        {
            if (s_ProjectionOverridden.Count > 0)
            {
                var projectionSnapshot = new List<Camera>(s_ProjectionOverridden);
                foreach (Camera cam in projectionSnapshot) Restore(cam);
            }

            // Cameraが破棄された後に辞書だけ残った場合も、ドメイン／Scene切替境界で回収します。
            s_ProjectionStates.Clear();
        }
    }
}
