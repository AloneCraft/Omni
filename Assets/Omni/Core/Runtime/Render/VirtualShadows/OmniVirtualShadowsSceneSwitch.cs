using UnityEngine;

namespace Omni{
    /// <summary>
    /// この部品がある Scene では、Renderer の仮想シャドウマップ(OmniVirtualShadowsFeature)を、既定が無効でも使う。
    /// 全ての Scene で使うときは Feature の「全ての Scene で使う」をオンにする。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Omni/Rendering/Virtual Shadows Scene Switch")]
    public sealed class OmniVirtualShadowsSceneSwitch:MonoBehaviour{
        /// <summary>有効な部品の数。</summary>
        public static int ActiveCount{get;private set;}
        private void OnEnable(){ActiveCount++;}
        private void OnDisable(){ActiveCount=Mathf.Max(0,ActiveCount-1);}
    }
}
