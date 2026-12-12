using System;
using System.Collections.Generic;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// VFX Graph の取り込みで生成される表示用シェーダーへ、取り込みのたびに Radial のパッチ（<see cref="RadialVfxShaderPatcher"/>）を当てます。
    /// <para>
    /// VFX Graph 17.6 は、ネイティブの取り込み処理から <c>VisualEffectResource.onCompileResource</c>（グラフを編集中は
    /// <c>onEarlyGetAuthoringCompileData</c>）を呼び、グラフから生成したシェーダーのソースを <c>VisualEffectAssetDesc.shaderSourceDesc</c>
    /// で直接返します。外部化したシェーダーのファイルを読み戻す仕組みは無く、以前の「外部化の設定を有効にして取り込み直す」方式では
    /// パッチ済みのシェーダーが使われていませんでした（2026-10-04 に確認）。そこで、この2つのコールバックを包み、返るソースに
    /// その場でパッチを当てます。生成物のファイルは作りません。
    /// </para>
    /// <para>
    /// コールバックは internal なので、リフレクションと式木で包みます（C# のデリゲートを差し替えるだけで、ネイティブの関数は呼びません）。
    /// 見つからない版では <see cref="Fault"/> に理由を残し、<see cref="RadialVfxBackend"/> が Faulted として報告します（Fail Closed）。
    /// 注入シェーダー（<see cref="InjectDirectory"/> の HLSL）と patcher の版から作る custom dependency を全ての VFX の取り込みに登録するので、
    /// どちらかを変えると、全ての VFX が取り込み直されます。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public static class RadialVfxImportHook
    {
        /// <summary>全ての VFX の取り込みが依存する custom dependency の名前。</summary>
        public const string DependencyName = "Omni/RadialVfxPatch";
        private const string StaticMeshSelectionDependency = "Omni/RadialVfxStaticMeshSelection";
        private const string StaticMeshSelectionPath = OmniGeneratedAssetPaths.ProjectSettingsRoot + "/VfxStaticMeshAssets.txt";
        /// <summary>VFX の表示用シェーダーが include する注入シェーダーの置き場（この下の HLSL の内容が依存の hash に入ります）。</summary>
        public static string InjectDirectory => OmniProductPaths.Combine("Runtime/Sharders");

        private const string ResourceTypeName = "UnityEditor.VFX.VisualEffectResource, UnityEditor.VFXModule";
        private const string PreprocessorTypeName = "UnityEditor.VFX.VFXGraphPreprocessor, Unity.VisualEffectGraph.Editor";
        private const string CompileMemberName = "onCompileResource";
        private const string AuthoringMemberName = "onEarlyGetAuthoringCompileData";
        // 「未対応の版」の警告を、1 回のエディターのセッションで1度だけ出すための印（ドメインの再読み込みをまたぐ）。
        private const string UnsupportedVersionWarnedKey = "Omni.RadialVfxImportHook.UnsupportedVersionWarned";

        private static Delegate s_CompileWrapper, s_AuthoringWrapper;

        /// <summary>この版のScene描画に必要なimportフックを包めたか。</summary>
        public static bool IsInstalled { get; private set; }
        /// <summary>グラフ編集中の旧authoringコールバックを包めたか。</summary>
        public static bool IsAuthoringHookInstalled => s_AuthoringWrapper != null;
        internal static bool UsesImportOnlyContract { get; private set; }
        /// <summary>包めなかった理由（包めたら null）。</summary>
        public static string Fault { get; private set; }
        /// <summary>直近に登録した依存の hash。</summary>
        public static Hash128 DependencyHash { get; private set; }
        /// <summary>このドメインで包んだコールバックが呼ばれた回数と、パッチを当てたソースの数（診断用）。</summary>
        public static int PatchCalls { get; private set; }
        public static int PatchedSources { get; private set; }
        public static string LastAssetPath { get; private set; }

        static RadialVfxImportHook()
        {
            RefreshDependency();
            RegisterStaticMeshSelection(ReadStaticMeshSelection());
            Install();
        }

        internal static SortedSet<string> ReadStaticMeshSelection() => new SortedSet<string>(
            File.Exists(StaticMeshSelectionPath) ? File.ReadAllLines(StaticMeshSelectionPath) : Array.Empty<string>(),
            StringComparer.Ordinal);

        internal static void WriteStaticMeshSelection(SortedSet<string> selection)
        {
            string temporaryPath = StaticMeshSelectionPath + ".tmp";
            Directory.CreateDirectory(OmniGeneratedAssetPaths.ProjectSettingsRoot);
            try
            {
                File.WriteAllText(temporaryPath, string.Join("\n", selection));
                if (File.Exists(StaticMeshSelectionPath)) File.Replace(temporaryPath, StaticMeshSelectionPath, null);
                else File.Move(temporaryPath, StaticMeshSelectionPath);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            RegisterStaticMeshSelection(selection);
        }

        private static void RegisterStaticMeshSelection(SortedSet<string> selection) =>
            AssetDatabase.RegisterCustomDependency(StaticMeshSelectionDependency, Hash128.Compute(string.Join("\n", selection)));

        /// <summary>注入シェーダーと patcher の版から依存の hash を作り直し、変わっていれば登録します（変わると VFX が取り込み直されます）。</summary>
        public static bool RefreshDependency()
        {
            Hash128 hash = ComputeDependencyHash();
            if (hash == DependencyHash) return false;
            DependencyHash = hash;
            AssetDatabase.RegisterCustomDependency(DependencyName, hash);
            return true;
        }

        internal static Hash128 ComputeDependencyHash()
        {
            var fingerprint = new StringBuilder();
            fingerprint.Append("patch-schema=").Append(RadialVfxShaderPatcher.SchemaVersion).Append('\n');
            fingerprint.Append("static-mesh-shader-graph=3\n");
            if (Directory.Exists(OmniProductPaths.CombineAbsolute("Runtime/Sharders")))
            {
                string[] files = Directory.GetFiles(OmniProductPaths.CombineAbsolute("Runtime/Sharders"), "*.hlsl", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.Ordinal);
                foreach (string file in files)
                {
                    fingerprint.Append(InjectDirectory + file.Replace('\\', '/').Substring(OmniProductPaths.CombineAbsolute("Runtime/Sharders").Length)).Append('\n');
                    fingerprint.Append(Hash128.Compute(File.ReadAllBytes(file))).Append('\n');
                }
            }
            return Hash128.Compute(fingerprint.ToString());
        }

        private static void Install()
        {
            IsInstalled = false;
            UsesImportOnlyContract = false;
            Fault = null;
            try
            {
                Type resourceType = Type.GetType(ResourceTypeName, false);
                if (resourceType == null) throw new TypeLoadException(ResourceTypeName + " が見つかりません。");
                // VFX パッケージがコールバックを登録する静的コンストラクターを先に実行させます（包んだ後に上書きされないように）。
                Type preprocessorType = Type.GetType(PreprocessorTypeName, false);
                if (preprocessorType == null) throw new TypeLoadException(PreprocessorTypeName + " が見つかりません。");
                RuntimeHelpers.RunClassConstructor(preprocessorType.TypeHandle);

                MethodInfo patch = typeof(RadialVfxImportHook).GetMethod(nameof(PatchDescription), BindingFlags.Static | BindingFlags.NonPublic);
                bool importOnly = UsesVfx177ImportContract(resourceType, preprocessorType);
                if (!importOnly)
                    s_AuthoringWrapper = Wrap(resourceType, AuthoringMemberName, s_AuthoringWrapper, patch, authoring: true);
                s_CompileWrapper = Wrap(resourceType, CompileMemberName, s_CompileWrapper, patch, authoring: false);
                UsesImportOnlyContract = importOnly;
                IsInstalled = true;
            }
            catch (Exception exception)
            {
                if (IsUnsupportedVersionFault(exception))
                {
                    // 既知のimport/authoring契約に一致しない版は、エラーではなく、
                    // 1 セッションに1度の警告にする。VFX を使わない利用者の Console を、再読み込みのたびに赤くしない。
                    // 機能は Fault で止まる（Fail Closed）ので、Radial VFX だけが使えず、他の機能には影響しない。
                    Fault = "この Unity／VFX Graph の版では、Radial VFX は使えません（取り込みのフックに使う内部の仕組みが見つかりません: " + exception.Message + "）";
                    if (!SessionState.GetBool(UnsupportedVersionWarnedKey, false))
                    {
                        SessionState.SetBool(UnsupportedVersionWarnedKey, true);
                        Debug.LogWarning("[Omni VFX] " + Fault + " 他の機能には影響しません。");
                    }
                    return;
                }

                Fault = "VFX の取り込みのフックを入れられませんでした（Radial VFX は使えません）: " + exception.Message;
                Debug.LogError("[Omni VFX] " + Fault + "\n" + exception);
            }
        }

        /// <summary>
        /// 取り込みのフックに使う内部のメンバー（<see cref="MissingMemberException"/>）や型（<see cref="TypeLoadException"/>）が
        /// この Unity／VFX Graph の版に無い、という「未対応の版」の失敗か。それ以外の想定外の失敗は false（エラーとして出す）。
        /// </summary>
        public static bool IsUnsupportedVersionFault(Exception exception)
        {
            return exception is MissingMemberException || exception is TypeLoadException;
        }

        private static bool UsesVfx177ImportContract(Type resourceType, Type preprocessorType)
        {
            const BindingFlags callbacks = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            if (resourceType.GetMember(AuthoringMemberName, callbacks).Length != 0) return false;
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(preprocessorType.Assembly);
            if (package?.name != "com.unity.visualeffectgraph" || package.version != "17.7.0") return false;

            // 17.7のGraph編集プレビューはGraph自身が別経路で生成する。importの検証と混同しない。
            var graph = preprocessorType.Assembly.GetType("UnityEditor.VFX.VFXGraph");
            return graph?.GetMethod("CompileAndUpdateAsset",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(UnityEngine.VFX.VisualEffectAsset) }, null) != null;
        }

        /// <summary>静的なデリゲートのメンバー（field か property）を読み、元を呼んでから <paramref name="patch"/> を当てる同じ型のデリゲートで置き換えます。</summary>
        private static Delegate Wrap(Type owner, string memberName, Delegate previousWrapper, MethodInfo patch, bool authoring)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo field = owner.GetField(memberName, flags);
            PropertyInfo property = field == null ? owner.GetProperty(memberName, flags) : null;
            if (field == null && property == null) throw new MissingMemberException(owner.FullName, memberName);
            Type delegateType = field != null ? field.FieldType : property.PropertyType;
            var current = (Delegate)(field != null ? field.GetValue(null) : property.GetValue(null));
            if (current == null) throw new InvalidOperationException(memberName + " が未登録です。");
            if (previousWrapper != null && ReferenceEquals(current, previousWrapper)) return previousWrapper;

            MethodInfo invoke = delegateType.GetMethod("Invoke");
            ParameterInfo[] parameters = invoke.GetParameters();
            var arguments = new ParameterExpression[parameters.Length];
            for (int i = 0; i < parameters.Length; i++) arguments[i] = Expression.Parameter(parameters[i].ParameterType, parameters[i].Name);
            ParameterExpression context = Array.Find(arguments, a => a.Type == typeof(AssetImportContext));
            if (context == null) throw new InvalidOperationException(memberName + " の引数に AssetImportContext がありません。");
            Expression original = Expression.Invoke(Expression.Constant(current, delegateType), arguments);

            Expression body;
            if (!authoring)
            {
                // desc = original(resource, context); return (Desc)PatchDescription(desc, context);
                if (invoke.ReturnType == typeof(void)) throw new InvalidOperationException(memberName + " が値を返しません。");
                body = Expression.Convert(
                    Expression.Call(patch, Expression.Convert(original, typeof(object)), context),
                    invoke.ReturnType);
            }
            else
            {
                // bool ok = original(guid, context, out desc); if (ok) desc = (Desc)PatchDescription(desc, context); return ok;
                ParameterExpression output = Array.Find(arguments, a => a.IsByRef);
                if (output == null || invoke.ReturnType != typeof(bool)) throw new InvalidOperationException(memberName + " の形が想定と違います。");
                ParameterExpression ok = Expression.Variable(typeof(bool), "ok");
                Type descType = output.Type;
                body = Expression.Block(new[] { ok },
                    Expression.Assign(ok, original),
                    Expression.IfThen(ok, Expression.Assign(output,
                        Expression.Convert(Expression.Call(patch, Expression.Convert(output, typeof(object)), context), descType))),
                    ok);
            }

            Delegate wrapper = Expression.Lambda(delegateType, body, arguments).Compile();
            if (field != null) field.SetValue(null, wrapper);
            else property.SetValue(null, wrapper);
            return wrapper;
        }

        // 同じ粒子に重ねる複数の出力だけを対象にする。単独の Flipbook や別の粒子系の補間は変えない。
        private static HashSet<int> LayeredCutouts(Array systems, Array sources)
        {
            var result = new HashSet<int>();
            if (systems == null) return result;
            foreach (object system in systems)
            {
                if (!(Member(system, "tasks") is Array tasks)) continue;
                var quads = new HashSet<int>();
                var graphs = new HashSet<int>();
                foreach (object task in tasks)
                {
                    if (!(Member(task, "shaderSourceIndex") is int index) || index < 0 || index >= sources.Length ||
                        !(Member(sources.GetValue(index), "source") is string source)) continue;
                    if (RadialVfxShaderPatcher.IsCutoutQuad(source)) quads.Add(index);
                    if (RadialVfxShaderPatcher.IsCutoutGraph(source)) graphs.Add(index);
                }
                if (quads.Count > 1) result.UnionWith(quads);
                if (graphs.Count > 1) result.UnionWith(graphs);
            }
            return result;
        }

        /// <summary>
        /// 取り込みの結果（VisualEffectAssetDesc）へパッチを当てます。VFX パッケージは、desc を返す前に生成したソースからシェーダーの
        /// オブジェクト（各タスクの材質の shader）を作り、取り込みの結果へ登録済みなので、ソースの文字列を書き換えるだけでは描画に
        /// 反映されません。そこで、パッチを当てた描画シェーダーを、同じオブジェクトのまま <see cref="ShaderUtil.UpdateShaderAsset(Shader,string,bool)"/>
        /// で作り直し、shaderSourceDesc のソースも同じ内容にそろえます。表示用の compute（並べ替えなど）は公開の作り直しの API が無いので
        /// 対象外です（位置の写像は描画シェーダー側）。失敗しても取り込みは止めません（パッチ無しのまま残り、状態の判定で報告されます）。
        /// </summary>
        private static object PatchDescription(object description, AssetImportContext context)
        {
            context?.DependsOnCustomDependency(DependencyName);
            PatchCalls++;
            LastAssetPath = context?.assetPath;
            if (description == null) return null;
            try
            {
                Array sources = Member(description, "shaderSourceDesc") as Array ?? Array.Empty<object>();
                var systems = Member(description, "systemDesc") as Array;
                var layered = LayeredCutouts(systems, sources);
                var patched = new string[sources.Length];
                for (int i = 0; i < sources.Length; i++)
                {
                    object entry = sources.GetValue(i);
                    if (entry == null) continue;
                    if (!(Member(entry, "source") is string source)) continue;
                    RadialVfxShaderPatcher.PatchResult result = RadialVfxShaderPatcher.Patch(source, layered.Contains(i));
                    if (!string.IsNullOrEmpty(result.Error))
                    {
                        Debug.LogWarning($"[Omni VFX] {context?.assetPath}: {result.Error}");
                        continue;
                    }
                    if (!result.Changed || !result.RenderShader) continue;
                    patched[i] = result.Text;
                    SetMember(entry, "source", result.Text);
                    sources.SetValue(entry, i);
                }

                // 各タスクの材質のシェーダーを、パッチ済みのソースで作り直します（同じシェーダーを使う材質が複数あっても1回だけ）。
                var updated = new System.Collections.Generic.HashSet<Shader>();
                if (systems != null)
                {
                    for (int i = 0; i < systems.Length; i++)
                    {
                        object system = systems.GetValue(i);
                        if (!(Member(system, "tasks") is Array tasks)) continue;
                        bool meshSystem = string.Equals(Member(system, "type")?.ToString(), "Mesh", StringComparison.Ordinal);
                        bool externalUpdated = false;
                        for (int j = 0; j < tasks.Length; j++)
                        {
                            object task = tasks.GetValue(j);
                            if (!(Member(task, "shaderSourceIndex") is int index)) continue;
                            object processor = Member(task, "processor");
                            var material = processor as Material;
                            Shader shader = material ? material.shader : processor as Shader;
                            if (meshSystem && index == -1 && shader &&
                                    TryResolveStaticMeshShaderGraph(shader, context, out Shader radialShader))
                            {
                                // VFXGraph 17.6 registers a Material before returning the import description.
                                // Its identity and serialized dependency belong to the imported VFX asset.
                                if (material)
                                {
                                    var settings = new Material(material);
                                    try
                                    {
                                        material.shader = radialShader;
                                        material.CopyPropertiesFromMaterial(settings);
                                    }
                                    finally
                                    {
                                        UnityEngine.Object.DestroyImmediate(settings);
                                    }
                                }
                                else
                                {
                                    SetMember(task, "processor", radialShader);
                                    tasks.SetValue(task, j);
                                    externalUpdated = true;
                                }
                                continue;
                            }
                            if (index < 0 || index >= patched.Length || patched[index] == null) continue;
                            if (shader == null || !updated.Add(shader)) continue;
                            ShaderUtil.UpdateShaderAsset(shader, patched[index], true);
                            PatchedSources++;
                        }
                        if (externalUpdated)
                        {
                            SetMember(system, "tasks", tasks);
                            systems.SetValue(system, i);
                        }
                    }
                    SetMember(description, "systemDesc", systems);
                }
            }
            catch (Exception exception)
            {
                Debug.LogError($"[Omni VFX] {context?.assetPath}: パッチを当てられませんでした。{exception}");
            }
            return description;
        }

        private static bool TryResolveStaticMeshShaderGraph(Shader source, AssetImportContext context, out Shader radial)
        {
            radial = null;
            string sourcePath = AssetDatabase.GetAssetPath(source);
            if (context == null || !RadialVfxBackend.IsStaticMeshShaderGraphSource(sourcePath)) return false;
            context.DependsOnCustomDependency(StaticMeshSelectionDependency);
            if (!ReadStaticMeshSelection().Contains(AssetDatabase.AssetPathToGUID(context.assetPath))) return false;
            string generatedPath = RadialMaterialConverter.GetOmniOutputPath(sourcePath);
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(generatedPath))) return false;
            context?.DependsOnArtifact(generatedPath);
            radial = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            return radial != null && radial != source;
        }

        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static object Member(object owner, string name)
        {
            if (owner == null) return null;
            Type type = owner.GetType();
            FieldInfo field = type.GetField(name, InstanceMembers);
            if (field != null) return field.GetValue(owner);
            PropertyInfo property = type.GetProperty(name, InstanceMembers);
            return property != null && property.CanRead ? property.GetValue(owner) : null;
        }

        /// <summary>箱に入った構造体の field を書き換えます（呼び出し側が配列へ書き戻します）。</summary>
        private static void SetMember(object owner, string name, object value)
        {
            Type type = owner.GetType();
            FieldInfo field = type.GetField(name, InstanceMembers);
            if (field != null) { field.SetValue(owner, value); return; }
            PropertyInfo property = type.GetProperty(name, InstanceMembers);
            if (property != null && property.CanWrite) property.SetValue(owner, value);
        }
    }
}
