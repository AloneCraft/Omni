namespace Omni.Editor.Manager.NativeDraw.Grass
{
    using System;
    using System.Collections.Generic;
    /// <summary>既存切替と、再読込を伴う Grass 操作の振分けを副作用なしで決める。</summary>
    internal static class GrassManagerRoute
    {
        internal enum Decision { ExistingSwitch, BeginGrass, AdvanceGrass, AlreadyApplied, RestoreGrass, RecoverRestore, Refuse }

        internal static Decision Decide(bool radial, GrassSwitchIntent.Scope scope, IReadOnlyList<string> roots, GrassSwitchIntent intent)
        {
            if (roots == null || !Enum.IsDefined(typeof(GrassSwitchIntent.Scope), scope)) return Decision.Refuse;
            if (intent == null || intent.Current == GrassSwitchIntent.Phase.Restored)
            {
                if (roots.Count == 0) return Decision.ExistingSwitch;
                if (roots.Count != 1 || string.IsNullOrWhiteSpace(roots[0])) return Decision.Refuse;
                return radial ? Decision.BeginGrass : Decision.ExistingSwitch;
            }
            if (scope != intent.TargetScope || roots.Count != 1 || !string.Equals(roots[0], intent.SourceRoot, StringComparison.Ordinal))
                return Decision.Refuse;
            switch (intent.Current)
            {
                case GrassSwitchIntent.Phase.Prepared:
                case GrassSwitchIntent.Phase.ImportRequested:
                case GrassSwitchIntent.Phase.Imported:
                case GrassSwitchIntent.Phase.RegistrationRequested:
                case GrassSwitchIntent.Phase.Registered:
                    return radial ? Decision.AdvanceGrass : Decision.Refuse;
                case GrassSwitchIntent.Phase.Applied:
                    return radial ? Decision.AlreadyApplied : Decision.RestoreGrass;
                case GrassSwitchIntent.Phase.RestoreRequested:
                    return radial ? Decision.Refuse : Decision.RecoverRestore;
                default:
                    // 不確実な適用途中は自動再実行しない。
                    return Decision.Refuse;
            }
        }
    }
}