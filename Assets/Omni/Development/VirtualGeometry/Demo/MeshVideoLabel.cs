using UnityEngine;

namespace VirtualGeometry.Omni{
    /// <summary>Game View の左上に、録画中の方式の名前と距離を出す(動画で、どちらの方式か分かるように)。</summary>
    public sealed class MeshVideoLabel:MonoBehaviour{
        public string Text="";
        private GUIStyle style;

        private void OnGUI(){
            if(this.style==null){
                this.style=new GUIStyle(GUI.skin.label){fontSize=34,fontStyle=FontStyle.Bold,wordWrap=false};
                this.style.normal.textColor=new Color(1f,0.95f,0.7f,1f);
            }
            Rect box=new Rect(30,24,Screen.width-60,130);
            GUI.color=new Color(0,0,0,0.55f);
            GUI.DrawTexture(box,Texture2D.whiteTexture);
            GUI.color=Color.white;
            GUI.Label(new Rect(box.x+16,box.y+8,box.width-32,box.height-16),this.Text,this.style);
        }
    }
}
