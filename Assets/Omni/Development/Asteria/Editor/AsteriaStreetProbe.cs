using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// 夜の通りの実験 E3（精度。DevelopmentDocs/Plans/AsteriaNightStreet.md）の計測。通りのカメラを置き、street:debug:4〜8 の検査値（AsteriaLineLights.hlsl の AsteriaStreetDebugOutput）を
    /// 浮動小数の RenderTexture へ描いて読み戻し、画素の位置・線光源の端点・ラスタの位置の食い違いを cm / px で集計する。
    /// 通常のフレームの流れ（EditorApplication.update の 1 回ごとに Play のフレームが進む）で 1 フレームずつ描くので、
    /// 瞬間移動の直後の最初のフレームも測れる（そのフレームの描画の直後にカメラを止めて読む）。
    ///   streetprobe:err:&lt;モード&gt;:&lt;光源番号&gt;:&lt;x&gt;:&lt;y&gt;:&lt;z&gt;:&lt;方位°&gt;:&lt;俯角°&gt;  … 1 地点。検査値を、カメラからの距離（2・8・30・100 m 刻み）ごとに集計する。
    ///   streetprobe:sweep:&lt;モード&gt;:&lt;光源番号&gt;:&lt;歩数&gt;:&lt;1 歩 mm&gt;:&lt;dx&gt;:&lt;dy&gt;:&lt;dz&gt;:&lt;x&gt;:&lt;y&gt;:&lt;z&gt;:&lt;方位°&gt;:&lt;俯角°&gt;  … 1 歩ずつ動かし、検査値の揺れ（モード 1・2 は画素の明るさの段）を集計する。
    ///   streetprobe:hop:&lt;モード&gt;:&lt;光源番号&gt;:&lt;fx&gt;:&lt;fy&gt;:&lt;fz&gt;:&lt;tx&gt;:&lt;ty&gt;:&lt;tz&gt;:&lt;方位°&gt;:&lt;俯角°&gt;  … 遠い地点から飛び、到着後 1・2・3・6・30 枚目のフレームを集計する。
    /// 座標はどれも通りの局所（X = 東、Y = 上、Z = 北）。結果は応答と Logs/Asteria/street-precision.txt。
    /// </summary>
    internal static class AsteriaStreetProbe{
        private const int Width=960,Height=540;
        private static readonly float[] BinEdges={0f,2f,8f,30f,100f,float.MaxValue};
        private static readonly string[] BinNames={"0-2m","2-8m","8-30m","30-100m","100m-"};

        private sealed class Step{
            public Action Apply;
            public int Mode;
            public int SettleFrames;
            public bool Sample;
            public string Tag;
        }

        private static List<Step> steps;
        private static int nextStep,pendingStep,renderCount,renderAtApply,holdAtRender,ticksWaiting;
        private static Camera camera;
        private static RenderTexture target;
        private static Texture2D readback;
        private static Action<int,Step,float[],int> onSample;
        private static Func<string> onFinish;
        private static bool postWas;
        private static float fieldOfViewWas;
        private static RenderTexture targetWas;
        private static bool running;
        private static string requestId;
        private static UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset pipelineAsset;
        private static UnityEngine.Rendering.Universal.HDRColorBufferPrecision precisionWas;

        private static double Number(string text)=>double.Parse(text,NumberStyles.Float,CultureInfo.InvariantCulture);

        public static string Start(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            if(running){throw new InvalidOperationException("street probe が実行中です。");}
            AsteriaStreet street=UnityEngine.Object.FindAnyObjectByType<AsteriaStreet>();
            if(street==null||!street.Shown){throw new InvalidOperationException("通りが置かれていません（street:on を先に実行してください）。");}
            streetBounds=street.Layout.LocalBounds;
            string[] p=argument.Split(':');
            switch(p[0]){
                case "err":BeginErr(street,p);break;
                case "sweep":BeginSweep(street,p);break;
                case "hop":BeginHop(street,p);break;
                default:throw new ArgumentException("streetprobe:err|sweep|hop:... の形式で指定します: "+argument);
            }
            // 結果は後のフレームで書くので、頼んだ要求の番号を控えて応答に付ける（その間に次の要求が来ても取り違えない）
            requestId=AsteriaAutomation.CurrentRequestId;
            return "street probe started: "+argument;
        }

        // ─────────────────────────── 姿勢 ───────────────────────────

        /// <summary>通りの局所座標（倍精度）→ 天体座標。回転は street の float の四元数から作る倍精度の行列（局所が 1 km でも 1 mm の歩みを保つ）。</summary>
        private static void LocalToBody(AsteriaStreet street,double x,double y,double z,out double bx,out double by,out double bz){
            Quaternion q=street.Rotation;
            double qx=q.x,qy=q.y,qz=q.z,qw=q.w;
            double n=Math.Sqrt(qx*qx+qy*qy+qz*qz+qw*qw);
            qx/=n;qy/=n;qz/=n;qw/=n;
            double r00=1-2*(qy*qy+qz*qz),r01=2*(qx*qy-qz*qw),r02=2*(qx*qz+qy*qw);
            double r10=2*(qx*qy+qz*qw),r11=1-2*(qx*qx+qz*qz),r12=2*(qy*qz-qx*qw);
            double r20=2*(qx*qz-qy*qw),r21=2*(qy*qz+qx*qw),r22=1-2*(qx*qx+qy*qy);
            bx=street.CenterX+r00*x+r01*y+r02*z;
            by=street.CenterY+r10*x+r11*y+r12*z;
            bz=street.CenterZ+r20*x+r21*y+r22*z;
        }

        private static void Place(AsteriaStreet street,double x,double y,double z,double heading,double pitch){
            Camera main=Camera.main;
            L.Transform pose=main.GetComponent<L.Transform>();
            LocalToBody(street,x,y,z,out double bx,out double by,out double bz);
            pose.LocalPosition=AsteriaMath.Vector(bx,by,bz);
            pose.LocalRotation=AsteriaMath.Rotation(street.Rotation*Quaternion.Euler((float)pitch,(float)heading,0f));
            pose.SyncUnityTransform();
            CheckEye(main,bx,by,bz);
        }

        // 置いた視点（倍精度の意図した位置）と、CPU が描画に使う Logical の視点（AsteriaMath.TryGetEye − 惑星の中心）の差の最大（mm）。
        // 線光源も画素の位置も同じ視点を基準にするので、視点が float に丸められると、位置の食い違い（モード 4〜6）には出ずに、ここへ出る。
        private static double maxEyeErrorMm;
        private static int eyeChecks,eyeFailures;

        private static void CheckEye(Camera main,double bx,double by,double bz){
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            if(shading==null||!AsteriaMath.TryGetEye(main,out L.Position3 eye)||!AsteriaMath.TryGetWorldPosition(shading.PlanetTransform,out L.Position3 center)||
               !AsteriaMath.TryDifference(eye,center,out double ex,out double ey,out double ez)){eyeFailures++;return;}
            eyeChecks++;
            double error=Math.Max(Math.Abs(ex-bx),Math.Max(Math.Abs(ey-by),Math.Abs(ez-bz)))*1000.0;
            if(error>maxEyeErrorMm){maxEyeErrorMm=error;}
        }

        // 感度の確認（負の対照）。0 以外なら、描画ごとに通りの原点のカメラ相対位置の x へこの値（cm）を足して、検査値（モード 4）が同じ量だけずれることを見る。
        private static double biasCm;

        // ─────────────────────────── 実行の枠組み ───────────────────────────

        private static AsteriaAtmosphere atmosphere;
        private static bool atmosphereWas;

        /// <param name="exactValues">検査値（モード 4〜8）を読む実行か。大気（AsteriaAtmosphere）の後処理が色を（距離に応じて）変えるので、検査値を読む間は切る（End で戻す）。
        /// 画面空間の反射（AsteriaStreetSsr）は切らない: 線光源の診断（DebugMode が 0 でない）のフレームでは、SSR がパスを足さない（検査値に鏡面を足さない）ので、検査の有効・無効の状態に触れる必要がない。</param>
        private static void Begin(List<Step> list,Action<int,Step,float[],int> sample,Func<string> finish,bool exactValues){
            camera=Camera.main;
            atmosphere=exactValues?UnityEngine.Object.FindAnyObjectByType<AsteriaAtmosphere>():null;
            atmosphereWas=atmosphere!=null&&atmosphere.enabled;
            if(atmosphereWas){atmosphere.enabled=false;}
            UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>()?.Release();
            var data=camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            postWas=data!=null&&data.renderPostProcessing;
            if(data!=null){data.renderPostProcessing=false;}
            targetWas=camera.targetTexture;
            // 既定の HDR の色バッファは 32 bit（R11G11B10。a も負の値も無く、仮数が 6 bit）なので、検査の間だけ 64 bit（RGBA の half）にして値を読む。End で戻す。
            pipelineAsset=GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if(pipelineAsset!=null){precisionWas=pipelineAsset.hdrColorBufferPrecision;pipelineAsset.hdrColorBufferPrecision=UnityEngine.Rendering.Universal.HDRColorBufferPrecision._64Bits;}
            target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear){name="AsteriaStreetProbe"};
            readback=new Texture2D(Width,Height,TextureFormat.RGBAFloat,false,true);
            camera.targetTexture=target;
            // 検査の画素の数・距離の分類は視野角 60° が前提（End で元の視野角へ戻す）
            fieldOfViewWas=camera.fieldOfView;
            camera.fieldOfView=60f;
            steps=list;onSample=sample;onFinish=finish;
            nextStep=0;pendingStep=-1;renderCount=0;ticksWaiting=0;running=true;
            maxEyeErrorMm=0;eyeChecks=0;eyeFailures=0;
            RenderPipelineManager.beginCameraRendering+=OnBegin;
            RenderPipelineManager.endCameraRendering+=OnEnd;
            EditorApplication.update+=Tick;
        }

        private static readonly int OriginRelId=Shader.PropertyToID("_AsteriaStreetOriginRel");

        // AsteriaStreet の beginCameraRendering（光源・原点の Upload）より後に購読しているので、その後ろで書き換えられる。
        private static void OnBegin(ScriptableRenderContext context,Camera c){
            if(c!=camera){return;}
            renderCount++;
            if(biasCm!=0.0){
                Vector4 origin=Shader.GetGlobalVector(OriginRelId);
                origin.x+=(float)(biasCm*0.01);
                Shader.SetGlobalVector(OriginRelId,origin);
            }
        }

        // 標本にするフレームの描画が終わったら、次の読み取りまでカメラを止める（読む前に次のフレームが描かれて、最初のフレームを逃さないため）。
        private static void OnEnd(ScriptableRenderContext context,Camera c){
            if(c==camera&&pendingStep>=0&&steps[pendingStep].Sample&&renderCount>=holdAtRender){camera.enabled=false;}
        }

        private static void End(string report,bool error){
            report+=FormattableString.Invariant($"\n  視点（Logical）の意図との差の最大 {maxEyeErrorMm:0.#######} mm（{eyeChecks} 回、取得失敗 {eyeFailures}）{(biasCm!=0.0?$"、対照の偏り {biasCm} cm":"")}");
            AsteriaStreet placed=UnityEngine.Object.FindAnyObjectByType<AsteriaStreet>();
            if(placed!=null&&placed.Shown){
                double radius=Math.Sqrt(placed.CenterX*placed.CenterX+placed.CenterY*placed.CenterY+placed.CenterZ*placed.CenterZ);
                report+=FormattableString.Invariant($"\n  通りの原点の惑星の中心からの距離 {radius:0.###} m（float の刻み {Math.Pow(2,Math.Floor(Math.Log(radius,2))-23)*100:0.###} cm）");
            }
            biasCm=0.0;
            EditorApplication.update-=Tick;
            RenderPipelineManager.beginCameraRendering-=OnBegin;
            RenderPipelineManager.endCameraRendering-=OnEnd;
            running=false;
            AsteriaLineLights.DebugMode=0;
            if(atmosphereWas&&atmosphere!=null){atmosphere.enabled=true;}
            atmosphere=null;
            if(pipelineAsset!=null){pipelineAsset.hdrColorBufferPrecision=precisionWas;pipelineAsset=null;}
            if(camera!=null){
                camera.enabled=true;
                camera.targetTexture=targetWas;
                camera.fieldOfView=fieldOfViewWas;
                var data=camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if(data!=null){data.renderPostProcessing=postWas;}
            }
            if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}
            if(readback!=null){UnityEngine.Object.DestroyImmediate(readback);}
            try{
                string path=Path.GetFullPath(AsteriaAutomation.LogFolder+"/street-precision.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllText(path,"["+DateTime.Now.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+"] "+report+"\r\n");
            }catch(Exception e){Debug.LogException(e);}
            AsteriaAutomation.Write((error?"ERROR\n":"OK\n")+report,requestId);
        }

        private static void Tick(){
            try{
                if(!EditorApplication.isPlaying){End("Play が終了しました。",true);return;}
                if(pendingStep>=0){
                    if(renderCount<holdAtRender){
                        if(++ticksWaiting>600){End("描画が進みません（renderCount="+renderCount+" 待ち="+holdAtRender+"）。",true);}
                        return;
                    }
                    Step step=steps[pendingStep];
                    if(step.Sample){
                        RenderTexture active=RenderTexture.active;
                        RenderTexture.active=target;
                        readback.ReadPixels(new Rect(0,0,Width,Height),0,0);
                        RenderTexture.active=active;
                        float[] pixels=readback.GetPixelData<float>(0).ToArray();
                        onSample(pendingStep,step,pixels,renderCount-renderAtApply);
                    }
                    pendingStep=-1;
                }
                if(nextStep>=steps.Count){End(onFinish(),false);return;}
                Step next=steps[nextStep];
                camera.enabled=true;
                next.Apply?.Invoke();
                AsteriaLineLights.DebugMode=next.Mode;
                renderAtApply=renderCount;
                holdAtRender=renderCount+next.SettleFrames+1;
                pendingStep=nextStep;nextStep++;ticksWaiting=0;
            }catch(Exception e){
                Debug.LogException(e);
                End(e.ToString(),true);
            }
        }

        // ─────────────────────────── 集計 ───────────────────────────

        private sealed class Accumulator{
            public int Count;
            public readonly double[] Sum=new double[3],SumSquares=new double[3],MaxAbs=new double[3];
            public void Add(float a,float b,float c){
                Count++;
                Add(0,a);Add(1,b);Add(2,c);
            }
            private void Add(int i,double v){
                Sum[i]+=v;SumSquares[i]+=v*v;
                if(Math.Abs(v)>MaxAbs[i]){MaxAbs[i]=Math.Abs(v);}
            }
            public double Mean(int i)=>Count>0?Sum[i]/Count:0;
            public double Rms(int i)=>Count>0?Math.Sqrt(SumSquares[i]/Count):0;
            public double MaxAll=>Math.Max(MaxAbs[0],Math.Max(MaxAbs[1],MaxAbs[2]));
            public string Describe(string unit)=>FormattableString.Invariant($"n={Count} mean=({Mean(0):0.####},{Mean(1):0.####},{Mean(2):0.####}) rms=({Rms(0):0.####},{Rms(1):0.####},{Rms(2):0.####}) max={MaxAll:0.####}{unit}");
        }

        /// <summary>通りの外接直方体（通りの局所。<see cref="AsteriaStreetLayout.LocalBounds"/>。検査を始めるときに置いた通りから取る）。</summary>
        private static Bounds streetBounds;

        /// <summary>
        /// 通りの画素の印（モード 7 の画像から）。3 成分とも 100 + 局所座標で、局所座標が通りの外接直方体（建物・壁・床のスカートを含む。0.2 m の余裕つき）に入る画素。
        /// 通りの材質（Kind 3・y = 6）だけがモード 7 の値を書く。通常の描画（夜の発光は 20 未満）が 3 成分とも 100 + 局所座標の範囲に入ることは無い。
        /// </summary>
        private static bool[] MakeMask(float[] local){
            var mask=new bool[Width*Height];
            Vector3 lo=streetBounds.min-Vector3.one*0.2f,hi=streetBounds.max+Vector3.one*0.2f;
            for(int i=0;i<mask.Length;i++){
                float x=local[i*4]-100f,y=local[i*4+1]-100f,z=local[i*4+2]-100f;
                mask[i]=x>=lo.x&&x<=hi.x&&y>=lo.y&&y<=hi.y&&z>=lo.z&&z<=hi.z;
            }
            return mask;
        }

        /// <summary>印の判定の切り分け用: モード 7 の画像で、3 成分とも [20, 800) の画素の数と、その画素の局所座標の範囲（箱の外へずれていないか）。</summary>
        private static string LooseMask(float[] local){
            int n=0;
            float[] lo={float.MaxValue,float.MaxValue,float.MaxValue},hi={float.MinValue,float.MinValue,float.MinValue};
            for(int i=0;i<Width*Height;i++){
                bool inside=true;
                for(int c=0;c<3;c++){float v=local[i*4+c];if(!(v>=20f&&v<800f)){inside=false;}}
                if(!inside){continue;}
                n++;
                for(int c=0;c<3;c++){float v=local[i*4+c]-100f;if(v<lo[c]){lo[c]=v;}if(v>hi[c]){hi[c]=v;}}
            }
            return n==0?"局所座標らしい画素なし":FormattableString.Invariant($"緩い判定 {n} 画素、局所 x[{lo[0]:0.##},{hi[0]:0.##}] y[{lo[1]:0.##},{hi[1]:0.##}] z[{lo[2]:0.##},{hi[2]:0.##}]");
        }

        private static int CountMask(bool[] mask){int n=0;foreach(bool m in mask){if(m){n++;}}return n;}

        /// <summary>検査値の復号（モード 4〜6 は cm、8 は px、7 は m）。値が符号化の範囲 [1, 2)（モード 7 は [88, 160)）の外なら false（誤差が範囲を超えた画素）。</summary>
        private static bool Decode(float[] pixels,int i,int mode,out float a,out float b,out float c){
            float x=pixels[i*4],y=pixels[i*4+1],z=pixels[i*4+2];
            if(mode==7){a=x-100f;b=y-100f;c=z-100f;return true;}
            float scale=mode==8?2f:5f;
            a=(x-1.5f)*scale;b=(y-1.5f)*scale;c=(z-1.5f)*scale;
            return x>=1f&&x<2f&&y>=1f&&y<2f&&z>=1f&&z<2f;
        }

        private static string Unit(int mode)=>mode==8?"px":mode==7?"m":"cm";

        /// <summary>検査値を、マスクの画素で集計する。範囲外（符号化の範囲を超えた誤差）の画素は数えるだけで平均には入れない。</summary>
        private static Accumulator Collect(float[] frame,bool[] mask,int mode,out int outOfRange){
            var all=new Accumulator();
            outOfRange=0;
            for(int i=0;i<mask.Length;i++){
                if(!mask[i]){continue;}
                if(Decode(frame,i,mode,out float a,out float b,out float c)){all.Add(a,b,c);}else{outOfRange++;}
            }
            return all;
        }

        /// <summary>検査値（モード 4〜6・8）を、全体とカメラからの距離ごとに集計する。距離は同じ姿勢で描いた局所座標（モード 7）から。</summary>
        private static string DescribeBinned(float[] error,float[] local,double cx,double cy,double cz,int mode){
            bool[] mask=MakeMask(local);
            Accumulator all=Collect(error,mask,mode,out int outOfRange);
            var bins=new Accumulator[BinEdges.Length-1];
            for(int b=0;b<bins.Length;b++){bins[b]=new Accumulator();}
            for(int i=0;i<mask.Length;i++){
                if(!mask[i]||!Decode(error,i,mode,out float ea,out float eb,out float ec)){continue;}
                Decode(local,i,7,out float lx,out float ly,out float lz);
                double dx=lx-cx,dy=ly-cy,dz=lz-cz;
                float d=(float)Math.Sqrt(dx*dx+dy*dy+dz*dz);
                for(int b=0;b<bins.Length;b++){
                    if(d>=BinEdges[b]&&d<BinEdges[b+1]){bins[b].Add(ea,eb,ec);break;}
                }
            }
            var text=new StringBuilder();
            text.Append("全体 ").Append(all.Describe(Unit(mode))).Append(FormattableString.Invariant($"（通りの画素 {CountMask(mask)}、符号化の範囲を超えた画素 {outOfRange}）"));
            for(int b=0;b<bins.Length;b++){
                if(bins[b].Count>0){text.Append("\n  距離 ").Append(BinNames[b]).Append(' ').Append(bins[b].Describe(Unit(mode)));}
            }
            return text.ToString();
        }

        // ─────────────────────────── err ───────────────────────────

        private static void BeginErr(AsteriaStreet street,string[] p){
            if(p.Length!=8&&p.Length!=9){throw new ArgumentException("streetprobe:err:<モード>:<光源>:<x>:<y>:<z>:<方位°>:<俯角°>[:<偏りcm（対照）>] の形式で指定します。");}
            biasCm=p.Length==9?Number(p[8]):0.0;
            int mode=(int)Number(p[1]);
            AsteriaLineLights.ProbeIndex=(int)Number(p[2]);
            double x=Number(p[3]),y=Number(p[4]),z=Number(p[5]),heading=Number(p[6]),pitch=Number(p[7]);
            float[] error=null,local=null;
            var list=new List<Step>{
                new Step{Apply=()=>Place(street,x,y,z,heading,pitch),Mode=mode,SettleFrames=3,Sample=true,Tag="error"},
                new Step{Mode=7,SettleFrames=0,Sample=true,Tag="local"},
            };
            Begin(list,(index,step,pixels,frames)=>{if(step.Tag=="error"){error=pixels;}else{local=pixels;}},
                ()=>FormattableString.Invariant($"err mode={mode} light={AsteriaLineLights.ProbeIndex} camera=({x},{y},{z}) heading={heading} pitch={pitch} uploaded={AsteriaLineLights.Uploaded}")+"\n"+DescribeBinned(error,local,x,y,z,mode)+"\n  "+LooseMask(local),true);
        }

        // ─────────────────────────── sweep ───────────────────────────

        private static void BeginSweep(AsteriaStreet street,string[] p){
            if(p.Length!=13){throw new ArgumentException("streetprobe:sweep:<モード>:<光源>:<歩数>:<1 歩 mm>:<dx>:<dy>:<dz>:<x>:<y>:<z>:<方位°>:<俯角°> の形式で指定します。");}
            int mode=(int)Number(p[1]);
            AsteriaLineLights.ProbeIndex=(int)Number(p[2]);
            int count=(int)Number(p[3]);
            double stepMetres=Number(p[4])*0.001;
            var direction=new Vector3((float)Number(p[5]),(float)Number(p[6]),(float)Number(p[7])).normalized;
            double x=Number(p[8]),y=Number(p[9]),z=Number(p[10]),heading=Number(p[11]),pitch=Number(p[12]);
            bool beauty=mode<4;
            var list=new List<Step>();
            for(int i=0;i<count;i++){
                int k=i;
                list.Add(new Step{
                    Apply=()=>Place(street,x+direction.x*stepMetres*k,y+direction.y*stepMetres*k,z+direction.z*stepMetres*k,heading,pitch),
                    Mode=mode,SettleFrames=k==0?3:0,Sample=true,Tag="step"+k});
                // 検査値は、同じ姿勢で描いた局所座標（モード 7）の画素の印と対にして集計する
                if(!beauty){list.Add(new Step{Mode=7,SettleFrames=0,Sample=true,Tag="mask"+k});}
            }
            var perStep=new List<Accumulator>();
            var outOfRanges=new List<int>();
            var counts=new List<int>();
            var frameDeltas=new List<int>();
            // 画素の明るさ（モード 0〜3）: 画面の格子点 40 x 30 の値の推移
            const int gridX=40,gridY=30;
            var series=new List<float[]>();
            float[] pending=null,previousLocal=null,firstLocal=null;
            bool[] previousMask=null,firstMask=null;
            var shifts=new List<double[]>();
            Begin(list,(index,step,pixels,frames)=>{
                frameDeltas.Add(frames);
                if(beauty){
                    var values=new float[gridX*gridY];
                    for(int gy=0;gy<gridY;gy++){
                        for(int gx=0;gx<gridX;gx++){
                            int i=((gy*Height/gridY)+Height/(2*gridY))*Width+(gx*Width/gridX)+Width/(2*gridX);
                            values[gy*gridX+gx]=pixels[i*4]+pixels[i*4+1]+pixels[i*4+2];
                        }
                    }
                    series.Add(values);
                    return;
                }
                if(!step.Tag.StartsWith("mask",StringComparison.Ordinal)){pending=pixels;return;}
                bool[] mask=MakeMask(pixels);
                if(mode==7){
                    if(previousLocal!=null){shifts.Add(MedianShift(previousLocal,pixels,previousMask,mask));}
                    previousLocal=pixels;previousMask=mask;
                    if(firstLocal==null){firstLocal=pixels;firstMask=mask;}
                }
                perStep.Add(Collect(pending,mask,mode,out int outOfRange));
                outOfRanges.Add(outOfRange);counts.Add(CountMask(mask));
            },()=>{
                var text=new StringBuilder();
                text.Append(FormattableString.Invariant($"sweep mode={mode} light={AsteriaLineLights.ProbeIndex} steps={count} step={stepMetres*1000:0.###}mm dir=({direction.x:0.##},{direction.y:0.##},{direction.z:0.##}) start=({x},{y},{z}) heading={heading} pitch={pitch}"))
                    .Append('\n');
                int multi=0;foreach(int d in frameDeltas){if(d!=1){multi++;}}
                text.Append(FormattableString.Invariant($"  1 標本あたりの描画回数が 1 でない標本: {multi}")).Append('\n');
                if(beauty){text.Append(DescribeSeries(series));}
                else if(mode==7){text.Append(DescribeShifts(shifts,stepMetres,direction,MedianShift(firstLocal,previousLocal,firstMask,previousMask,0.5f),count-1));}
                else{text.Append(DescribeSweep(perStep,counts,outOfRanges,mode));}
                return text.ToString();
            },!beauty);
        }

        /// <summary>
        /// 連続する 2 歩の通りの局所座標（モード 7）の、同じ画素での差の中央値（床・壁のどの画素も、カメラを面に平行に動かした分だけ同じ向きに動く）。
        /// 視点を 1 歩 stepMetres 動かしたとき、描かれる位置の移動が歩ごとにその値と等しい（段・跳び・止まりが無い）ことを見る。幾何の縁をまたぐ画素（差が 5 cm 超）は除く。
        /// </summary>
        private static double[] MedianShift(float[] a,float[] b,bool[] ma,bool[] mb,float limit=0.05f){
            var d=new[]{new List<float>(),new List<float>(),new List<float>()};
            for(int i=0;i<ma.Length;i+=5){
                if(!ma[i]||!mb[i]){continue;}
                float dx=b[i*4]-a[i*4],dy=b[i*4+1]-a[i*4+1],dz=b[i*4+2]-a[i*4+2];
                if(Math.Abs(dx)>limit||Math.Abs(dy)>limit||Math.Abs(dz)>limit){continue;}
                d[0].Add(dx);d[1].Add(dy);d[2].Add(dz);
            }
            var result=new double[3];
            for(int k=0;k<3;k++){d[k].Sort();result[k]=d[k].Count>0?d[k][d[k].Count/2]:double.NaN;}
            return result;
        }

        private static string DescribeShifts(List<double[]> shifts,double stepMetres,Vector3 direction,double[] total,int totalSteps){
            var text=new StringBuilder();
            text.Append(FormattableString.Invariant($"  歩ごとの描画位置の移動（画素ごとの局所座標の差の中央値、{shifts.Count} 歩分。期待 = 向き × {stepMetres*1000:0.###} mm）:")).Append('\n');
            for(int axis=0;axis<3;axis++){
                double lo=double.MaxValue,hi=double.MinValue,sum=0;
                foreach(double[] s in shifts){lo=Math.Min(lo,s[axis]);hi=Math.Max(hi,s[axis]);sum+=s[axis];}
                double expected=axis==0?direction.x:axis==1?direction.y:direction.z;
                text.Append(FormattableString.Invariant($"    成分{"xyz"[axis]}: 期待 {expected*stepMetres*1000:0.####} mm、実測 {lo*1000:0.####}〜{hi*1000:0.####} mm（平均 {sum/shifts.Count*1000:0.####}）")).Append('\n');
            }
            text.Append(FormattableString.Invariant($"  最初と最後の画像の差（{totalSteps} 歩の合計。期待 = 向き × {stepMetres*1000*totalSteps:0.###} mm）: x {total[0]*1000:0.###} mm、y {total[1]*1000:0.###} mm、z {total[2]*1000:0.###} mm")).Append('\n');
            return text.ToString();
        }

        private static string DescribeSweep(List<Accumulator> perStep,List<int> counts,List<int> outOfRanges,int mode){
            var text=new StringBuilder();
            string unit=Unit(mode);
            int minCount=int.MaxValue,maxCount=0,outTotal=0;
            foreach(int c in counts){minCount=Math.Min(minCount,c);maxCount=Math.Max(maxCount,c);}
            foreach(int o in outOfRanges){outTotal+=o;}
            text.Append(FormattableString.Invariant($"  通りの画素数: {minCount}〜{maxCount}、符号化の範囲を超えた画素（全歩の合計）: {outTotal}")).Append('\n');
            // 平均の誤差の歩ごとの推移（揺れ = 最大 − 最小、歩と歩の差の最大）と、rms・最大の範囲
            for(int axis=0;axis<3;axis++){
                double lo=double.MaxValue,hi=double.MinValue,maxStep=0,stepLo=double.MaxValue,stepHi=double.MinValue,previous=double.NaN;
                double rmsLo=double.MaxValue,rmsHi=double.MinValue,maxLo=double.MaxValue,maxHi=double.MinValue;
                foreach(Accumulator a in perStep){
                    double m=a.Mean(axis);
                    lo=Math.Min(lo,m);hi=Math.Max(hi,m);
                    if(!double.IsNaN(previous)){maxStep=Math.Max(maxStep,Math.Abs(m-previous));stepLo=Math.Min(stepLo,m-previous);stepHi=Math.Max(stepHi,m-previous);}
                    previous=m;
                    rmsLo=Math.Min(rmsLo,a.Rms(axis));rmsHi=Math.Max(rmsHi,a.Rms(axis));
                    maxLo=Math.Min(maxLo,a.MaxAbs[axis]);maxHi=Math.Max(maxHi,a.MaxAbs[axis]);
                }
                text.Append(FormattableString.Invariant($"  成分{"xyz"[axis]}: 平均 {lo:0.#####}〜{hi:0.#####}{unit}（歩ごとの変化 {stepLo:0.######}〜{stepHi:0.######}、絶対値の最大 {maxStep:0.######}）、rms {rmsLo:0.#####}〜{rmsHi:0.#####}、最大 {maxLo:0.#####}〜{maxHi:0.#####}")).Append('\n');
            }
            return text.ToString();
        }

        /// <summary>画素の明るさの推移の滑らかさ。各画素の系列 v[i] の 2 階差分 |v[i+1] − 2v[i] + v[i−1]| を、その画素の最大の明るさで割って分布を見る。</summary>
        private static string DescribeSeries(List<float[]> series){
            int n=series.Count,pixels=series[0].Length;
            var d1=new List<double>();
            var d2=new List<double>();
            int flat=0,used=0,zeroSteps=0,movingSteps=0;
            for(int p=0;p<pixels;p++){
                double peak=0;
                for(int i=0;i<n;i++){peak=Math.Max(peak,Math.Abs(series[i][p]));}
                if(peak<1e-3){continue;}
                used++;
                bool stuck=true;
                for(int i=1;i<n;i++){if(Math.Abs(series[i][p]-series[i-1][p])>1e-7*peak){stuck=false;break;}}
                for(int i=1;i<n;i++){
                    double step=series[i][p]-series[i-1][p];
                    d1.Add(Math.Abs(step)/peak);
                    if(!stuck){movingSteps++;if(Math.Abs(step)<=1e-7*peak){zeroSteps++;}}
                    if(i+1<n){
                        double second=series[i+1][p]-2*series[i][p]+series[i-1][p];
                        d2.Add(Math.Abs(second)/peak);
                    }
                }
                if(stuck){flat++;}
            }
            d1.Sort();d2.Sort();
            if(d1.Count==0){return "  明るさが 1e-3 を超える画素がありません。\n";}
            double Percentile(List<double> v,double q)=>v[Math.Min(v.Count-1,(int)(v.Count*q))];
            return FormattableString.Invariant($"  光のある画素 {used}（全歩で変化しない画素 {flat}。それ以外の画素で、歩の間に全く変わらない割合 {(movingSteps>0?100.0*zeroSteps/movingSteps:0):0.###}%）\n  1 階差分/ピーク: p50={Percentile(d1,0.5):0.######} p99={Percentile(d1,0.99):0.######} max={d1[d1.Count-1]:0.######}\n  2 階差分/ピーク: p50={Percentile(d2,0.5):0.######} p99={Percentile(d2,0.99):0.######} p99.9={Percentile(d2,0.999):0.######} max={d2[d2.Count-1]:0.######}\n");
        }

        // ─────────────────────────── hop ───────────────────────────

        private static readonly int[] HopFrames={1,2,3,6,30};

        private static void BeginHop(AsteriaStreet street,string[] p){
            if(p.Length!=11){throw new ArgumentException("streetprobe:hop:<モード>:<光源>:<fx>:<fy>:<fz>:<tx>:<ty>:<tz>:<方位°>:<俯角°> の形式で指定します。");}
            int mode=(int)Number(p[1]);
            AsteriaLineLights.ProbeIndex=(int)Number(p[2]);
            double fx=Number(p[3]),fy=Number(p[4]),fz=Number(p[5]),tx=Number(p[6]),ty=Number(p[7]),tz=Number(p[8]),heading=Number(p[9]),pitch=Number(p[10]);
            var list=new List<Step>{
                new Step{Apply=()=>Place(street,fx,fy,fz,heading,pitch),Mode=mode,SettleFrames=20,Sample=false,Tag="far"},
            };
            int previous=0;
            for(int h=0;h<HopFrames.Length;h++){
                int frame=HopFrames[h];
                bool first=h==0;
                list.Add(new Step{
                    Apply=first?()=>Place(street,tx,ty,tz,heading,pitch):null,
                    Mode=mode,SettleFrames=frame-previous-1,Sample=true,Tag="frame"+frame});
                previous=frame;
            }
            // 最後に、同じ姿勢で通りの画素の印（モード 7）を描く
            list.Add(new Step{Mode=7,SettleFrames=0,Sample=true,Tag="mask"});
            var images=new List<float[]>();
            var deltas=new List<int>();
            Begin(list,(index,step,pixels,frames)=>{images.Add(pixels);deltas.Add(frames);},()=>{
                var text=new StringBuilder();
                text.Append(FormattableString.Invariant($"hop mode={mode} light={AsteriaLineLights.ProbeIndex} from=({fx},{fy},{fz}) to=({tx},{ty},{tz}) heading={heading} pitch={pitch}")).Append('\n');
                bool[] mask=MakeMask(images[images.Count-1]);
                float[] settled=images[images.Count-2];
                text.Append(FormattableString.Invariant($"  通りの画素（最後の姿勢）: {CountMask(mask)}")).Append('\n');
                for(int h=0;h<HopFrames.Length;h++){
                    text.Append(FormattableString.Invariant($"  到着後 {HopFrames[h]} 枚目（この標本までの描画 {deltas[h]} 回）: "));
                    text.Append(mode>=4?DescribeProbeFrame(images[h],mask,mode):DescribeBeautyFrame(images[h],settled,mask));
                    text.Append('\n');
                }
                return text.ToString();
            },true);
        }

        private static string DescribeProbeFrame(float[] pixels,bool[] mask,int mode){
            Accumulator all=Collect(pixels,mask,mode,out int outOfRange);
            return all.Describe(Unit(mode))+FormattableString.Invariant($" 符号化の範囲を超えた画素 {outOfRange}");
        }

        /// <summary>通常の見た目（モード 1・2）: 通りの画素だけで、最終のフレームとの差を見る。</summary>
        private static string DescribeBeautyFrame(float[] pixels,float[] settled,bool[] mask){
            double sum=0,diff=0,maxDiff=0,peak=0;
            int different=0,lit=0;
            for(int i=0;i<mask.Length;i++){
                if(!mask[i]){continue;}
                double a=pixels[i*4]+pixels[i*4+1]+pixels[i*4+2],b=settled[i*4]+settled[i*4+1]+settled[i*4+2];
                sum+=a;peak=Math.Max(peak,b);
                if(b>1e-4){lit++;}
                double d=Math.Abs(a-b);
                diff+=d;maxDiff=Math.Max(maxDiff,d);
                if(d>0.01*Math.Max(b,1e-4)&&d>1e-4){different++;}
            }
            return FormattableString.Invariant($"通りの明るさ合計 {sum:0.###}、最終との差の合計 {diff:0.#####}、最大 {maxDiff:0.#####}（最終のピーク {peak:0.###}）、1% を超えて違う画素 {different} / 光のある画素 {lit}");
        }
    }
}
