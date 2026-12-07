using System;
using UnityEngine;
using M=Omni.Asteria.AsteriaCityMath;

namespace Omni.Asteria{
    /// <summary>
    /// 都市の建物の屋根の詳細（Virtual Object の R2 詳細。DevelopmentDocs/Plans/AsteriaVirtualObject.md「都市の詳細」）。
    /// 計画の高さ（箱の上端）は変えず、その上に足す部材だけを作る: 屋根の縁のパラペット、壁の上端の庇（コーニス）、屋上設備の箱、高い建物の細いマスト。
    /// 座標は区画の局所座標（Y が上）。形は建物の鍵から決まる（同じ建物は同じ形）。
    /// </summary>
    public static class AsteriaCityDetailKit{
        /// <summary>パラペット（屋根の縁の低い壁）の厚さと高さ（m）。屋根の内側へ張り出さず、縁に沿って立つ。</summary>
        public const float ParapetThickness=0.4f,ParapetHeight=1.1f;
        /// <summary>庇（壁の上端の帯）: 壁から出る長さ、帯の高さ、屋根の上端から帯の上端までの下がり（m）。</summary>
        public const float CorniceOut=0.6f,CorniceHeight=0.7f,CorniceDrop=0.9f;
        /// <summary>屋上設備: 屋根の縁から置かない余白（m。パラペットの厚さ 0.4 と設備の半分の最大 2.2 に余裕を足した値）、1 台の大きさ（平面の半分の長さ・高さ）の範囲、屋根の面積 1 台あたり（m²）、最大の台数。</summary>
        public const float EquipmentMargin=3.0f,EquipmentHalfMin=0.8f,EquipmentHalfMax=2.2f,EquipmentHeightMin=1.2f,EquipmentHeightMax=3.2f,AreaPerEquipment=350f;
        public const int MaximumEquipment=4;
        /// <summary>マストを立てる建物の高さの下限（m）と、マストの高さの範囲・太さ（m）。</summary>
        public const float MastMinimumBuildingHeight=100f,MastHeightMin=6f,MastHeightMax=16f,MastHalfWidth=0.25f;

        private const long Salt=0xDE7A11;
        /// <summary>縁のすぐ外が空いているかを調べる標本の間隔（m）。</summary>
        private const float EdgeStep=4f;

        /// <summary>
        /// 屋根 1 枚の詳細を kit に足す。top は屋根の 4 隅（外周の順、局所座標）、seed は建物の鍵、buildingHeight は箱の上端の高さ（m）、
        /// covered は「その点は、より高い別の箱の中（屋根の上ではない）か」。abutting は「屋根の縁のすぐ外の点は、同じかそれ以上の高さの別の箱の中（屋根が続くか壁が続く）か」で、
        /// そこにはパラペットと庇を作らない（同じ高さの棟が接する継ぎ目に壁ができない）。null なら全ての縁に付ける。戻り値は置いた屋上設備の数（マストは数えない）。
        /// パラペットと庇は辺の長さが 1.5 m 未満の屋根には付けない。
        /// </summary>
        public static int Roof(AsteriaMeshKit kit,Vector3[] top,long seed,float buildingHeight,Func<Vector3,bool> covered,Func<Vector3,bool> abutting=null){
            if(kit==null){throw new ArgumentNullException(nameof(kit));}
            if(top==null||top.Length!=4){throw new ArgumentException("屋根の隅は 4 点です。",nameof(top));}
            Vector3 center=(top[0]+top[1]+top[2]+top[3])*0.25f;
            for(int k=0;k<4;k++){
                int n=(k+1)%4;
                Vector3 a=top[k],b=top[n];
                Vector3 edge=b-a;
                float length=edge.magnitude;
                if(length<1.5f){continue;}
                Vector3 direction=edge/length;
                Vector3 inward=center-(a+b)*0.5f;
                inward-=direction*Vector3.Dot(inward,direction);
                inward.y=0;
                if(inward.sqrMagnitude<1e-6f){continue;}
                inward.Normalize();
                // 縁を EdgeStep ごとの標本で調べ、縁のすぐ外が空いている（別の箱に接していない）連続した区間にだけ付ける
                int samples=Mathf.Max(1,Mathf.CeilToInt(length/EdgeStep));
                int runStart=-1;
                for(int s=0;s<=samples;s++){
                    bool open=s<samples&&(abutting==null||!abutting(a+direction*(length*(s+0.5f)/samples)-inward*0.3f));
                    if(open&&runStart<0){runStart=s;}
                    if(!open&&runStart>=0){
                        float t0=(float)runStart/samples,t1=(float)s/samples;
                        Vector3 p0=a+direction*(length*t0),p1=a+direction*(length*t1);
                        // パラペット: 縁から内側へ厚さぶん、屋根の上へ高さぶん（基材に接する底と、隣の辺と重なる両端は作らない）
                        Strip(kit,p0,p1,inward,0,ParapetThickness,0,ParapetHeight,false,AsteriaPart.Light);
                        // 庇: 屋根の上端から CorniceDrop 下がった所に、壁から外へ CorniceOut 出る帯。辺の端（角）では隣の辺の庇と重なるよう CorniceOut だけ延ばす
                        Vector3 c0=t0<=0f?p0-direction*CorniceOut:p0,c1=t1>=1f?p1+direction*CorniceOut:p1;
                        Strip(kit,c0,c1,inward,-CorniceOut,0,-(CorniceDrop+CorniceHeight),-CorniceDrop,true,AsteriaPart.Light);
                        runStart=-1;
                    }
                }
            }
            float len0=(top[1]-top[0]).magnitude,len1=(top[3]-top[0]).magnitude;
            if(len0<1.5f||len1<1.5f){return 0;}
            Vector3 e0=(top[1]-top[0])/len0,e1=(top[3]-top[0])/len1;
            float room0=len0*0.5f-EquipmentMargin,room1=len1*0.5f-EquipmentMargin;
            int count=0;
            if(room0>EquipmentHalfMax&&room1>EquipmentHalfMax){
                int wanted=Mathf.Clamp(Mathf.FloorToInt(len0*len1/AreaPerEquipment),0,MaximumEquipment);
                for(int i=0;i<wanted;i++){
                    float u=Mathf.Lerp(-room0,room0,(float)M.Unit(seed,i,Salt,1));
                    float v=Mathf.Lerp(-room1,room1,(float)M.Unit(seed,i,Salt,2));
                    float hx=Mathf.Lerp(EquipmentHalfMin,EquipmentHalfMax,(float)M.Unit(seed,i,Salt,3));
                    float hz=Mathf.Lerp(EquipmentHalfMin,EquipmentHalfMax,(float)M.Unit(seed,i,Salt,4));
                    float height=Mathf.Lerp(EquipmentHeightMin,EquipmentHeightMax,(float)M.Unit(seed,i,Salt,5));
                    Vector3 position=center+e0*u+e1*v;
                    if(covered!=null&&(covered(position)||covered(position+e0*hx+e1*hz)||covered(position-e0*hx-e1*hz)||covered(position+e0*hx-e1*hz)||covered(position-e0*hx+e1*hz))){continue;}
                    Box(kit,position,e0,e1,hx,hz,height,AsteriaPart.Dark);
                    count++;
                }
            }
            if(buildingHeight>=MastMinimumBuildingHeight&&M.Unit(seed,0,Salt,6)<0.5&&(covered==null||!covered(center))){
                float height=Mathf.Lerp(MastHeightMin,MastHeightMax,(float)M.Unit(seed,0,Salt,7));
                Box(kit,center,e0,e1,MastHalfWidth,MastHalfWidth,height,AsteriaPart.Dark);
            }
            return count;
        }

        /// <summary>
        /// 辺 a→b に沿う、長方形の断面の帯。inward は屋根の内側へ向く水平な単位ベクトル、横は offset0〜offset1（inward の向きに測る）、縦は屋根の上端から y0〜y1。
        /// 外向きの面（横の外側・内側・上面）を作り、底は作らない（hideBottom が true のときは内側の面を作らない: 壁に接する庇用）。両端は作らない。
        /// </summary>
        private static void Strip(AsteriaMeshKit kit,Vector3 a,Vector3 b,Vector3 inward,float offset0,float offset1,float y0,float y1,bool cornice,AsteriaPart part){
            Vector3 P(Vector3 p,float offset,float y)=>p+inward*offset+Vector3.up*y;
            float low=Mathf.Min(offset0,offset1),high=Mathf.Max(offset0,offset1);
            // 屋根の外側の面（inward の逆向き）: 庇は壁から出た先の面、パラペットは縁の外壁
            kit.Quad(P(a,low,y0),P(b,low,y0),P(b,low,y1),P(a,low,y1),-inward,part);
            // 内側の面: パラペットだけ（庇は壁に接している）
            if(!cornice){kit.Quad(P(b,high,y0),P(a,high,y0),P(a,high,y1),P(b,high,y1),inward,part);}
            // 上面
            kit.Quad(P(a,low,y1),P(b,low,y1),P(b,high,y1),P(a,high,y1),Vector3.up,part);
            // 庇の下面（パラペットの底は屋根に接するので作らない）
            if(cornice){kit.Quad(P(a,low,y0),P(b,low,y0),P(b,high,y0),P(a,high,y0),Vector3.down,part);}
        }

        /// <summary>屋根の上に立つ箱（e0・e1 は屋根の水平な単位ベクトル。底は屋根に接するので作らない）。</summary>
        private static void Box(AsteriaMeshKit kit,Vector3 position,Vector3 e0,Vector3 e1,float halfX,float halfZ,float height,AsteriaPart part){
            var bottom=new[]{position+e0*halfX+e1*halfZ,position-e0*halfX+e1*halfZ,position-e0*halfX-e1*halfZ,position+e0*halfX-e1*halfZ};
            var up=new Vector3[4];
            for(int k=0;k<4;k++){up[k]=bottom[k]+Vector3.up*height;}
            kit.Loft(bottom,up,part,false,true);
        }
    }
}
