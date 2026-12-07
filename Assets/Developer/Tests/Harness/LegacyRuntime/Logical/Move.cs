using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;
namespace Omni.Logical
{
    [global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "", sourceAssembly: null, sourceClassName: "LogicalMove")]
    public class Move : MonoBehaviour
    {
        [SerializeField]
        private global::UnityEngine.Vector3 from;
        [SerializeField]
        private global::UnityEngine.Vector3 to;
        [SerializeField]
        private float second = 10;
        private float elapsed;
        private Omni.Logical.Transform logicalTransform;
        private Omni.Logical.Vector3 basePosition;
        private void OnEnable()
        {
            this.logicalTransform = this.GetComponent<Omni.Logical.Transform>();
            this.elapsed = 0;
            if (this.logicalTransform == null)
            {
                return;
            }

            // 正本(LocalPosition)を一度だけ読み、以後はこの値からのみ再計算する。
            // 旧来の狭小化ビューを経由すると、読み出した時点で位置・回転の正本が
            // Unity/GPU境界の精度へ切り捨てられ、有効になった直後に永久劣化する。
            this.basePosition = this.logicalTransform.LocalPosition;
            if (this.TryComputePosition(this.from, out Omni.Logical.Vector3 startPosition))
            {
                this.logicalTransform.LocalPosition = startPosition;
            }

            this.logicalTransform.SyncUnityTransform();
        }

        private void Update()
        {
            if (this.logicalTransform == null)
            {
                return;
            }

            this.elapsed += Time.deltaTime;
            float t;
            if (this.second > 0)
            {
                t = Mathf.PingPong(this.elapsed, this.second) / this.second;
            }
            else
            {
                t = 0;
            }

            if (this.TryComputePosition(global::UnityEngine.Vector3.Lerp(this.from, this.to, t), out Omni.Logical.Vector3 position))
            {
                this.logicalTransform.LocalPosition = position;
            }

            this.logicalTransform.SyncUnityTransform();
        }

        private bool TryComputePosition(global::UnityEngine.Vector3 offset, out Omni.Logical.Vector3 result)
        {
            result = this.basePosition;
            if (!Omni.Logical.Vector3.TryFromFloat3(new float3(offset.x, offset.y, offset.z), out Omni.Logical.Vector3 logicalOffset))
            {
                return false;
            }

            if (!Omni.Logical.Quaternion.TryRotate(this.logicalTransform.LocalRotation, logicalOffset, out Omni.Logical.Vector3 rotatedOffset))
            {
                return false;
            }

            return Omni.Logical.Vector3.TryAdd(this.basePosition, rotatedOffset, out result);
        }
    }
}