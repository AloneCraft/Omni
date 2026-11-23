using System;
using System.Globalization;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Earth2.Editor{
    /// <summary>
    /// Earth2 の天候の VFX(雨粒・しぶき・稲妻)を、コードで VFX Graph として作る(今の降着円盤 AccretionDiskVfxAuthoring と同じ作り)。
    /// 作った資産が生成物の正本(Docs/Plans/0.2.0/Earth2Design.md の「天候: 雨・稲妻・嵐」)。
    /// 粒子の位置は、カメラに追従するホスト(Earth2Precipitation)の局所の箱の中で、GPU が粒子の番号と時刻から決める
    /// (寿命・生成・CPU の確保が無い。粒子の数は一定で、箱の下端へ着いたら上端へ戻る)。Radial は頂点だけを写像するので、筋の長さは世界の長さで決める。
    /// </summary>
    public static class Earth2VfxAuthoring{
        public const string Folder="Assets/Omni/Demos/Earth2/VFX";
        public const string RainPath=Folder+"/Earth2Rain.vfx";
        /// <summary>雨粒の数の上限(1 つの VFX の粒子の容量)。降水の強さで見える割合を変える。</summary>
        public const int RainCapacity=40000;

        // 雨粒の位置と筋: 局所の箱(半径 radius、高さ height)の中で、粒子の番号から水平の位置を決め、時刻で高さを落とす。
        // 強さ intensity 未満の番号の粒子だけを見せる(残りは大きさ 0)。筋は速度の向き(下向き + 風)へ、速さ × 筋の時間だけ伸ばす。
        private const string RainInitCode=
"void RainInit(inout VFXAttributes attributes, in float radius, in float height, in float intensity, in float3 wind, in float fallSpeed, in float streakSeconds, in float dropSize)\n" +
"{\n" +
"    uint id = attributes.particleId;\n" +
"    // 番号から決まる乱数(0〜1)。同じ番号なら毎フレーム同じ水平の位置。\n" +
"    uint h = id * 747796405u + 2891336453u;\n" +
"    h = ((h >> ((h >> 28u) + 4u)) ^ h) * 277803737u; h = (h >> 22u) ^ h;\n" +
"    uint g = h * 1664525u + 1013904223u; g ^= g >> 16u;\n" +
"    uint k = g * 2246822519u + 3266489917u; k ^= k >> 13u;\n" +
"    float r0 = (float)(h & 0xffffu) / 65535.0;\n" +
"    float r1 = (float)(g & 0xffffu) / 65535.0;\n" +
"    float r2 = (float)(k & 0xffffu) / 65535.0;\n" +
"    float r3 = (float)((k >> 16u) & 0xffffu) / 65535.0;\n" +
"    // 見える粒は少なめ(強さの 0.45 倍)。大きさと濃さは粒ごとにばらつかせ、一様な線の雨にしない。\n" +
"    float visible = step((float)(id & 0x3fffu) / 16384.0, intensity * 0.45);\n" +
"    float angle = 6.2831853 * r0;\n" +
"    float distance = radius * sqrt(r1);\n" +
"    // 落ち方: 高さ方向に周期 height / fallSpeed で循環(位相は番号ごと。時刻の分は更新の段 RainMove が足す)\n" +
"    float period = height / max(fallSpeed, 0.1);\n" +
"    float phase = r2;\n" +
"    float y = height * (0.5 - phase);\n" +
"    float3 drift = wind * (phase - 0.5) * period;\n" +
"    attributes.position = float3(cos(angle) * distance, y, sin(angle) * distance) + float3(drift.x, 0.0, drift.z);\n" +
"    float3 velocity = float3(wind.x, -fallSpeed, wind.z);\n" +
"    float speed = length(velocity);\n" +
"    attributes.velocity = velocity;\n" +
"    float sizeScale = 0.5 + 0.8 * r3;\n" +
"    attributes.size = dropSize * sizeScale * visible;\n" +
"    attributes.scaleY = max(speed * streakSeconds / max(dropSize * sizeScale, 1e-4), 1.0);\n" +
"    attributes.color = float3(0.6, 0.68, 0.78);\n" +
"    attributes.alpha = 0.16 * (0.35 + 0.65 * r2) * visible;\n" +
"}\n";

        /// <summary>雨と稲妻の VFX を作る(author-earth2-vfx)。</summary>
        public static string AuthorAll()=>AuthorRain()+" | "+AuthorLightning()+" | "+AuthorBeam();

        public static string AuthorRain(){
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            VisualEffectAsset asset=VfxGraphAuthoring.Author(RainPath,BuildRain);
            RadialVfxBackend.CountPatchedShaders(asset,out int renderShaders,out int patchedShaders);
            if(renderShaders==0){throw new InvalidOperationException("雨の表示用シェーダーが生成されませんでした: "+RainPath);}
            return RainPath+" renderShaders="+renderShaders+" patched="+patchedShaders;
        }

        private static void BuildRain(VfxGraphBuilder g){
            object radius=g.Parameter(typeof(float),"Radius",30f,new Vector2(-900,0));
            object height=g.Parameter(typeof(float),"Height",30f,new Vector2(-900,100));
            object intensity=g.Parameter(typeof(float),"Intensity",1f,new Vector2(-900,200));
            object wind=g.Parameter(typeof(Vector3),"Wind",new Vector3(2f,0f,0f),new Vector2(-900,300));
            object fall=g.Parameter(typeof(float),"FallSpeed",9f,new Vector2(-900,400));
            object streak=g.Parameter(typeof(float),"StreakSeconds",0.035f,new Vector2(-900,500));
            object size=g.Parameter(typeof(float),"DropSize",0.012f,new Vector2(-900,600));
            // 経過時間(秒)。C#(Earth2Precipitation)が毎フレーム書く(VFX の Custom HLSL から総時間を直接読む関数の名前を確証できないため)。
            object time=g.Parameter(typeof(float),"Time",0f,new Vector2(-900,700));

            object spawner=g.Context("VFXBasicSpawner",new Vector2(0,0));
            object burst=g.Block(spawner,"VFXSpawnerBurst",("repeat","Single"),("spawnMode","Constant"));
            g.SetValue(g.Slot(burst,"Count"),(float)RainCapacity);

            object initialize=g.Context("VFXBasicInitialize",new Vector2(0,300));
            g.Set(g.DataOf(initialize),"capacity",(uint)RainCapacity);
            g.SetSpace(initialize,"Local");
            g.Link(spawner,initialize);
            // 境界箱は固定(粒子が箱の中を周回するので、視錐台の外で消えないように大きめ)。
            g.Set(g.DataOf(initialize),"boundsMode","Manual");
            g.SetValue(g.Slot(initialize,"bounds"),g.Box(Vector3.zero,new Vector3(80f,80f,80f)));
            object init=g.CustomHlslBlock(initialize,RainInitCode);
            g.Connect(radius,g.Slot(init,"_radius"));
            g.Connect(height,g.Slot(init,"_height"));
            g.Connect(intensity,g.Slot(init,"_intensity"));
            g.Connect(wind,g.Slot(init,"_wind"));
            g.Connect(fall,g.Slot(init,"_fallSpeed"));
            g.Connect(streak,g.Slot(init,"_streakSeconds"));
            g.Connect(size,g.Slot(init,"_dropSize"));

            object update=g.Context("VFXBasicUpdate",new Vector2(0,700));
            g.Set(update,"integration","None");
            g.Link(initialize,update);
            // 時刻による落下は、更新の段で位置を書き直す(初期化は粒子が生まれた時の 1 回だけのため)。
            object move=g.CustomHlslBlock(update,RainUpdateCode);
            g.Connect(radius,g.Slot(move,"_radius"));
            g.Connect(height,g.Slot(move,"_height"));
            g.Connect(wind,g.Slot(move,"_wind"));
            g.Connect(fall,g.Slot(move,"_fallSpeed"));
            g.Connect(time,g.Slot(move,"_time"));

            object output=g.Context("VFXPlanarPrimitiveOutput",new Vector2(0,1100));
            g.Set(output,"primitiveType","Quad");
            g.Set(output,"blendMode","Additive");
            g.Set(output,"castShadows",false);
            g.Set(output,"sortingPriority",10);
            g.Set(output,"zTestMode","Default");
            g.Set(output,"useBaseColorMap","None");
            g.Link(update,output);
            // 筋は速度の向きに沿って伸ばす
            g.Block(output,"Orient",("mode","AlongVelocity"));
        }

        // ---- 巨大なビーム(ナウシカの巨神兵のような、地平線を左から右へ走る光と、連なる爆発) ----
        public const string BeamPath=Folder+"/Earth2GiantBeam.vfx";
        /// <summary>粒子の数: 0〜1 がビーム(芯と光の縁)、2 以降が爆発の火球。</summary>
        public const int BeamCapacity=6000;

        public static string AuthorBeam(){
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            VisualEffectAsset asset=VfxGraphAuthoring.Author(BeamPath,BuildBeam);
            RadialVfxBackend.CountPatchedShaders(asset,out int renderShaders,out int patchedShaders);
            if(renderShaders==0){throw new InvalidOperationException("ビームの表示用シェーダーが生成されませんでした: "+BeamPath);}
            return BeamPath+" renderShaders="+renderShaders+" patched="+patchedShaders;
        }

        // 規模 scale(m)で全部が決まる(道筋の半分の長さ 0.6 倍、火球の半径 0.028 倍、ビームの太さ)。時間は kk(規模が大きいほど長い。1 の単位 = 道筋を走り切る時間)で割って正規化する。
        // 局所の枠: +X = 右(画面の左から右へ走る向き)、+Y = 上、+Z = 前(カメラの向き)。原点は爆発の道筋の中心(地面)。地球の丸みの落ち込み(距離²/2R)を高さへ足す。
        // Custom HLSL は最初の関数だけが入口で、#define と補助関数は使えない(稲妻と同じ)。
        private const string BeamCode=
"void BeamUpdate(inout VFXAttributes attributes, in float time, in float scale, in float kk, in float seed)\n" +
@"{
    uint id = attributes.particleId;
    float earthR = 6371000.0;
    float halfLength = 0.6 * scale;
    float tn = time / max(kk, 1e-3);
    attributes.velocity = float3(0.0, 1.0, 0.0);
    attributes.scaleY = 1.0;
    if (id < 2u)
    {
        float head = saturate(tn);
        float hx = -halfLength + 2.0 * halfLength * head;
        float hy = -(hx * hx) / (2.0 * earthR);
        float3 emitter = float3(-1.15 * halfLength, 0.45 * scale, -0.25 * scale);
        float3 headPoint = float3(hx, hy, 0.0);
        float3 seg = headPoint - emitter; float segLen = max(length(seg), 1.0);
        float on = step(0.001, tn) * (1.0 - smoothstep(1.05, 1.6, tn));
        float3 mid = 0.5 * (emitter + headPoint);
        float w = (id == 0u) ? 0.0025 * scale : 0.009 * scale;
        w = max(w, length(mid) * ((id == 0u) ? 0.002 : 0.006));
        attributes.position = mid;
        attributes.velocity = seg / segLen;
        attributes.size = w * on;
        attributes.scaleY = max(segLen * 1.02 / w, 1.0);
        attributes.color = (id == 0u) ? float3(1.0, 0.95, 0.8) * 12.0 : float3(1.0, 0.55, 0.15) * 1.5;
        attributes.alpha = on * ((id == 0u) ? 1.0 : 0.35);
    }
    else
    {
        uint j = id - 2u;
        uint k = j % 6u;
        float r0 = frac(sin((float)j * 12.9898 + seed * 78.233) * 43758.5453) * 2.0 - 1.0;
        float r1 = frac(sin((float)j * 39.3468 + seed * 11.135) * 24634.6345) * 2.0 - 1.0;
        float r2 = frac(sin((float)j * 73.1561 + seed * 51.713) * 31718.9317) * 2.0 - 1.0;
        float r3 = frac(sin((float)j * 5.7123 + seed * 93.989) * 12345.6789) * 2.0 - 1.0;
        // 道筋の上に 6 つの爆発(音の 6 回と同じ時刻)。それぞれが、柱・傘・地面の煙・衝撃波を持つきのこ雲になる。
        float tk = 0.08 + 0.17 * (float)k;
        float cx = -halfLength + 2.0 * halfLength * tk;
        float life = 4.0;
        float B = 0.06 * scale * (0.8 + 0.2 * frac(sin((float)k * 7.31 + seed * 3.17) * 9371.1));
        float age = tn - tk;
        float a = max(age, 0.0);
        // 正規化した寿命 nu(0〜1)。全部の動きを nu の曲線で決める。
        // 参考: Niagara の講座「Stylized Nuke Explosion」(セクション 13)。頭・胴・煙・衝撃波を別の役にし、規模は最初に一気に立ち上がりその後ゆっくり、
        // 頭は爆発のあともゆっくり上へ、煙は XY を広げて Z を抑える、衝撃波は上向きの輪が速く広がってゆっくり進み橙から透明へ消える。
        float nu = saturate(a / life);
        float quick = 1.0 - exp(-nu * 40.0);
        float slow = nu * nu * (3.0 - 2.0 * nu);
        float easeOut = 1.0 - (1.0 - nu) * (1.0 - nu);
        float gy = -(cx * cx) / (2.0 * earthR);
        float q = r3 * 0.5 + 0.5;
        float headScale = 0.7 * quick + 0.8 * slow;
        float headRise = B * (1.2 + 2.6 * easeOut) * (0.4 + 0.6 * quick);
        float hot = exp(-nu * 9.0);
        float fade = 1.0 - smoothstep(0.65, 1.0, nu);
        float visible = step(0.0, age) * step(age, life);
        float3 fire = lerp(float3(1.0, 0.32, 0.05), float3(1.0, 0.92, 0.7), hot);
        float3 position = float3(cx, gy, 0.0);
        float diameter = B * 0.2;
        float3 tint = fire * lerp(0.7, 5.0, hot);
        float opacity = 0.05;
        if (q < 0.18)
        {
            // 柱: 地面から傘の下まで、細く立つ。上ほど少し細い。
            float t = abs(r1);
            float rad = B * 0.2 * (1.0 - 0.35 * t) * (0.5 + 0.5 * quick);
            position = float3(cx + r0 * rad, gy + t * headRise, r2 * rad);
            diameter = B * 0.2;
            tint = lerp(fire, float3(0.6, 0.45, 0.35), t * 0.5) * lerp(0.6, 3.0, hot);
        }
        else if (q < 0.55)
        {
            // 傘: 巻き込む輪(トーラス)。規模は headScale、爆発のあともゆっくり上へ。輝きは最初に強く、時間とともに引く。
            float th = r0 * 3.14159265;
            float ph = r2 * 3.14159265;
            float R = B * 1.15 * headScale / 1.5 + B * 0.1;
            float minor = 0.5 * R;
            float ring = R + minor * cos(ph);
            position = float3(cx + ring * cos(th), gy + headRise + minor * 0.8 * sin(ph), ring * sin(th));
            diameter = B * 0.28 * (0.5 + 0.5 * headScale);
            tint = lerp(float3(1.0, 0.4, 0.08), float3(1.0, 0.85, 0.55), hot) * lerp(1.0, 4.5, hot);
            opacity = 0.06;
        }
        else if (q < 0.8)
        {
            // 地面の煙: XY を速く広げてからゆっくり、高さは抑える。輝きは付けず白っぽく。
            float ang = r0 * 3.14159265;
            float spread = B * 2.4 * (0.85 * (1.0 - exp(-nu * 14.0)) + 0.15 * slow) * sqrt(abs(r1) + 0.05);
            position = float3(cx + spread * cos(ang), gy + B * 0.12 * abs(r2) * (0.4 + 0.6 * easeOut), spread * sin(ang));
            diameter = B * 0.45 * (0.4 + 0.6 * quick);
            tint = lerp(float3(0.85, 0.5, 0.25), float3(0.72, 0.7, 0.68), easeOut) * 1.0;
            opacity = 0.045;
        }
        else
        {
            // 衝撃波: 地面に寝た輪。速く広がってゆっくり進み、橙から透明へ消える。
            float phi = r2 * 3.14159265;
            float R = B * 4.2 * (0.55 * (1.0 - exp(-nu * 22.0)) + 0.45 * easeOut);
            position = float3(cx + R * cos(phi), gy + B * 0.03 + B * 0.1 * easeOut, R * sin(phi));
            diameter = B * 0.14;
            tint = lerp(float3(1.0, 0.6, 0.25), float3(0.9, 0.93, 1.0), nu) * 1.5;
            opacity = 0.08 * (1.0 - smoothstep(0.0, 1.0, nu));
        }
        attributes.position = position;
        attributes.color = tint;
        attributes.alpha = visible * fade * opacity;
        attributes.size = max(diameter, 1.0) * visible;
        attributes.scaleY = 1.0;
    }
}
";

        private static void BuildBeam(VfxGraphBuilder g){
            object time=g.Parameter(typeof(float),"Time",0f,new Vector2(-900,0));
            object scale=g.Parameter(typeof(float),"Scale",1.0e6f,new Vector2(-900,100));
            object kk=g.Parameter(typeof(float),"TimeScale",1f,new Vector2(-900,200));
            object seed=g.Parameter(typeof(float),"Seed",1f,new Vector2(-900,300));

            object spawner=g.Context("VFXBasicSpawner",new Vector2(0,0));
            object burst=g.Block(spawner,"VFXSpawnerBurst",("repeat","Single"),("spawnMode","Constant"));
            g.SetValue(g.Slot(burst,"Count"),(float)BeamCapacity);

            object initialize=g.Context("VFXBasicInitialize",new Vector2(0,300));
            g.Set(g.DataOf(initialize),"capacity",(uint)BeamCapacity);
            g.SetSpace(initialize,"Local");
            g.Link(spawner,initialize);
            g.Set(g.DataOf(initialize),"boundsMode","Manual");
            g.SetValue(g.Slot(initialize,"bounds"),g.Box(Vector3.zero,new Vector3(4.0e6f,4.0e6f,4.0e6f)));

            object update=g.Context("VFXBasicUpdate",new Vector2(0,700));
            g.Set(update,"integration","None");
            g.Link(initialize,update);
            object beam=g.CustomHlslBlock(update,BeamCode);
            g.Connect(time,g.Slot(beam,"_time"));
            g.Connect(scale,g.Slot(beam,"_scale"));
            g.Connect(kk,g.Slot(beam,"_kk"));
            g.Connect(seed,g.Slot(beam,"_seed"));

            // 火球は丸く(八角形)、ビームは細長い四角形。向きは速度の向き(ビームは線に沿い、火球は上向き)。
            object output=g.Context("VFXPlanarPrimitiveOutput",new Vector2(0,1100));
            g.Set(output,"primitiveType","Octagon");
            g.Set(output,"blendMode","Additive");
            g.Set(output,"castShadows",false);
            g.Set(output,"sortingPriority",30);
            g.Set(output,"zTestMode","Default");
            g.Set(output,"useBaseColorMap","None");
            g.Link(update,output);
            g.Block(output,"Orient",("mode","AlongVelocity"));
        }

        public const string LightningPath=Folder+"/Earth2LightningBolt.vfx";
        /// <summary>稲妻の線分の数(本線 128 + 枝 4 本 × 32)。</summary>
        public const int LightningCapacity=256;

        public static string AuthorLightning(){
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            VisualEffectAsset asset=VfxGraphAuthoring.Author(LightningPath,BuildLightning);
            RadialVfxBackend.CountPatchedShaders(asset,out int renderShaders,out int patchedShaders);
            if(renderShaders==0){throw new InvalidOperationException("稲妻の表示用シェーダーが生成されませんでした: "+LightningPath);}
            return LightningPath+" renderShaders="+renderShaders+" patched="+patchedShaders;
        }

        // 稲妻: 粒子 1 つが線分 1 本。番号から、本線(0〜127)か枝(128〜255)かと、その中の位置を決める。
        // 折れ線のずれは、種と位置から決まる 3 段のなめらかな乱数の和(大きい曲がりから細かい曲がりへ)。始点・終点・種・閃光だけが入力。
        // 太さは、本線 Thickness(m)と「距離 × MinAngular」の大きい方(遠くても、画面で数画素より細くならない。対数投影で頂点が圧縮されても、世界の太さで決まる)。
        // Custom HLSL は最初の関数だけを入口として読み、#define も取り込まない。そのため補助の関数・マクロは使えず、
        // 乱数と折れ線のずれの式は、C# で HLSL の断片に展開して入口の中へ直接並べる。
        private static string BoltHash(string output,string x,string k)=>
            "float "+output+" = frac(sin(("+x+") * 12.9898 + ("+k+") * 78.233) * 43758.5453) * 2.0 - 1.0;\n";

        // 3 段(6・18・54 周期)のなめらかな乱数の和(大きい曲がりから細かい曲がりへ)を output へ入れる。
        private static string BoltJag(string output,string t,string k,string seed){
            return @"
            float OUT = 0.0;
            {
                float jt = (TT); float jk = (KK) + (SS);
                for (int q = 0; q < 3; q++)
                {
                    float fr = (q == 0) ? 6.0 : ((q == 1) ? 18.0 : 54.0);
                    float am = (q == 0) ? 1.0 : ((q == 1) ? 0.45 : 0.2);
                    float off = (q == 0) ? 0.0 : ((q == 1) ? 7.0 : 13.0);
                    float xx = jt * fr; float fl = floor(xx); float ff = xx - fl; ff = ff * ff * (3.0 - 2.0 * ff);
                    float h0 = frac(sin(fl * 12.9898 + (jk + off) * 78.233) * 43758.5453) * 2.0 - 1.0;
                    float h1 = frac(sin((fl + 1.0) * 12.9898 + (jk + off) * 78.233) * 43758.5453) * 2.0 - 1.0;
                    OUT += lerp(h0, h1, ff) * am;
                }
            }

            ".Replace("OUT",output).Replace("TT",t).Replace("KK",k).Replace("SS",seed);
        }

        private static readonly string LightningCode=
            "void BoltUpdate(inout VFXAttributes attributes, in float3 startPoint, in float3 endPoint, in float seed, in float flash, in float thickness, in float minAngular)\n{\n"+
            @"
            uint id = attributes.particleId;
            float3 pathStart = startPoint; float3 pathEnd = endPoint;
            float t0 = 0.0; float t1 = 0.0; float pathSeed = seed; float width = thickness;
            if (id < 128u)
            {
                t0 = (float)id / 128.0; t1 = (float)(id + 1u) / 128.0;
            }
            else
            {
                uint kk = id - 128u; uint branch = kk / 32u; uint jj = kk % 32u;
                float fb = (float)branch;
            "+
            BoltHash("hb0","fb","seed + 31.0")+BoltHash("hb1","fb","seed + 41.0")+BoltHash("hb2","fb","seed + 57.0")+BoltHash("hb3","fb","seed + 71.0")+
            @"
                float tb = 0.2 + 0.55 * (hb0 * 0.5 + 0.5);
                float3 axis0 = endPoint - startPoint; float len0 = length(axis0); float3 down = axis0 / max(len0, 1e-3);
                float3 a0 = normalize(cross(down, float3(0.0, 1.0, 0.001))); float3 b0 = cross(down, a0);
                float amp0 = len0 * 0.05 * sin(3.14159265 * tb);
            "+
            BoltJag("ja0","tb","1.0","seed")+BoltJag("jb0","tb","2.0","seed")+
            @"
                float3 origin = startPoint + axis0 * tb + a0 * (ja0 * amp0) + b0 * (jb0 * amp0);
                float3 side = normalize(float3(hb1, 0.0, hb2) + float3(0.0, 0.0, 1e-3));
                float3 bdir = normalize(down * 0.55 + side * 0.85);
                float blen = len0 * 0.3 * (0.6 + 0.4 * (hb3 * 0.5 + 0.5));
                pathStart = origin; pathEnd = origin + bdir * blen;
                t0 = (float)jj / 32.0; t1 = (float)(jj + 1u) / 32.0;
                pathSeed = seed + 5.0 * fb; width = thickness * 0.5;
            }
            float3 axis = pathEnd - pathStart; float len = length(axis); float3 dir = axis / max(len, 1e-3);
            float3 pa = normalize(cross(dir, float3(0.0, 1.0, 0.001))); float3 pb = cross(dir, pa);
            float amp = len * 0.05;
            "+
            BoltJag("ja1","t0","1.0","pathSeed")+BoltJag("jb1","t0","2.0","pathSeed")+BoltJag("ja2","t1","1.0","pathSeed")+BoltJag("jb2","t1","2.0","pathSeed")+
            @"
            float3 p0 = pathStart + axis * t0 + pa * (ja1 * amp * sin(3.14159265 * saturate(t0))) + pb * (jb1 * amp * sin(3.14159265 * saturate(t0)));
            float3 p1 = pathStart + axis * t1 + pa * (ja2 * amp * sin(3.14159265 * saturate(t1))) + pb * (jb2 * amp * sin(3.14159265 * saturate(t1)));
            float3 mid = 0.5 * (p0 + p1); float3 seg = p1 - p0; float segLen = length(seg);
            width = max(width, length(mid) * minAngular);
            attributes.position = mid;
            attributes.velocity = seg / max(segLen, 1e-4);
            attributes.size = width * step(0.001, flash);
            attributes.scaleY = max(segLen * 1.05 / max(width, 1e-4), 1.0);
            attributes.color = float3(0.75, 0.85, 1.0) * (6.0 * flash);
            attributes.alpha = saturate(flash);
            }

            ";

        private static void BuildLightning(VfxGraphBuilder g){
            object start=g.Parameter(typeof(Vector3),"Start",new Vector3(0f,2200f,3000f),new Vector2(-900,0));
            object end=g.Parameter(typeof(Vector3),"End",new Vector3(0f,0f,3000f),new Vector2(-900,100));
            object seed=g.Parameter(typeof(float),"Seed",1f,new Vector2(-900,200));
            object flash=g.Parameter(typeof(float),"Flash",1f,new Vector2(-900,300));
            object thickness=g.Parameter(typeof(float),"Thickness",0.6f,new Vector2(-900,400));
            object angular=g.Parameter(typeof(float),"MinAngular",0.0015f,new Vector2(-900,500));

            object spawner=g.Context("VFXBasicSpawner",new Vector2(0,0));
            object burst=g.Block(spawner,"VFXSpawnerBurst",("repeat","Single"),("spawnMode","Constant"));
            g.SetValue(g.Slot(burst,"Count"),(float)LightningCapacity);

            object initialize=g.Context("VFXBasicInitialize",new Vector2(0,300));
            g.Set(g.DataOf(initialize),"capacity",(uint)LightningCapacity);
            g.SetSpace(initialize,"Local");
            g.Link(spawner,initialize);
            g.Set(g.DataOf(initialize),"boundsMode","Manual");
            g.SetValue(g.Slot(initialize,"bounds"),g.Box(Vector3.zero,new Vector3(40000f,40000f,40000f)));

            object update=g.Context("VFXBasicUpdate",new Vector2(0,700));
            g.Set(update,"integration","None");
            g.Link(initialize,update);
            object bolt=g.CustomHlslBlock(update,LightningCode);
            g.Connect(start,g.Slot(bolt,"_startPoint"));
            g.Connect(end,g.Slot(bolt,"_endPoint"));
            g.Connect(seed,g.Slot(bolt,"_seed"));
            g.Connect(flash,g.Slot(bolt,"_flash"));
            g.Connect(thickness,g.Slot(bolt,"_thickness"));
            g.Connect(angular,g.Slot(bolt,"_minAngular"));

            object output=g.Context("VFXPlanarPrimitiveOutput",new Vector2(0,1100));
            g.Set(output,"primitiveType","Quad");
            g.Set(output,"blendMode","Additive");
            g.Set(output,"castShadows",false);
            g.Set(output,"sortingPriority",20);
            g.Set(output,"zTestMode","Default");
            g.Set(output,"useBaseColorMap","None");
            g.Link(update,output);
            g.Block(output,"Orient",("mode","AlongVelocity"));
        }

        // 更新の段: 粒子の番号と経過時間(露出パラメーター Time)で、周期的に落とす位置を毎フレーム求める。
        private const string RainUpdateCode=
"void RainMove(inout VFXAttributes attributes, in float radius, in float height, in float3 wind, in float fallSpeed, in float time)\n" +
"{\n" +
"    uint id = attributes.particleId;\n" +
"    uint h = id * 747796405u + 2891336453u;\n" +
"    h = ((h >> ((h >> 28u) + 4u)) ^ h) * 277803737u; h = (h >> 22u) ^ h;\n" +
"    uint g = h * 1664525u + 1013904223u; g ^= g >> 16u;\n" +
"    uint k = g * 2246822519u + 3266489917u; k ^= k >> 13u;\n" +
"    float r0 = (float)(h & 0xffffu) / 65535.0;\n" +
"    float r1 = (float)(g & 0xffffu) / 65535.0;\n" +
"    float r2 = (float)(k & 0xffffu) / 65535.0;\n" +
"    float angle = 6.2831853 * r0;\n" +
"    float distance = radius * sqrt(r1);\n" +
"    float period = height / max(fallSpeed, 0.1);\n" +
"    float phase = frac(time / period + r2);\n" +
"    float3 drift = wind * (phase - 0.5) * period;\n" +
"    attributes.position = float3(cos(angle) * distance + drift.x, height * (0.5 - phase), sin(angle) * distance + drift.z);\n" +
"}\n";
    }
}
