using System.Collections.Generic;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Converter
{
    /// <summary>
    /// シーンの「Radial マテリアル適用状態」を<b>シーンの実データから</b>数えた結果です。
    /// <para>
    /// 以前は UI 側の非シリアライズ bool 1 個で適用状態を覚えていたため、
    /// ドメインリロードのたびに「元に戻す」ボタンが押せなくなり、
    /// 同時に一覧も 0 件になって「放射マテリアル」も押せない、という詰みが起きていました。
    /// 状態は毎回シーンから数え直すこと。覚えないのが正解です。
    /// </para>
    /// </summary>
    public struct RadialSceneState
    {
        /// <summary>生成マテリアルを指しており、かつ実際に Radial ワープ注入済みのシェーダーを
        /// 参照しているスロット数。</summary>
        public int AppliedSlots;

        /// <summary>生成マテリアルを指しているが、割り当てシェーダーが Radial 注入済みではない
        /// スロット数。<see cref="RadialSourceResolver.IsRadialInjected"/> のコメント参照。</summary>
        public int UnwarpedSlots;

        /// <summary>そのうち、元マテリアルを解決できたスロット数。</summary>
        public int RevertibleSlots;

        /// <summary>生成物を持つ元マテリアルを指しているスロット数（＝適用できる）。</summary>
        public int ApplicableSlots;

        /// <summary>変換不能を可視化する管理診断Materialを参照しているスロット数。</summary>
        public int DiagnosticSlots;

        /// <summary>
        /// そのスロットが参照する管理診断Materialの数（重複なし）。変換できなかった元Materialの数と同じです
        /// （元Material 1つにつき管理診断Materialは1つ）。1つのMaterialを複数のRendererが使うと
        /// <see cref="DiagnosticSlots"/> より少なくなります。
        /// </summary>
        public int DiagnosticMaterials;

        /// <summary>Radial未適用の永続Materialで、現在は標準描画として残るスロット数。</summary>
        public int StandardSlots;

        /// <summary>
        /// 生成物ではなく、対数契約を直接実装したShader（RenderObjectsのoverrideに使う
        /// <c>Custom/StencilOnly</c> 等）のスロット数。標準版を持たず、RadialCameraの有無に
        /// かかわらず正しく描けるので、適用済み（標準へ戻す対象）には数えません。数えると、
        /// これを使うSceneは標準レンダリングへ切り替えられなくなります（Terminal等で発生）。
        /// Manager上は「Omni 対応済（ネイティブ）」として表示し、ヘッダーの対応済み数にだけ含め、
        /// 切替の有無の判定（<c>HasSwitchTargets</c>）にも使います（UB-009）。復元の対象にはなりません。
        /// </summary>
        public int NativeRadialSlots;

        /// <summary>解決できなかったスロットの説明。</summary>
        public List<string> Unresolved;

        /// <summary>描画中のランタイムインスタンスを掴んだ等、走査が信用できない場合。</summary>
        public bool Unreliable;

        /// <summary>Omniが管理するVFX Graphの非AssetランタイムMaterialスロット数。</summary>
        public int ManagedVfxRuntimeSlots;

        /// <summary>所有者を証明できない非AssetランタイムMaterialスロット数。</summary>
        public int UnknownRuntimeSlots;

        /// <summary>現在のSceneで必要なVFX presentation backendの状態。</summary>
        public RadialVfxSceneState Vfx;
    }

    /// <summary>
    /// シーン内の Renderer / Terrain / DecalProjector を走査して、適用・復元の可否を判断します。
    /// </summary>
    public static class RadialSceneMaterialState
    {
        /// <summary>
        /// シーンの Renderer を列挙します。
        /// <para>
        /// <b>非アクティブを含めます。</b>既定の <c>FindObjectsByType</c> は非アクティブを除外するため、
        /// 従来は「適用時に非アクティブだった物」が Revert でも漏れ、生成マテリアルを
        /// 持ったまま取り残されていました。
        /// </para>
        /// <para>
        /// <b>Prefab Stage は除外します。</b>Prefab を開いていると走査がその中身も返し、
        /// 書き込むとプレハブアセット本体が書き換わってしまいます。
        /// </para>
        /// </summary>
        public static IEnumerable<Renderer> EnumerateRenderers()
        {
            Renderer[] all = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Include);

            foreach (Renderer r in all)
            {
                if (!IsPersistentSceneComponent(r)) continue;
                yield return r;
            }
        }

        public static IEnumerable<Terrain> EnumerateTerrains()
        {
            Terrain[] all = UnityEngine.Object.FindObjectsByType<Terrain>(
                FindObjectsInactive.Include);

            foreach (Terrain t in all)
            {
                if (!IsPersistentSceneComponent(t)) continue;
                yield return t;
            }
        }

        /// <summary>
        /// シーンのDecal Projectorを、Rendererと同じ永続性規則で列挙します。
        /// DecalProjectorはRenderer派生ではないため、明示的に含めないとRadial生成Materialが
        /// 存在しても元の非対応ShaderGraphを描画し続けます。
        /// </summary>
        public static IEnumerable<DecalProjector> EnumerateDecalProjectors()
        {
            DecalProjector[] all = UnityEngine.Object.FindObjectsByType<DecalProjector>(
                FindObjectsInactive.Include);

            foreach (DecalProjector projector in all)
            {
                if (!IsPersistentSceneComponent(projector)) continue;
                yield return projector;
            }
        }

        /// <summary>
        /// シーン保存対象のComponentだけを状態走査へ含めます。Scene Viewや各種Previewが
        /// 一時生成するRendererは非Asset Materialを持つため、混入すると安定状態を誤って
        /// Unreliableへ落としてしまいます。
        /// </summary>
        internal static bool IsPersistentSceneComponent(Component component)
        {
            if (component == null || EditorUtility.IsPersistent(component))
            {
                return false;
            }

            GameObject gameObject = component.gameObject;
            if (gameObject == null || EditorUtility.IsPersistent(gameObject))
            {
                return false;
            }

            UnityEngine.SceneManagement.Scene scene = gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded ||
                EditorSceneManager.IsPreviewSceneObject(gameObject) ||
                !RadialSwitchSceneScope.Includes(scene))
            {
                return false;
            }

            const HideFlags excluded = HideFlags.DontSaveInEditor | HideFlags.HideAndDontSave;
            if ((component.hideFlags & excluded) != 0)
            {
                return false;
            }

            for (Transform current = gameObject.transform; current != null; current = current.parent)
            {
                if ((current.gameObject.hideFlags & excluded) != 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Prefab Stage が開いているか。開いている間は適用・復元を拒否します。</summary>
        public static bool IsPrefabStageOpen() =>
            UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage() != null;

        /// <summary>シーンの適用状態を数えます。</summary>
        public static RadialSceneState Scan()
        {
            var state = new RadialSceneState { Unresolved = new List<string>() };
            var diagnosticMaterials = new HashSet<Material>();

            foreach (Renderer r in EnumerateRenderers())
            {
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;

                for (int i = 0; i < mats.Length; i++)
                    Count(ref state, diagnosticMaterials, r, mats[i], $"{r.name}[{i}]");
            }

            foreach (Terrain t in EnumerateTerrains())
                Count(ref state, diagnosticMaterials, null, t.materialTemplate, $"{t.name}(Terrain)");

            foreach (DecalProjector projector in EnumerateDecalProjectors())
                Count(ref state, diagnosticMaterials, null, projector.material, $"{projector.name}(DecalProjector)");

            state.DiagnosticMaterials = diagnosticMaterials.Count;
            state.Vfx = RadialVfxBackend.ScanLoadedScenes();

            return state;
        }

        /// <summary>
        /// 指定した1つのSceneだけの適用状態を数えます（VFXは含めません）。
        /// 他のSceneが同時に開いていても、そのSceneのRenderer／Terrain／DecalProjectorだけを見ます。
        /// 「このSceneのMaterialは対数か」の判定（RadialCameraの自動付与の可否）に使います。
        /// </summary>
        public static RadialSceneState Scan(UnityEngine.SceneManagement.Scene scene)
        {
            var state = new RadialSceneState { Unresolved = new List<string>() };
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return state;
            }

            var diagnosticMaterials = new HashSet<Material>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (!IsPersistentSceneComponent(r)) continue;
                    Material[] mats = r.sharedMaterials;
                    if (mats == null) continue;

                    for (int i = 0; i < mats.Length; i++)
                        Count(ref state, diagnosticMaterials, r, mats[i], $"{r.name}[{i}]");
                }

                foreach (Terrain t in root.GetComponentsInChildren<Terrain>(true))
                {
                    if (!IsPersistentSceneComponent(t)) continue;
                    Count(ref state, diagnosticMaterials, null, t.materialTemplate, $"{t.name}(Terrain)");
                }

                foreach (DecalProjector projector in root.GetComponentsInChildren<DecalProjector>(true))
                {
                    if (!IsPersistentSceneComponent(projector)) continue;
                    Count(ref state, diagnosticMaterials, null, projector.material, $"{projector.name}(DecalProjector)");
                }
            }

            state.DiagnosticMaterials = diagnosticMaterials.Count;
            return state;
        }

        /// <summary>適用状態を、PostValidation失敗時に原因を失わない形式で説明します。</summary>
        public static string Describe(in RadialSceneState state)
        {
            var builder = new StringBuilder();
            builder.Append("Applied=").Append(state.AppliedSlots)
                .Append(", Applicable=").Append(state.ApplicableSlots)
                .Append(", Diagnostic=").Append(state.DiagnosticSlots)
                .Append(", Standard=").Append(state.StandardSlots)
                .Append(", Unwarped=").Append(state.UnwarpedSlots)
                .Append(", NativeRadial=").Append(state.NativeRadialSlots)
                .Append(", Revertible=").Append(state.RevertibleSlots)
                .Append(", ManagedVfxRuntime=").Append(state.ManagedVfxRuntimeSlots)
                .Append(", UnknownRuntime=").Append(state.UnknownRuntimeSlots)
                .Append(", Unreliable=").Append(state.Unreliable)
                .Append(", VfxReady=").Append(state.Vfx.IsReady);
            if (state.Unresolved != null && state.Unresolved.Count > 0)
            {
                builder.AppendLine();
                builder.Append("Unresolved=").Append(state.Unresolved.Count);
                for (int i = 0; i < state.Unresolved.Count && i < 20; i++)
                {
                    builder.AppendLine().Append("  ").Append(state.Unresolved[i]);
                }
            }

            return builder.ToString();
        }

        private static void Count(
            ref RadialSceneState state, HashSet<Material> diagnosticMaterials, Renderer owner, Material mat,
            string label)
        {
            if (mat == null) return;

            string path = AssetDatabase.GetAssetPath(mat);

            if (string.IsNullOrEmpty(path))
            {
                if (RadialVfxBackend.IsManagedRuntimeMaterial(owner, mat))
                {
                    // VFX Graphが出力ごとに所有する正規ランタイムMaterialです。
                    // Asset参照へ書き戻す対象ではなく、backend readinessで別途検証します。
                    state.ManagedVfxRuntimeSlots++;
                    return;
                }

                // 描画中のランタイムインスタンスを掴んでいます。この状態で書き込むと
                // 非永続オブジェクトの参照がシーンに残るので、走査結果自体を信用しません。
                state.UnknownRuntimeSlots++;
                state.Unreliable = true;
                state.Unresolved.Add(OmniL10n.Tr("{0}: not an asset material ({1})", label, mat.name));
                return;
            }

            if(OmniMaterialShaderSwitchService.TryGetDiagnosticReplacement(
                    mat,out _,out Shader originalShader,out string failureReason))
            {
                state.DiagnosticSlots++;
                diagnosticMaterials.Add(mat);
                state.RevertibleSlots++;
                state.Unresolved.Add(
                    $"{label}: 変換エラー・診断表示中; 元Shader="+
                    $"{(originalShader!=null?originalShader.name:"<missing>")}; "+
                    failureReason);
                return;
            }

            if(OmniMaterialShaderSwitchService.TryGetManagedReplacementSource(
                    mat,out Material managedOriginal))
            {
                // 読取専用MaterialやVariantの代わりの管理Materialです。参照の差し戻しで標準へ戻ります。
                state.AppliedSlots++;
                if(managedOriginal!=null) state.RevertibleSlots++;
                return;
            }

            if(OmniMaterialShaderSwitchService.IsApplied(mat))
            {
                state.AppliedSlots++;
                state.RevertibleSlots++;
                return;
            }

            if(OmniShaderCatalogResolver.IsBundledOmniShader(mat.shader))
            {
                state.AppliedSlots++;
                state.RevertibleSlots++;
                return;
            }

            if (RadialSourceResolver.IsGeneratedPath(path))
            {
                if (RadialSourceResolver.IsRadialInjected(mat))
                {
                    state.AppliedSlots++;
                }
                else
                {
                    state.UnwarpedSlots++;
                    string shaderPath = mat.shader == null
                        ? "<null>"
                        : AssetDatabase.GetAssetPath(mat.shader);
                    state.Unresolved.Add(
                        $"{label}: generated Material uses a non-Radial Shader ({shaderPath})");
                }
                Material source = RadialSourceResolver.ResolveSourceMaterial(mat, out string reason);
                if (source != null) state.RevertibleSlots++;
                else if (reason != null) state.Unresolved.Add($"{label}: {reason}");
                return;
            }

            if(RadialSourceResolver.IsRadialInjected(mat))
            {
                // 対数契約を直接実装した独自Shaderです。標準版が無く、どちらの表示方式でも
                // そのまま描けるので、適用済みにも標準にも数えません。
                state.NativeRadialSlots++;
                return;
            }

            // 生成物を持っているなら適用できる。
            if(OmniShaderCatalogResolver.TryResolve(mat.shader,out _,out _))
            {
                state.ApplicableSlots++;
                return;
            }

            string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(mat);
            if (!string.IsNullOrEmpty(omniPath) &&
                AssetDatabase.LoadAssetAtPath<Material>(omniPath) != null)
            {
                state.ApplicableSlots++;
                return;
            }

            // 切替の計画（Analyze）が変換対象から外すMaterial（URPの2D Shaderと、比較Sceneの元のMaterial）は、
            // 「変換できていない標準」として数えません。数えるとIsFullyRadialが永久に満たされず、
            // 切替が必ず巻き戻されます。
            if(OmniRadialExemptShaders.IsExempt(mat.shader)||OmniComparisonAssets.IsComparisonMaterial(mat))
            {
                return;
            }
            state.StandardSlots++;
        }

        // ── 復元 ────────────────────────────────────────────────────

        public struct RevertResult
        {
            public int Renderers;
            public int Terrains;
            public int DecalProjectors;
            public int Slots;
            public List<string> Unresolved;
            public bool Aborted;
            public string AbortReason;
        }

        /// <summary>
        /// シーンのマテリアルを元へ戻します。
        /// </summary>
        /// <param name="dryRun">true なら何も書き込まず、件数と未解決だけを返します。</param>
        public static RevertResult Revert(bool dryRun)
        {
            var result = new RevertResult { Unresolved = new List<string>() };

            if (IsPrefabStageOpen())
            {
                result.Aborted = true;
                result.AbortReason = OmniL10n.Tr(
                    "A Prefab is open. Close it before running " +
                    "(running while it is open would rewrite the prefab asset itself).");
                return result;
            }

            var renderers = new List<Renderer>(EnumerateRenderers());
            var terrains = new List<Terrain>(EnumerateTerrains());
            var decalProjectors = new List<DecalProjector>(EnumerateDecalProjectors());

            // 先に全件を解決してから書き込みます。途中で中断すると半分だけ戻った
            // 状態になり、何が起きたのか分からなくなるためです。
            var plan = new List<(Renderer renderer, Material[] restored)>();

            foreach (Renderer r in renderers)
            {
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                Material[] restored = null;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;

                    string path = AssetDatabase.GetAssetPath(mats[i]);
                    if (string.IsNullOrEmpty(path))
                    {
                        if (RadialVfxBackend.IsManagedRuntimeMaterial(r, mats[i]))
                        {
                            // VFXの正規ランタイムMaterialはAssetへ復元しません。
                            continue;
                        }

                        // ランタイムインスタンスを掴んでいます。ここへ来た時点で
                        // 描画との排他が壊れているので、スキップではなく全体を中止します。
                        result.Aborted = true;
                        result.AbortReason = OmniL10n.Tr(
                            "{0} references a material that is not an asset ({1}). " +
                            "Aborted because it may be holding a runtime instance currently being rendered. " +
                            "Retry after Scene view repainting has settled down.", r.name, mats[i].name);
                        return result;
                    }

                    // 診断Materialと管理Materialは台帳による参照の差し戻しで戻すので、ここでは扱いません。
                    if(OmniMaterialShaderSwitchService.TryGetDiagnosticReplacement(
                            mats[i],out _,out _,out _)||
                        OmniMaterialShaderSwitchService.TryGetManagedReplacementSource(mats[i],out _))
                        continue;
                    if (!RadialSourceResolver.IsGeneratedPath(path)) continue;

                    Material source =
                        RadialSourceResolver.ResolveSourceMaterial(mats[i], out string reason);
                    if (source == null)
                    {
                        if (reason != null) result.Unresolved.Add($"{r.name}[{i}]: {reason}");
                        continue;
                    }

                    restored ??= (Material[])mats.Clone();
                    restored[i] = source;
                    result.Slots++;
                }

                if (restored != null) plan.Add((r, restored));
            }

            var terrainPlan = new List<(Terrain terrain, Material restored)>();
            foreach (Terrain t in terrains)
            {
                Material mat = t.materialTemplate;
                if (mat == null) continue;

                string path = AssetDatabase.GetAssetPath(mat);
                if(OmniMaterialShaderSwitchService.TryGetDiagnosticReplacement(
                        mat,out _,out _,out _)||
                    OmniMaterialShaderSwitchService.TryGetManagedReplacementSource(mat,out _))
                    continue;
                if (string.IsNullOrEmpty(path) || !RadialSourceResolver.IsGeneratedPath(path))
                    continue;

                Material source = RadialSourceResolver.ResolveSourceMaterial(mat, out string reason);
                if (source == null)
                {
                    if (reason != null) result.Unresolved.Add($"{t.name}(Terrain): {reason}");
                    continue;
                }

                terrainPlan.Add((t, source));
            }

            var decalPlan = new List<(DecalProjector projector, Material restored)>();
            foreach (DecalProjector projector in decalProjectors)
            {
                Material mat = projector.material;
                if (mat == null) continue;

                string path = AssetDatabase.GetAssetPath(mat);
                if(OmniMaterialShaderSwitchService.TryGetDiagnosticReplacement(
                        mat,out _,out _,out _)||
                    OmniMaterialShaderSwitchService.TryGetManagedReplacementSource(mat,out _))
                    continue;
                if (string.IsNullOrEmpty(path) || !RadialSourceResolver.IsGeneratedPath(path))
                    continue;

                Material source =
                    RadialSourceResolver.ResolveSourceMaterial(mat, out string reason);
                if (source == null)
                {
                    if (reason != null)
                        result.Unresolved.Add($"{projector.name}(DecalProjector): {reason}");
                    continue;
                }

                decalPlan.Add((projector, source));
                result.Slots++;
            }

            result.Renderers = plan.Count;
            result.Terrains = terrainPlan.Count;
            result.DecalProjectors = decalPlan.Count;

            if (dryRun) return result;

            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(OmniL10n.Tr("Omni: Restore Original Materials"));

            foreach ((Renderer r, Material[] restored) in plan)
            {
                Undo.RecordObject(r, OmniL10n.Tr("Omni: Restore Original Materials"));
                r.sharedMaterials = restored;
                EditorUtility.SetDirty(r);
            }

            VerifyAndHealMaterialSlots("Revert (Radial→Unity)", plan);

            foreach ((Terrain t, Material restored) in terrainPlan)
            {
                Undo.RecordObject(t, OmniL10n.Tr("Omni: Restore Original Materials"));
                t.materialTemplate = restored;
                EditorUtility.SetDirty(t);
            }

            foreach ((DecalProjector projector, Material restored) in decalPlan)
            {
                Undo.RecordObject(projector, OmniL10n.Tr("Omni: Restore Original Materials"));
                projector.material = restored;
                EditorUtility.SetDirty(projector);
            }

            Undo.CollapseUndoOperations(group);

            // マテリアルを差し替えたら必ず収集をやり直させます。sharedMaterials への代入は
            // hierarchyChanged を起こさないため、これが無いと RadialGlobalRenderSystem の
            // 「Radial / 非Radial」分類が古いまま固着します（詳細は RadialMaterialApplier
            // .ApplyToScene のコメント参照）。
            Omni.RadialGlobalRenderSystem.MarkDirty();
            return result;
        }

        // プレハブ既定値と同じ値になったオーバーライドを見た目上クリーンアップする処理は、
        // 意図的に持ちません。以前は PrefabUtility.RevertPropertyOverride で消していましたが、
        // 多段ネストしたプレハブ（RoomScreens_Prefab のように、内側のプレハブ自身の既定値と
        // 外側のプレハブインスタンス側のオーバーライドが別々の階層に記録されている場合）では、
        // 自分が処理したレンダラーではなく同じネスト構造を共有する別のプレハブインスタンス
        // （兄弟インスタンス）のスロットを巻き添えで空にすることが2回（2026-08-02, 2026-08-04）
        // 確認されています。値自体は上のループで既に正しく書き込み済みなので、クリーンアップは
        // 実害の無い冗長オーバーライドを許容してでも省く方が安全です。

        /// <summary>
        /// プレハブインスタンスの Renderer で、対応するプレハブ側は非 null なのにインスタンス側が
        /// null になっているスロットを探します。
        /// <para>
        /// <see cref="Revert"/> 自体はもう他インスタンスを巻き添えにしませんが、それでも将来
        /// 別の経路（Inspector操作・別ツール等）で同種の破損が起きたときに、保存前に気付ける
        /// ようにするための最終チェックです。呼び出し元（<c>RadialRenderingSwitch.SwitchToUnity</c>）
        /// が結果をログへ出します。
        /// </para>
        /// </summary>
        public static List<string> FindBrokenPrefabMaterialSlots()
        {
            var broken = new List<string>();

            foreach (Renderer r in EnumerateRenderers())
            {
                if (!PrefabUtility.IsPartOfPrefabInstance(r)) continue;

                var source = PrefabUtility.GetCorrespondingObjectFromSource(r) as Renderer;
                if (source == null) continue;

                Material[] mine = r.sharedMaterials;
                Material[] theirs = source.sharedMaterials;
                if (mine == null || theirs == null) continue;

                int count = Mathf.Min(mine.Length, theirs.Length);
                for (int i = 0; i < count; i++)
                {
                    if (mine[i] == null && theirs[i] != null)
                        broken.Add(OmniL10n.Tr("{0}[{1}] (the prefab side is {2})", r.name, i, theirs[i].name));
                }
            }

            return broken;
        }

        /// <summary>
        /// <b>暫定の安全網です。根本原因が特定・修正され、十分な期間この警告が出なくなったことが
        /// 確認できたら、この関数ごと削除して構いません。</b>
        /// <para>
        /// <see cref="RadialMaterialApplier.ApplyToScene"/>・<see cref="Revert"/>
        /// それぞれの書き込みループ直後に、実際に書き込んだ (Renderer, 意図した値) の一覧を渡して
        /// 呼び出します。両者とも自身のロジックは解決失敗時に既存の値を保持するだけでnullを
        /// 書き込む分岐は無いことを確認済みですが、多段ネストしたプレハブ（RoomScreens_Prefab
        /// のように同じソースプレハブを複数の兄弟インスタンスが共有する構造）では、Unity側の
        /// プレハブオーバーライド記録機構そのものの副作用と見られる原因不明の巻き添えで、
        /// 意図した値のはずのスロットが書き込み直後に null へ変わっていることが
        /// 2026-08-02・2026-08-04、および本関数を追加するきっかけとなった再発時に確認されています。
        /// </para>
        /// <para>
        /// ここでは書き込み直後に同じRendererを読み直し、意図した値と食い違うスロットを
        /// その場で書き戻して自己修復した上で、AIによる原因調査にそのまま使える詳細度で
        /// <see cref="Debug.LogError"/> します（保存されるまで誰も気付かない、という事態を防ぐため）。
        /// </para>
        /// </summary>
        /// <param name="context">呼び出し元の識別（例: "ApplyToScene (Unity→Radial)"）。ログに含めます。</param>
        /// <param name="written">今回書き込んだ (Renderer, 意図した sharedMaterials) の一覧。</param>
        public static void VerifyAndHealMaterialSlots(
            string context, IReadOnlyList<(Renderer renderer, Material[] intended)> written)
        {
            foreach ((Renderer renderer, Material[] intended) in written)
            {
                if (renderer == null || intended == null) continue;

                Material[] actual = renderer.sharedMaterials;
                if (actual == null) continue;

                var mismatches = new StringBuilder();
                int count = Mathf.Min(actual.Length, intended.Length);
                for (int i = 0; i < count; i++)
                {
                    if (intended[i] != null && actual[i] == null)
                    {
                        mismatches.AppendLine(OmniL10n.Tr(
                            "  Slot[{0}]: expected '{1}' (path: {2}), but it was detected as None " +
                            "when re-read immediately after writing.",
                            i, intended[i].name, AssetDatabase.GetAssetPath(intended[i])));
                    }
                }

                if (mismatches.Length == 0) continue;

                renderer.sharedMaterials = intended;
                EditorUtility.SetDirty(renderer);

                Debug.LogError(
                    OmniL10n.Tr(
                        "[RadialSelfHeal] {0}: On Renderer '{1}', detected material slots that should have " +
                        "been written now showing as None immediately after writing, and self-healed by " +
                        "writing back the intended values.\n{2}" +
                        "[Investigation needed] It has been confirmed that ApplyToScene()/Revert()'s own " +
                        "logic has no branch that writes null — on resolution failure it only keeps the " +
                        "existing value. In the past, a call to PrefabUtility.RevertPropertyOverride was " +
                        "diagnosed as the cause of the same symptom (sibling instances of a multi-level " +
                        "nested prefab being caught in the crossfire) and was removed, but the same symptom " +
                        "has recurred through a different path. Please investigate whether this Renderer is " +
                        "a multi-level nested PrefabInstance (whether it has sibling instances sharing the " +
                        "same source prefab), or whether Unity's own prefab override recording mechanism " +
                        "could be the cause. Once the root cause is identified and fixed, and it is " +
                        "confirmed that this warning stops appearing for a sufficient period, this " +
                        "self-verification/self-healing code (RadialMaterialApplier.cs / " +
                        "RadialSceneMaterialState.VerifyAndHealMaterialSlots and its call sites) may be " +
                        "deleted.",
                        context, renderer.name, mismatches),
                    renderer);
            }
        }

        /// <summary>復元結果を人間向けの文字列にします。</summary>
        public static string Describe(in RevertResult r)
        {
            var sb = new StringBuilder();
            if (r.Aborted)
            {
                sb.AppendLine(OmniL10n.Tr("Aborted: {0}", r.AbortReason));
                return sb.ToString();
            }

            sb.AppendLine(OmniL10n.Tr(
                "Renderer: {0} / Terrain: {1} / Decal Projector: {2} / Slots: {3}",
                r.Renderers, r.Terrains, r.DecalProjectors, r.Slots));
            if (r.Unresolved != null && r.Unresolved.Count > 0)
            {
                sb.AppendLine(OmniL10n.Tr("Unresolved slots: {0}", r.Unresolved.Count));
                for (int i = 0; i < r.Unresolved.Count && i < 20; i++)
                    sb.AppendLine("  " + r.Unresolved[i]);
                if (r.Unresolved.Count > 20)
                    sb.AppendLine(OmniL10n.Tr("  ... and {0} more", r.Unresolved.Count - 20));
            }
            return sb.ToString();
        }
    }
}
