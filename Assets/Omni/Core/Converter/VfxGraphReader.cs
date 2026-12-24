using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Omni.Converter
{
    /// <summary>
    /// 変換の対象を調べるための、VFX Graph の internal API の読み取りです。失敗は必ず例外にします。
    /// VFX をコードから組み立てる処理は、開発用の Omni.Developer.VfxAuthoring にあります。
    /// </summary>
    internal static class VfxGraphReader
    {
        internal const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        internal const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly string[] s_Assemblies =
        {
            "Unity.VisualEffectGraph.Editor",
            "Unity.RenderPipelines.Universal.Editor",
            "UnityEditor.VFXModule",
        };

        /// <summary>名前に "." を含むときは完全名で、含まないときは単純名で、ちょうど1つの型を引きます。</summary>
        public static Type FindType(string name)
        {
            // ブロックと演算子に同名の型（CustomHLSL など）があるので、完全名でも引けるようにします。
            bool full = name.Contains('.');
            Type[] matches = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
                .Where(assembly => s_Assemblies.Contains(assembly.GetName().Name))
                .SelectMany(SafeTypes)
                .Where(type => full ? type.FullName == name : type.Name == name)
                .ToArray();
            if (matches.Length != 1)
            {
                throw new InvalidOperationException(
                    $"VFX の型 {name} がちょうど1つではありません（{matches.Length} 個）。");
            }
            return matches[0];
        }

        private static IEnumerable<Type> SafeTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                return exception.Types.Where(type => type != null);
            }
        }

        public static object GetResourceAtPath(string path)
        {
            object resource = FindType("VisualEffectResource")
                .GetMethod("GetResourceAtPath", Static, null, new[] { typeof(string) }, null)
                ?.Invoke(null, new object[] { path });
            return resource ?? throw new InvalidOperationException("VisualEffectResource が見つかりません: " + path);
        }

        public static object ReadGraph(object resource)
        {
            MethodInfo method = FindType("VisualEffectResourceExtensions").GetMethod("GetGraph", Static)
                ?? throw new MissingMethodException("VisualEffectResourceExtensions.GetGraph");
            return method.Invoke(null, new[] { resource });
        }

        public static object ReadProperty(object target, string name)
        {
            PropertyInfo property = FindProperty(target.GetType(), name)
                ?? throw new MissingMemberException(target.GetType().Name, name);
            return property.GetValue(target);
        }

        public static object Invoke(object target, string name, params object[] arguments)
        {
            return FindMethod(target.GetType(), name, arguments.Length).Invoke(target, arguments);
        }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                MethodInfo method = current.GetMethods(Instance | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(candidate => candidate.Name == name && candidate.GetParameters().Length == parameterCount);
                if (method != null) return method;
            }
            throw new MissingMethodException(type.Name, name);
        }

        private static PropertyInfo FindProperty(Type type, string name)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                PropertyInfo property = current.GetProperty(name, Instance | BindingFlags.DeclaredOnly);
                if (property != null) return property;
            }
            return null;
        }
    }
}
