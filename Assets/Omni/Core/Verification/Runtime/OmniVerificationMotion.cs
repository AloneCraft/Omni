using System.Collections.Generic;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// 検証Sceneの対象物をPlay中に左右へ往復させ、MotionVectorsを目視できるようにします。
    /// 既定は停止で、停止すると開始位置へ正確に戻します。固定位置で比較する既存の自動撮影を
    /// 変えないため、明示的に <see cref="SetPlaying"/> した間だけ動かします。
    /// </summary>
    [AddComponentMenu("Omni/Verification/Verification Motion")]
    [DisallowMultipleComponent]
    public sealed class OmniVerificationMotion : MonoBehaviour
    {
        [Tooltip("動かす対象です。Logical Transformを持つ物体は含めません（Logical座標が正本のため）。")]
        [SerializeField]
        private List<Transform> m_Targets = new List<Transform>();

        [Tooltip("往復の方向（ワールド）です。")]
        [SerializeField]
        private Vector3 m_Axis = Vector3.right;

        [Tooltip("片側の振幅（ワールド単位）です。")]
        [SerializeField]
        private float m_Amplitude = 1.0f;

        [Tooltip("1往復の秒数です。")]
        [SerializeField]
        private float m_Period = 2.0f;

        private readonly List<Vector3> m_StartPositions = new List<Vector3>();
        private bool m_Playing;
        private float m_StartTime;

        /// <summary>動かす対象があるときtrueです。</summary>
        public bool HasTargets
        {
            get
            {
                for (int index = 0; index < this.m_Targets.Count; index++)
                {
                    if (this.m_Targets[index] != null)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>動かしている間trueです。</summary>
        public bool Playing => this.m_Playing;

        /// <summary>動かす対象です。</summary>
        public IReadOnlyList<Transform> Targets => this.m_Targets;

        /// <summary>検証Sceneの生成時に対象を設定します。</summary>
        public void Configure(IEnumerable<Transform> targets, float amplitude)
        {
            this.SetPlaying(false);
            this.m_Targets.Clear();
            if (targets != null)
            {
                this.m_Targets.AddRange(targets);
            }

            if (amplitude > 0.0f)
            {
                this.m_Amplitude = amplitude;
            }
        }

        /// <summary>
        /// 往復を開始または停止します。停止すると開始位置へ戻します。
        /// Play中だけ動かし、Edit ModeではSceneを変更しません。
        /// </summary>
        public void SetPlaying(bool playing)
        {
            if (playing == this.m_Playing)
            {
                return;
            }

            if (playing)
            {
                if (!Application.isPlaying)
                {
                    return;
                }

                this.m_StartPositions.Clear();
                for (int index = 0; index < this.m_Targets.Count; index++)
                {
                    Transform target = this.m_Targets[index];
                    Vector3 start = Vector3.zero;
                    if (target != null)
                    {
                        start = target.position;
                    }

                    this.m_StartPositions.Add(start);
                }

                this.m_StartTime = Time.time;
                this.m_Playing = true;
                return;
            }

            this.RestoreStartPositions();
            this.m_Playing = false;
        }

        private void Update()
        {
            if (!this.m_Playing)
            {
                return;
            }

            float period = Mathf.Max(0.01f, this.m_Period);
            float phase = (Time.time - this.m_StartTime) * (2.0f * Mathf.PI / period);
            Vector3 offset = this.m_Axis.normalized * (Mathf.Sin(phase) * this.m_Amplitude);
            for (int index = 0; index < this.m_Targets.Count && index < this.m_StartPositions.Count; index++)
            {
                Transform target = this.m_Targets[index];
                if (target != null)
                {
                    target.position = this.m_StartPositions[index] + offset;
                }
            }
        }

        private void OnDisable()
        {
            this.SetPlaying(false);
        }

        private void RestoreStartPositions()
        {
            for (int index = 0; index < this.m_Targets.Count && index < this.m_StartPositions.Count; index++)
            {
                Transform target = this.m_Targets[index];
                if (target != null)
                {
                    target.position = this.m_StartPositions[index];
                }
            }

            this.m_StartPositions.Clear();
        }
    }
}
