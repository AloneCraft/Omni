using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicHierarchy の Player の録画（"CosmicHierarchy Director" に付く。起動引数 -hierarchy-record=&lt;出力のファイル&gt; のときだけ動きます）。
    /// 最初から突入の終わりまでを、ゲームの時間を 1/60 秒ずつ進めて（実時間によらない）、毎フレームの画面（HUD を含む）を
    /// GPU から読み戻して ffmpeg の標準入力へ生の画素で渡し、可逆に近い H.264 の中間ファイルにします。VP9 などへの変換は後で行います。
    /// 画面を外から撮ると、ほかの窓が重なったときに写り込んだ（2026-10-05、gdigrab で後半に Claude の窓が写った）ため、Player の中で撮ります。
    /// ffmpeg は PATH から探し、-hierarchy-record-ffmpeg=&lt;ffmpeg.exe&gt; で指定もできます。音は入れません（BGM は後で重ねる）。
    /// 出力を tcp://&lt;ホスト&gt;:&lt;ポート&gt; にすると、ffmpeg を起動せず、待ち受けている ffmpeg（-i "tcp://...?listen"）へ生の画素（RGBA）を送ります。
    /// 行の順は読み戻しのとおりで、D3D12 の Player では上の行から届きました（受け側で vflip すると上下が逆の動画になった、2026-10-06）。
    /// 受け側は <see cref="SystemInfo.graphicsUVStartsAtTop"/> が true の API では上下を反転しません。
    /// IL2CPP の Player では ffmpeg を起動できなかった（Process.Start が失敗、2026-10-05）ため、Player ではこちらを使います。
    /// </summary>
    public sealed class CosmicHierarchyRecorder:MonoBehaviour{
        public const string Argument="hierarchy-record=",FfmpegArgument="hierarchy-record-ffmpeg=";
        /// <summary>録画する周回の数（既定 1。2 なら 2 周目の突入の終わりまで）。</summary>
        public const string LapsArgument="hierarchy-record-laps=";
        public const int FramesPerSecond=60;
        /// <summary>録画の上限（ゲームの秒）。自動再生は約 7 分で突入の終わりまで行く。</summary>
        public const double LimitSeconds=1800;
        /// <summary>読み戻しの待ちの上限（これを超えたら全部の読み戻しを待つ）。</summary>
        public const int MaxPending=4;
        [SerializeField]private CosmicHierarchyDirector m_Director;
        private Process m_Process;
        private Stream m_Input;
        private RenderTexture m_Frame;
        private int m_Pending,m_Written;
        private string m_Error;

        public void Configure(CosmicHierarchyDirector director){this.m_Director=director;}

        private static string Value(string prefix){
            string a=Environment.GetCommandLineArgs().FirstOrDefault(x=>x.TrimStart('-').StartsWith(prefix,StringComparison.Ordinal));
            return a?.TrimStart('-').Substring(prefix.Length);
        }

        private void Start(){
            string output=Value(Argument);
            if(string.IsNullOrEmpty(output)){return;}
            this.StartCoroutine(this.Run(output));
        }

        private IEnumerator Run(string output){
            while(this.m_Director==null||!this.m_Director.Started){yield return null;}
            int width=Screen.width,height=Screen.height;
            string ffmpeg=Value(FfmpegArgument)??"ffmpeg";
            if(output.StartsWith("tcp://",StringComparison.Ordinal)){
                string[] parts=output.Substring(6).Split(':');
                System.Net.Sockets.TcpClient client=null;
                try{client=new System.Net.Sockets.TcpClient(parts[0],int.Parse(parts[1],System.Globalization.CultureInfo.InvariantCulture));this.m_Input=client.GetStream();}
                catch(Exception e){UnityEngine.Debug.LogError("[CosmicHierarchy録画] 送り先に接続できません: "+e.Message);Application.Quit(2);yield break;}
            }else{
            // 生の画素（RGBA）を受け、H.264（CRF 12、yuv420p）の中間ファイルにします。D3D 系（UV が上から）では読み戻しが上の行からなので反転しません
            // （D3D12 で観測）。OpenGL 系は下の行からと推定して反転します（未確認）。
            string flip=SystemInfo.graphicsUVStartsAtTop?"":"-vf vflip ";
            var info=new ProcessStartInfo(ffmpeg,
                "-y -loglevel error -f rawvideo -pix_fmt rgba -s "+width+"x"+height+" -r "+FramesPerSecond+" -i - "+flip+
                "-c:v libx264 -preset veryfast -crf 12 -pix_fmt yuv420p \""+output+"\""){
                UseShellExecute=false,RedirectStandardInput=true,CreateNoWindow=true};
            try{this.m_Process=Process.Start(info);this.m_Input=this.m_Process.StandardInput.BaseStream;}
            catch(Exception e){UnityEngine.Debug.LogError("[CosmicHierarchy録画] ffmpeg を起動できません: "+e.Message);Application.Quit(2);yield break;}
            }
            this.m_Frame=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32);
            CosmicHierarchyDirector.FixedFrameSeconds=1.0/FramesPerSecond;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            CosmicHierarchyDirector director=this.m_Director;
            director.InputSuppressed=true;director.UiHidden=false;
            director.Restart();director.Playing=true;
            int laps=int.TryParse(Value(LapsArgument),out int requested)?Math.Max(1,requested):1;
            bool plunged=false;
            double elapsed=0;
            var endOfFrame=new WaitForEndOfFrame();
            while(elapsed<LimitSeconds&&this.m_Error==null){
                yield return endOfFrame;
                ScreenCapture.CaptureScreenshotIntoRenderTexture(this.m_Frame);
                this.m_Pending++;
                AsyncGPUReadback.Request(this.m_Frame,0,TextureFormat.RGBA32,this.Write);
                if(this.m_Pending>MaxPending){AsyncGPUReadback.WaitAllRequests();}
                elapsed+=1.0/FramesPerSecond;
                if(director.Plunging){plunged=true;}
                else if(plunged){
                    // 突入が終わって次の周回へ入った。録画する周回の数に達したら止めます。
                    if(director.Lap>laps){break;}
                    plunged=false;
                }
            }
            AsyncGPUReadback.WaitAllRequests();
            this.m_Input.Close();
            int code=0;
            if(this.m_Process!=null){this.m_Process.WaitForExit();code=this.m_Process.ExitCode;}
            UnityEngine.Debug.Log("[CosmicHierarchy録画] 完了: "+output+" フレーム="+this.m_Written+" ffmpeg="+code+(this.m_Error!=null?" エラー="+this.m_Error:""));
            CosmicHierarchyDirector.FixedFrameSeconds=0;
            Application.Quit(code==0&&this.m_Error==null?0:1);
        }

        private void Write(AsyncGPUReadbackRequest request){
            this.m_Pending--;
            if(this.m_Error!=null){return;}
            if(request.hasError){this.m_Error="GPU の読み戻しに失敗しました";return;}
            NativeArray<byte> data=request.GetData<byte>();
            try{this.m_Input.Write(data.AsReadOnlySpan());this.m_Written++;}
            catch(Exception e){this.m_Error=e.Message;}
        }

        private void OnDestroy(){
            if(this.m_Frame!=null){this.m_Frame.Release();Destroy(this.m_Frame);}
        }
    }
}
