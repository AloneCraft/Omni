using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace VirtualGeometry.Omni{
    /// <summary><see cref="ScaleComparisonDemo"/> が読むキー。</summary>
    public enum ScaleComparisonKey{
        /// <summary>ボールを動かす(押している間は繰り返す): x、上下 y、手前奥 z。</summary>
        BallXMinus,BallXPlus,BallUp,BallDown,BallZMinus,BallZPlus,
        /// <summary>camera を飛ばす(向きに対して前後・左右、上下は世界の上下)。Home・End は前後(向いている方向へ)。</summary>
        FlyForward,FlyBack,FlyLeft,FlyRight,FlyUp,FlyDown,ZoomIn,ZoomOut,
        /// <summary>camera をボールに向け直す(今の向きを保ち、ボールから既定の距離に置く)。</summary>
        Frame,
        /// <summary>量の修飾(Shift で 10 倍、Ctrl で 1/10)。</summary>
        Coarse,Fine,
        /// <summary>ボールを 4 面の角(原点)へ置く。</summary>
        Corner,
        /// <summary>選ぶ面を次の面へ(VG → Standard10Km → Standard100Km → Standard1000Km → VG)。</summary>
        SelectFace,
        /// <summary>ボールの中心を、選んだ面の高さに置く(ボールの半分がその面に埋まる)。</summary>
        Bury,
        /// <summary>見ている点(camera の中心線と選んだ面の交点)へ、ボールを選んだ面の高さに置く。</summary>
        BuryAim,
        /// <summary>ドリブルの開始 / 停止(キー 4)。</summary>
        Dribble,
        /// <summary>操作パネル(HUD とボタン)を隠す / 出す(キー H)。</summary>
        Panel,
        /// <summary>論理ニアクリップのプリセットを、一段細かく(7)/ 粗く(8)。</summary>
        ScaleFiner,ScaleCoarser,
        /// <summary>選んだ面の高さを下げる / 上げる(1mm。Shift で 10mm、Ctrl で 0.1mm)。</summary>
        FaceDown,FaceUp,
        /// <summary>初期化。</summary>
        Reset,
    }

    /// <summary>
    /// <see cref="ScaleComparisonDemo"/> のキーの入力元。既定は Input System のキーボードとマウス(<see cref="ScaleComparisonKeyboard"/>)。
    /// 焦点の無い batchmode では仮想のキーボードのイベントが届かないので、検証ではこれを差し替えて、キーの割り当てと量を確かめる。
    /// </summary>
    public interface IScaleComparisonKeys{
        bool Held(ScaleComparisonKey key);
        bool PressedThisFrame(ScaleComparisonKey key);
        /// <summary>右ドラッグの移動量(画素)。無ければ 0。</summary>
        Vector2 LookDelta();
        /// <summary>ホイールの量(上が正)。無ければ 0。</summary>
        float ZoomDelta();
    }

    /// <summary>Input System のキーボードとマウスを読む。無いときは何も押されていない。</summary>
    public sealed class ScaleComparisonKeyboard:IScaleComparisonKeys{
        public static readonly ScaleComparisonKeyboard Instance=new ScaleComparisonKeyboard();

        public bool Held(ScaleComparisonKey key){
            Keyboard keyboard=Keyboard.current;
            if(keyboard==null){return false;}
            switch(key){
                case ScaleComparisonKey.Coarse:return keyboard.leftShiftKey.isPressed||keyboard.rightShiftKey.isPressed;
                case ScaleComparisonKey.Fine:return keyboard.leftCtrlKey.isPressed||keyboard.rightCtrlKey.isPressed;
            }
            KeyControl control=Control(keyboard,key);
            return control!=null&&control.isPressed;
        }

        public bool PressedThisFrame(ScaleComparisonKey key){
            Keyboard keyboard=Keyboard.current;
            if(keyboard==null){return false;}
            switch(key){
                case ScaleComparisonKey.Coarse:return keyboard.leftShiftKey.wasPressedThisFrame||keyboard.rightShiftKey.wasPressedThisFrame;
                case ScaleComparisonKey.Fine:return keyboard.leftCtrlKey.wasPressedThisFrame||keyboard.rightCtrlKey.wasPressedThisFrame;
            }
            KeyControl control=Control(keyboard,key);
            return control!=null&&control.wasPressedThisFrame;
        }

        public Vector2 LookDelta(){
            Mouse mouse=Mouse.current;
            if(mouse==null||!mouse.rightButton.isPressed){return Vector2.zero;}
            return mouse.delta.ReadValue();
        }

        public float ZoomDelta(){
            Mouse mouse=Mouse.current;
            if(mouse==null){return 0f;}
            return mouse.scroll.ReadValue().y/120f;
        }

        private static KeyControl Control(Keyboard keyboard,ScaleComparisonKey key){
            switch(key){
                case ScaleComparisonKey.BallXMinus:return keyboard.leftArrowKey;
                case ScaleComparisonKey.BallXPlus:return keyboard.rightArrowKey;
                case ScaleComparisonKey.BallUp:return keyboard.upArrowKey;
                case ScaleComparisonKey.BallDown:return keyboard.downArrowKey;
                case ScaleComparisonKey.BallZMinus:return keyboard.pageDownKey;
                case ScaleComparisonKey.BallZPlus:return keyboard.pageUpKey;
                case ScaleComparisonKey.FlyForward:return keyboard.wKey;
                case ScaleComparisonKey.FlyBack:return keyboard.sKey;
                case ScaleComparisonKey.FlyLeft:return keyboard.aKey;
                case ScaleComparisonKey.FlyRight:return keyboard.dKey;
                case ScaleComparisonKey.FlyUp:return keyboard.eKey;
                case ScaleComparisonKey.FlyDown:return keyboard.qKey;
                case ScaleComparisonKey.Frame:return keyboard.cKey;
                case ScaleComparisonKey.ZoomIn:return keyboard.homeKey;
                case ScaleComparisonKey.ZoomOut:return keyboard.endKey;
                case ScaleComparisonKey.Corner:return keyboard.digit1Key;
                case ScaleComparisonKey.SelectFace:return keyboard.digit2Key;
                case ScaleComparisonKey.BuryAim:return keyboard.digit3Key;
                case ScaleComparisonKey.Dribble:return keyboard.digit4Key;
                case ScaleComparisonKey.Panel:return keyboard.hKey;
                case ScaleComparisonKey.Bury:return keyboard.digit5Key;
                case ScaleComparisonKey.ScaleFiner:return keyboard.digit7Key;
                case ScaleComparisonKey.ScaleCoarser:return keyboard.digit8Key;
                case ScaleComparisonKey.FaceDown:return keyboard.leftBracketKey;
                case ScaleComparisonKey.FaceUp:return keyboard.rightBracketKey;
                case ScaleComparisonKey.Reset:return keyboard.rKey;
            }
            return null;
        }
    }
}
