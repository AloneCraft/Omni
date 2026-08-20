using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>画面中央Rayが最初に捉えた表面の情報です。</summary>
    /// <remarks>
    /// 段階2のSurface Anchor（<see cref="SurfaceAnchor"/>）が必要とする項目を最初から揃えて
    /// います。Anchor確定時に同じ走査をやり直さずに済むためです。ただしこの構造体は
    /// 1フレーム限りの一時値で、<see cref="Owner"/>を保持し続けてはいけません
    /// （Anchorは値のコピーだけを持つ契約です。<see cref="SurfaceAnchor"/>のdoc参照）。
    /// </remarks>
    internal readonly struct SurfaceHit
    {
        /// <summary>表面を捉えたかどうかです。</summary>
        internal readonly bool IsValid;

        /// <summary>視点から表面までの論理距離（メートル）です。</summary>
        internal readonly double Distance;

        /// <summary>表面の外向き法線です。<see cref="HasNormal"/>がfalseなら未定義です。</summary>
        internal readonly double3 Normal;

        /// <summary>法線が得られたかどうかです。</summary>
        internal readonly bool HasNormal;

        /// <summary>表示用の対象名です。</summary>
        internal readonly string TargetName;

        /// <summary>
        /// 距離が論理AABBの近似で求められたかどうかです。
        /// </summary>
        /// <remarks>
        /// 三角形の厳密な交差ではなく近似へ落ちるのは、頂点数が予算を超えた場合、
        /// Meshを持たない対象の場合、比較モード（ワープ中心が視点と異なるため画面上の
        /// 直線が論理空間で曲線になる）の場合です。
        /// </remarks>
        internal readonly bool IsApproximate;

        /// <summary>当たった対象です。フレームを跨いで保持しないでください。</summary>
        internal readonly GameObject Owner;

        internal SurfaceHit(
            double distance,in double3 normal,bool hasNormal,string targetName,
            bool isApproximate,GameObject owner)
        {
            this.IsValid=true;
            this.Distance=distance;
            this.Normal=normal;
            this.HasNormal=hasNormal;
            this.TargetName=targetName;
            this.IsApproximate=isApproximate;
            this.Owner=owner;
        }

        /// <summary>何も捉えていない状態です。</summary>
        internal static SurfaceHit None => default;
    }

    /// <summary>
    /// Scene Viewの画面中央から論理空間へRayを飛ばし、最初に当たる表面を求めます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>Physics.Raycast</c>は使えません。</b>Omniの論理オブジェクトはColliderを持たず、
    /// 持っていても<c>LogicalRenderProxyRegistry.AcquireColliders</c>が安全域外の対象の
    /// Colliderを<c>enabled=false</c>にします。さらにTransformが中立化された対象では
    /// Colliderは原点に潰れています。
    /// </para>
    /// <para>
    /// <b><c>Renderer.bounds</c>も使えません。</b>安全域外では
    /// <c>LogicalRenderProxyRegistry</c>が<c>localBounds</c>を「カメラ中心・半径8mの箱」へ
    /// 差し替えるためです。論理的に正しいAABBはMeshアセットのローカルBoundsを
    /// <c>LogicalRenderPose</c>の基底で変換して作ります。
    /// </para>
    /// <para>
    /// <b>ワープは方向を保存します。</b><c>RadialWarp</c>は
    /// <c>camPos + direction * mappedDist</c>という純粋な放射写像なので、
    /// ワープ中心が視点と一致している限り、画面上の直線は論理空間でも直線です。
    /// したがってRayの方向は<c>camera.transform.forward</c>をそのまま使えて、
    /// 歪むのは距離だけです。<b>例外は比較モード</b>で、ワープ中心が視点と異なるため
    /// 画面上の直線が論理空間では曲線になります。この場合は近似へ落とし
    /// <see cref="SurfaceHit.IsApproximate"/>を立てます。
    /// </para>
    /// <para>
    /// <b>探索は近い順の早期打ち切りです。</b>全対象の全三角形を毎フレーム走査するのは
    /// 現実的ではありません。まず論理AABBとの交差距離で候補を集めて近い順に並べ、
    /// 厳密な交差が得られた時点で「次の候補のAABB進入距離」より近ければ打ち切ります。
    /// 通常は1オブジェクトしか三角形判定に掛かりません。
    /// </para>
    /// </remarks>
    internal static class OmniSurfaceRaycast
    {
        /// <summary>
        /// 1対象あたりの頂点数の上限です。
        /// </summary>
        /// <remarks>
        /// <c>OmniSelectionOutline</c>および<c>LogicalLinearReferenceMeshRenderer</c>の
        /// 同名定数と同値・同意味です。超える対象は論理AABBの近似距離へフォールバックします
        /// （除外はしません。足掛かりが消えるとNavigation Scaleが不定になるためです）。
        /// </remarks>
        private const int MaxVerticesPerObject=20000;

        /// <summary>1フレームあたりに三角形判定へ掛ける頂点数の上限です。</summary>
        private const int MaxVerticesPerFrame=150000;

        private readonly struct Candidate
        {
            internal readonly Renderer Target;
            internal readonly double Entry;
            internal readonly double3 Relative;
            internal readonly double3x3 Basis;

            internal Candidate(
                Renderer target,double entry,in double3 relative,in double3x3 basis)
            {
                this.Target=target;
                this.Entry=entry;
                this.Relative=relative;
                this.Basis=basis;
            }
        }

        private static readonly List<Candidate> Candidates=new();

        /// <summary>
        /// このScene Viewの画面中央が捉えている表面を求めます。
        /// </summary>
        /// <remarks>
        /// Orthographicでは呼ばないでください。仕様上、直交投影のNavigation Scaleは
        /// 表面距離ではなく<c>orthographicSize</c>基準です。
        /// </remarks>
        internal static bool TryRaycastCentre(
            SceneView sceneView,OmniViewState viewState,out SurfaceHit hit)
        {
            hit=SurfaceHit.None;
            if(sceneView==null||sceneView.camera==null||sceneView.camera.orthographic)
            {
                return false;
            }

            if(!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    sceneView,out LogicalPosition3 logicalCamera))
            {
                return false;
            }

            Vector3 forward=sceneView.camera.transform.forward;
            double3 direction=new double3(forward.x,forward.y,forward.z);
            if(!math.all(math.isfinite(direction))||math.lengthsq(direction)<=0.0)
            {
                return false;
            }

            direction=math.normalize(direction);

            // 比較モードはワープ中心が視点と異なり、画面上の直線が論理空間で曲線になります。
            // 厳密な交差を計算しても「画面中央に見えているもの」とは一致しないので、
            // 近似であることを明示して返します。
            bool comparisonMode=viewState!=null&&viewState.ComparisonMode;

            CollectCandidates(sceneView,logicalCamera,direction);
            if(Candidates.Count==0)
            {
                return false;
            }

            Candidates.Sort(CompareByEntry);
            return TryResolveNearest(direction,comparisonMode,out hit);
        }

        /// <remarks>
        /// 姿勢の解決には<see cref="RadialGlobalRenderSystem.TryResolveLogicalRenderPose"/>を
        /// 使います。<c>LogicalRenderPose.TryResolve</c>を直接呼ぶと
        /// <see cref="ILogicalRenderPoseProvider"/>（球のTMPラベルを画面へ向けるビルボード等）を
        /// 無視してしまい、実際に描画されている位置とは無関係な姿勢で交差判定することになります。
        /// 安全域外の巨大な球ではUnity Transformが中立化されているため、この不一致が
        /// カメラ直近（ナノメートル級）の見かけの候補を生み、Navigation Scaleを異常な極小値へ
        /// 引きずり込む不具合として実機で確認されました。実際の描画と同じ経路を使うことで
        /// 「見えているものに当たる」を保証します。
        /// </remarks>
        private static void CollectCandidates(
            SceneView sceneView,in LogicalPosition3 logicalCamera,in double3 direction)
        {
            Candidates.Clear();

            SceneViewLogicalRenderContext context=
                SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera);

            IReadOnlyList<Renderer> targets=RadialGlobalRenderSystem.Targets;
            for(int i=0;i<targets.Count;i++)
            {
                Renderer target=targets[i];
                if(target==null)
                {
                    continue;
                }

                if(!LogicalRenderProxyRegistry.TryGetLocalBounds(target,out Bounds localBounds))
                {
                    continue;
                }

                if(!RadialGlobalRenderSystem.TryResolveLogicalRenderPose(
                        target,sceneView.camera,in context,out LogicalRenderPose pose)||
                    !pose.TryGetRelative(logicalCamera,out double3 relative))
                {
                    continue;
                }

                double3x3 basis=pose.Basis;
                if(!OmniSurfaceRaycastMath.TryTransformLocalBounds(
                        basis,relative,localBounds,out double3 minimum,out double3 maximum))
                {
                    continue;
                }

                if(!OmniSurfaceRaycastMath.TryIntersectBounds(
                        double3.zero,direction,minimum,maximum,out double entry))
                {
                    continue;
                }

                Candidates.Add(new Candidate(target,entry,relative,basis));
            }
        }

        private static bool TryResolveNearest(
            in double3 direction,bool comparisonMode,out SurfaceHit hit)
        {
            hit=SurfaceHit.None;
            double bestDistance=double.PositiveInfinity;
            double3 bestNormal=double3.zero;
            bool bestHasNormal=false;
            bool bestApproximate=false;
            GameObject bestOwner=null;
            int spentVertices=0;

            for(int i=0;i<Candidates.Count;i++)
            {
                Candidate candidate=Candidates[i];

                // Entryの昇順に並べてあるので、確定済みの交点より手前から始まらない候補は
                // 以降すべて同じです。ここで打ち切れば通常は1オブジェクトしか三角形判定に
                // 掛かりません。
                if(candidate.Entry>=bestDistance)
                {
                    break;
                }

                double distance;
                double3 normal=double3.zero;
                bool hasNormal=false;
                bool approximate;

                if(TryGetTriangleBudget(
                        candidate,comparisonMode,spentVertices,
                        out Vector3[] vertices,out int[] triangles))
                {
                    spentVertices+=vertices.Length;
                    if(!TryIntersectMesh(
                            direction,candidate,vertices,triangles,
                            out distance,out normal))
                    {
                        // AABBには入っていても実体には当たっていません。近似距離で拾うと
                        // 的外れなスケールになるので、この候補は捨てます。
                        continue;
                    }

                    hasNormal=true;
                    approximate=false;
                }
                else
                {
                    // 厳密判定を掛けられない対象（比較モード・Mesh無し・頂点予算超過）は
                    // 論理AABBへの進入距離で代用します。除外はしません。足掛かりが消えると
                    // Navigation Scaleが不定になるためです。
                    distance=candidate.Entry;
                    approximate=true;
                }

                if(!(distance>0.0)||!double.IsFinite(distance)||distance>=bestDistance)
                {
                    continue;
                }

                bestDistance=distance;
                bestNormal=normal;
                bestHasNormal=hasNormal;
                bestApproximate=approximate;
                bestOwner=candidate.Target.gameObject;
            }

            if(bestOwner==null||!double.IsFinite(bestDistance))
            {
                return false;
            }

            hit=new SurfaceHit(
                bestDistance,bestNormal,bestHasNormal,bestOwner.name,
                bestApproximate,bestOwner);
            return true;
        }

        /// <summary>
        /// この候補へ厳密な三角形判定を掛けてよいか判定し、掛けるなら頂点配列を返します。
        /// </summary>
        /// <remarks>
        /// 比較モードではワープ中心が視点と異なり、画面上の直線が論理空間では曲線になります。
        /// 厳密に交差を解いても「画面中央に見えているもの」とは一致しないので、
        /// 計算する意味がありません。
        /// </remarks>
        private static bool TryGetTriangleBudget(
            in Candidate candidate,bool comparisonMode,int spentVertices,
            out Vector3[] vertices,out int[] triangles)
        {
            vertices=null;
            triangles=null;
            if(comparisonMode)
            {
                return false;
            }

            if(!TryGetMesh(candidate.Target,out Mesh mesh)||
                !OmniMeshDataCache.TryGetData(mesh,out vertices,out triangles))
            {
                return false;
            }

            if(vertices.Length>MaxVerticesPerObject||
                spentVertices+vertices.Length>MaxVerticesPerFrame)
            {
                vertices=null;
                triangles=null;
                return false;
            }

            return true;
        }

        private static bool TryIntersectMesh(
            in double3 direction,in Candidate candidate,
            Vector3[] vertices,int[] triangles,out double distance,out double3 normal)
        {
            distance=double.PositiveInfinity;
            normal=double3.zero;
            bool found=false;

            for(int t=0;t+2<triangles.Length;t+=3)
            {
                int i0=triangles[t];
                int i1=triangles[t+1];
                int i2=triangles[t+2];
                if(i0<0||i1<0||i2<0||
                    i0>=vertices.Length||i1>=vertices.Length||i2>=vertices.Length)
                {
                    continue;
                }

                double3 a=OmniSurfaceRaycastMath.ToCameraRelative(
                    candidate.Basis,candidate.Relative,vertices[i0]);
                double3 b=OmniSurfaceRaycastMath.ToCameraRelative(
                    candidate.Basis,candidate.Relative,vertices[i1]);
                double3 c=OmniSurfaceRaycastMath.ToCameraRelative(
                    candidate.Basis,candidate.Relative,vertices[i2]);

                if(OmniSurfaceRaycastMath.TryIntersectTriangle(
                        double3.zero,direction,a,b,c,
                        out double hitDistance,out double3 hitNormal)&&
                    hitDistance<distance)
                {
                    distance=hitDistance;
                    normal=hitNormal;
                    found=true;
                }
            }

            return found;
        }

        private static bool TryGetMesh(Renderer renderer,out Mesh mesh)
        {
            mesh=null;
            if(renderer==null)
            {
                return false;
            }

            if(renderer is SkinnedMeshRenderer skinned)
            {
                mesh=skinned.sharedMesh;
                return mesh!=null;
            }

            if(renderer.TryGetComponent(out MeshFilter filter))
            {
                mesh=filter.sharedMesh;
                return mesh!=null;
            }

            return false;
        }

        private static int CompareByEntry(Candidate left,Candidate right)
        {
            return left.Entry.CompareTo(right.Entry);
        }
    }
}
