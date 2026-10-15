using System;
using System.Globalization;
using UnityEngine;

namespace VirtualGeometry.Omni{
    // 操作パネル(OnGUI の左の列と 4 つのタブ)と、画面に出す文字。状態は ScaleComparisonDemo.cs の private フィールドを読み書きする。
    public sealed partial class ScaleComparisonDemo{
        private void OnGUI(){
            if(!this.showHud){return;}
            if(this.style==null){
                this.style=new GUIStyle(GUI.skin.label){fontSize=15,richText=true,wordWrap=true};
                this.noteStyle=new GUIStyle(GUI.skin.label){fontSize=13,richText=true,wordWrap=true};
                this.noteStyle.normal.textColor=new Color(0.78f,0.78f,0.78f,1f);
                this.buttonStyle=new GUIStyle(GUI.skin.button){fontSize=15,richText=true};
            }
            // 操作パネルは左の細い列に置く(幅 PanelWidth)。右側は何も描かず、ボールと面を見せる。
            float x=12;float w=Mathf.Min(PanelWidth,Screen.width-24f);
            float top=10;
            // Play と Edit Mode で同じ操作パネルを出す(ドリブルとキーだけは Play のときだけ動く)。
            string panelLabel="[H] 操作パネルを隠す";
            if(!this.showPanel){panelLabel="[H] 操作パネルを出す";}
            if(GUI.Button(new Rect(x,top,w,26),panelLabel,this.buttonStyle)){this.showPanel=!this.showPanel;}
            if(!this.showPanel){
                // 隠すと、ボールの高さとドリブルの状態の 1 行だけが、ボタンの右に残る。
                if(this.initialized){
                    string dribbleState="止まっている";
                    if(this.dribble.Running){dribbleState="中";}
                    Color before=GUI.color;
                    GUI.color=new Color(0,0,0,0.6f);GUI.DrawTexture(new Rect(x+w+6,top,420,26),Texture2D.whiteTexture);GUI.color=Color.white;
                    GUI.Label(new Rect(x+w+12,top+2,410,24),"ボールの高さ "+Height(this.offsetY)+"   ドリブル: "+dribbleState,this.style);
                    GUI.color=before;
                }
                return;
            }
            top+=32;
            // 文字と高さは 0.1 秒ごとにだけ作り直す(毎フレームだと fps が約 3 割下がった。Editor で実測)。組み直しは Layout イベントだけで行い、同じフレームの Layout と Repaint で中身を変えない。
            if(this.statusText==null||this.textWidthUsed!=w||(Event.current.type==EventType.Layout&&Time.unscaledTime>=this.hudRefreshTime)){
                this.RefreshPanelText(w);
            }
            // 初期化の前は、待っている理由だけを出す(操作は出さない)。
            if(!this.initialized){
                DrawBackground(new Rect(x-6,top-4,w+12,this.statusHeight+8));
                GUI.Label(new Rect(x,top,w,this.statusHeight),this.statusText,this.style);
                return;
            }
            // 状態(いつも出す)、タブ、タブの中身(スクロール)の順に縦に並べる。
            float y=top;
            DrawBackground(new Rect(x-6,y-4,w+12,this.statusHeight+8));
            GUI.Label(new Rect(x,y,w,this.statusHeight),this.statusText,this.style);
            y+=this.statusHeight+8;
            int tab=GUI.Toolbar(new Rect(x,y,w,28),this.panelTab,PanelTabNames,this.buttonStyle);
            if(tab!=this.panelTab){
                this.panelTab=tab;
                this.panelScroll=Vector2.zero;
            }
            y+=28+6;
            // 内容が画面に収まらないときは、スクロールで見る(高さは画面の下まで)。
            float viewHeight=Mathf.Max(60f,Screen.height-y-12f);
            DrawBackground(new Rect(x-6,y-4,w+12,viewHeight+8));
            // 内容の高さは前の描画で求めた値を使う(このフレームの高さは、描画の後でしか分からないため)。縦スクロールバーの分だけ幅を詰める。
            float contentWidth=w-14f;
            var inner=new Rect(0,0,contentWidth,Mathf.Max(this.tabContentHeight,viewHeight));
            this.panelScroll=GUI.BeginScrollView(new Rect(x,y,w,viewHeight),this.panelScroll,inner);
            float cy;
            switch(this.panelTab){
                case 1:cy=this.DrawFaceTab(0,contentWidth);break;
                case 2:cy=this.DrawCameraTab(0,contentWidth);break;
                case 3:cy=this.DrawKeysTab(0,contentWidth);break;
                default:cy=this.DrawBallTab(0,contentWidth);break;
            }
            this.tabContentHeight=cy;
            GUI.EndScrollView();
        }

        // 操作パネルの文字と高さを作り直す(0.1 秒ごとと、幅が変わったとき。Layout イベントだけで行う)。
        private void RefreshPanelText(float width){
            this.statusText=this.BuildStatusText();
            this.statusHeight=this.style.CalcHeight(new GUIContent(this.statusText),width);
            this.faceListText=this.BuildFaceListText();
            this.cameraText=this.BuildCameraText();
            this.keysText=this.BuildKeysText();
            this.textWidthUsed=width;
            this.hudRefreshTime=Time.unscaledTime+HudRefreshSeconds;
        }

        // 暗い板を敷く(面の模様の上でも文字が読めるように)。
        private static void DrawBackground(Rect rect){
            Color old=GUI.color;
            GUI.color=new Color(0,0,0,0.6f);GUI.DrawTexture(rect,Texture2D.whiteTexture);GUI.color=old;
        }

        // タブ「ボール」: 角へ戻す、ドリブル、埋める。
        private float DrawBallTab(float y,float w){
            float h=28;
            bool enabled=GUI.enabled;
            // ドリブルは Update で進むので、Edit Mode では動かせない(ドリブルのボタンと速さは灰色)。
            bool playing=Application.isPlaying;
            bool dribbling=this.dribble.Running;
            GUI.Label(new Rect(0,y,w,h),"ボールの操作",this.style);
            y+=h-4;
            y+=this.Note(0,y,w,"「角」は、4 枚の面が集まる中央の点です。ドリブルを始めると、カメラがボールの後ろ "+DribbleDistance.ToString("0.###",CultureInfo.InvariantCulture)+" m に下がり、ボールはカメラの前 "+DribbleDistance.ToString("0.###",CultureInfo.InvariantCulture)+" m に付いてきます。")+4;
            if(GUI.Button(new Rect(0,y,w,h),"[1] ボールを角へ戻す",this.buttonStyle)){this.TeleportToCorner();}
            y+=h+2;
            string dribbleLabel="[4] ドリブルを始める(1 m まで跳ねる)";
            if(dribbling){dribbleLabel="[4] ドリブルを止める(いま: ドリブル中)";}
            GUI.enabled=enabled&&playing;
            if(this.ToggleButton(new Rect(0,y,w,h),dribbleLabel,dribbling)){this.ToggleDribble();}
            y+=h+2;
            // ドリブルの速さ: 左ほどゆっくり(最高の 1 m は変わらない)。ドリブル中でも動かせる。
            GUI.Label(new Rect(0,y,w,h),"ドリブルの速さ "+this.dribbleSpeed.ToString("0.00",CultureInfo.InvariantCulture)+" 倍(左ほどゆっくり)",this.style);
            y+=h-4;
            this.DribbleSpeed=GUI.HorizontalSlider(new Rect(0,y+4,w,18),this.dribbleSpeed,MinimumDribbleSpeed,1f);
            GUI.enabled=enabled;
            y+=26;
            string physicsText="物理エンジンで動かしています(重力 "+ScaleComparisonDribble.Gravity.ToString("0.00",CultureInfo.InvariantCulture)+" m/s²、反発係数 "+ScaleComparisonDribble.Bounciness.ToString("0.0",CultureInfo.InvariantCulture)+")。ボールは上下だけ動き、面に埋まったところで跳ね返ります。";
            if(!playing){physicsText="Edit Mode では、ドリブルは動きません(Play で動かします)。"+physicsText;}
            y+=this.Note(0,y,w,physicsText)+4;
            // ドリブル中は、ボールの位置をドリブルが決めるので、埋める操作は灰色にして使えなくする。
            GUI.enabled=enabled&&!dribbling;
            if(GUI.Button(new Rect(0,y,w,h),"[3] 画面の中央に置く(下を向いて押す)",this.buttonStyle)){this.BuryAtAim();}
            y+=h+2;
            if(GUI.Button(new Rect(0,y,w,h),"[5] 今の場所で、操作する面に半分埋める",this.buttonStyle)){this.BuryBall();}
            y+=h+2;
            GUI.enabled=enabled;
            y+=this.Note(0,y,w,"[3] [5] は、ボールの中心が「操作する面」の高さになり、ボールの半分が面に埋まります。ボールの赤い線が、ボールの中心の高さです。")+4;
            if(this.aimNote!=null){y+=this.Note(0,y,w,"画面の中央に置いた結果: "+this.aimNote)+4;}
            y+=this.Note(0,y,w,"ボールの場所(角から) x "+Mm(this.offsetX)+"  z "+Mm(this.offsetZ));
            return y;
        }

        // タブ「面」: 操作する面を選んで、その高さを動かす。4 面の一覧。
        private float DrawFaceTab(float y,float w){
            float h=28;
            GUI.Label(new Rect(0,y,w,h),"面の高さを動かす",this.style);
            y+=h-4;
            y+=this.Note(0,y,w,"「操作する面」だけが上下に動きます(ボールは動きません)。面の境目とボールの赤い線のずれで、高さの違いが見えます。ボールの直径は 22 cm です。1 mm はごく小さく、100 mm 以上なら面のずれが目で見えます。")+4;
            if(GUI.Button(new Rect(0,y,w,h),"[2] 面を切り替える(いま: "+Tint(this.selectedFace)+")",this.buttonStyle)){this.SelectNextFace();}
            y+=h+4;
            // 単位は 0.1 mm。左の列が下げる、右の列が上げる。上の行ほど大きい。
            long[] amounts={-10000,10000,-1000,1000,-100,100,-10,10};
            string[] labels={"下げる 1m","上げる 1m","下げる 100mm","上げる 100mm","下げる 10mm","上げる 10mm","下げる 1mm","上げる 1mm"};
            float bw=w/2f;
            for(int i=0;i<amounts.Length;i++){
                Rect rect=new Rect((i%2)*bw,y+(i/2)*(h+2),bw-3,h);
                if(GUI.Button(rect,labels[i],this.buttonStyle)){this.AdjustFace(this.selectedFace,amounts[i]);}
            }
            y+=4*(h+2);
            if(GUI.Button(new Rect(0,y,w-3,h),"この面の高さを 0 に戻す",this.buttonStyle)){this.ResetFace(this.selectedFace);}
            y+=h+4;
            if(this.faceNote!=null){y+=this.Note(0,y,w,"押した結果: "+this.faceNote)+4;}
            GUI.Label(new Rect(0,y,w,h),"4 面の一覧",this.style);
            y+=h-4;
            y+=this.Note(0,y,w,this.faceListText);
            return y;
        }

        // タブ「カメラ」: 位置と、近づける限界(ニアクリップ)のプリセット。
        private float DrawCameraTab(float y,float w){
            float h=28;
            GUI.Label(new Rect(0,y,w,h),"カメラ",this.style);
            y+=h-4;
            y+=this.Note(0,y,w,this.cameraText)+4;
            GUI.Label(new Rect(0,y,w,h),"カメラの近づける限界(ニアクリップ。キー 7・8)",this.style);
            y+=h-4;
            y+=this.Note(0,y,w,"カメラが映す一番近い距離です。小さくすると、1 mm や 10 pm のような極端に近いものまで映せます(ボールの直径は 22 cm)。通常は 0.03 m です。")+4;
            // 5 つのプリセットを 3 + 2 に並べる。
            float bw=w/3f;
            for(int i=0;i<ScaleNames.Length;i++){
                string presetLabel=ScaleNames[i];
                if(i==0){presetLabel="通常";}
                Rect rect=new Rect((i%3)*bw,y+(i/3)*(h+2),bw-3,h);
                if(this.PresetButton(rect,presetLabel,i)){this.SetScalePreset(i);}
            }
            y+=2*(h+2);
            return y;
        }

        // タブ「キー」: キーの説明(Play のときだけ効く)。
        private float DrawKeysTab(float y,float w){
            float h=28;
            GUI.Label(new Rect(0,y,w,h),"キー(Play のときだけ効く)",this.style);
            y+=h-4;
            y+=this.Note(0,y,w,this.keysText);
            return y;
        }
        // 灰色の説明の文字(幅で折り返す)。使った高さを返す。
        private float Note(float x,float y,float width,string text){
            float height=this.noteStyle.CalcHeight(new GUIContent(text),width);
            GUI.Label(new Rect(x,y,width,height),text,this.noteStyle);
            return height;
        }

        // 入り切りのボタン: 入っているときは色を変えて、「いまここ」と分かるようにする。
        private bool ToggleButton(Rect rect,string label,bool on){
            Color old=GUI.backgroundColor;
            if(on){GUI.backgroundColor=new Color(0.6f,1f,0.6f,1f);}
            bool pressed=GUI.Button(rect,label,this.buttonStyle);
            GUI.backgroundColor=old;
            return pressed;
        }

        // 今のプリセットのボタンは、色を変えて、「いまここ」と分かるようにする。
        private bool PresetButton(Rect rect,string label,int index){
            return this.ToggleButton(rect,label,this.scalePreset==index);
        }

        /// <summary>
        /// HUD に出す文字(状態・面の一覧・カメラ・キーのすべて)。検証(ScaleComparisonPlaySmoke)が、呼び名と内容を確かめる。
        /// </summary>
        public string BuildHudText(){
            return this.BuildStatusText()+this.BuildFaceListText()+this.BuildCameraText()+this.BuildKeysText();
        }

        // 状態(左の列の一番上に、いつも出す)。初期化の前は、待っている理由だけ。
        public string BuildStatusText(){
            var lines=new System.Text.StringBuilder();
            if(!this.initialized){
                string reason="4 枚の面の地形を待っています";
                if(this.failure!=null){reason=this.failure;}
                lines.AppendLine("ScaleComparisonDemo: "+reason);
                return lines.ToString();
            }
            string dribbleText="止まっている";
            if(this.dribble.Running){dribbleText="中";}
            lines.AppendLine("ボールの高さ "+Height(this.offsetY)+"(0 mm = 4 枚の面が集まる角の高さ)   ドリブル: "+dribbleText);
            lines.AppendLine("操作する面: "+Tint(this.selectedFace));
            if(this.failure!=null){lines.AppendLine("失敗: "+this.failure);}
            return lines.ToString();
        }

        // 4 面の一覧(呼び名・大きさ・作り方・高さ)。操作する面に印を付ける。
        public string BuildFaceListText(){
            var lines=new System.Text.StringBuilder();
            if(!this.initialized){return lines.ToString();}
            for(int f=0;f<ScaleComparisonLayout.FaceCount;f++){
                string detail=this.FaceDetail((ScaleComparisonFace)f);
                string marker="";
                if(f==this.selectedFace){marker="   ◀ 操作する面";}
                lines.AppendLine(Tint(f)+": "+detail+"   高さ "+Mm(this.faceOffsetUnits[f])+marker);
            }
            return lines.ToString();
        }

        // カメラの位置と、近づける限界(警告は、Near の実測が設定と違うとき)。
        public string BuildCameraText(){
            var lines=new System.Text.StringBuilder();
            if(!this.initialized){return lines.ToString();}
            lines.AppendLine("カメラの位置 x "+this.cameraPosition.x.ToString("0.000",CultureInfo.InvariantCulture)+" y "+this.cameraPosition.y.ToString("0.000",CultureInfo.InvariantCulture)+" z "+this.cameraPosition.z.ToString("0.000",CultureInfo.InvariantCulture)+" m");
            string warning="";
            if(this.cameraNearSampled){warning="   [警告: カメラの Near の値が設定と違います(Omni が描画中に書き換えた値が戻っていない)]";}
            lines.AppendLine("カメラの近づける限界: "+ScaleNames[this.scalePreset]+warning);
            return lines.ToString();
        }

        // キーの説明(Play のときだけ効く)。
        public string BuildKeysText(){
            var lines=new System.Text.StringBuilder();
            lines.AppendLine("カメラ: W S A D = 前後左右 / Q E = 下・上 / 右ドラッグ = 向き / ホイール = 前後 / C = ボールを見る / Shift = 速く / Ctrl = ゆっくり");
            lines.AppendLine("ボール: ← → = x 方向 / PageUp PageDown = z 方向 / ↑ ↓ = 上下 / 4 = ドリブル / 1 = 角へ戻す / R = ぜんぶ最初に戻す");
            lines.AppendLine("面: 2 = 操作する面を切り替える / [ ] = 操作する面を下げる・上げる / 7 8 = カメラの近づける限界 / H = この操作パネルを隠す・出す");
            return lines.ToString();
        }
        // 面ごとの説明(HUD の 1 行)。
        private string FaceDetail(ScaleComparisonFace face){
            double size=this.layout.FaceSize(face);
            string sizeText;
            if(size>=1000){
                sizeText=(size/1000).ToString("0",CultureInfo.InvariantCulture)+" km";
            }else{
                sizeText=size.ToString("0",CultureInfo.InvariantCulture)+" m";
            }
            switch(face){
                case ScaleComparisonFace.Vg:
                    return "一辺 "+sizeText+"。VG の面(カメラの近くだけ細かく描く。いちばん細かい升目は "+ScaleComparisonLayout.TargetCellMeters.ToString("0",CultureInfo.InvariantCulture)+" m 以下、最大階層 "+this.layout.VgMaximumLevel+")";
                default:
                    return "一辺 "+sizeText+"。"+this.layout.BaseMeters.ToString("0",CultureInfo.InvariantCulture)+" m の板を "+this.layout.StandardScale(face).ToString("N0",CultureInfo.InvariantCulture)+" 倍に拡大しただけの面(分割しない)";
            }
        }

        private string Tint(int face){
            return "<color=#"+ColorUtility.ToHtmlStringRGB(UiColor(face))+">"+FaceNames[face]+"</color>";
        }

        // 画面の文字に使う色(面の色は暗いので、白へ寄せる)。
        private static Color UiColor(int face){
            return Color.Lerp(FaceColors[face],Color.white,0.4f);
        }

        // ボールの高さ: 1 m 未満は mm、それ以上は m で出す(ドリブルの最高点は 1 m)。
        private static string Height(long tenthMm){
            if(Math.Abs(tenthMm)>=10000){
                return (tenthMm*UnitMeters).ToString("0.000",CultureInfo.InvariantCulture)+" m";
            }
            return Mm(tenthMm);
        }

        private static string Mm(long tenthMm){
            return (tenthMm*0.1).ToString("0.0",CultureInfo.InvariantCulture)+" mm";
        }
    }
}
