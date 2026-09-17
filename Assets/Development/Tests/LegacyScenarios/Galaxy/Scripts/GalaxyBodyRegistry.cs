using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Diagnostics;

using UnityEngine;

namespace Omni.Galaxy{
    /// <summary>
    /// シーンに配置された1天体への参照です。島の名前と天体キーの組で一意に引けます。
    /// </summary>
    [Serializable]
    public struct GalaxyBodyBinding{
        /// <summary>属する島の名前（"Lineup" / "Pair_MoonEarth" など）。</summary>
        public string Island;

        /// <summary>天体キー（<see cref="GalaxyBodyCatalog"/> のキー）。</summary>
        public string BodyKey;

        /// <summary>天体本体のLogicalTransform。</summary>
        public Omni.Logical.Transform Body;
    }

    /// <summary>
    /// シーン上の全天体を島×天体キーで引けるようにし、自転アニメーションを適用します。
    /// <para>
    /// 自転も<see cref="GalaxyDirector"/>と同じく時刻の純関数です（前フレームからの
    /// 差分を積むのではなく、時刻から角度を直接求めます）。シークしても破綻せず、
    /// 録画のたびに同じ絵になります。
    /// </para>
    /// シーン: Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity の "Galaxy Director" に付きます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GalaxyBodyRegistry:MonoBehaviour{
        [SerializeField]private GalaxyBodyBinding[] m_Bindings=new GalaxyBodyBinding[0];
        [SerializeField]private Transform[] m_IslandRoots=new Transform[0];

        private Dictionary<LookupKey,int> m_Lookup;
        private string m_ActiveIsland;
        private int m_ActiveIslandRootIndex=-1;

        private readonly struct LookupKey:IEquatable<LookupKey>{
            private readonly string m_Island;
            private readonly string m_BodyKey;

            public LookupKey(string island,string bodyKey){
                this.m_Island=island;
                this.m_BodyKey=bodyKey;
            }

            public bool Equals(LookupKey other){
                return string.Equals(this.m_Island,other.m_Island,StringComparison.Ordinal)&&
                    string.Equals(this.m_BodyKey,other.m_BodyKey,StringComparison.Ordinal);
            }

            public override bool Equals(object obj){
                return obj is LookupKey other&&this.Equals(other);
            }

            public override int GetHashCode(){
                unchecked{
                    int islandHash=this.m_Island==null
                        ? 0
                        : StringComparer.Ordinal.GetHashCode(this.m_Island);
                    int bodyHash=this.m_BodyKey==null
                        ? 0
                        : StringComparer.Ordinal.GetHashCode(this.m_BodyKey);
                    return (islandHash*397)^bodyHash;
                }
            }
        }

        /// <summary>
        /// 配置済みの天体を登録します。GalaxySceneBuilderから呼びます。
        /// </summary>
        /// <param name="bindings">島・天体キー・実体の対応表。</param>
        public void Configure(GalaxyBodyBinding[] bindings,Transform[] islandRoots){
            this.m_Bindings=bindings;
            this.m_IslandRoots=islandRoots;
            this.m_Lookup=null;
            this.m_ActiveIsland=null;
            this.m_ActiveIslandRootIndex=-1;
        }

        /// <summary>
        /// 指定した島だけを有効にし、他の島は無効にします。
        /// <para>
        /// 対数レンダリングでは遠くの物体も潰れずに見えるため、島を離して置くだけでは
        /// 背景に別の島が映り込みます。島間の絶対座標をfinite proxyの基準にせず、
        /// 間隔ではなく有効/無効で切り分けています。
        /// </para>
        /// </summary>
        /// <param name="island">有効にする島の名前。</param>
        public void SetActiveIsland(string island){
            if(this.m_IslandRoots==null){
                this.m_ActiveIsland=island;
                this.m_ActiveIslandRootIndex=-1;
                return;
            }

            bool islandChanged=
                !string.Equals(this.m_ActiveIsland,island,StringComparison.Ordinal);
            if(islandChanged){
                this.m_ActiveIsland=island;
                this.m_ActiveIslandRootIndex=this.FindIslandRootIndex(island);
            }else if(this.IsActiveIslandStateConsistent()){
                return;
            }

            for(int i=0;i<this.m_IslandRoots.Length;i++){
                Transform root=this.m_IslandRoots[i];
                if(root==null){
                    continue;
                }

                bool shouldBeActive=i==this.m_ActiveIslandRootIndex;
                if(root.gameObject.activeSelf!=shouldBeActive){
                    root.gameObject.SetActive(shouldBeActive);
                }
            }
        }

        /// <summary>
        /// 同じ島名でも実GameObject状態を確認します。撮影、Undo、外部ツールなどが
        /// activeSelfを復元しても、文字列キャッシュだけを信じて重複表示を残しません。
        /// 通常フレームは固定長配列のactiveSelf比較だけで、文字列取得やGCは行いません。
        /// </summary>
        private bool IsActiveIslandStateConsistent(){
            for(int i=0;i<this.m_IslandRoots.Length;i++){
                Transform root=this.m_IslandRoots[i];
                if(root!=null&&root.gameObject.activeSelf!=(i==this.m_ActiveIslandRootIndex)){
                    return false;
                }
            }
            return true;
        }

        private int FindIslandRootIndex(string island){
            for(int i=0;i<this.m_IslandRoots.Length;i++){
                Transform root=this.m_IslandRoots[i];
                if(root!=null&&string.Equals(root.name,island,StringComparison.Ordinal)){
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// 島×天体キーの索引を必要に応じて作ります。
        /// <para>
        /// 「一度作ったら作らない」というフラグは持ちません。エディタの再コンパイルや
        /// シーンの読み直しで、シリアライズされない索引だけが失われて
        /// フラグが残る（＝空の索引を使い続ける）状態を作らないためです。
        /// 実際にこの形で、天体が1つも引けずカメラが動かない不具合を踏みました。
        /// </para>
        /// </summary>
        private void BuildLookupIfNeeded(){
            int bindingCount=0;
            if(this.m_Bindings!=null){
                bindingCount=this.m_Bindings.Length;
            }

            if(this.m_Lookup!=null&&this.m_Lookup.Count==bindingCount){
                return;
            }

            this.m_Lookup=new Dictionary<LookupKey,int>(bindingCount);
            for(int i=0;i<bindingCount;i++){
                var key=new LookupKey(
                    this.m_Bindings[i].Island,
                    this.m_Bindings[i].BodyKey);
                this.m_Lookup[key]=i;
            }
        }

        /// <summary>
        /// 島と天体キーから、その天体のワールド論理位置とカタログ情報を引きます。
        /// </summary>
        /// <param name="island">島の名前。</param>
        /// <param name="bodyKey">天体キー。</param>
        /// <param name="worldPosition">ワールド論理位置（メートル）。</param>
        /// <param name="info">カタログ上の天体情報。</param>
        public bool TryGetBodyWorldPosition(string island,string bodyKey,out Omni.Logical.Position3 worldPosition,out GalaxyBodyInfo info){
            return this.TryGetBodyWorldPosition(island,bodyKey,out worldPosition,out info,out string _);
        }

        /// <summary>
        /// 島と天体キーから位置を引き、失敗した場合はその理由も返します。
        /// </summary>
        /// <param name="island">島の名前。</param>
        /// <param name="bodyKey">天体キー。</param>
        /// <param name="worldPosition">ワールド論理位置（メートル）。</param>
        /// <param name="info">カタログ上の天体情報。</param>
        /// <param name="failureReason">失敗した理由。成功時は空文字。</param>
        public bool TryGetBodyWorldPosition(string island,string bodyKey,out Omni.Logical.Position3 worldPosition,out GalaxyBodyInfo info,out string failureReason){
            worldPosition=Omni.Logical.Position3.Zero;
            info=default;
            failureReason=string.Empty;
            this.BuildLookupIfNeeded();

            if(!this.m_Lookup.TryGetValue(new LookupKey(island,bodyKey),out int index)){
                failureReason=$"索引に無い（登録数={this.m_Lookup.Count}）";
                return false;
            }

            Omni.Logical.Transform body=this.m_Bindings[index].Body;
            if(body==null){
                failureReason="Bodyの参照がnull";
                return false;
            }

            if(!body.TryGetWorldTrs(out worldPosition,out Omni.Logical.Quaternion _,out Omni.Logical.Vector3 _)){
                failureReason="TryGetWorldLogicalTrsが失敗";
                return false;
            }

            if(!GalaxyBodyCatalog.TryGet(bodyKey,out info)){
                failureReason="カタログに無い天体キー";
                return false;
            }

            return true;
        }

        /// <summary>
        /// 島と天体キーから、その天体のMeshRendererを引きます。診断用です。
        /// </summary>
        /// <param name="island">島の名前。</param>
        /// <param name="bodyKey">天体キー。</param>
        /// <param name="renderer">見つかったMeshRenderer。</param>
        public bool TryGetBodyRenderer(string island,string bodyKey,out MeshRenderer renderer){
            renderer=null;
            this.BuildLookupIfNeeded();
            if(!this.m_Lookup.TryGetValue(new LookupKey(island,bodyKey),out int index)){
                return false;
            }

            Omni.Logical.Transform body=this.m_Bindings[index].Body;
            if(body==null){
                return false;
            }

            return body.TryGetComponent(out renderer);
        }

        /// <summary>
        /// 島ルートのLogicalTransformを引きます。カメラを論理原点に置いたまま
        /// 島の側を動かすために使います。
        /// </summary>
        /// <param name="island">島の名前。</param>
        /// <param name="root">見つかった島ルートのLogicalTransform。</param>
        public bool TryGetIslandRoot(string island,out Omni.Logical.Transform root){
            root=null;
            if(this.m_IslandRoots==null){
                return false;
            }

            for(int i=0;i<this.m_IslandRoots.Length;i++){
                Transform candidate=this.m_IslandRoots[i];
                if(candidate==null){
                    continue;
                }

                if(string.Equals(candidate.name,island,StringComparison.Ordinal)){
                    return candidate.TryGetComponent(out root);
                }
            }

            return false;
        }

        /// <summary>登録されている天体の数。診断用です。</summary>
        public int BindingCount{
            get{
                if(this.m_Bindings==null){
                    return 0;
                }

                return this.m_Bindings.Length;
            }
        }

        /// <summary>
        /// 登録順で天体Bindingを取得します。Playerの共通Pickerが、Sceneの階層を
        /// 再走査せず同じ登録表を使うための読み取り専用入口です。
        /// </summary>
        /// <param name="index">0以上BindingCount未満のインデックス。</param>
        /// <param name="binding">取得したBinding。</param>
        /// <returns>指定範囲のBindingを取得できた場合はtrue。</returns>
        public bool TryGetBindingAt(int index,out GalaxyBodyBinding binding){
            binding=default;
            if(this.m_Bindings==null||index<0||index>=this.m_Bindings.Length){
                return false;
            }

            binding=this.m_Bindings[index];
            return binding.Body!=null;
        }

        /// <summary>
        /// 全天体の自転を指定時刻の状態へ更新します。
        /// 傾斜軸まわりに<see cref="GalaxyBodyInfo.SpinDegreesPerSecond"/>で回します。
        /// </summary>
        /// <param name="timeSeconds">デモ開始からの経過秒。</param>
        public void ApplySpin(double timeSeconds){
            using(OmniPerformanceMarkers.GalaxyDirectorApplySpin.Auto()){
                if(this.m_Bindings==null){
                    return;
                }

                for(int i=0;i<this.m_Bindings.Length;i++){
                    GalaxyBodyBinding binding=this.m_Bindings[i];
                    Omni.Logical.Transform body=binding.Body;
                    GalaxyBodyInfo info;
                    Quaternion unityRotation;
                    using(OmniPerformanceMarkers.GalaxyDirectorApplySpinResolveRotation.Auto()){
                        if(body==null||!body.gameObject.activeInHierarchy||!GalaxyBodyCatalog.TryGet(binding.BodyKey,out info)){
                            continue;
                        }

                        float spinDegrees=(float)(timeSeconds*info.SpinDegreesPerSecond%360.0);
                        Quaternion tilt=Quaternion.AngleAxis(info.AxialTiltDegrees,Vector3.forward);
                        Quaternion spin=Quaternion.AngleAxis(spinDegrees,Vector3.up);
                        unityRotation=tilt*spin;
                    }

                    using(OmniPerformanceMarkers.GalaxyDirectorApplySpinSyncTransform.Auto()){
                        if(Omni.Logical.Quaternion.TryFromFloat4(unityRotation.x,unityRotation.y,unityRotation.z,unityRotation.w,out Omni.Logical.Quaternion logicalRotation)){
                            body.LocalRotation=logicalRotation;
                            body.SyncUnityTransform();
                        }
                    }
                }
            }
        }
    }
}
