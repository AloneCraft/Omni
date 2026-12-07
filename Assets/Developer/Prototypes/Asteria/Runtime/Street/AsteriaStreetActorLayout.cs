using System;
using System.Collections.Generic;

namespace Omni.Asteria
{
    public enum AsteriaStreetActorKind { Android, Mech }
    public enum AsteriaStreetActorMotion { Idle, WalkInPlace }

    /// <summary>Asteria通りへ置く既存の14体の配置と初期モーションです。移動経路は持ちません。</summary>
    public readonly struct AsteriaStreetActorPlacement
    {
        public readonly string Id;
        public readonly AsteriaStreetActorKind Kind;
        public readonly double X, Z, SourceYawRadians;
        public readonly AsteriaStreetActorMotion InitialMotion;

        public AsteriaStreetActorPlacement(string id, AsteriaStreetActorKind kind, double x, double z,
            double sourceYawRadians, AsteriaStreetActorMotion initialMotion)
        {
            Id = id; Kind = kind; X = x; Z = z;
            SourceYawRadians = sourceYawRadians; InitialMotion = initialMotion;
        }
    }

    /// <summary>Blender~/street_lookdev.py の既存配置。向きは未受入のため、FBX種別ごとの明示補正を別途要求します。</summary>
    public static class AsteriaStreetActorLayout
    {
        private static readonly IReadOnlyList<AsteriaStreetActorPlacement> placements = Array.AsReadOnly(new[]
        {
            Android(0, -10.5, 14, 0.2), Android(1, -9.6, 22, 3.0), Android(2, 9.6, 18, -2.9),
            Android(3, 9.4, 33.5, 3.3), Android(4, -10.8, 46, 0), Android(5, -9.4, 58, 3.1),
            Android(6, 9.4, 69, 0.05), Android(7, 9.9, 81, 3.0), Android(8, -10.1, 92, 0.1),
            Android(9, 9.9, 106, 0), Android(10, -9.3, 130.5, 3.1), Android(11, 10, 150, 0),
            new AsteriaStreetActorPlacement("walker_0", AsteriaStreetActorKind.Mech, 9.2, 44,
                Math.PI - 0.5, AsteriaStreetActorMotion.WalkInPlace),
            new AsteriaStreetActorPlacement("walker_1", AsteriaStreetActorKind.Mech, -6.5, 150,
                Math.PI + 0.6, AsteriaStreetActorMotion.WalkInPlace)
        });

        public static IReadOnlyList<AsteriaStreetActorPlacement> Placements => placements;

        private static AsteriaStreetActorPlacement Android(int index, double x, double north, double sourceYaw) =>
            new AsteriaStreetActorPlacement("andr_" + index, AsteriaStreetActorKind.Android, x, north,
                sourceYaw + Math.PI, AsteriaStreetActorMotion.Idle);
    }
}
