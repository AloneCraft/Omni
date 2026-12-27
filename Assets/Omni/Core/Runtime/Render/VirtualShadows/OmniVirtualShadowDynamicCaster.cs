using System.Collections.Generic;
using UnityEngine;

namespace Omni{
    /// <summary>
    /// 仮想シャドウマップ(OmniVirtualShadowsFeature)へ「この物は動く・形が変わる」と知らせる部品。
    /// <para>
    /// 仮想シャドウマップは、描いたページを使い回す。動く物・形が変わる物の影は、その物の範囲に重なるページだけを描き直す必要がある。
    /// この部品を付けた物(と子)の、影を落とす Renderer の範囲が動いたら、前の範囲と今の範囲に重なるページが「古い」になり、すぐ描き直される。
    /// 位置は変わらないが中身が変わる物(メッシュを作り直した等)は、<see cref="MarkChanged"/> を呼ぶ。
    /// </para>
    /// 付けていない動く物の影は、順番の描き直し(Feature の「描き直すページの数」)で数秒遅れて追いつく。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("Omni/Rendering/Virtual Shadows Dynamic Caster")]
    public sealed class OmniVirtualShadowDynamicCaster:MonoBehaviour{
        private static readonly List<OmniVirtualShadowDynamicCaster> s_Active=new List<OmniVirtualShadowDynamicCaster>();
        /// <summary>有効な部品(Feature が毎フレーム見る)。</summary>
        internal static IReadOnlyList<OmniVirtualShadowDynamicCaster> Active=>s_Active;

        /// <summary>ページの格子の座標(カメラの Logical の位置に固定)での箱。</summary>
        internal struct LatticeBox{
            public ShadowVector3d Center,Extents;
            public bool Differs(in LatticeBox other,double tolerance){
                ShadowVector3d c=this.Center-other.Center,e=this.Extents-other.Extents;
                return System.Math.Abs(c.X)>tolerance||System.Math.Abs(c.Y)>tolerance||System.Math.Abs(c.Z)>tolerance||
                    System.Math.Abs(e.X)>tolerance||System.Math.Abs(e.Y)>tolerance||System.Math.Abs(e.Z)>tolerance;
            }
        }

        private Renderer[] renderers;
        internal ulong Revision { get; private set; }

        /// <summary>位置は同じでも、影の形が変わったことを知らせる(メッシュの作り直しなど)。次のフレームで描き直される。</summary>
        public void MarkChanged(){this.Revision++;}

        /// <summary>子の Renderer が増減したときに呼ぶ(有効になったときに 1 回集める)。</summary>
        public void RefreshRenderers(){this.renderers=this.GetComponentsInChildren<Renderer>(true);this.MarkChanged();}

        private void OnEnable(){
            this.RefreshRenderers();
            s_Active.Add(this);
        }

        private void OnDisable(){
            s_Active.Remove(this);
        }

        /// <summary>
        /// 有効な Renderer を合わせた範囲(Logical のワールド座標、m)。1 つも無ければ false。
        /// Renderer.localBounds は、描画の間 Radial がカリング用に広げることがあるので、Mesh の範囲を読む共通部品を使う。
        /// Renderer.bounds は使わない: Logical の物は Unity の Transform が巨大な値のままのことがあり(BRG が描く)、float では数十 m の誤差になる。
        /// Logical を使わない物は、RenderPose が Unity の Transform から同じ値を返す。
        /// 影を落とす設定(shadowCastingMode)は見ない(BRG が描く Renderer は、元の Renderer の設定が実際の描画と違うことがある)。
        /// </summary>
        internal bool TryGetWorldBox(out ShadowVector3d center,out ShadowVector3d extents, Camera comparisonCamera=null){
            center=default;extents=default;
            if(this.renderers==null){return false;}
            bool any=false;
            double minX=0,minY=0,minZ=0,maxX=0,maxY=0,maxZ=0;
            foreach(Renderer renderer in this.renderers){
                if(renderer==null||!renderer.enabled||!renderer.gameObject.activeInHierarchy){continue;}
                if(comparisonCamera!=null){
                    if((comparisonCamera.cullingMask&(1<<renderer.gameObject.layer))==0){continue;}
#if UNITY_EDITOR
                    ulong sceneMask=comparisonCamera.overrideSceneCullingMask;
                    if(sceneMask!=0&&(sceneMask&renderer.gameObject.sceneCullingMask)==0){continue;}
#endif
                }
                if(!Omni.Logical.RenderPose.TryResolve(renderer.transform,out Omni.Logical.RenderPose pose)||
                    !Omni.Bake.RadialBakeBounds.TryResolve(renderer,in pose,out Omni.Logical.Aabb box)||
                    !box.Center.Value.X.TryToDouble(out double cx)||!box.Center.Value.Y.TryToDouble(out double cy)||!box.Center.Value.Z.TryToDouble(out double cz)||
                    !box.Extents.X.TryToDouble(out double ex)||!box.Extents.Y.TryToDouble(out double ey)||!box.Extents.Z.TryToDouble(out double ez)){continue;}
                if(!any){minX=cx-ex;maxX=cx+ex;minY=cy-ey;maxY=cy+ey;minZ=cz-ez;maxZ=cz+ez;any=true;continue;}
                minX=System.Math.Min(minX,cx-ex);maxX=System.Math.Max(maxX,cx+ex);
                minY=System.Math.Min(minY,cy-ey);maxY=System.Math.Max(maxY,cy+ey);
                minZ=System.Math.Min(minZ,cz-ez);maxZ=System.Math.Max(maxZ,cz+ez);
            }
            if(!any){return false;}
            center=new ShadowVector3d((minX+maxX)*0.5,(minY+maxY)*0.5,(minZ+maxZ)*0.5);
            extents=new ShadowVector3d((maxX-minX)*0.5,(maxY-minY)*0.5,(maxZ-minZ)*0.5);
            return true;
        }
    }
}
