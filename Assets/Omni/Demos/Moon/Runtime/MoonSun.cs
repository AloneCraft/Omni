using UnityEngine;

namespace Omni.Moon{
    /// <summary>
    /// 太陽の向き・強さを、月のシェーダーの global(_MoonSun)へ毎フレーム書く。向きは太陽へ向かう向き(Light の前方の逆)で、Logical の世界軸。
    /// URP のライトの位置は使わない(Radial のラスタ位置と物理の照明データを混ぜないため)。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class MoonSun:MonoBehaviour{
        private static readonly int SunId=Shader.PropertyToID("_MoonSun");

        [SerializeField] private Light sun;
        [SerializeField,Min(0)] private float intensity=0.7f;

        public Light Sun{get=>this.sun;set=>this.sun=value;}
        public float Intensity{get=>this.intensity;set=>this.intensity=Mathf.Max(0,value);}

        private void OnEnable(){this.Write();}
        private void Update(){this.Write();}

        private void Write(){
            Transform source=this.sun!=null?this.sun.transform:this.transform;
            Vector3 toSun=-source.forward;
            Shader.SetGlobalVector(SunId,new Vector4(toSun.x,toSun.y,toSun.z,this.intensity));
        }
    }
}
