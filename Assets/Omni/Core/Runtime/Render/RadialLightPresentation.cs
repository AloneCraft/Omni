using System.Collections.Generic;
using UnityEngine;

namespace Omni{
    /// <summary>
    /// 原点から遠い Logical の場所にある Point／Spot Light を、描く Camera ごとに「Camera の近くの位置」へ置きます。
    /// <para>
    /// URP は光の位置を Unity の Transform（float）から作ります。安全域（<see cref="Omni.Logical.PhysicalSafety.Limit"/>）の外では、
    /// Unity の Transform は float へ丸めた絶対位置（例: 3.2×10⁸ m では 32 m 刻み）なので、光の位置と範囲の判定が崩れます。
    /// 照らされる側の位置は「Logical の Camera 相対位置 + Camera の Unity 位置」（<c>OmniRadialShadowPhysicalPosition</c>）で
    /// 作るので、光も同じ決まりで「Camera の Unity 位置 + 光と Camera の Logical の差」へ置きます。
    /// </para>
    /// <para>
    /// 置き方: 光から上へたどった、安全域の外にある <see cref="Omni.Logical.Transform"/> の節を浅い順に、所有権つきの代理
    /// （<see cref="Omni.Logical.Transform.TryAcquirePresentationPlaceholder"/>）で置き直します。祖先が近くへ来るので、
    /// その下の小さな相対位置（Logical を持たない子の光など）は精度を保ちます。代理は world の倍率を 1 にするので、
    /// Logical を持たない光は最後に world 位置を直接合わせ、描き終わったら元の local 位置へ戻します。
    /// 安全域の内側の節は書き換えません（Unity の Transform が実値で、Editor の取り込みと衝突するため）。
    /// </para>
    /// <para>設計: Docs/refactoring-designs/20261113-1642-logical-far-lights.md（段階 1）。</para>
    /// </summary>
    internal static class RadialLightPresentation{
        private static readonly object s_Owner=new();
        private static readonly HashSet<Omni.Logical.Transform> s_Owned=new();
        private static readonly List<Omni.Logical.Transform> s_Nodes=new();
        private static readonly List<Light> s_Targets=new();
        private static readonly List<(Transform transform,Vector3 localPosition)> s_MovedLights=new();
        private static int s_ContextDepth;

        /// <summary>光の world 位置を直接合わせるときの許容差（m）。</summary>
        internal const float LightPositionTolerance=0.001f;

        internal static void BeginContext(){
            s_ContextDepth++;
        }

        internal static void EndContext(){
            if(s_ContextDepth>0){
                s_ContextDepth--;
            }
            RestoreOutsideContext();
        }

        internal static void RestoreOutsideContext(){
            if(s_ContextDepth==0){
                ReleaseAll();
            }
        }

        /// <summary>
        /// <paramref name="camera"/> の描画のために、<paramref name="lights"/> のうち遠い場所の Point／Spot を置きます。
        /// Camera の元の位置（<see cref="RadialCameraPhysicalOrigin"/>）を決めた後、culling の前に呼びます。
        /// 置けない Camera（Radial でない、Logical の位置が無い）では、前の Camera のために置いた代理を解放します。
        /// </summary>
        internal static void Prepare(Camera camera,IReadOnlyList<Light> lights){
            RestoreMovedLights();
            if(camera==null||lights==null||lights.Count==0||
                !camera.TryGetComponent(out RadialCamera radial)||!radial.enabled||
                !Omni.Logical.RenderPose.TryResolve(camera.transform,out Omni.Logical.RenderPose cameraPose)||
                !cameraPose.PrecisionGuaranteed){
                ReleasePlaceholders();
                return;
            }

            CollectTargets(lights);
            if(s_Targets.Count==0){
                ReleasePlaceholders();
                return;
            }

            // Camera の祖先を動かすことがあるので、元の位置は Camera の代理を確定させてから読みます。
            Vector3 origin=camera.transform.position;
            PlaceNodes(in cameraPose,origin);
            // 祖先を動かした後で Camera の代理を置き直す（Camera が光と同じ枠の子のとき）。
            RadialCameraPhysicalOrigin.Prepare(camera);
            origin=camera.transform.position;
            PlaceLights(in cameraPose,origin);
        }

        private static void CollectTargets(IReadOnlyList<Light> lights){
            s_Targets.Clear();
            s_Nodes.Clear();
            for(int i=0;i<lights.Count;i++){
                Light light=lights[i];
                if(light==null||!light.enabled||!light.gameObject.activeInHierarchy||
                    light.type!=LightType.Point&&light.type!=LightType.Spot){
                    continue;
                }

                bool far=false;
                for(Transform t=light.transform;t!=null;t=t.parent){
                    if(t.TryGetComponent(out Omni.Logical.Transform logical)&&logical.IsPoseNeutralizedForFiniteProxy){
                        far=true;
                        if(!s_Nodes.Contains(logical)){
                            s_Nodes.Add(logical);
                        }
                    }
                }
                if(far){
                    s_Targets.Add(light);
                }
            }
            s_Nodes.Sort((a,b)=>Depth(a.transform).CompareTo(Depth(b.transform)));
        }

        private static void PlaceNodes(in Omni.Logical.RenderPose cameraPose,Vector3 origin){
            // 今回の Camera で使わない節の代理は外す。
            s_Owned.RemoveWhere(owned=>{
                if(owned!=null&&s_Nodes.Contains(owned)) return false;
                if(owned!=null) owned.TryReleasePresentationPlaceholder(s_Owner);
                return true;
            });

            for(int i=0;i<s_Nodes.Count;i++){
                Omni.Logical.Transform node=s_Nodes[i];
                if(!TryGetPresentationPosition(node.transform,in cameraPose,origin,out Vector3 position)){
                    continue;
                }
                // 影の caster の代理など、別の持ち主が同じ式で置いている節はそのまま使います。
                if(node.TryAcquirePresentationPlaceholder(s_Owner,position)){
                    s_Owned.Add(node);
                }
            }
        }

        private static void PlaceLights(in Omni.Logical.RenderPose cameraPose,Vector3 origin){
            for(int i=0;i<s_Targets.Count;i++){
                Light light=s_Targets[i];
                if(light.TryGetComponent(out Omni.Logical.Transform _)){
                    // 光自身が Logical を持つなら、節として置いた代理が光の位置です。
                    continue;
                }
                if(!TryGetPresentationPosition(light.transform,in cameraPose,origin,out Vector3 position)){
                    continue;
                }
                Transform transform=light.transform;
                if((transform.position-position).sqrMagnitude<=LightPositionTolerance*LightPositionTolerance){
                    continue;
                }
                s_MovedLights.Add((transform,transform.localPosition));
                transform.position=position;
            }
        }

        /// <summary>対象の Logical の位置を、Camera の Unity 位置 + Camera との Logical の差（float）にします。</summary>
        internal static bool TryGetPresentationPosition(
            Transform target,in Omni.Logical.RenderPose cameraPose,Vector3 origin,out Vector3 position){
            position=default;
            if(!Omni.Logical.RenderPose.TryResolve(target,out Omni.Logical.RenderPose pose)||!pose.PrecisionGuaranteed||
                !Omni.Logical.Position3.TryDifference(pose.Position,cameraPose.Position,out Omni.Logical.Vector3 relative)||
                !relative.TryToFloat3(out Unity.Mathematics.float3 finite)){
                return false;
            }
            position=origin+new Vector3(finite.x,finite.y,finite.z);
            return float.IsFinite(position.x)&&float.IsFinite(position.y)&&float.IsFinite(position.z);
        }

        private static int Depth(Transform transform){
            int depth=0;
            for(Transform t=transform.parent;t!=null;t=t.parent){
                depth++;
            }
            return depth;
        }

        private static void RestoreMovedLights(){
            for(int i=s_MovedLights.Count-1;i>=0;i--){
                (Transform transform,Vector3 localPosition)=s_MovedLights[i];
                if(transform!=null){
                    transform.localPosition=localPosition;
                }
            }
            s_MovedLights.Clear();
        }

        private static void ReleasePlaceholders(){
            foreach(Omni.Logical.Transform logical in s_Owned){
                if(logical!=null){
                    logical.TryReleasePresentationPlaceholder(s_Owner);
                }
            }
            s_Owned.Clear();
        }

        /// <summary>置いた代理と、直接動かした光の位置をすべて元へ戻します。</summary>
        internal static void ReleaseAll(){
            // 光は祖先を戻す前に戻す（local 位置で記録しているので順番によらないが、子から戻すと読みやすい）。
            RestoreMovedLights();
            ReleasePlaceholders();
            s_Targets.Clear();
            s_Nodes.Clear();
        }

        internal static void ClearAll(){
            ReleaseAll();
            s_ContextDepth=0;
        }
    }
}
