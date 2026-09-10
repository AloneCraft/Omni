using System;
using System.Text;
using Omni.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// Galaxyシーンが「なぜ映らないか」を切り分けるための事実を集めます。
    /// <para>
    /// 対数レンダリングでは、消える理由がカリング・マテリアル・安全域・カメラ姿勢の
    /// どれなのかで調査先がまったく変わります。推測で直す前に、どの経路にいるのかを
    /// 確定させるための出力です。
    /// </para>
    /// </summary>
    public static class GalaxyDiagnostics{
        /// <summary>
        /// シーンの状態を1つの文字列にまとめて返します。
        /// </summary>
        public static string Describe(){
            var builder=new StringBuilder();

            if(!EditorSceneManager.GetActiveScene().path.Equals(GalaxySceneBuilder.ScenePath,StringComparison.Ordinal)){
                EditorSceneManager.OpenScene(GalaxySceneBuilder.ScenePath,OpenSceneMode.Single);
            }

            builder.AppendLine($"scene={EditorSceneManager.GetActiveScene().path}");

            Material skybox=RenderSettings.skybox;
            if(skybox==null){
                builder.AppendLine("skybox=NULL (デフォルトのスカイボックスが使われます)");
            }else{
                builder.AppendLine($"skybox={skybox.name} shader={skybox.shader.name} mainTex={DescribeTexture(skybox,"_MainTex")}");
            }

            builder.AppendLine($"ambient={RenderSettings.ambientLight} mode={RenderSettings.ambientMode}");

            Camera camera=Camera.main;
            if(camera==null){
                builder.AppendLine("camera=NULL");
            }else{
                builder.AppendLine($"camera={camera.name} fov={camera.fieldOfView:0.0} near={camera.nearClipPlane} far={camera.farClipPlane} ortho={camera.orthographic} clear={camera.clearFlags}");


                RadialCamera radial=camera.GetComponent<RadialCamera>();
                if(radial==null){
                    builder.AppendLine("RadialCamera=NULL (対数ワープが効きません)");
                }else{
                    builder.AppendLine($"RadialCamera: enabled={radial.enabled} mode={radial.mode} linearRadius={radial.linearRadius} autoScale={radial.autoRadialScale} nearClip={radial.EffectiveNearClip} farClip={radial.EffectiveFarClip} log2ViewScale={radial.EffectiveLog2ViewScale:0.###}");
                }

                Omni.Logical.OmniNearClip logicalNear;
                if(Omni.Logical.OmniCullingDebug.TryGetPendingNearClip(camera,out logicalNear)||
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameNearClip(camera,out logicalNear)){
                    builder.AppendLine(
                        $"lastFrame.logicalNear: resolved={logicalNear.Resolved} " +
                        $"renderNear={logicalNear.RenderNear:R} cameraNear={logicalNear.CameraNear:R} " +
                        $"exact={logicalNear.HardwarePlaneMatches}");
                }

                Omni.Logical.OmniProjectionClip projectionClip;
                if(Omni.Logical.OmniCullingDebug.TryGetPendingProjectionClip(camera,out projectionClip)||
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameProjectionClip(camera,out projectionClip)){
                    builder.AppendLine(
                        $"lastFrame.projection: neededFar={projectionClip.NeededFar:R} " +
                        $"inputFar={projectionClip.InputFar:R} appliedFar={projectionClip.AppliedFar:R} " +
                        $"overridden={projectionClip.Overridden}");
                }

                Omni.Logical.Transform cameraPose=camera.GetComponent<Omni.Logical.Transform>();
                if(cameraPose==null){
                    builder.AppendLine("camera.LogicalTransform=NULL");
                }else{
                    if(cameraPose.TryGetWorldTrs(out Omni.Logical.Position3 position,out Omni.Logical.Quaternion _,out Omni.Logical.Vector3 _)){
                        builder.AppendLine($"camera.logicalPos={position}");
                    }else{
                        builder.AppendLine("camera.logicalPos=解決できません");
                    }
                }
            }

            var registry=UnityEngine.Object.FindAnyObjectByType<GalaxyBodyRegistry>();
            if(registry==null){
                builder.AppendLine("GalaxyBodyRegistry=NULL");
            }else{
                builder.AppendLine($"registry.bindingCount={registry.BindingCount}");
                builder.AppendLine("--- 解決テスト ---");
                DescribeResolution(registry,builder);
                builder.AppendLine("--- bodies ---");
                DescribeBodies(registry,builder);
            }

            var director=UnityEngine.Object.FindAnyObjectByType<GalaxyDirector>();
            builder.AppendLine("--- radial camera targets ---");
            DescribeRadialTargets(builder);
            if(director==null){
                builder.AppendLine("GalaxyDirector=NULL");
            }else{
                string showName="NULL";
                if(director.Show!=null){
                    showName=director.Show.DisplayName;
                }

                builder.AppendLine($"director.show={showName} total={director.TotalDurationSeconds:0.0}s");
            }

            return builder.ToString().TrimEnd();
        }

        /// <summary>CameraごとのMPB対象を列挙し、BRG所有Meshの混入を診断します。</summary>
        private static void DescribeRadialTargets(StringBuilder builder){
            var targets=RadialGlobalRenderSystem.Targets;
            builder.AppendLine($"radialTargetCount={targets.Count}");
            for(int i=0;i<targets.Count;i++){
                Renderer renderer=targets[i];
                if(renderer==null){
                    builder.AppendLine($"[{i}] NULL");
                    continue;
                }

                builder.AppendLine(
                    $"[{i}] type={renderer.GetType().Name} path={GetPath(renderer.transform)} " +
                    $"forceOff={renderer.forceRenderingOff} " +
                    $"warpExcluded={RadialGlobalRenderSystem.IsWarpExcluded(renderer)}");
            }
        }

        private static string GetPath(Transform transform){
            string path=transform!=null?transform.name:"NULL";
            while(transform!=null&&transform.parent!=null){
                transform=transform.parent;
                path=transform.name+"/"+path;
            }

            return path;
        }

        /// <summary>
        /// Standardショーの各ショットについて、対象天体を実際に引けるかを試します。
        /// 引けない場合はどの段階で失敗したかを出します。
        /// </summary>
        private static void DescribeResolution(GalaxyBodyRegistry registry,StringBuilder builder){
            var show=AssetDatabase.LoadAssetAtPath<GalaxyShowDefinition>(GalaxyShowAssetBuilder.StandardPath);
            if(show==null){
                builder.AppendLine("Standardショー定義が見つかりません");
                return;
            }

            GalaxyShot[] shots=show.Shots;
            for(int i=0;i<shots.Length;i++){
                // 無効な島の天体は姿勢を解決できないため、Directorと同じ順序で有効化してから試します。
                registry.SetActiveIsland(shots[i].TargetIsland);
                bool resolved=registry.TryGetBodyWorldPosition(shots[i].TargetIsland,shots[i].TargetBody,out Omni.Logical.Position3 position,out GalaxyBodyInfo info,out string reason);
                if(resolved){
                    builder.AppendLine($"shot{i} {shots[i].TargetIsland}/{shots[i].TargetBody} OK pos={position} r={info.RadiusMeters}");
                }else{
                    builder.AppendLine($"shot{i} {shots[i].TargetIsland}/{shots[i].TargetBody} NG {reason}");
                }
            }
        }

        /// <summary>各天体のRenderer・マテリアル・論理姿勢を列挙します。</summary>
        private static void DescribeBodies(GalaxyBodyRegistry registry,StringBuilder builder){
            MeshRenderer[] renderers=UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude);
            builder.AppendLine($"meshRendererCount={renderers.Length}");

            int described=0;
            for(int i=0;i<renderers.Length&&described<6;i++){
                MeshRenderer renderer=renderers[i];
                Transform parent=renderer.transform.parent;
                string island="(none)";
                if(parent!=null){
                    island=parent.name;
                }

                string shaderName="NULL";
                bool hasRadialFlag=false;
                Material material=renderer.sharedMaterial;
                if(material!=null){
                    shaderName=material.shader.name;
                    hasRadialFlag=material.HasProperty("_RadialGlobal_UseRadialTransform");
                }

                var logical=renderer.GetComponent<Omni.Logical.Transform>();
                string logicalText="(no LogicalTransform)";
                if(logical!=null&&logical.TryGetWorldTrs(out Omni.Logical.Position3 position,out Omni.Logical.Quaternion _,out Omni.Logical.Vector3 scale)){
                    logicalText=$"pos={position} scale={scale}";
                }

                builder.AppendLine($"[{island}/{renderer.name}] enabled={renderer.enabled} forceOff={renderer.forceRenderingOff} warpExcluded={RadialGlobalRenderSystem.IsWarpExcluded(renderer)} shader={shaderName} radialProp={hasRadialFlag}");
                builder.AppendLine($"    {logicalText}（Unity Transformの有限proxy座標は診断値に使わない）");
                described++;
            }
        }

        /// <summary>マテリアルのテクスチャ参照を短く説明します。</summary>
        private static string DescribeTexture(Material material,string propertyName){
            if(!material.HasProperty(propertyName)){
                return "(プロパティ無し)";
            }

            Texture texture=material.GetTexture(propertyName);
            if(texture==null){
                return "NULL";
            }

            return $"{texture.name}({texture.width}x{texture.height})";
        }
    }
}
