using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// キットのトリムシートの規則で、建物の箱（AsteriaCityGrammar.Parts）に実寸の外装を敷きます（DevelopmentDocs/Plans/AsteriaBlenderKit.md「統合」）。
    /// 実際の都市の建物は、キットの公称の 0.5〜9 倍（高さは中央値で約 4 倍）なので、メッシュを拡縮すると窓が潰れる。そこで Blender の規則
    /// （<c>Blender~/build_kit.py</c> の wall・roof）を同じ数値で使い、壁は 1 階 1 枚の帯、屋根は奥行き 4 m ごとの帯に、箱の寸法ちょうどで敷く。
    /// トリムシートは v を繰り返せないので、壁も屋根も v は帯の中だけを使い、u（長さ方向。32 m で繰り返す）に階ごとの 2 m の倍数のずれを入れて灯りの並びを散らす。
    /// 階の高さは 4 m に近い値（箱の高さを階数で割る）で、箱の高さを変えない。
    /// 遠く（区画が画面で約 4,000 画素より小さい。2 km の区画で約 470 m より遠い）は、基本の区画のシェーダーが描く窓の平均のほうが安定して明るいので、外装は敷かない
    /// （面ごとに 1 枚へ縮めた LOD は夜の灯りが細い線に潰れて基本の壁より暗くなったので、持たない。AsteriaBlenderKit.md「統合」）。
    /// </summary>
    public static class AsteriaKitFacade{
        /// <summary>トリムシートの帯（kit.json の bandNames の順）。</summary>
        public enum Band{CurtainA=0,CurtainB=1,Panels=2,Fins=3,Plinth=4,Circuit=5,Greeble=6,Trim=7}

        /// <summary>1 階の高さ（帯の高さ）、シートの水平の繰り返し、帯の上下の余白（帯に対する割合）、灯りの並びを散らすずれの刻み（m）。</summary>
        public const float FloorMeters=4f,SheetMeters=32f,BandPad=6f/512f,OffsetStep=2f;
        /// <summary>基本の区画の箱の面に対して、外装を外へ出す量（壁）と上へ上げる量（屋根）（m）。深度の衝突を避ける。</summary>
        public const float WallOutset=0.4f,RoofLift=0.15f;
        public const int BandCount=8;

        /// <summary>grammar の建物の型（小文字）→ キットの型の名前。</summary>
        public static string KitType(string grammarType){
            switch(grammarType){
                case "stepcourt":return "StepCourt";
                case null:
                case "":throw new ArgumentException("建物の型が空です。");
                default:return char.ToUpperInvariant(grammarType[0])+grammarType.Substring(1);
            }
        }

        /// <summary>帯 band の v の範囲（帯の中の割合 f0〜f1。上下の余白を除く）。</summary>
        public static Vector2 VRange(int band,float f0=0f,float f1=1f){
            float lo=band/(float)BandCount+BandPad/BandCount,hi=(band+1)/(float)BandCount-BandPad/BandCount;
            return new Vector2(Mathf.Lerp(lo,hi,f0),Mathf.Lerp(lo,hi,f1));
        }

        /// <summary>階数（箱の高さ ÷ 4 m を丸める。最低 1）。</summary>
        public static int Floors(float height)=>Mathf.Max(1,Mathf.RoundToInt(height/FloorMeters));

        /// <summary>灯りの並びを散らす u のずれ（2 m の倍数、シートの幅の中。0〜1 の u）。壁の辺・階・箱の種から決まる（同じ建物は同じ並び）。</summary>
        public static float OffsetU(long seed,int a,int b){
            int steps=Mathf.RoundToInt(SheetMeters/OffsetStep);
            int n=Mathf.Min(steps-1,(int)(AsteriaCityMath.Unit(seed,a,b,0xFAC)*steps));
            return n*OffsetStep/SheetMeters;
        }

        /// <summary>
        /// 箱 1 つ（足元の 4 隅 bottom・上端の 4 隅 top。隣り合う順に周る、長方形）の外装を kit へ足す。
        /// ground が true で階が 2 以上なら地上階は style.Plinth の帯、最上部の style.TopFloors 階は style.Top の帯、残りは style.Wall の帯。
        /// 壁は 1 階 1 枚、屋根は 4 m ごとの帯。seed は建物の鍵と箱の番号から作る値。外向きは箱の中心から辺の中点へ向かう向き（水平）。
        /// </summary>
        public static void AddBox(AsteriaMeshKit kit,Vector3[] bottom,Vector3[] top,bool ground,long seed,AsteriaKitCatalog.FacadeStyle style){
            if(kit==null){throw new ArgumentNullException(nameof(kit));}
            if(bottom==null||top==null||bottom.Length!=4||top.Length!=4){throw new ArgumentException("箱の隅は 4 点です。");}
            Outset(bottom,top,out Vector3[] normals,out Vector3[] b,out Vector3[] t);
            float height=Mathf.Max(0.01f,Vector3.Distance(bottom[0],top[0]));
            int floors=Floors(height);
            int topFloors=Mathf.Clamp(style.TopFloors,0,floors-1);
            for(int k=0;k<4;k++){
                int n=(k+1)%4;
                float length=Vector3.Distance(b[k],b[n]);
                if(length<0.05f){continue;}
                for(int f=0;f<floors;f++){
                    int band=(ground&&f==0&&floors>1)?style.Plinth:(f>=floors-topFloors?style.Top:style.Wall);
                    Vector2 v=VRange(band);
                    float u0=OffsetU(seed,k,f+1);
                    float t0=(float)f/floors,t1=(float)(f+1)/floors;
                    kit.QuadUv(Vector3.Lerp(b[k],t[k],t0),Vector3.Lerp(b[n],t[n],t0),Vector3.Lerp(b[n],t[n],t1),Vector3.Lerp(b[k],t[k],t1),
                        new Vector2(u0,v.x),new Vector2(u0+length/SheetMeters,v.x),new Vector2(u0+length/SheetMeters,v.y),new Vector2(u0,v.y),normals[k],AsteriaPart.Structure);
                }
            }
            AddRoof(kit,t,seed,style);
        }

        /// <summary>
        /// 辺ごとの水平の外向き normals と、壁を WallOutset だけ外へ出した足元 b・上端 t の隅。隅は隣り合う 2 辺の外向きの和ぶん外へ出す（長方形で、どの壁も WallOutset だけ外へ出る）。
        /// 外装の壁も、近景の細部（<see cref="AddNearDetail"/>）も、この面を基準にする。
        /// </summary>
        public static void Outset(Vector3[] bottom,Vector3[] top,out Vector3[] normals,out Vector3[] b,out Vector3[] t){
            Vector3 center=Vector3.zero;
            for(int k=0;k<4;k++){center+=bottom[k]*0.25f;}
            normals=new Vector3[4];
            for(int k=0;k<4;k++){
                Vector3 mid=(bottom[k]+bottom[(k+1)%4])*0.5f-center;
                mid.y=0;
                normals[k]=mid.sqrMagnitude>1e-12f?mid.normalized:Vector3.right;
            }
            b=new Vector3[4];
            t=new Vector3[4];
            for(int k=0;k<4;k++){
                Vector3 push=(normals[(k+3)%4]+normals[k])*WallOutset;
                b[k]=bottom[k]+push;
                t[k]=top[k]+push;
            }
        }

        /// <summary>近景の細部（Blender の LOD0 と同じ部材）: 各階の縁の出っ張り（床の高さの帯）と、壁の帯が Fins の建物の縦のフィン。外装の壁（WallOutset）の外へ張り出す。</summary>
        public const float LedgeProtrusion=0.25f,LedgeHeight=0.18f,FinProtrusion=0.4f,FinWidth=0.3f,FinSpacing=2f;

        /// <summary>
        /// 箱 1 つの近景の細部を kit へ足す。zLow〜zHigh は箱の足元からの高さの範囲（m。視点の近くの階だけに作る。範囲の外は作らない）。
        /// 出っ張りは範囲の中の階の境（床）ごとに、4 辺へ細い角柱（外面・上面・下面）。フィンは style.Wall が Fins のときだけ、辺に 2 m ごとの縦の角柱（外面・両側面）を範囲の高さぶん。
        /// 位置は外装の壁（<see cref="Outset"/>）の外。UV は帯 Trim の無地の区画（出っ張り）と帯 Panels（フィン）の小さな範囲で、潰れない。
        /// </summary>
        public static void AddNearDetail(AsteriaMeshKit kit,Vector3[] bottom,Vector3[] top,bool ground,long seed,AsteriaKitCatalog.FacadeStyle style,float zLow,float zHigh){
            if(kit==null){throw new ArgumentNullException(nameof(kit));}
            if(bottom==null||top==null||bottom.Length!=4||top.Length!=4){throw new ArgumentException("箱の隅は 4 点です。");}
            float height=Mathf.Max(0.01f,Vector3.Distance(bottom[0],top[0]));
            int floors=Floors(height);
            float floorHeight=height/floors;
            zLow=Mathf.Max(0f,zLow);zHigh=Mathf.Min(height,zHigh);
            if(!(zHigh>zLow)){return;}
            Outset(bottom,top,out Vector3[] normals,out Vector3[] b,out Vector3[] t);
            Vector2 ledgeV=VRange((int)Band.Trim,TrimPlain.x,TrimPlain.y);
            Vector2 finV=VRange((int)Band.Panels,0.1f,0.3f);
            // 範囲の中の階の境（床。0 と最上階の上端は作らない）
            int first=Mathf.Max(1,Mathf.CeilToInt(zLow/floorHeight-1e-4f)),last=Mathf.Min(floors-1,Mathf.FloorToInt(zHigh/floorHeight+1e-4f));
            for(int k=0;k<4;k++){
                int n=(k+1)%4;
                float length=Vector3.Distance(b[k],b[n]);
                if(length<0.05f){continue;}
                Vector3 push=normals[k];
                float u1=length/SheetMeters;
                for(int f=first;f<=last;f++){
                    float tt=(float)f/floors;
                    Vector3 a=Vector3.Lerp(b[k],t[k],tt),c=Vector3.Lerp(b[n],t[n],tt);
                    Vector3 down=Vector3.down*(LedgeHeight*0.5f),up=Vector3.up*(LedgeHeight*0.5f),out_=push*LedgeProtrusion;
                    float u0=OffsetU(seed,k,f+200);
                    // 外面、上面、下面（壁に接する面と両端は作らない。隅は隣の辺の出っ張りと重なる）
                    kit.QuadUv(a+down+out_,c+down+out_,c+up+out_,a+up+out_,new Vector2(u0,ledgeV.x),new Vector2(u0+u1,ledgeV.x),new Vector2(u0+u1,ledgeV.y),new Vector2(u0,ledgeV.y),push,AsteriaPart.Structure);
                    kit.QuadUv(a+up,c+up,c+up+out_,a+up+out_,new Vector2(u0,ledgeV.x),new Vector2(u0+u1,ledgeV.x),new Vector2(u0+u1,ledgeV.y),new Vector2(u0,ledgeV.y),Vector3.up,AsteriaPart.Structure);
                    kit.QuadUv(a+down+out_,c+down+out_,c+down,a+down,new Vector2(u0,ledgeV.x),new Vector2(u0+u1,ledgeV.x),new Vector2(u0+u1,ledgeV.y),new Vector2(u0,ledgeV.y),Vector3.down,AsteriaPart.Structure);
                }
                if(style.Wall!=(int)Band.Fins){continue;}
                int fins=Mathf.Max(1,Mathf.FloorToInt(length/FinSpacing));
                Vector3 along=(b[n]-b[k]).normalized;
                Vector3 lo=Vector3.up*zLow,hi=Vector3.up*zHigh;
                for(int i=0;i<fins;i++){
                    float s=(i+0.5f)*length/fins;
                    Vector3 p=Vector3.Lerp(b[k],b[n],s/length);
                    Vector3 w=along*(FinWidth*0.5f),o=push*FinProtrusion;
                    Vector3 baseLow=new Vector3(p.x,b[k].y,p.z)+lo,baseHigh=new Vector3(p.x,b[k].y,p.z)+hi;
                    float v0=finV.x,v1=finV.x+(finV.y-finV.x)*Mathf.Clamp01((zHigh-zLow)/FloorMeters/8f);
                    float ua=OffsetU(seed,k,i+400);
                    // 外面と両側面。縦に長いので、v は小さな範囲を繰り返さず一定の高さへ伸ばす（Panels の無地）
                    kit.QuadUv(baseLow-w+o,baseLow+w+o,baseHigh+w+o,baseHigh-w+o,new Vector2(ua,v0),new Vector2(ua+FinWidth/SheetMeters,v0),new Vector2(ua+FinWidth/SheetMeters,v1),new Vector2(ua,v1),push,AsteriaPart.Structure);
                    kit.QuadUv(baseLow+w,baseLow+w+o,baseHigh+w+o,baseHigh+w,new Vector2(ua,v0),new Vector2(ua+FinProtrusion/SheetMeters,v0),new Vector2(ua+FinProtrusion/SheetMeters,v1),new Vector2(ua,v1),along,AsteriaPart.Structure);
                    kit.QuadUv(baseLow-w+o,baseLow-w,baseHigh-w,baseHigh-w+o,new Vector2(ua,v0),new Vector2(ua+FinProtrusion/SheetMeters,v0),new Vector2(ua+FinProtrusion/SheetMeters,v1),new Vector2(ua,v1),-along,AsteriaPart.Structure);
                }
            }
        }

        /// <summary>帯 Trim の無地の区画（build_kit.py の TRIM7['plain']）。出っ張りの UV に使う。</summary>
        private static readonly Vector2 TrimPlain=new Vector2(0.02f,0.38f);

        private static void AddRoof(AsteriaMeshKit kit,Vector3[] t,long seed,AsteriaKitCatalog.FacadeStyle style){
            var c=new Vector3[4];
            for(int k=0;k<4;k++){c[k]=t[k]+Vector3.up*RoofLift;}
            float l0=Vector3.Distance(c[0],c[1]),l1=Vector3.Distance(c[0],c[3]);
            if(l0<0.05f||l1<0.05f){return;}
            // 屋根は c0→c3 の向きに 4 m ごとの帯へ分け、帯ごとに u をずらす（v を繰り返せないので、帯の v は 1 階ぶんだけ）。
            int strips=Mathf.Max(1,Mathf.CeilToInt(l1/FloorMeters-1e-4f));
            for(int s=0;s<strips;s++){
                float m0=s*FloorMeters,m1=Mathf.Min(l1,(s+1)*FloorMeters);
                float f0=m0/l1,f1=m1/l1;
                Vector2 v=VRange(style.Roof,0f,(m1-m0)/FloorMeters);
                float u0=OffsetU(seed,5,s+100);
                kit.QuadUv(Vector3.Lerp(c[0],c[3],f0),Vector3.Lerp(c[1],c[2],f0),Vector3.Lerp(c[1],c[2],f1),Vector3.Lerp(c[0],c[3],f1),
                    new Vector2(u0,v.x),new Vector2(u0+l0/SheetMeters,v.x),new Vector2(u0+l0/SheetMeters,v.y),new Vector2(u0,v.y),Vector3.up,AsteriaPart.Light);
            }
        }
    }
}
