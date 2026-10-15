using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    internal enum TrackballOrbitPhase
    {
        Idle,
        OrbitBegin,
        OrbitDragging,
    }

    internal enum TrackballOrbitTargetMode
    {
        PivotFallback,
        ActiveSelection,
    }

    internal readonly struct TrackballOrbitDiagnostics
    {
        internal readonly TrackballOrbitPhase Phase;
        internal readonly Vector3 StartVector;
        internal readonly Vector3 CurrentVector;
        internal readonly Vector3 Axis;
        internal readonly float AngleDegrees;
        internal readonly Omni.Logical.Position3 Pivot;
        internal readonly Omni.Logical.Position3 TargetPosition;
        internal readonly Vector2 ScreenCenter;
        internal readonly Vector2 TargetGuiPosition;
        internal readonly Vector2 CurrentTargetGuiPosition;
        internal readonly float TargetScreenErrorPixels;
        internal readonly TrackballOrbitTargetMode TargetMode;
        internal readonly float PivotDistance;

        internal TrackballOrbitDiagnostics(
            TrackballOrbitPhase phase,
            Vector3 startVector,
            Vector3 currentVector,
            Vector3 axis,
            float angleDegrees,
            in Omni.Logical.Position3 logicalPivot,
            in Omni.Logical.Position3 targetPosition,
            Vector2 screenCenter,
            Vector2 targetGuiPosition,
            Vector2 currentTargetGuiPosition,
            float targetScreenErrorPixels,
            TrackballOrbitTargetMode targetMode,
            float pivotDistance)
        {
            Phase = phase;
            StartVector = startVector;
            CurrentVector = currentVector;
            Axis = axis;
            AngleDegrees = angleDegrees;
            Pivot = logicalPivot;
            TargetPosition = targetPosition;
            ScreenCenter = screenCenter;
            TargetGuiPosition = targetGuiPosition;
            CurrentTargetGuiPosition = currentTargetGuiPosition;
            TargetScreenErrorPixels = targetScreenErrorPixels;
            TargetMode = targetMode;
            PivotDistance = pivotDistance;
        }
    }
}