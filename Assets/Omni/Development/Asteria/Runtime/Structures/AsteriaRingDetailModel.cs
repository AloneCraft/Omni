using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 軌道リングの 1 区画（トラスの区切り 1 つ = 1 bay）の実物の部材（Virtual Object の R2 詳細。DevelopmentDocs/Plans/AsteriaVirtualObject.md「リングの詳細」）。
    /// 基材の 1° 区間（中実の角柱）の表面に、シェーダーが模様で描いている弦材・節・斜材を、実際に立ち上がった部材として足す。
    /// 区画の局所座標は AsteriaRingPiece と同じ約束: 原点は中心線の区画の中央、X = 接線（区画の長さ方向。天体座標の左右の約束で符号は問わない。実際の +X は角度が増える向きの逆）、Y = 面の法線、Z = 外向き（幅の方向）。
    /// 区画は曲がらない平らな板として作る（4 km で外周の曲がりは約 0.2 m）。
    /// 部材の UV0 は部材ごとに一定で、基材の模様（弦材の線・節の線）の線の真上の値（シェーダーは明るい枠として描く）。基材と同じ材質で描ける。
    /// </summary>
    public static class AsteriaRingDetailModel{
        /// <summary>弦材（長さ方向の主材）の断面（幅 × 面からの高さ、m）。基材の模様の線の幅（300 m）に合わせる。</summary>
        public const float RailWidth=300,RailHeight=150;
        /// <summary>区画の両端の節（幅方向の梁）の接線方向の厚さ（片側の区画ぶん）と面からの高さ。隣の区画の梁と合わせて、基材の模様の節（250 m）の幅になる。</summary>
        public const float RibWidth=125,RibHeight=120;
        /// <summary>斜材の断面（幅 × 面からの高さ、m）。</summary>
        public const float BraceWidth=100,BraceHeight=80;
        /// <summary>側面の柱と斜材が側面から出る長さ（m）。</summary>
        public const float WallDepth=80;
        /// <summary>長い部材の面の分割の最大の辺の長さ（Radial の対数圧縮は頂点ごとなので、長い辺は途中で形がずれる）。</summary>
        public const float RailMaxEdge=400,LongMaxEdge=800;
        /// <summary>
        /// 節の標識灯（基材のシェーダーが、|UV0.y| = 半幅 − 150 m・節の両端に描く 80 m の発光の点）。梁の上に同じ位置で置き、発光は UV0 で決まるので、梁が基材の標識灯を覆っても消えない。
        /// </summary>
        public const float LampInset=150f,LampSize=80f,LampHeight=6f;
        /// <summary>斜材の桁の再帰の深さ（0 は 1 本の角柱、1 は弦材とジグザグの斜材、2 は斜材もさらに桁）と、その寸法（弦材の中心の半幅は斜材の幅の半分）。</summary>
        public const int GirderDepth=1;
        public static readonly AsteriaMechanicalGirder.Dimensions GirderDimensions=new AsteriaMechanicalGirder.Dimensions(BraceWidth*0.5f,30f,20f,1000f);

        public enum MemberKind{Rail,Rib,Post,Brace,WallBrace,Lamp}

        /// <summary>部材 1 つ。Rail・Rib・Post は中心 Center と大きさ Size の箱、Brace・WallBrace は From から To の角柱（断面 Size.x × Size.y）。</summary>
        public readonly struct Member{
            public readonly MemberKind Kind;
            public readonly Vector3 Center,Size,From,To;
            /// <summary>部材の UV0（基材の模様の線の真上）。</summary>
            public readonly Vector2 Uv;
            public Member(MemberKind kind,Vector3 center,Vector3 size,Vector3 from,Vector3 to,Vector2 uv){
                this.Kind=kind;this.Center=center;this.Size=size;this.From=from;this.To=to;this.Uv=uv;
            }
        }

        /// <summary>
        /// 区画の中心の、1° 区間の中心から数えた弧の長さ（m）の大きさ。節は bay の整数倍の位置にあり、区画の端は節の上。
        /// 局所 +X は角度が増える向きの逆なので、区間の局所の位置は符号が逆になるが、節の並びは原点について対称で、模様は bay の周期なので、描画は変わらない。
        /// </summary>
        public static double CenterX(double bay,int bayIndex)=>(bayIndex+0.5)*bay;

        /// <summary>区画の中心の角度（度、リングの角度の基準から）。segment は 0 から数える 1° 区間の番号。</summary>
        public static double AngleDeg(double radius,int segment,double centerX)=>(segment+0.5)*AsteriaRing.SegmentDeg+centerX/radius*(180/Math.PI);

        /// <summary>
        /// 区画の部材の一覧。width・thickness はリングの幅と厚さ、bay は節の間隔（BayFor。区画の長さ）、centerX は区画の中心の弧の長さ（区間の中心から）、chords は弦材の本数。
        /// 上面と下面（Y = ±thickness/2）の両方に、弦材・両端の節・Warren 形の斜材を、両側面（Z = ±width/2）に柱と斜材を置く。
        /// 節の上には、基材と同じ位置（|UV0.y| = 半幅 − 150 m）に標識灯の部材を置く。
        /// </summary>
        public static List<Member> Plan(double width,double thickness,double bay,double centerX,int chords){
            if(!(width>0)||!(thickness>0)||!(bay>0)){throw new ArgumentOutOfRangeException(nameof(width));}
            if(chords<2){throw new ArgumentOutOfRangeException(nameof(chords));}
            float w=(float)width,t=(float)thickness,l=(float)bay;
            float pitch=w/(chords-1);
            float xa=-l*0.5f+RibWidth,xb=l*0.5f-RibWidth;
            var members=new List<Member>();
            // 基材の模様の周期（bay）の節の値。区画の局所 x から、基材の UV0.x と同じ位相の節を求める（節は bay の整数倍）
            float Joint(float x)=>(float)(Math.Floor((centerX+x)/bay+0.5)*bay);
            Vector2 Uv(float x,float z){
                int line=Mathf.Clamp(Mathf.RoundToInt((z+w*0.5f)/pitch),0,chords-1);
                return new Vector2(Joint(x),-w*0.5f+line*pitch);
            }
            foreach(float s in new[]{1f,-1f}){
                float surface=s*t*0.5f;
                for(int j=0;j<chords;j++){
                    float z=-w*0.5f+j*pitch;
                    members.Add(new Member(MemberKind.Rail,new Vector3(0,surface+s*RailHeight*0.5f,z),new Vector3(l,RailHeight,RailWidth),default,default,Uv(0,z)));
                }
                foreach(float end in new[]{-1f,1f}){
                    float x=end*(l*0.5f-RibWidth*0.5f);
                    members.Add(new Member(MemberKind.Rib,new Vector3(x,surface+s*RibHeight*0.5f,0),new Vector3(RibWidth,RibHeight,w+RailWidth),default,default,Uv(x,0)));
                    // 節の標識灯: 節（梁の外の端、x = ±bay/2）の上の、両側の標識灯の線（基材と同じ UV0）
                    float joint=end*l*0.5f;
                    foreach(float side in new[]{1f,-1f}){
                        float lampZ=side*(w*0.5f-LampInset);
                        members.Add(new Member(MemberKind.Lamp,new Vector3(joint,surface+s*(RibHeight+LampHeight*0.5f),lampZ),new Vector3(LampSize,LampHeight,LampSize),default,default,new Vector2(Joint(joint),lampZ)));
                    }
                }
                float braceY=surface+s*BraceHeight*0.5f;
                for(int j=0;j+1<chords;j++){
                    float z0=-w*0.5f+j*pitch,z1=z0+pitch;
                    bool forward=(j&1)==0;
                    var from=new Vector3(forward?xa:xb,braceY,z0);
                    var to=new Vector3(forward?xb:xa,braceY,z1);
                    members.Add(new Member(MemberKind.Brace,default,new Vector3(BraceWidth,BraceHeight,0),from,to,Uv(0,(z0+z1)*0.5f)));
                }
            }
            foreach(float side in new[]{1f,-1f}){
                float z=side*(w*0.5f+WallDepth*0.5f);
                foreach(float end in new[]{-1f,1f}){
                    float x=end*(l*0.5f-RibWidth*0.5f);
                    members.Add(new Member(MemberKind.Post,new Vector3(x,0,z),new Vector3(RibWidth,t,WallDepth),default,default,Uv(x,side*w*0.5f)));
                }
                bool up=side>0;
                var from=new Vector3(xa,up?-t*0.5f:t*0.5f,z);
                var to=new Vector3(xb,up?t*0.5f:-t*0.5f,z);
                members.Add(new Member(MemberKind.WallBrace,default,new Vector3(WallDepth,BraceWidth,0),from,to,Uv(0,side*w*0.5f)));
            }
            return members;
        }

        /// <summary>区画のメッシュ。部材の数や三角形の数は <see cref="Plan"/> と MaxEdge で決まる（リング A で約 3,000 三角形）。</summary>
        public static Mesh Build(string name,double width,double thickness,double bay,double centerX,int chords){
            var kit=new AsteriaMeshKit();
            foreach(Member m in Plan(width,thickness,bay,centerX,chords)){
                // 標識灯だけは基材の模様と同じ UV0 を一定に使い（発光は UV0 で決まる）、Tag は 0。
                // ほかの部材は面の上の長さの UV0 を持ち、機械の細部（Tag 1。シェーダーが鋲と目地の法線を揺らし、基材の弦材の塗りは使わない）として描く。
                bool lamp=m.Kind==MemberKind.Lamp;
                kit.UvOverride=lamp?m.Uv:(Vector2?)null;
                kit.Tag=lamp?0f:1f;
                switch(m.Kind){
                    case MemberKind.Rail:
                        // 基材に接する面（上面の部材は下向き、下面の部材は上向き）は作らない。ただし外側の弦材は基材の側面より外へ張り出す（断面が 300 m で中心が側面の上）ので、
                        // 張り出した部分の面が欠けないよう、接する面も作る（基材の内側の面は裏面として捨てられる）
                        kit.MaxEdge=RailMaxEdge;
                        kit.Beam(m.Center,m.Size,Mathf.Abs(m.Center.z)>=(float)width*0.5f-1f?Vector3.zero:(m.Center.y>0?Vector3.down:Vector3.up),AsteriaPart.Structure);
                        break;
                    case MemberKind.Lamp:
                        // 標識灯は発光だけ（UV0 が一定なので、面の向きに依らず同じ明るさ）
                        kit.MaxEdge=LongMaxEdge;
                        kit.Box(m.Center,m.Size,AsteriaPart.Structure);
                        break;
                    case MemberKind.Rib:
                        // 梁は幅の全体より左右に 150 m ずつ張り出すので、接する面も作る
                        kit.MaxEdge=LongMaxEdge;
                        kit.Beam(m.Center,m.Size,Vector3.zero,AsteriaPart.Structure);
                        break;
                    case MemberKind.Post:
                        // 側面の柱: 基材の側面に接する面（+Z 側の柱は −Z 向き、−Z 側は +Z 向き）は作らない
                        kit.MaxEdge=LongMaxEdge;
                        kit.Beam(m.Center,m.Size,m.Center.z>0?Vector3.back:Vector3.forward,AsteriaPart.Structure);
                        break;
                    case MemberKind.Brace:{
                        // 斜材は機械の桁（弦材 2 本とジグザグの斜材。斜材はさらに桁、再帰の深さ GirderDepth）。桁の面（局所の Y が面の法線）の中で、長さに直交する向きへ弦材を開く。
                        kit.MaxEdge=RailMaxEdge;
                        Vector3 across=Vector3.Cross(m.To-m.From,Vector3.up);
                        AsteriaMechanicalGirder.Build(kit,m.From,m.To,across,GirderDepth,GirderDimensions,AsteriaPart.Structure);
                        break;
                    }
                    case MemberKind.WallBrace:{
                        kit.MaxEdge=RailMaxEdge;
                        // 断面の横（Prism の side）が側面から出る向き、縦（up）が側面の中の向き
                        float d=m.Size.x*0.5f,w=m.Size.y*0.5f;
                        kit.Prism(new[]{new Vector2(-d,-w),new Vector2(d,-w),new Vector2(d,w),new Vector2(-d,w)},m.From,m.To,AsteriaPart.Structure);
                        break;
                    }
                }
            }
            return kit.Build(name,0);
        }
    }
}
