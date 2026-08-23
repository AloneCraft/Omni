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
        OrbitEnd,
    }

    internal enum TrackballOrbitTargetMode
    {
        LogicalPivotFallback,
        ActiveSelection,
    }

    internal readonly struct TrackballOrbitDiagnostics
    {
        internal readonly TrackballOrbitPhase Phase;
        internal readonly Vector3 StartVector;
        internal readonly Vector3 CurrentVector;
        internal readonly Vector3 Axis;
        internal readonly float AngleDegrees;
        internal readonly LogicalPosition3 LogicalPivot;
        internal readonly LogicalPosition3 TargetLogicalPosition;
        internal readonly Vector2 ScreenCenter;
        internal readonly Vector2 TargetGuiPosition;
        internal readonly Vector2 CurrentTargetGuiPosition;
        internal readonly float TargetScreenErrorPixels;
        internal readonly TrackballOrbitTargetMode TargetMode;
        internal readonly float PivotDistance;
        internal readonly bool HasValue;

        internal TrackballOrbitDiagnostics(
            TrackballOrbitPhase phase,
            Vector3 startVector,
            Vector3 currentVector,
            Vector3 axis,
            float angleDegrees,
            in LogicalPosition3 logicalPivot,
            in LogicalPosition3 targetLogicalPosition,
            Vector2 screenCenter,
            Vector2 targetGuiPosition,
            Vector2 currentTargetGuiPosition,
            float targetScreenErrorPixels,
            TrackballOrbitTargetMode targetMode,
            float pivotDistance,
            bool hasValue)
        {
            Phase = phase;
            StartVector = startVector;
            CurrentVector = currentVector;
            Axis = axis;
            AngleDegrees = angleDegrees;
            LogicalPivot = logicalPivot;
            TargetLogicalPosition = targetLogicalPosition;
            ScreenCenter = screenCenter;
            TargetGuiPosition = targetGuiPosition;
            CurrentTargetGuiPosition = currentTargetGuiPosition;
            TargetScreenErrorPixels = targetScreenErrorPixels;
            TargetMode = targetMode;
            PivotDistance = pivotDistance;
            HasValue = hasValue;
        }
    }
}