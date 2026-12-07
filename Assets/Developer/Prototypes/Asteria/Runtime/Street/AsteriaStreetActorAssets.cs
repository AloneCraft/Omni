using System;
using UnityEngine;

namespace Omni.Asteria
{
    /// <summary>AsteriaStreetで使う確認済みAndroid/Mech prefab、Animator階層、clip、寸法正規化記録です。</summary>
    [CreateAssetMenu(menuName = "Asteria/Street Actor Assets", fileName = "AsteriaStreetActorAssets")]
    public sealed class AsteriaStreetActorAssets : ScriptableObject
    {
        [Serializable]
        public sealed class Actor
        {
            public GameObject preparedPrefab;
            public string animatorPath;
            public AnimationClip idle;
            public AnimationClip walkInPlace;
            public Material[] litMaterials;
            public Material[] radialMaterials;
            public Normalization normalization;
            public CurveBindingAudit idleBinding;
            public CurveBindingAudit walkBinding;
        }

        [Serializable]
        public struct Normalization
        {
            public string sourceModelPath;
            public string sourceModelGuid;
            public string sourceModelSha256;
            public Quaternion sourceRootRotation;
            public Vector3 sourceRootScale;
            public Vector3 sourceRootPosition;
            public Vector3 sourceFrameBoundsMin;
            public Vector3 sourceFrameBoundsMax;
            public float sourceHeightMeters;
            public float targetHeightMeters;
            public float wrapperUniformScale;
            public float wrapperFootOffsetMeters;
        }

        [Serializable]
        public struct CurveBindingAudit
        {
            public int totalBindings;
            public int reboundBindings;
            public int droppedRootPoseBindings;
            public int unmatchedBindings;
        }

        public Actor android;
        public Actor mech;
        public string sourceContractsSha256;
    }
}
