using System;
using NUnit.Framework;
using Omni.SolarSystem.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// SolarSystem の背景（実在の恒星の点）。方向の軸（天体の暦と同じ J2000 黄道）、升目の表が星を取りこぼさないこと、
    /// そして C# の表の作り方と HLSL の引き方が一致して、星が実際にその方向へ描かれることを確かめる。
    /// </summary>
    public sealed class SolarSkyTests{
        private const double Epsilon=1e-6;
        private static readonly double Obliquity=SolarSkyAuthoring.ObliquityDegrees*Math.PI/180;

        [Test]public void TheCelestialAxesLandOnTheEclipticWorldAxes(){
            // 春分点は +X、赤道座標の北極は黄道北 (+Y) から黄経 90° (+Z) の側へ傾斜角だけ離れる（暦の Y = 黄道北、Z = 黄経 90° と同じ）。
            SolarSkyAuthoring.WorldDirection(0,0,out double x,out double y,out double z);
            Assert.That(x,Is.EqualTo(1).Within(Epsilon));Assert.That(y,Is.EqualTo(0).Within(Epsilon));Assert.That(z,Is.EqualTo(0).Within(Epsilon));
            SolarSkyAuthoring.WorldDirection(0,90,out x,out y,out z);
            Assert.That(x,Is.EqualTo(0).Within(Epsilon));Assert.That(y,Is.EqualTo(Math.Cos(Obliquity)).Within(Epsilon));Assert.That(z,Is.EqualTo(Math.Sin(Obliquity)).Within(Epsilon));
            SolarSkyAuthoring.WorldDirection(90,0,out x,out y,out z);
            Assert.That(x,Is.EqualTo(0).Within(Epsilon));Assert.That(y,Is.EqualTo(-Math.Sin(Obliquity)).Within(Epsilon));Assert.That(z,Is.EqualTo(Math.Cos(Obliquity)).Within(Epsilon));
        }

        [Test]public void TheCatalogHasTheBrightStarsAtTheirRealPlaces(){
            SolarSkyAuthoring.CatalogStar[] stars=SolarSkyAuthoring.ReadCatalog(System.IO.File.ReadAllBytes(SolarSkyAuthoring.CatalogPath));
            Assert.That(stars.Length,Is.GreaterThan(9000));
            int brightest=0;
            for(int i=1;i<stars.Length;i++){if(stars[i].V<stars[brightest].V){brightest=i;}}
            // シリウス（赤経 101.287°、赤緯 −16.716°、V = −1.46）が最も明るい。
            Assert.That(stars[brightest].V,Is.EqualTo(-1.46f).Within(0.02f));
            Assert.That(stars[brightest].Ra,Is.EqualTo(101.287).Within(0.05));Assert.That(stars[brightest].Dec,Is.EqualTo(-16.716).Within(0.05));
        }

        [Test]public void EveryStarIsFoundInTheCellsAroundIt(){
            SolarSkyAuthoring.Entry[] entries=SolarSkyAuthoring.ToEntries(SolarSkyAuthoring.ReadCatalog(System.IO.File.ReadAllBytes(SolarSkyAuthoring.CatalogPath)));
            SolarSkyAuthoring.BuildTables(entries,out float[] cells,out Vector4[] list,out int overflow,out int maxCount,out int listCount);
            Assert.That(overflow,Is.Zero,"升目の上限で星を落としてはいけない");
            Assert.That(maxCount,Is.LessThanOrEqualTo(SolarSkyAuthoring.MaxPerCell));
            double margin=SolarSkyAuthoring.MarginDegrees*Math.PI/180*0.9;
            int missing=0;
            for(int i=0;i<entries.Length;i++){
                SolarSkyAuthoring.Entry e=entries[i];
                double n=Math.Sqrt(e.X*e.X+e.Y*e.Y+e.Z*e.Z),sx=e.X/n,sy=e.Y/n,sz=e.Z/n;
                // 星の方向から余白の内で少しずれた方向（画素が星の近くにあるとき）でも、その升目に星が入っている。
                double hx=Math.Abs(sy)<0.9?0:1,hy=Math.Abs(sy)<0.9?1:0;
                double t1x=-sz*hy,t1y=sz*hx,t1z=sx*hy-sy*hx,t1n=Math.Sqrt(t1x*t1x+t1y*t1y+t1z*t1z);t1x/=t1n;t1y/=t1n;t1z/=t1n;
                double t2x=sy*t1z-sz*t1y,t2y=sz*t1x-sx*t1z,t2z=sx*t1y-sy*t1x;
                for(int k=0;k<8;k++){
                    double a=k*Math.PI/4;
                    double px=sx+(t1x*Math.Cos(a)+t2x*Math.Sin(a))*margin,py=sy+(t1y*Math.Cos(a)+t2y*Math.Sin(a))*margin,pz=sz+(t1z*Math.Cos(a)+t2z*Math.Sin(a))*margin;
                    if(!Contains(cells,list,px,py,pz,(float)sx,(float)sy,(float)sz)){missing++;}
                }
            }
            // 余白の円は升目の境界を斜めに横切るので、角の取りこぼしがごくわずかに出てもよい（星の広がりの縁、輝度は芯の 1% 未満）。
            Assert.That(missing,Is.LessThan(entries.Length*8/1000),"余白の内の方向で星が見つからない件数");
        }

        private static bool Contains(float[] cells,Vector4[] list,double x,double y,double z,float starX,float starY,float starZ){
            SolarSkyAuthoring.Cell(x,y,z,out int cellX,out int cellY,out int face);
            int code=(int)(cells[(face*SolarSkyAuthoring.Resolution+cellY)*SolarSkyAuthoring.Resolution+cellX]+0.5f);
            int start=code/SolarSkyAuthoring.CountRange,count=code%SolarSkyAuthoring.CountRange;
            for(int i=0;i<count;i++){
                Vector4 a=list[(start+i)*2];
                if(Mathf.Abs(a.x-starX)+Mathf.Abs(a.y-starY)+Mathf.Abs(a.z-starZ)<1e-5f){return true;}
            }
            return false;
        }

        [Test]public void TheSkyboxDrawsSiriusWhereTheCatalogPutsItAndNothingAtTheOppositePoint(){
            Material material=AssetDatabase.LoadAssetAtPath<Material>(SolarSkyAuthoring.MaterialPath);
            Assert.That(material,Is.Not.Null,"sky-build でスカイボックスの材質を作ってから試験する");
            SolarSkyAuthoring.WorldDirection(101.287,-16.716,out double sx,out double sy,out double sz);
            var siriusDirection=new Vector3((float)sx,(float)sy,(float)sz).normalized;
            var preview=EditorSceneManager.NewPreviewScene();
            var go=new GameObject("Solar sky owned fixture");SceneManager.MoveGameObjectToScene(go,preview);
            var camera=go.AddComponent<Camera>();camera.scene=preview;camera.fieldOfView=20;camera.nearClipPlane=.01f;camera.farClipPlane=10;
            camera.clearFlags=CameraClearFlags.Skybox;camera.allowHDR=true;
            go.AddComponent<Skybox>().material=material;
            go.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing=false;
            var rt=new RenderTexture(256,256,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);rt.Create();camera.targetTexture=rt;
            var image=new Texture2D(256,256,TextureFormat.RGBAFloat,false,true);
            var saved=RenderTexture.active;
            try{
                camera.transform.rotation=Quaternion.LookRotation(siriusDirection,Vector3.up);
                float atSirius=BrightestAround(camera,rt,image,128,128,3);
                camera.transform.rotation=Quaternion.LookRotation(-siriusDirection,Vector3.up);
                float opposite=BrightestAround(camera,rt,image,128,128,3);
                Assert.That(atSirius,Is.GreaterThan(1f),"シリウスは明るい点として画面の中心に描かれる（HDR で 1 を超える）");
                Assert.That(opposite,Is.LessThan(0.5f),"シリウスの反対側の中心には明るい星がない");
            }finally{
                RenderTexture.active=saved;camera.targetTexture=null;
                UnityEngine.Object.DestroyImmediate(image);rt.Release();UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(go);EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private static float BrightestAround(Camera camera,RenderTexture rt,Texture2D image,int cx,int cy,int radius){
            camera.Render();
            RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);image.Apply();
            float best=0;
            for(int y=cy-radius;y<=cy+radius;y++)for(int x=cx-radius;x<=cx+radius;x++){
                Color c=image.GetPixel(x,y);best=Mathf.Max(best,Mathf.Max(c.r,Mathf.Max(c.g,c.b)));
            }
            return best;
        }
    }
}
