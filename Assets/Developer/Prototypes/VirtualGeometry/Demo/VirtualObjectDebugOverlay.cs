using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Omni.VirtualObject;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// VO 置換の可視化の、画面に依らない部分（枠の色・位置・大きさ・ラベル・点線）。EditMode で試せる。
    /// 約束: 段 0（VO が何も置き換えていない = 元の対象のまま）は<b>点線</b>、段 1 以上（VO の表現に置き換わっている）は<b>実線</b>。
    /// 色は段ごと（段 0 灰、段 1 青、段 2 紫、段 3 橙、それ以上は緑・水色の順）。準備待ち（望む段 &gt; 描く段）は点滅、Show の失敗（Fail Closed）は赤。
    /// </summary>
    public static class VirtualObjectDebugView{
        public static readonly Color[] LevelColors={
            new Color(0.62f,0.64f,0.68f,1f),
            new Color(0.35f,0.50f,1f,1f),
            new Color(0.90f,0.20f,0.78f,1f),
            new Color(1f,0.55f,0.10f,1f),
            new Color(0.30f,0.85f,0.40f,1f),
            new Color(0.30f,0.85f,0.90f,1f),
        };
        public static readonly Color FailureColor=new Color(1f,0.15f,0.15f,1f);
        public const float MinimumHalfSize=6f;
        public const float DashLength=8f;
        public const float BlinkHertz=3f;

        public static bool IsReplaced(int level)=>level>=1;

        public static Color LevelColor(int level){
            if(level<0){level=0;}
            return LevelColors[Math.Min(level,LevelColors.Length-1)];
        }

        /// <summary>枠の色。失敗は赤、準備待ちは色の透明度を点滅させる（time は秒）。</summary>
        public static Color FrameColor(int level,bool waiting,bool failed,double time){
            if(failed){return FailureColor;}
            Color color=LevelColor(level);
            if(waiting){
                float phase=(float)(Math.Sin(time*2*Math.PI*BlinkHertz)*0.5+0.5);
                color.a=0.25f+0.75f*phase;
            }
            return color;
        }

        /// <summary>
        /// 対象を直径 pixels（画素）で見た枠（GUI 座標、y 下向き）。小さすぎる対象も見えるよう、半幅は <see cref="MinimumHalfSize"/> 以上にする。
        /// </summary>
        public static Rect FrameRect(Vector2 center,double pixels){
            float half=(float)Math.Max(MinimumHalfSize,double.IsNaN(pixels)||pixels<0?0:pixels*0.5);
            return new Rect(center.x-half,center.y-half,2*half,2*half);
        }

        /// <summary>
        /// カメラから対象への向き（world 軸の単位ベクトル）から、画面の位置（GUI 座標、左上が原点）を求める。カメラの後ろ（視錐台の前方でない）は false。
        /// Radial の写像は向きを変えないので、対数描画でも標準描画でも同じ式で画面の位置になる。
        /// </summary>
        public static bool TryProject(Camera camera,Vector3 direction,out Vector2 gui){
            gui=default;
            if(camera==null||direction.sqrMagnitude<0.5f){return false;}
            Vector3 screen=camera.WorldToScreenPoint(camera.transform.position+direction);
            if(!(screen.z>0f)||float.IsNaN(screen.x)||float.IsNaN(screen.y)){return false;}
            gui=new Vector2(screen.x,camera.pixelHeight-screen.y);
            return true;
        }

        /// <summary>枠の上のラベル。</summary>
        public static string Label(string name,int level,int desired,double pixels,bool waiting,string failure){
            var text=new StringBuilder();
            text.Append("VO: ").Append(name).Append("  段 ").Append(level.ToString(CultureInfo.InvariantCulture));
            if(desired!=level){text.Append(" → ").Append(desired.ToString(CultureInfo.InvariantCulture));}
            text.Append("  ").Append(pixels.ToString("0",CultureInfo.InvariantCulture)).Append("px");
            text.Append(IsReplaced(level)?"  置換":"  元");
            if(waiting){text.Append("  準備待ち");}
            if(!string.IsNullOrEmpty(failure)){text.Append("  失敗");}
            return text.ToString();
        }

        /// <summary>点線の線分（始点と終点の組）。長さ <see cref="DashLength"/> の線と同じ長さの空きを交互に並べる。</summary>
        public static List<KeyValuePair<Vector2,Vector2>> DashedLine(Vector2 from,Vector2 to){
            var segments=new List<KeyValuePair<Vector2,Vector2>>();
            Vector2 delta=to-from;
            float length=delta.magnitude;
            if(length<=0f){return segments;}
            Vector2 unit=delta/length;
            for(float position=0f;position<length;position+=2*DashLength){
                float end=Math.Min(position+DashLength,length);
                segments.Add(new KeyValuePair<Vector2,Vector2>(from+unit*position,from+unit*end));
            }
            return segments;
        }
    }

#if UNITY_EDITOR || UNITY_INCLUDE_INSTRUMENTATION
    /// <summary>
    /// VO 置換の可視化（デバッグ用、開発ビルドと Editor だけ。既定は無効）。シーンの <see cref="VirtualObjectBehaviour"/> ごとに、対象の位置に枠とラベルを描く:
    /// 枠の大きさは VO が測った画面上の大きさ（画素）、色は今描いている段、実線 = VO の表現に置き換わっている、点線 = 置き換えていない（元のまま）、
    /// 準備待ちは点滅、Show の失敗は赤。描画の材質や経路には触れない（IMGUI の重ね描き）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VirtualObjectDebugOverlay:MonoBehaviour{
        [SerializeField] private bool show;
        [SerializeField] private Camera viewCamera;
        private readonly List<VirtualObjectBehaviour> objects=new List<VirtualObjectBehaviour>();
        private GUIStyle labelStyle;

        public bool Show{get=>this.show;set=>this.show=value;}
        public Camera ViewCamera{get=>this.viewCamera;set=>this.viewCamera=value;}
        /// <summary>前回の描画で枠を描いた VO の数（確認用）。</summary>
        public int DrawnCount{get;private set;}
        /// <summary>OnGUI の呼び出しと、そのうち Repaint の回数、見つけた VO の数（確認用）。</summary>
        public int OnGuiCalls{get;private set;}
        public int Repaints{get;private set;}
        public int ObjectCount=>this.objects.Count;

        private void OnGUI(){
            this.OnGuiCalls++;
            if(Event.current.type!=EventType.Repaint){return;}
            this.Repaints++;
            this.DrawnCount=0;
            if(!this.show){return;}
            Camera camera=this.viewCamera!=null?this.viewCamera:Camera.main;
            if(camera==null){return;}
            this.objects.Clear();
            this.objects.AddRange(VirtualObjectBehaviour.Active);
            if(this.labelStyle==null){
                this.labelStyle=new GUIStyle(GUI.skin.label){fontSize=12,fontStyle=FontStyle.Bold,normal={textColor=Color.white}};
            }
            foreach(VirtualObjectBehaviour vo in this.objects){
                if(vo==null||vo.Controller==null||!vo.HasView){continue;}
                if(!VirtualObjectDebugView.TryProject(camera,vo.LastDirection,out Vector2 center)){continue;}
                VirtualObjectController controller=vo.Controller;
                bool waiting=controller.DesiredLevel>controller.Level&&controller.LastFailure==null;
                bool failed=controller.LastFailure!=null;
                Color color=VirtualObjectDebugView.FrameColor(controller.Level,waiting,failed,Time.unscaledTimeAsDouble);
                Rect frame=VirtualObjectDebugView.FrameRect(center,vo.LastPixels);
                DrawFrame(frame,color,VirtualObjectDebugView.IsReplaced(controller.Level));
                string label=VirtualObjectDebugView.Label(vo.name,controller.Level,controller.DesiredLevel,vo.LastPixels,waiting,controller.LastFailure?.Message);
                GUI.color=color;
                GUI.Label(new Rect(frame.x,frame.y-18f,420f,18f),label,this.labelStyle);
                GUI.color=Color.white;
                this.DrawnCount++;
            }
        }

        private static void DrawFrame(Rect frame,Color color,bool solid){
            var previous=GUI.color;
            GUI.color=color;
            Vector2 a=new Vector2(frame.xMin,frame.yMin),b=new Vector2(frame.xMax,frame.yMin),c=new Vector2(frame.xMax,frame.yMax),d=new Vector2(frame.xMin,frame.yMax);
            DrawLine(a,b,solid);DrawLine(b,c,solid);DrawLine(c,d,solid);DrawLine(d,a,solid);
            GUI.color=previous;
        }

        private static void DrawLine(Vector2 from,Vector2 to,bool solid){
            const float Thickness=2f;
            if(solid){DrawSegment(from,to,Thickness);return;}
            foreach(KeyValuePair<Vector2,Vector2> segment in VirtualObjectDebugView.DashedLine(from,to)){DrawSegment(segment.Key,segment.Value,Thickness);}
        }

        // 軸に平行な線だけ（枠は軸平行）。
        private static void DrawSegment(Vector2 from,Vector2 to,float thickness){
            float x=Math.Min(from.x,to.x),y=Math.Min(from.y,to.y);
            float w=Math.Max(Math.Abs(to.x-from.x),thickness),h=Math.Max(Math.Abs(to.y-from.y),thickness);
            GUI.DrawTexture(new Rect(x-thickness*0.5f,y-thickness*0.5f,w,h),Texture2D.whiteTexture);
        }
    }
#endif
}
