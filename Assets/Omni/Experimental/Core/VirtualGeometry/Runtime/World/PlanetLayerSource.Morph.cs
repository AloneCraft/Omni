using System.Collections.Generic;
using UnityEngine;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>
    /// geomorph(階層の境目で頂点を親の面へ連続的に寄せる)。Cell ごとに、4 隅の寄せる割合と、親の slot・原点の差を shader へ渡す
    /// (<c>Shaders/PlanetMorph.hlsl</c> が頂点位置と法線を寄せる。親の頂点を、同じ pool から読む)。既定は無効(<see cref="Geomorph"/>)。
    /// 設計と測定: <c>DevelopmentDocs/Plans/VirtualGeometryNaniteMigration.md</c> §2.3.4。
    /// </summary>
    public abstract partial class PlanetLayerSource{
        [SerializeField] private bool geomorph=false;

        /// <summary>
        /// 階層の境目の頂点を、親の面へ連続的に寄せる。無効なら従来どおり(階層の境目で細かさが段になる)。起動引数 <c>-vgGeomorph on|off</c> が優先する(検証用)。
        /// 材質が落とした octave を shader で戻す補償(Moon の <c>_PlanetCellQuad.x</c>)は、寄せた形を知らない。補償のある材質は、調整が済むまで無効のままにする。
        /// </summary>
        public bool Geomorph{get=>this.ResolveGeomorph();set{if(this.geomorph==value){return;}this.geomorph=value;this.drawSet?.Invalidate();}}

        private static readonly int MorphId=Shader.PropertyToID("_PlanetMorph");
        private static readonly int MorphInfoId=Shader.PropertyToID("_PlanetMorphInfo");
        private static readonly int MorphOffsetId=Shader.PropertyToID("_PlanetMorphOffset");

        private readonly HashSet<PlanetCellKey> morphSelected=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> morphRefined=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> morphFixed=new HashSet<PlanetCellKey>();
        private readonly Dictionary<PlanetCellKey,int> morphCoverLevels=new Dictionary<PlanetCellKey,int>();
        private System.Func<PlanetCellKey,int> morphCoverLevelCallback;
        private readonly float[] morphErrors=new float[4];
        private readonly float[] morphAmounts=new float[4];
        private bool morphWritten;
        private bool? morphCommandLine;
        private bool morphCommandLineResolved;
        private float currentMorphPadding;
        // slot ごとの、Cell の 4 隅の原点からの相対位置(高さを除く)と、親の slot・原点の差(slot の世代で無効にする)。
        private Vector3[] morphCorners;
        private Vector3[] morphCornerNormals;
        private int[] morphCornerVersion;
        private int[] morphParentSlot;
        private int[] morphParentVersion;
        private int[] morphChildVersion;
        private Vector3[] morphParentOffset;
        /// <summary>直近の frame で、寄せる割合が 0 でなかった Cell の数と、寄せられなかった(親が無い・接地)Cell の数(診断用)。</summary>
        public int LastMorphedCells{get;private set;}
        public int LastUnmorphableCells{get;private set;}

        private bool ResolveGeomorph(){
            if(!this.morphCommandLineResolved){
                this.morphCommandLineResolved=true;
                string[] arguments=System.Environment.GetCommandLineArgs();
                for(int i=0;i+1<arguments.Length;i++){
                    if(arguments[i]!="-vgGeomorph"){continue;}
                    if(arguments[i+1]=="on"){this.morphCommandLine=true;}
                    if(arguments[i+1]=="off"){this.morphCommandLine=false;}
                }
            }
            return this.morphCommandLine??this.geomorph;
        }

        // 選んだ Cell の集合(隅を共有する Cell の階層を調べる)。選択の直後に呼ぶ。
        private void PrepareMorph(){
            this.LastMorphedCells=0;this.LastUnmorphableCells=0;
            if(!this.ResolveGeomorph()){return;}
            this.morphSelected.Clear();
            this.morphRefined.Clear();
            this.morphFixed.Clear();
            this.morphCoverLevels.Clear();
            this.morphCoverLevelCallback??=this.MorphCoverLevel;
            for(int i=0;i<this.output.Count;i++){
                PlanetCellKey key=this.output[i];
                this.morphSelected.Add(key);
                while(key.Level>0){
                    key=key.Parent();
                    if(!this.morphRefined.Add(key)){break;}
                }
            }
            foreach(PlanetCellKey key in this.output){
                if(this.IsMorphFixed(in key)){this.morphFixed.Add(key);}
            }
        }

        // 親の面を参照できないCellも固定される。camera内でこのready/bounds snapshotを変えない。
        private bool IsMorphFixed(in PlanetCellKey key){
            if(key.Level==0||this.pinned.Contains(key)||this.pinnedPath.Contains(key)){return true;}
            if(!this.slotByKey.TryGetValue(key,out int own)||!this.IsReady(own)||!this.actualValid[own]){return true;}
            PlanetCellKey parent=key.Parent();
            return !this.slotByKey.TryGetValue(parent,out int slot)||!this.IsReady(slot)||!this.actualValid[slot];
        }

        // 選んだ集合で key の領域を覆う Cell の階層(祖先を含む)。無ければ −1。
        private int MorphCoverLevel(PlanetCellKey key){
            if(this.morphCoverLevels.TryGetValue(key,out int cached)){return cached;}
            int level=this.FindMorphCoverLevel(key);
            this.morphCoverLevels.Add(key,level);
            return level;
        }

        // 選択が終わった同じ camera の集合では結果が変わらない。共有する隅からの重複問い合わせを cache する。
        private int FindMorphCoverLevel(PlanetCellKey key){
            return PlanetMorphCoverage.Find(key,this.morphSelected,this.morphRefined,this.morphFixed);
        }

        private void EnsureMorphBuffers(){
            int capacity=this.PoolCapacity;
            if(this.morphCorners!=null&&this.morphCorners.Length==capacity*4&&this.morphCornerNormals!=null&&this.morphCornerNormals.Length==capacity*4){return;}
            this.morphCornerNormals=new Vector3[capacity*4];this.morphCorners=new Vector3[capacity*4];this.morphCornerVersion=new int[capacity];
            this.morphParentSlot=new int[capacity];this.morphParentVersion=new int[capacity];this.morphChildVersion=new int[capacity];this.morphParentOffset=new Vector3[capacity];
        }

        // Cell の頂点を寄せる割合を、MaterialPropertyBlock へ書く(無効なら、書いたことがあるときだけ「寄せない」を書く)。
        private void ResolveMorph(int slot,in PlanetSelectionView view,out Vector4 morph,out Vector4 info,out Vector4 morphOffset){
            morph=info=morphOffset=Vector4.zero;
            this.currentMorphPadding=0f;
            if(!this.ResolveGeomorph()){
                return;
            }
            this.morphWritten=true;
            this.EnsureMorphBuffers();
            PlanetCellKey key=this.keyBySlot[slot];
            // 根・接地の領域(描く三角形が接地の計算と同じでなければならない)・親が無い Cell は寄せない。
            if(key.Level==0||this.pinned.Contains(key)||this.pinnedPath.Contains(key)){this.LastUnmorphableCells++;return;}
            PlanetCellKey parentKey=key.Parent();
            if(!this.slotByKey.TryGetValue(parentKey,out int parentSlot)||!this.IsReady(parentSlot)){this.LastUnmorphableCells++;return;}
            int n=this.Layout.CellQuads;
            // 4 隅の、Cell の原点からの相対位置(高さを除く)。slot の世代ごとに 1 回だけ求める。
            int version=this.SlotVersion(slot);
            if(this.morphCornerVersion[slot]!=version){
                PlanetCellFrame frame=this.cellFrames[slot];
                PlanetCellMeshBuilder.CenterDirection(in frame,out double ux,out double uy,out double uz);
                for(int corner=0;corner<4;corner++){
                    PlanetCellMeshBuilder.SpherePoint(in frame,n,this.Radius,(corner&1)==0?0:n,(corner&2)==0?0:n,out double rx,out double ry,out double rz,out double dx,out double dy,out double dz);
                    this.morphCornerNormals[slot*4+corner]=new Vector3((float)dx,(float)dy,(float)dz);
                    double shift=frame.HeightShift;
                    this.morphCorners[slot*4+corner]=new Vector3((float)(rx-ux*shift),(float)(ry-uy*shift),(float)(rz-uz*shift));
                }
                this.morphCornerVersion[slot]=version;
            }
            // 親の原点 − 自分の原点(Logical で引いてから float)。親・自分の slot の世代が同じなら使い回す。
            int parentVersion=this.SlotVersion(parentSlot);
            if(this.morphParentSlot[slot]!=parentSlot||this.morphParentVersion[slot]!=parentVersion||this.morphChildVersion[slot]!=version){
                if(!LogicalVector3.TrySubtract(this.cellFrames[parentSlot].Origin,this.cellFrames[slot].Origin,out LogicalVector3 difference)||!difference.TryToFloat3(out Unity.Mathematics.float3 offset)){this.LastUnmorphableCells++;return;}
                this.morphParentSlot[slot]=parentSlot;this.morphParentVersion[slot]=parentVersion;this.morphChildVersion[slot]=version;this.morphParentOffset[slot]=(Vector3)offset;
            }
            // 親の画面誤差(4 隅で)から、寄せる割合。
            Vector3 origin=this.selector.OriginFromCamera(in view,in key);
            for(int corner=0;corner<4;corner++){
                float error=this.selector.PointScreenError(in view,parentKey.Level,origin+this.morphCorners[slot*4+corner],this.morphCornerNormals[slot*4+corner]);
                float target=this.selector.ResolveTargetPixels(error,parentKey.Level);
                this.morphErrors[corner]=target>0?error*this.selector.TargetPixels/target:error;
            }
            PlanetCellMorph.CornerAmounts(in key,this.morphErrors,this.selector.TargetPixels,this.selector.Hysteresis,this.morphCoverLevelCallback,this.morphAmounts);
            float largest=Mathf.Max(Mathf.Max(this.morphAmounts[0],this.morphAmounts[1]),Mathf.Max(this.morphAmounts[2],this.morphAmounts[3]));
            if(!(largest>0f)){return;}
            if(!this.actualValid[slot]||!this.actualValid[parentSlot]){this.LastUnmorphableCells++;return;}
            Vector4 ownBounds=this.actualBounds[slot],parentBounds=this.actualBounds[parentSlot];
            Vector3 parentCenter=new Vector3(parentBounds.x,parentBounds.y,parentBounds.z)+this.morphParentOffset[slot];
            this.currentMorphPadding=PlanetCellMorph.DisplacementBound(new Vector3(ownBounds.x,ownBounds.y,ownBounds.z),ownBounds.w,parentCenter,parentBounds.w,largest);
            this.LastMorphedCells++;
            int quadrant=key.ChildIndex;
            morph=new Vector4(this.morphAmounts[0],this.morphAmounts[1],this.morphAmounts[2],this.morphAmounts[3]);
            morphOffset=this.morphParentOffset[slot];
            info=new Vector4(parentSlot,n,this.Layout.SlotVertexCount,quadrant+1);
        }

        private void WriteMorph(MaterialPropertyBlock block,int slot,in PlanetSelectionView view){
            this.ResolveMorph(slot,in view,out Vector4 morph,out Vector4 info,out Vector4 offset);
            if(!this.ResolveGeomorph()&&!this.morphWritten){return;}
            block.SetVector(MorphInfoId,info);
            if(info.w<0.5f){return;}
            block.SetVector(MorphId,morph);block.SetVector(MorphOffsetId,offset);
        }

        // WriteMorph の直後、同じ Cell の配置へコピーする。無効な Cell は 0。
        private float MorphBoundsPadding(int slot){return this.currentMorphPadding;}
    }
}
