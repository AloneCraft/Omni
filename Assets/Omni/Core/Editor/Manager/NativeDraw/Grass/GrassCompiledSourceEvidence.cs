using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.NativeDraw.Generation;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>ロード済み型の定数と manifest の生成 C# を照合する。</summary>
    internal static class GrassCompiledSourceEvidence
    {
        internal static void Require(GrassIndirectPlan plan) => Require(plan, UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies());

        internal static void Require(GrassIndirectPlan plan, IEnumerable<Assembly> assemblies)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (assemblies == null) throw new ArgumentNullException(nameof(assemblies));
            GrassIndirectPlan.FromManifest(plan.Data);
            var loaded = assemblies.ToArray();
            Check(plan, loaded, "/Scripts/GrassInstancer.cs", "GrassInstancer", "Acetix.Grass.GrassInstancer");
            Check(plan, loaded, "/Scripts/GrassInstancerController.cs", "GrassInstancerController", "Acetix.Grass.GrassInstancerController");
            Check(plan, loaded, "/DrawResources.cs", "DrawResources", "Omni.Generated.GrassIndirect.DrawResources");
        }

        private static void Check(GrassIndirectPlan plan, Assembly[] assemblies, string suffix, string name, string fullName)
        {
            var changes = plan.Data.Changes.Where(change => change.Path.EndsWith(suffix, StringComparison.Ordinal)).ToArray();
            if (changes.Length != 1) throw new InvalidOperationException("Grass generated source identity is missing or ambiguous: " + suffix);
            string source = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(changes[0].GeneratedBase64));
            string prefix = "\n        internal const string " + GrassIndirectPlan.CompilationField + " = \"";
            int start = source.IndexOf(prefix, StringComparison.Ordinal);
            if (start < 0 || source.IndexOf(prefix, start + prefix.Length, StringComparison.Ordinal) >= 0 ||
                start + prefix.Length + 66 > source.Length || source.Substring(start + prefix.Length + 64, 2) != "\";")
                throw new InvalidOperationException("Grass generated source marker is missing or ambiguous: " + suffix);
            string expected = source.Substring(start + prefix.Length, 64);
            string unstamped = source.Remove(start, prefix.Length + 66);
            if (expected != GrassIndirectPlan.CompilationFingerprint(name, unstamped))
                throw new InvalidOperationException("Grass generated source marker does not match its content: " + suffix);
            var types = assemblies.Select(assembly => assembly.GetType(fullName, false, false)).Where(type => type != null).ToArray();
            if (types.Length != 1) throw new InvalidOperationException("Grass compiled type is missing or ambiguous: " + fullName);
            var field = types[0].GetField(GrassIndirectPlan.CompilationField,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (field == null || !field.IsLiteral || field.FieldType != typeof(string) || (string)field.GetRawConstantValue() != expected)
                throw new InvalidOperationException("Grass compiled type does not match the current generated source: " + fullName);
        }
    }
}
