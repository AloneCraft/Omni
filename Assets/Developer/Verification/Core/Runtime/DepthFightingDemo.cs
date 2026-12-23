using System;
using UnityEngine;
using Scalar = Omni.Logical.Scalar;
using LogicalPose = Omni.Logical.Transform;
using LogicalVector = Omni.Logical.Vector3;

namespace Omni.Verification
{
    // B03 の保存値と基準撮影を維持し、Play 中だけ奥の青い板を動かす。
    [DisallowMultipleComponent]
    public sealed class DepthFightingDemo : MonoBehaviour
    {
        public enum Gap
        {
            [InspectorName("Original (20 cm / 20 m)")] Original,
            [InspectorName("10⁻⁴")] Ratio4 = 4,
            [InspectorName("10⁻⁵")] Ratio5,
            [InspectorName("10⁻⁶")] Ratio6,
            [InspectorName("10⁻⁷")] Ratio7,
            [InspectorName("10⁻⁸")] Ratio8
        }

        [SerializeField] Transform standardFrame = null;
        [SerializeField] Transform omniFrame = null;
        [SerializeField] Gap gap = Gap.Original;
        Gap applied;
        Pair[] pairs;

        public void Configure(Transform standard, Transform omni)
        {
            standardFrame = standard;
            omniFrame = omni;
        }

        void Update()
        {
            if (applied == gap) return;
            if (gap == Gap.Original) { Restore(); return; }
            try
            {
                pairs ??= new[] { new Pair("Near", standardFrame, omniFrame), new Pair("Far", standardFrame, omniFrame) };
                foreach (var pair in pairs) pair.Set(gap);
                applied = gap;
            }
            catch
            {
                Restore();
                enabled = false;
                throw;
            }
        }

        void OnDisable() => Restore();

        void Restore()
        {
            if (pairs != null)
                foreach (var pair in pairs) pair.Restore();
            applied = Gap.Original;
            pairs = null;
        }

        sealed class Pair
        {
            readonly Transform standard;
            readonly LogicalPose blue;
            readonly LogicalVector original;
            readonly Vector3 standardOriginal;
            readonly Scalar distance;

            public Pair(string name, Transform standardFrame, Transform omniFrame)
            {
                standard = standardFrame.Find(name + " blue (Standard)");
                blue = omniFrame.Find(name + " blue (Omni)").GetComponent<LogicalPose>();
                distance = omniFrame.Find(name + " red (Omni)").GetComponent<LogicalPose>().LocalPosition.Z;
                standardOriginal = standard.localPosition;
                original = blue.LocalPosition;
            }

            public void Set(Gap setting)
            {
                if ((int)setting < 4 || (int)setting > 8 ||
                    !Scalar.TryFromDouble(System.Math.Pow(10, (int)setting), out var divisor) ||
                    !Scalar.TryDivide(distance, divisor, out var separation) ||
                    !DepthPlatePlacement.TryPlace(distance, Scalar.Zero, separation, out var pair) ||
                    !pair.Back.Value.Z.TryToFloat(out float standardZ))
                    throw new InvalidOperationException("B03 cannot represent this plate spacing.");

                standard.localPosition = new Vector3(standardOriginal.x, standardOriginal.y, standardZ);
                blue.LocalPosition = new LogicalVector(original.X, original.Y, pair.Back.Value.Z);
                blue.SyncUnityTransform();
            }

            public void Restore()
            {
                if (standard) standard.localPosition = standardOriginal;
                if (!blue) return;
                blue.LocalPosition = original;
                blue.SyncUnityTransform();
            }
        }
    }
}
