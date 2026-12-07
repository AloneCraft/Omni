using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 名所の形（寸法表 landmarks から）。設計図のスクリプト（仕様/Asteria/blender/build_sheets.py の sheet_central_spire、gothic_tower、
    /// sheet_hero_tower）と同じ規則で、同じ寸法の形を作ります（QG1 で承認した形）。
    /// 局所座標は X = 東、Y = 上、Z = 北（設計図の Blender は x = 東、y = 北、z = 上）。原点は名所の中心の地面。
    /// </summary>
    public static class AsteriaLandmarkModel{
        /// <summary>
        /// 夜に足元から照らし上げる名所の印（UV2 = (足元からの高さ, −1, 名所の高さ, 0)。AsteriaStructurePass.hlsl が高さに応じて弱める光を足す）。
        /// スパイアと名所の塔だけに付けます（夜の主役。峡谷とレイヤードシティの建物は照らさない）。
        /// </summary>
        private static void Floodlit(AsteriaMeshKit kit,double height){
            kit.Occlusion=-1;
            kit.OcclusionGround=0;
            kit.Seed=(float)height;
        }

        /// <summary>セントラルスパイアの主塔（4 段・縦の稜線・段の縁の金の帯・角の小尖塔・頂部・8 本の支え・根元の小尖塔 12 本）。</summary>
        public static AsteriaMeshKit SpireTower(AsteriaWorld world){
            AsteriaNode cs=world.Node("landmarks","centralSpire");
            var kit=new AsteriaMeshKit();
            var tiers=cs.Children("tiers");
            Floodlit(kit,tiers[tiers.Count-1].Number("top"));
            float z=0;
            for(int i=0;i<tiers.Count;i++){
                float top=(float)tiers[i].Number("top"),w=(float)tiers[i].Number("width");
                kit.Frustum(Vector2.zero,z,top,new Vector2(w,w),new Vector2(w*0.94f,w*0.94f),AsteriaPart.Structure,0.18f);
                // 縦の稜線（各面 5 本）
                for(int side=0;side<4;side++){
                    for(int k=-2;k<=2;k++){
                        float ang=side*Mathf.PI/2,off=w*0.5f,along=k*w*0.17f;
                        float cx=Mathf.Cos(ang)*off-Mathf.Sin(ang)*along,cy=Mathf.Sin(ang)*off+Mathf.Cos(ang)*along;
                        float fin=w*0.035f;
                        float sx=side%2==1?fin:fin*1.6f,sy=side%2==1?fin*1.6f:fin;
                        kit.Box(new Vector3(cx,(z+top)/2,cy),new Vector3(sx,top-z,sy),AsteriaPart.Dark);
                    }
                }
                // 段の縁の灯（金の帯）
                kit.Frustum(Vector2.zero,top-40,top,new Vector2(w*0.95f,w*0.95f),new Vector2(w*0.95f,w*0.95f),AsteriaPart.Gold,0.18f);
                // 段の角の小尖塔（面取りした 8 角の頂点）
                float hw=w*0.47f,tierHeight=top-z;
                for(int k=0;k<8;k++){
                    float ang=(22.5f+45*k)*Mathf.Deg2Rad;
                    var p=new Vector2(Mathf.Cos(ang)*hw*1.08f,Mathf.Sin(ang)*hw*1.08f);
                    float pw=w*0.07f,ph=tierHeight*0.32f;
                    kit.Frustum(p,top,top+ph,new Vector2(pw,pw),new Vector2(pw*0.6f,pw*0.6f),AsteriaPart.Structure,0.2f);
                    kit.Frustum(p,top+ph,top+ph*1.6f,new Vector2(pw*0.6f,pw*0.6f),new Vector2(pw*0.04f,pw*0.04f),AsteriaPart.Gold,0.2f);
                }
                z=top;
            }
            AsteriaNode crown=cs.Child("crown");
            float crownBase=(float)crown.Number("baseWidth");
            kit.Frustum(Vector2.zero,z,(float)crown.Number("top"),new Vector2(crownBase,crownBase),new Vector2(2,2),AsteriaPart.Gold,0.2f);
            // 三角の支え（厚さ 80 m）
            AsteriaNode bt=cs.Child("buttresses");
            int count=bt.Integer("count");
            float reach=(float)bt.Number("reach"),btop=(float)bt.Number("top");
            float baseHalf=(float)tiers[0].Number("width")/2;
            for(int k=0;k<count;k++){
                float ang=2*Mathf.PI*k/count+Mathf.PI/count;
                var d=new Vector3(Mathf.Cos(ang),0,Mathf.Sin(ang));
                var side=new Vector3(-d.z,0,d.x)*40;
                Vector3 p0=d*(baseHalf*0.9f);
                var pts=new[]{p0,p0+d*reach,p0+Vector3.up*btop};
                kit.Loft(new[]{pts[0]-side,pts[1]-side,pts[2]-side},new[]{pts[0]+side,pts[1]+side,pts[2]+side},AsteriaPart.Dark);
            }
            // 根元を囲む小尖塔の輪（12 本）
            float rr=(float)tiers[0].Number("width")*0.95f;
            for(int k=0;k<12;k++){
                float ang=(15+30*k)*Mathf.Deg2Rad;
                var p=new Vector2(Mathf.Cos(ang)*rr,Mathf.Sin(ang)*rr);
                kit.Frustum(p,0,1400,new Vector2(160,160),new Vector2(90,90),AsteriaPart.Structure,0.2f);
                kit.Frustum(p,1400,1900,new Vector2(90,90),new Vector2(4,4),AsteriaPart.Gold,0.2f);
            }
            return kit;
        }

        /// <summary>スパイアの副塔 4 本（半径 secondaryRadius、45° から 90° おき。幅は高さの 1/6、上 2 割が金の角錐）。</summary>
        public static AsteriaMeshKit SpireSecondaries(AsteriaWorld world){
            AsteriaNode cs=world.Node("landmarks","centralSpire");
            var kit=new AsteriaMeshKit();
            double[] heights=cs.Numbers("secondaryHeights");
            double tallest=0;
            foreach(double h in heights){tallest=Math.Max(tallest,h);}
            Floodlit(kit,tallest);
            float radius=(float)cs.Number("secondaryRadius");
            for(int k=0;k<heights.Length;k++){
                float ang=(45+90*k)*Mathf.Deg2Rad,h=(float)heights[k],w=h/6;
                var c=new Vector2(Mathf.Cos(ang)*radius,Mathf.Sin(ang)*radius);
                kit.Frustum(c,0,h*0.8f,new Vector2(w,w),new Vector2(w*0.7f,w*0.7f),AsteriaPart.Structure,0.2f);
                kit.Frustum(c,h*0.8f,h,new Vector2(w*0.5f,w*0.5f),new Vector2(w*0.05f,w*0.05f),AsteriaPart.Gold,0.2f);
            }
            return kit;
        }

        /// <summary>広場の同心の壁（半径 plazaRingRadii、幅と高さ plazaWall）と 8 本の大通り（幅 120 m、2.6 km から 30 km）。</summary>
        public static AsteriaMeshKit SpirePlaza(AsteriaWorld world){
            AsteriaNode cs=world.Node("landmarks","centralSpire");
            var kit=new AsteriaMeshKit();
            AsteriaNode wall=cs.Child("plazaWall");
            float width=(float)wall.Number("width"),height=(float)wall.Number("height");
            double[] radii=cs.Numbers("plazaRingRadii");
            foreach(double r in radii){
                // 外周が 200 m 以下の区間になる分割
                int segments=Mathf.Max(64,Mathf.CeilToInt((float)(2*Math.PI*r/kit.MaxEdge)));
                kit.Annulus(Vector2.zero,(float)r-width/2,(float)r+width/2,0,height,segments,AsteriaPart.Light);
            }
            float outer=(float)radii[radii.Length-1];
            var profile=new[]{new Vector2(-60,0),new Vector2(60,0),new Vector2(60,4),new Vector2(-60,4)};
            for(int k=0;k<8;k++){
                float ang=(22.5f+45*k)*Mathf.Deg2Rad;
                var a=new Vector3(Mathf.Cos(ang),0,Mathf.Sin(ang));
                kit.Prism(profile,a*2600,a*outer,AsteriaPart.Light);
            }
            return kit;
        }

        /// <summary>発着台の中心の、名所の塔の中心からの北への距離（m。塔の北面 + 発着台の半径 + 6 m。夜の通りの原点もこの真下）。</summary>
        public static float PadNorthOffset(AsteriaWorld world){
            double[] footprint=world.Node("landmarks","heroTower").Numbers("footprint");
            return (float)footprint[1]/2+(float)world.Node("lander","landingPad").Number("diameter")/2+6;
        }

        /// <summary>名所の塔と双子の塔、空中通路（手すりと下面の灯り）、北側の発着台、西の面の垂れ幕。</summary>
        public static AsteriaMeshKit HeroTowers(AsteriaWorld world){
            AsteriaNode ht=world.Node("landmarks","heroTower");
            var kit=new AsteriaMeshKit();
            Floodlit(kit,ht.Number("height"));
            double[] footprint=ht.Numbers("footprint");
            float fx=(float)footprint[0],fy=(float)footprint[1];
            var tiers=ht.Children("tiers");
            var mainTiers=new (float Top,float Scale)[tiers.Count];
            for(int i=0;i<tiers.Count;i++){mainTiers[i]=((float)tiers[i].Number("top"),(float)tiers[i].Number("scale"));}
            GothicTower(kit,Vector2.zero,new Vector2(fx,fy),mainTiers);
            AsteriaNode twin=ht.Child("twin");
            double[] offset=twin.Numbers("offset"),twinFootprint=twin.Numbers("footprint");
            float tx=(float)offset[0],th=(float)twin.Number("height");
            GothicTower(kit,new Vector2(tx,(float)offset[1]),new Vector2((float)twinFootprint[0],(float)twinFootprint[1]),
                new[]{(th*0.42f,1.0f),(th*0.75f,0.78f),(th*0.93f,0.55f),(th,0.2f)});
            // 空中通路（床の厚さ 6 m、両側の手すり、下面の灯り）
            float ww=(float)ht.Number("walkwayWidth"),rail=(float)ht.Number("railingHeight");
            float x0=fx/2,x1=tx-(float)twinFootprint[0]/2;
            foreach(double altitude in ht.Numbers("walkwayAltitudes")){
                float alt=(float)altitude;
                kit.Box(new Vector3((x0+x1)/2,alt-3,0),new Vector3(x1-x0,6,ww),AsteriaPart.Light);
                foreach(int s in new[]{-1,1}){
                    kit.Box(new Vector3((x0+x1)/2,alt+rail/2,s*(ww/2-0.3f)),new Vector3(x1-x0,rail,0.3f),AsteriaPart.Dark);
                }
                kit.Box(new Vector3((x0+x1)/2,alt-6.5f,0),new Vector3(x1-x0,1,ww*0.6f),AsteriaPart.Gold);
            }
            // 発着台（主塔の北側、高さ landingPad.altitude）。中心に昇降台の開口を開け、真下に昇降台の柱 4 本を立てる（AsteriaElevatorModel。台は AsteriaLandmarks が動かす）
            AsteriaNode pad=world.Node("lander","landingPad");
            float pr=(float)pad.Number("diameter")/2,padAlt=(float)pad.Number("altitude");
            float py=PadNorthOffset(world);
            AsteriaElevatorModel.PadWithOpening(kit,new Vector3(0,padAlt-AsteriaElevatorModel.PadThickness,py),pr,AsteriaElevatorModel.PadThickness,AsteriaElevatorModel.OpeningSize,48,AsteriaPart.Light);
            AsteriaElevatorModel.AddPillars(kit,py,padAlt);
            kit.Box(new Vector3(0,padAlt-8,fy/2+3),new Vector3(12,12,10),AsteriaPart.Dark);
            kit.Annulus(new Vector2(0,py),pr-1.5f,pr-0.8f,padAlt,padAlt+0.05f,48,AsteriaPart.Gold);
            // 垂れ幕（西の面）。設計図は壁の 2 m 外だが、縦の稜線（幅 20 m、壁から 10 m 張り出す）が中央を貫いて文字が隠れるので、
            // 稜線の外（壁から 12 m）に吊ります（台本 C3b: 文字が読めること）。
            AsteriaNode banner=ht.Child("banner");
            float bw=(float)banner.Number("width"),bh=(float)banner.Number("height");
            kit.Box(new Vector3(-fx/2-12,2050,0),new Vector3(2,bh,bw),AsteriaPart.Banner);
            return kit;
        }

        /// <summary>名所の塔の形（設計図の gothic_tower）。tiers: (上端 m, 倍率)。最後の段は金の尖塔。</summary>
        public static void GothicTower(AsteriaMeshKit kit,Vector2 center,Vector2 footprint,(float Top,float Scale)[] tiers){
            float z=0;
            for(int i=0;i<tiers.Length;i++){
                (float top,float s)=tiers[i];
                float sx=footprint.x*s,sy=footprint.y*s;
                if(i==tiers.Length-1){
                    kit.Frustum(center,z,top,new Vector2(sx,sy),new Vector2(sx*0.05f,sy*0.05f),AsteriaPart.Gold,0.2f);
                    break;
                }
                kit.Frustum(center,z,top,new Vector2(sx,sy),new Vector2(sx*0.95f,sy*0.95f),AsteriaPart.Structure,0.16f);
                for(int side=0;side<4;side++){
                    float length=side%2==1?sx:sy;
                    for(int k=-1;k<=1;k++){
                        float ang=side*Mathf.PI/2,off=(side%2==0?sx:sy)*0.5f,along=k*length*0.3f;
                        float cx=center.x+Mathf.Cos(ang)*off-Mathf.Sin(ang)*along,cy=center.y+Mathf.Sin(ang)*off+Mathf.Cos(ang)*along;
                        float rib=Mathf.Min(sx,sy)*0.05f;
                        kit.Box(new Vector3(cx,(z+top)/2,cy),new Vector3(rib,top-z,rib),AsteriaPart.Dark);
                    }
                }
                for(int k=0;k<4;k++){
                    float px=center.x+(k==0||k==3?1:-1)*sx*0.46f,py=center.y+(k<2?1:-1)*sy*0.46f;
                    float pw=Mathf.Min(sx,sy)*0.09f,ph=(top-z)*0.3f;
                    kit.Frustum(new Vector2(px,py),top,top+ph,new Vector2(pw,pw),new Vector2(pw*0.5f,pw*0.5f),AsteriaPart.Structure,0.2f);
                    kit.Frustum(new Vector2(px,py),top+ph,top+ph*1.5f,new Vector2(pw*0.5f,pw*0.5f),new Vector2(1,1),AsteriaPart.Gold,0.2f);
                }
                kit.Frustum(center,top-12,top,new Vector2(sx*0.96f,sy*0.96f),new Vector2(sx*0.96f,sy*0.96f),AsteriaPart.Gold,0.16f);
                z=top;
            }
        }
    }
}
