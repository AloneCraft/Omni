using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// URP の平行光源（同じ GameObject の <see cref="Light"/>）の向きを、CosmicScale の主光源（<see cref="CosmicScaleDirector.ActiveKeyLight"/>、主光源へ向かう向き）へ毎フレーム合わせる。
    /// CosmicScale の天体のシェーダーは主光源を独自の global（_CosmicKeyLight）で受け取り URP の光を使わないが、デモ共通の月（LunarTerrainVG）は URP の主光源で照らすため。
    /// 2026-11-19 に月をデモ共通の Prefab へ置き換えたときに足した。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Light))]
    public sealed class CosmicKeyLightSync:MonoBehaviour{
        private void LateUpdate(){
            Vector3 toLight=CosmicScaleDirector.ActiveKeyLight;
            if(toLight.sqrMagnitude<1e-12f){return;}
            // 平行光源は forward の向きへ光が進む。主光源へ向かう向きの逆。
            this.transform.rotation=Quaternion.LookRotation(-toLight.normalized,Mathf.Abs(toLight.normalized.y)>0.99f?Vector3.forward:Vector3.up);
        }
    }
}
