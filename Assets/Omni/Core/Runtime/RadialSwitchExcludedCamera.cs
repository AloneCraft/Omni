using UnityEngine;

namespace Omni
{
    /// <summary>
    /// この Camera(と子の Camera)を、対数への切り替えの対象から外す目印です。付けた Camera には RadialCamera が付かず、
    /// 標準の Unity のまま描きます。標準の Unity と Omni を同じ Scene で並べて比べる検証 Scene(Functions/Basics)などで使います。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Omni/Radial Switch Excluded Camera")]
    public sealed class RadialSwitchExcludedCamera : MonoBehaviour
    {
    }
}
