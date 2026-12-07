using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 着陸艇（全長 18 m・幅 9 m・高さ 5 m、乗員 4 名。寸法表 lander）の手続きのメッシュ。保存しない（実行時に作る）。
    /// 局所座標は X = 右、Y = 上、Z = 機首。原点は脚の接地パッドの底で、左右と前後は中央（機首が +Z 9 m、噴射口が −Z 9 m）。
    /// 形: 先細りの胴（断面は面取りした長方形）の機首側が耐熱材、左右の張り出し（幅 9 m にする）、屋根の窓、4 本の脚と接地パッド、尾の 3 つのノズル、姿勢制御の小さな箱、アンテナ。
    /// 部位（UV1.x）は AsteriaPart.LanderHull〜LanderPlume。噴射は別のメッシュ（Plume）に分ける（噴射が無いときは描かない。発光だけの不透明な殻なので、消せない）。
    /// </summary>
    public static class AsteriaLanderModel{
        /// <summary>胴の断面の高さの中心（地面から。m）。</summary>
        public const float BodyCenterHeight=2.2f;
        /// <summary>噴射の殻の長さ（m）。UV0.y は根元からこの長さまで 0..Length。</summary>
        public const float PlumeLength=6f;

        /// <summary>機体（噴射を除く）。寸法表の全長・幅・高さの許容は、テストで境界から確かめる。</summary>
        public static Mesh BuildBody(){
            var kit=new AsteriaMeshKit{MaxEdge=2.5f};
            float yc=BodyCenterHeight;
            // 胴: 断面（z、半幅、半高）
            Vector3[] Section(float z,float halfWidth,float halfHeight,float centerY,float chamfer=0.3f){
                float cx=halfWidth*chamfer,cy=halfHeight*chamfer;
                var pts=new[]{new Vector2(halfWidth,halfHeight-cy),new Vector2(halfWidth-cx,halfHeight),new Vector2(-halfWidth+cx,halfHeight),new Vector2(-halfWidth,halfHeight-cy),
                    new Vector2(-halfWidth,-halfHeight+cy),new Vector2(-halfWidth+cx,-halfHeight),new Vector2(halfWidth-cx,-halfHeight),new Vector2(halfWidth,-halfHeight+cy)};
                var ring=new Vector3[pts.Length];
                for(int k=0;k<pts.Length;k++){ring[k]=new Vector3(pts[k].x,centerY+pts[k].y,z);}
                return ring;
            }
            Vector3[] s0=Section(-7.5f,2.4f,1.4f,yc),s1=Section(-5f,3.0f,1.7f,yc),s2=Section(0f,3.0f,1.8f,yc),s3=Section(4.5f,2.5f,1.5f,yc),s4=Section(7f,1.6f,1.0f,yc),s5=Section(9f,0.6f,0.4f,yc);
            kit.Loft(s0,s1,AsteriaPart.LanderHull,true,false);
            kit.Loft(s1,s2,AsteriaPart.LanderHull,false,false);
            kit.Loft(s2,s3,AsteriaPart.LanderHull,false,false);
            kit.Loft(s3,s4,AsteriaPart.LanderHeat,false,false);
            kit.Loft(s4,s5,AsteriaPart.LanderHeat,false,true);
            // 左右の張り出し（幅 9 m）
            kit.Box(new Vector3(3.45f,1.4f,-2f),new Vector3(2.1f,1.5f,9f),AsteriaPart.LanderHull);
            kit.Box(new Vector3(-3.45f,1.4f,-2f),new Vector3(2.1f,1.5f,9f),AsteriaPart.LanderHull);
            // 屋根の窓（胴の上へ載る。断面は低く、前へ細る）
            kit.Loft(Section(2.7f,1.3f,0.3f,yc+1.8f+0.2f,0.4f),Section(5.3f,0.8f,0.2f,yc+1.45f+0.1f,0.4f),AsteriaPart.LanderGlass);
            // 脚と接地パッド（4 組。パッドの底が y = 0）
            foreach(float x in new[]{-4.0f,4.0f}){
                foreach(float z in new[]{4.0f,-5.5f}){
                    kit.Box(new Vector3(x,0.4f,z),new Vector3(0.3f,0.55f,0.3f),AsteriaPart.LanderDark);
                    kit.Box(new Vector3(x,0.06f,z),new Vector3(1.1f,0.12f,1.1f),AsteriaPart.LanderDark);
                }
            }
            // 尾の 3 つのノズル（中央が大きい）
            Nozzle(kit,new Vector2(0f,yc),0.7f,1.1f,-7.5f,-9f);
            Nozzle(kit,new Vector2(2.2f,yc-0.6f),0.4f,0.65f,-7.5f,-8.5f);
            Nozzle(kit,new Vector2(-2.2f,yc-0.6f),0.4f,0.65f,-7.5f,-8.5f);
            // 姿勢制御の小さな箱（機首の左右と尾の四隅）とアンテナ
            foreach(float x in new[]{-1.1f,1.1f}){kit.Box(new Vector3(x,yc,6.2f),new Vector3(0.35f,0.35f,0.35f),AsteriaPart.LanderDark);}
            foreach(float x in new[]{-3.2f,3.2f}){foreach(float y in new[]{0.9f,1.9f}){kit.Box(new Vector3(x,y,-6.6f),new Vector3(0.45f,0.3f,0.3f),AsteriaPart.LanderDark);}}
            kit.Box(new Vector3(0f,yc+1.8f+0.3f,-5f),new Vector3(0.12f,0.6f,0.12f),AsteriaPart.LanderDark);
            // 降下用の下向きのノズル（張り出しの底の 4 か所。着陸の最後の逆噴射）
            foreach(Vector2 p in LiftNozzles){kit.Box(new Vector3(p.x,0.55f,p.y),new Vector3(0.55f,0.2f,0.55f),AsteriaPart.LanderDark);}
            return kit.Build("AsteriaLanderBody",0);
        }

        /// <summary>
        /// 噴射の殻（発光だけの細い円錐。尾の中央のノズルの後ろ 6 m、側面の 2 つは 4.8 m）。部位は LanderPlume。UV0.y が根元からの長さ（m）で、
        /// シェーダーが根元ほど明るく先で消える発光にする（先の暗い輪郭は不透明な殻の限界）。
        /// </summary>
        public static Mesh BuildPlume(){
            var kit=new AsteriaMeshKit{MaxEdge=2f};
            float yc=BodyCenterHeight;
            Cone(kit,new Vector2(0f,yc),0.62f,-9f,-9f-PlumeLength);
            Cone(kit,new Vector2(2.2f,yc-0.6f),0.36f,-8.5f,-8.5f-PlumeLength*0.8f);
            Cone(kit,new Vector2(-2.2f,yc-0.6f),0.36f,-8.5f,-8.5f-PlumeLength*0.8f);
            return kit.Build("AsteriaLanderPlume",0);
        }

        /// <summary>下向きのノズルの位置（x, z）。張り出しの底（y = 0.65）の下。</summary>
        public static readonly Vector2[] LiftNozzles={new(3.45f,1.0f),new(3.45f,-5.0f),new(-3.45f,1.0f),new(-3.45f,-5.0f)};
        /// <summary>下向きの噴射の殻の長さ（m）。</summary>
        public const float LiftPlumeLength=4f;

        /// <summary>
        /// 着陸の最後の逆噴射の殻（下向きの細い円錐が 4 本。根元は張り出しの底のノズル、先は下へ LiftPlumeLength m）。部位は LanderPlume。UV0.y は根元からの長さ。
        /// </summary>
        public static Mesh BuildLiftPlume(){
            var kit=new AsteriaMeshKit{MaxEdge=2f};
            foreach(Vector2 p in LiftNozzles){
                var top=new Vector3[12];
                var tip=new Vector3[12];
                for(int k=0;k<12;k++){
                    float a=2*Mathf.PI*k/12;
                    top[k]=new Vector3(p.x+Mathf.Cos(a)*0.26f,0.45f,p.y+Mathf.Sin(a)*0.26f);
                    tip[k]=new Vector3(p.x+Mathf.Cos(a)*0.02f,0.45f-LiftPlumeLength,p.y+Mathf.Sin(a)*0.02f);
                }
                kit.Loft(top,tip,AsteriaPart.LanderPlume,false,false);
            }
            return kit.Build("AsteriaLanderLiftPlume",0);
        }

        private static Vector3[] Circle(Vector2 centerXY,float radius,float z,int segments=12){
            var ring=new Vector3[segments];
            for(int k=0;k<segments;k++){
                float a=2*Mathf.PI*k/segments;
                ring[k]=new Vector3(centerXY.x+Mathf.Cos(a)*radius,centerXY.y+Mathf.Sin(a)*radius,z);
            }
            return ring;
        }

        private static void Nozzle(AsteriaMeshKit kit,Vector2 centerXY,float radiusThroat,float radiusExit,float zStart,float zEnd){
            kit.Loft(Circle(centerXY,radiusThroat,zStart),Circle(centerXY,radiusExit,zEnd),AsteriaPart.LanderDark,false,true);
        }

        private static void Cone(AsteriaMeshKit kit,Vector2 centerXY,float radius,float zStart,float zEnd){
            kit.Loft(Circle(centerXY,radius,zStart),Circle(centerXY,0.03f,zEnd),AsteriaPart.LanderPlume,false,false);
        }
    }
}
