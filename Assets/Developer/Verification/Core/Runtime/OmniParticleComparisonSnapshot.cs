using System;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>パーティクルの比較に、両カメラで同じシードと経過時間を設定します。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class OmniParticleComparisonSnapshot : MonoBehaviour
    {
        [SerializeField] private ParticleSystem[] m_Systems = Array.Empty<ParticleSystem>();

        public void Configure(ParticleSystem[] systems) => m_Systems = systems;

        private void OnEnable()
        {
            foreach (ParticleSystem system in m_Systems)
                if (system != null) SetInitialState(system);
        }

        public static void SetInitialState(ParticleSystem system)
        {
            system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            system.useAutoRandomSeed = false;
            system.randomSeed = 48u;
            system.Simulate(0.8f, withChildren: false, restart: true, fixedTimeStep: true);
            system.Pause(false);
        }
    }
}
