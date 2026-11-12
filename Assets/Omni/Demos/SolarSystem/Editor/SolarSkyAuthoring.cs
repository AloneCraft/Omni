using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem の背景（実在の恒星を点で描くスカイボックス）の表と材質を作ります。
    /// 星は CosmicScale の階層デモと同じエール輝星カタログ第5版（BSC5、Tools/Build-CosmicHierarchyCatalogs.py が変換した HierarchyStars.bytes）。
    /// 方向は赤道座標（J2000）を黄道座標へ回し、SolarSystem のワールド（Y = 黄道北、X = 春分点、Z = 黄経 90°）へ並べ替えます（天体の暦と同じ軸）。
    /// 表は立方体の面ごとの升目（Shaders/SolarSky.shader の SolarSkyCell と同じ写像）で、星の近くの升目にも同じ星を重ねて入れます。
    /// 同じカタログからは同じ表ができます（乱数なし）。Edit Mode でだけ呼びます。
    /// </summary>
    public static class SolarSkyAuthoring{
        public const string CatalogPath="Assets/Omni/Demos/CosmicScale/Data/HierarchyStars.bytes";
        public static readonly string ShaderPath=SolarSystemSceneBuilder.Folder+"/Shaders/SolarSky.shader";
        public static readonly string MaterialPath=SolarSystemSceneBuilder.Folder+"/Materials/SolarSky.mat";
        public static readonly string CellsPath=SolarSystemSceneBuilder.Folder+"/Textures/SolarSkyCells.asset";
        public static readonly string StarsPath=SolarSystemSceneBuilder.Folder+"/Textures/SolarSkyStars.asset";
        /// <summary>面ごとの升目の分割数（1 升目は面の中心でおよそ 0.7°。表の大きさ＝リポジトリの容量を小さく保つため粗くし、星は余白の重ねで取りこぼさない）。</summary>
        public const int Resolution=128;
        /// <summary>星の近くの升目へ重ねる余白（度）。星の広がり（画素の約 2 個ぶん）がこの内に収まる。</summary>
        public const double MarginDegrees=0.3;
        /// <summary>1 升目に入れる星の上限（個数は 6 ビット）。超えた分は暗い星から落とします。</summary>
        public const int MaxPerCell=63;
        /// <summary>升目の値は 開始位置 × CountRange ＋ 個数（float で正確に持てる範囲）。</summary>
        public const int CountRange=64;
        public const int ListWidth=1024;
        /// <summary>J2000 の黄道傾斜角（度）。</summary>
        public const double ObliquityDegrees=23.439291111;

        public readonly struct CatalogStar{
            public readonly double Ra,Dec;public readonly float V,BV;
            public CatalogStar(double ra,double dec,float v,float bv){this.Ra=ra;this.Dec=dec;this.V=v;this.BV=bv;}
        }

        public readonly struct Entry{
            public readonly double X,Y,Z;public readonly float Magnitude,R,G,B;
            public Entry(double x,double y,double z,float magnitude,float r,float g,float b){this.X=x;this.Y=y;this.Z=z;this.Magnitude=magnitude;this.R=r;this.G=g;this.B=b;}
        }

        /// <summary>資産と材質を作り（既存なら更新し）、材質を返します。読み込み中の SolarSystem が保存済みなら、その背景をこの材質へ替えて保存します。</summary>
        public static Material Build(){
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling){throw new InvalidOperationException("Edit Mode で、コンパイルの終了後に実行してください。");}
            Directory.CreateDirectory(SolarSystemSceneBuilder.Folder+"/Textures");
            Directory.CreateDirectory(SolarSystemSceneBuilder.Folder+"/Materials");
            CatalogStar[] stars=ReadCatalog(File.ReadAllBytes(CatalogPath));
            Entry[] entries=ToEntries(stars);
            BuildTables(entries,out float[] cells,out Vector4[] list,out int overflow,out int maxCount,out int listCount);
            Texture2D cellTexture=NewTexture(Resolution,Resolution*6,TextureFormat.RFloat);
            cellTexture.SetPixelData(cells,0);cellTexture.Apply(false,false);
            int rows=(listCount*2+ListWidth-1)/ListWidth;
            var padded=new Vector4[ListWidth*Math.Max(rows,1)];
            Array.Copy(list,padded,list.Length);
            Texture2D starTexture=NewTexture(ListWidth,Math.Max(rows,1),TextureFormat.RGBAFloat);
            starTexture.SetPixelData(padded,0);starTexture.Apply(false,false);
            cellTexture=SolarSystemSceneBuilder.SaveAsset(cellTexture,CellsPath);
            starTexture=SolarSystemSceneBuilder.SaveAsset(starTexture,StarsPath);
            Shader shader=SolarSystemSceneBuilder.Load<Shader>(ShaderPath);
            Material material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){material=new Material(shader){name="SolarSky"};AssetDatabase.CreateAsset(material,MaterialPath);}
            else if(material.shader!=shader){material.shader=shader;}
            material.SetFloat("_Exposure",1f);
            material.SetTexture("_SolarSkyCells",cellTexture);material.SetTexture("_SolarSkyStars",starTexture);
            material.SetVector("_SolarSkyGrid",new Vector4(Resolution,(float)(MarginDegrees*Math.PI/180),ListWidth,0));
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Debug.Log(Report(stars.Length,entries.Length,listCount,maxCount,overflow));
            return material;
        }

        /// <summary>sky-build コマンド: 資産を作り、読み込み中の SolarSystem（未保存の変更がない）の背景をこの材質へ替えて保存します。</summary>
        public static string BuildAndApply(){
            Material material=Build();
            Scene scene=SceneManager.GetSceneByPath(SolarSystemSceneBuilder.ScenePath);
            string where;
            if(!scene.IsValid()||!scene.isLoaded){where="Scene は開いていないので背景は替えていません（次の build か、Scene を開いてからもう一度）。";}
            else if(scene.isDirty){where="Scene に未保存の変更があるので背景は替えていません（保存してからもう一度）。";}
            else{
                var previous=SceneManager.GetActiveScene();
                SceneManager.SetActiveScene(scene);
                try{
                    RenderSettings.skybox=material;
                    EditorSceneManager.MarkSceneDirty(scene);
                    if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("SolarSystem の保存に失敗しました。");}
                }finally{if(previous.IsValid()&&previous.isLoaded&&previous!=scene){SceneManager.SetActiveScene(previous);}}
                where="SolarSystem の背景を替えて保存しました。";
            }
            return "sky built; "+where;
        }

        private static Texture2D NewTexture(int width,int height,TextureFormat format){
            return new Texture2D(width,height,format,false,true){name="SolarSky",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,anisoLevel=0};
        }

        private static string Report(int stars,int entries,int listCount,int maxCount,int overflow){
            return string.Format(CultureInfo.InvariantCulture,"[SolarSky] stars={0}; entries={1}; cellEntries={2}; maxPerCell={3}; overflowDropped={4}; grid={5}x{5}x6; margin={6}deg",stars,entries,listCount,maxCount,overflow,Resolution,MarginDegrees);
        }

        public static CatalogStar[] ReadCatalog(byte[] bytes){
            using var reader=new BinaryReader(new MemoryStream(bytes));
            string magic=new string(reader.ReadChars(4));
            if(magic!="CHS1"){throw new InvalidDataException("恒星カタログの形式が違います: "+magic+"（期待 CHS1）");}
            int count=reader.ReadInt32();
            var stars=new CatalogStar[count];
            for(int i=0;i<count;i++){
                float ra=reader.ReadSingle(),dec=reader.ReadSingle();reader.ReadSingle();
                float v=reader.ReadSingle(),bv=reader.ReadSingle();reader.ReadByte();
                stars[i]=new CatalogStar(ra,dec,v,bv);
            }
            return stars;
        }

        /// <summary>赤経・赤緯（度、J2000）から SolarSystem のワールドの単位方向へ。</summary>
        public static void WorldDirection(double raDegrees,double decDegrees,out double x,out double y,out double z){
            double ra=raDegrees*Math.PI/180,dec=decDegrees*Math.PI/180;
            double ex=Math.Cos(dec)*Math.Cos(ra),ey=Math.Cos(dec)*Math.Sin(ra),ez=Math.Sin(dec);
            double obliquity=ObliquityDegrees*Math.PI/180,c=Math.Cos(obliquity),s=Math.Sin(obliquity);
            // 赤道 → 黄道（x 軸まわりに −ε）。右手系の黄道 (x, y, z) をワールド（左手系）の (x, z, y) へ並べ替える（暦の SwapYZ と同じ）。
            double ecliptic_x=ex,ecliptic_y=ey*c+ez*s,ecliptic_z=-ey*s+ez*c;
            x=ecliptic_x;y=ecliptic_z;z=ecliptic_y;
        }

        public static Entry[] ToEntries(CatalogStar[] stars){
            var entries=new Entry[stars.Length];
            for(int i=0;i<stars.Length;i++){
                WorldDirection(stars[i].Ra,stars[i].Dec,out double x,out double y,out double z);
                float bv=float.IsNaN(stars[i].BV)?0.65f:Mathf.Clamp(stars[i].BV,-0.4f,2.0f);
                Color color=ColorOfBV(bv);
                entries[i]=new Entry(x,y,z,stars[i].V,color.r,color.g,color.b);
            }
            return entries;
        }

        /// <summary>B−V から星の色（線形 RGB、最大の成分 1）。黒体の色温度の近似（Ballesteros 2012 の温度から Tanner Helland の近似）。</summary>
        public static Color ColorOfBV(float bv){
            double kelvin=4600*(1/(0.92*bv+1.7)+1/(0.92*bv+0.62));
            double t=Math.Clamp(kelvin,1000,40000)/100;
            double r=t<=66?1:Math.Clamp(1.29293618*Math.Pow(t-60,-0.1332047592),0,1);
            double g=t<=66?Math.Clamp(0.39008157*Math.Log(t)-0.63184144,0,1):Math.Clamp(1.12989086*Math.Pow(t-60,-0.0755148492),0,1);
            double b=t>=66?1:(t<=19?0:Math.Clamp(0.54320679*Math.Log(t-10)-1.19625409,0,1));
            r*=r;g*=g;b*=b;
            double m=Math.Max(r,Math.Max(g,b));
            return new Color((float)(r/m),(float)(g/m),(float)(b/m),1);
        }

        /// <summary>方向 → (升目 x、升目 y、面)。Shaders/SolarSky.shader の SolarSkyCell と同じ写像。</summary>
        public static void Cell(double x,double y,double z,out int cellX,out int cellY,out int face){
            double ax=Math.Abs(x),ay=Math.Abs(y),az=Math.Abs(z),s,t;
            if(ax>=ay&&ax>=az){face=x>=0?0:1;s=y/ax;t=z/ax;}
            else if(ay>=az){face=y>=0?2:3;s=x/ay;t=z/ay;}
            else{face=z>=0?4:5;s=x/az;t=y/az;}
            double u=Math.Atan(s)*(2/Math.PI)+0.5,v=Math.Atan(t)*(2/Math.PI)+0.5;
            cellX=Math.Clamp((int)Math.Floor(u*Resolution),0,Resolution-1);
            cellY=Math.Clamp((int)Math.Floor(v*Resolution),0,Resolution-1);
        }

        /// <summary>升目の表（開始位置×<see cref="CountRange"/>＋個数）と、升目ごとにまとめた星の表（1 星が 2 画素）を作ります。</summary>
        public static void BuildTables(Entry[] entries,out float[] cells,out Vector4[] list,out int overflow,out int maxCount,out int listCount){
            var members=new List<int>[Resolution*Resolution*6];
            double margin=MarginDegrees*Math.PI/180;
            var seen=new HashSet<int>();
            for(int index=0;index<entries.Length;index++){
                Entry e=entries[index];
                double n=Math.Sqrt(e.X*e.X+e.Y*e.Y+e.Z*e.Z);
                double sx=e.X/n,sy=e.Y/n,sz=e.Z/n;
                // 接線の基底（星の方向に直交する 2 本）。
                double hx=Math.Abs(sy)<0.9?0:1,hy=Math.Abs(sy)<0.9?1:0;
                double t1x=sy*0-sz*hy,t1y=sz*hx-sx*0,t1z=sx*hy-sy*hx;
                double t1n=Math.Sqrt(t1x*t1x+t1y*t1y+t1z*t1z);t1x/=t1n;t1y/=t1n;t1z/=t1n;
                double t2x=sy*t1z-sz*t1y,t2y=sz*t1x-sx*t1z,t2z=sx*t1y-sy*t1x;
                seen.Clear();
                AddCell(members,seen,sx,sy,sz,index);
                foreach(double radius in new[]{margin,margin*0.5}){
                    for(int k=0;k<24;k++){
                        double angle=k*Math.PI/12,cs=Math.Cos(angle)*radius,sn=Math.Sin(angle)*radius;
                        AddCell(members,seen,sx+t1x*cs+t2x*sn,sy+t1y*cs+t2y*sn,sz+t1z*cs+t2z*sn,index);
                    }
                }
            }
            cells=new float[Resolution*Resolution*6];
            var entriesOut=new List<Vector4>();
            overflow=0;maxCount=0;listCount=0;
            for(int face=0;face<6;face++){
                for(int y=0;y<Resolution;y++){
                    for(int x=0;x<Resolution;x++){
                        List<int> inCell=members[(face*Resolution+y)*Resolution+x];
                        if(inCell==null){continue;}
                        // 明るい星（等級の小さい順）を残す。
                        inCell.Sort((a,b)=>entries[a].Magnitude.CompareTo(entries[b].Magnitude));
                        if(inCell.Count>MaxPerCell){overflow+=inCell.Count-MaxPerCell;inCell.RemoveRange(MaxPerCell,inCell.Count-MaxPerCell);}
                        maxCount=Math.Max(maxCount,inCell.Count);
                        cells[(face*Resolution+y)*Resolution+x]=listCount*CountRange+inCell.Count;
                        foreach(int index in inCell){
                            Entry e=entries[index];
                            double n=Math.Sqrt(e.X*e.X+e.Y*e.Y+e.Z*e.Z);
                            entriesOut.Add(new Vector4((float)(e.X/n),(float)(e.Y/n),(float)(e.Z/n),e.Magnitude));
                            entriesOut.Add(new Vector4(e.R,e.G,e.B,0));
                            listCount++;
                        }
                    }
                }
            }
            list=entriesOut.ToArray();
        }

        private static void AddCell(List<int>[] members,HashSet<int> seen,double x,double y,double z,int index){
            Cell(x,y,z,out int cellX,out int cellY,out int face);
            int key=(face*Resolution+cellY)*Resolution+cellX;
            if(!seen.Add(key)){return;}
            (members[key]??=new List<int>()).Add(index);
        }
    }
}
