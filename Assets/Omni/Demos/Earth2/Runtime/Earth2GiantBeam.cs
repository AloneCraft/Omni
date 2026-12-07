using UnityEngine;
using UnityEngine.VFX;
using Omni.Earth.Demo;
using L=Omni.Logical;

namespace Omni.Earth2{
    /// <summary>
    /// 巨大なビームと連なる爆発(ナウシカの巨神兵のプロトンビームのような演出)を 1 発分描く(DevelopmentDocs/Plans/0.2.0/Earth2Script.md)。
    /// 地平線の上を左から右へ光が走り、通った所が順に爆発する。規模 <see cref="ScaleMeters"/>(1 km、10 km、100 km、1,000 km)で、道筋の長さ・火球の大きさ・ビームの太さが比例し、
    /// 時間は規模の 0.4 乗で伸びる(<see cref="TimeScale"/>)。小さい爆発は速く、大きい爆発はゆっくりに見え、遠距離を対数で見るデモになる。
    /// 位置は、撃った時のカメラの前の地面(<see cref="Show"/> に渡す緯度・経度)に局所の枠(+X = 右、+Y = 上、+Z = 前)を置き、
    /// 倍精度で作った位置を Logical へ書く。枠の中は float で、規模(最大 1,000 km)の範囲に収まる。経過時間は呼ぶ側(脚本)が渡すので、どの時刻へ飛んでも同じ絵になる。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class Earth2GiantBeam:MonoBehaviour{
        private static readonly int TimeId=Shader.PropertyToID("Time");
        private static readonly int ScaleId=Shader.PropertyToID("Scale");
        private static readonly int TimeScaleId=Shader.PropertyToID("TimeScale");
        private static readonly int SeedId=Shader.PropertyToID("Seed");

        /// <summary>爆発の火球が消えるまでの長さ(時間の単位 <see cref="TimeScale"/> の何倍か。VFX の life と同じ)。</summary>
        public const double LifeUnits=4.0;

        private static readonly int BlastAId=Shader.PropertyToID("_Earth2BlastA");
        private static readonly int BlastBId=Shader.PropertyToID("_Earth2BlastB");
        /// <summary>地形の跡を持てる発数(Earth2Height.hlsl の _Earth2BlastA/B の長さ)。</summary>
        public const int MaximumShots=4;
        private static readonly Vector4[] BlastA=new Vector4[MaximumShots];
        private static readonly Vector4[] BlastB=new Vector4[MaximumShots];

        [SerializeField] private int slot;
        [SerializeField] private VisualEffect effect;
        [SerializeField] private double scaleMeters=1.0e6;
        [SerializeField] private float seed=1f;
        private L.Transform logical;

        public void Configure(VisualEffect visualEffect,double scale,float randomSeed,int shotSlot=0){this.effect=visualEffect;this.scaleMeters=scale;this.seed=randomSeed;this.slot=Mathf.Clamp(shotSlot,0,MaximumShots-1);}
        public double ScaleMeters=>this.scaleMeters;

        /// <summary>規模 scale(m)の時間の単位(秒)。1 km で 1 秒、10 km で約 2.5 秒、100 km で約 6.3 秒、1,000 km で約 16 秒(規模の 0.4 乗)。</summary>
        public static double TimeScale(double scaleMeters)=>System.Math.Pow(System.Math.Max(scaleMeters,1.0)/1000.0,0.4);

        /// <summary>全部が終わるまでの秒数(道筋を走り切る 1 単位と、火球の寿命)。</summary>
        public double TotalSeconds=>TimeScale(this.scaleMeters)*(1.0+LifeUnits);

        private void OnEnable(){this.logical=this.GetComponent<L.Transform>();}

        private void OnDisable(){
            BlastA[this.slot]=Vector4.zero;BlastB[this.slot]=new Vector4(0,0,0,-1f);
            Shader.SetGlobalVectorArray(BlastAId,BlastA);Shader.SetGlobalVectorArray(BlastBId,BlastB);
        }

        // 地形の跡の入力(爆発の道筋の中心の向き・前・規模・正規化した経過時間)を、シェーダーのグローバルへ置く。
        private void SetTerrain(double secondsSinceFire,double lat,double lon,double heading){
            if(secondsSinceFire<=0.0){
                BlastA[this.slot]=Vector4.zero;BlastB[this.slot]=new Vector4(0,0,0,-1f);
            }else{
                EarthOrbitCamera.ViewVectors(lat,lon,heading,0,out EarthOrbitCamera.Vector3d outward,out EarthOrbitCamera.Vector3d forward,out _);
                BlastA[this.slot]=new Vector4((float)outward.X,(float)outward.Y,(float)outward.Z,(float)this.scaleMeters);
                BlastB[this.slot]=new Vector4((float)forward.X,(float)forward.Y,(float)forward.Z,(float)(secondsSinceFire/TimeScale(this.scaleMeters)));
            }
            Shader.SetGlobalVectorArray(BlastAId,BlastA);Shader.SetGlobalVectorArray(BlastBId,BlastB);
        }

        /// <summary>撃ってからの秒数 secondsSinceFire で描く。lat・lon・heading は、道筋の中心の地面の緯度・経度と、前(+Z)の向き(北から時計回りの度)。groundMeters はその地点の地面の海面からの高さ(m)。</summary>
        public void Show(double secondsSinceFire,double lat,double lon,double heading,double groundMeters=0.0){
            if(this.effect==null){return;}
            // 地形の跡は、撃った後はずっと残る(効果の表示が終わっても)。撃つ前は無し。
            this.SetTerrain(secondsSinceFire,lat,lon,heading);
            bool active=secondsSinceFire>0.0&&secondsSinceFire<this.TotalSeconds;
            if(this.effect.enabled!=active){this.effect.enabled=active;}
            if(!active){return;}
            if(this.logical==null){this.logical=this.GetComponent<L.Transform>();}
            if(this.logical==null){return;}
            EarthOrbitCamera.ViewVectors(lat,lon,heading,0,out EarthOrbitCamera.Vector3d outward,out EarthOrbitCamera.Vector3d forward,out _);
            double radius=Omni.Earth.EarthDefinition.RadiusMeters+groundMeters;
            if(!L.Scalar.TryFromDouble(outward.X*radius,out L.Scalar px)||!L.Scalar.TryFromDouble(outward.Y*radius,out L.Scalar py)||!L.Scalar.TryFromDouble(outward.Z*radius,out L.Scalar pz)){return;}
            this.logical.LocalPosition=new L.Vector3(in px,in py,in pz);
            var rotation=Quaternion.LookRotation(new Vector3((float)forward.X,(float)forward.Y,(float)forward.Z),new Vector3((float)outward.X,(float)outward.Y,(float)outward.Z));
            if(L.Quaternion.TryFromFloat4(rotation.x,rotation.y,rotation.z,rotation.w,out L.Quaternion q)){this.logical.LocalRotation=q;}
            this.logical.SyncUnityTransform();
            this.effect.SetFloat(TimeId,(float)secondsSinceFire);
            this.effect.SetFloat(ScaleId,(float)this.scaleMeters);
            this.effect.SetFloat(TimeScaleId,(float)TimeScale(this.scaleMeters));
            this.effect.SetFloat(SeedId,this.seed);
        }
    }
}
