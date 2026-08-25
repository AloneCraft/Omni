using System;
using System.Collections.Generic;
using Omni.Core;
using Omni;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni
{
    /// <summary>
    /// Float Origin のリベースが起きたとき、世界の側を実際に追従させる駆動システムです。
    ///
    /// <para><b>2系統をどう扱うか</b></para>
    /// <list type="table">
    /// <item>
    /// <term>UnityTransform（素の GameObject。<c>RadialCamera</c> によるGPU頂点ワープ対象も含む）</term>
    /// <description>
    /// 位置の正本が <c>transform.position</c> なので、<c>-shift</c> だけ動かします。
    /// GPUワープ対象は Unity Transform に実座標が入っており、頂点シェーダーが描画時に
    /// <c>world - ワープ中心</c> を計算して曲げるため、対象とカメラが同じ量だけ動けば
    /// この差は変わりません。よって素の GameObject と<b>まったく同じ操作</b>で済みます。
    /// </description>
    /// </item>
    /// <item>
    /// <term><see cref="LogicalTransform"/></term>
    /// <description>
    /// 固定小数点の論理値が正本なので、ここでは<b>何もしません</b>。その Unity Transform は
    /// Origin非依存のfloat実座標スナップショット（<c>SyncUnityTransform</c>が書くのは
    /// <b>ローカル</b>論理値そのもので、Origin減算は行いません）で、Runtime描画は
    /// Logical/RadialTransformを直接使うため、Origin変更で同期し直す必要がありません。
    /// </description>
    /// </item>
    /// </list>
    ///
    /// <para><b>なぜ1つのシステムに集約するのか</b></para>
    /// <para>
    /// 系統ごとに専用コンポーネントを分ける案もありますが、採りません。
    /// 実行時の分岐は<b>存在しない</b>（種別の判定は収集時に1回で、実行時は
    /// 2つの独立したリストを順に回すだけ）ので分ける性能上の動機がなく、
    /// むしろ <see cref="LogicalFloatOrigin.Origin"/> がプロセス全体で共有される
    /// 静的状態である以上、決定点を分けると「LogicalTransform は新 Origin で
    /// 再導出済みだが他系統はまだシフト前」というフレームが生じます。
    /// <b>リベースの原子性は正しさの要件</b>です。
    /// </para>
    ///
    /// <para><b>Edit Mode では動きません（恒久的に無効です）</b></para>
    /// <para>
    /// Edit Mode でシフトするとシーンが dirty になり、<c>Origin != 0</c> のまま保存すると
    /// ファイルには原点相対の座標が入るのに次回起動時 <c>Origin</c> は 0 に戻ります。
    /// UnityTransform には復元元の論理値が無いため、保存された数値が実座標として誤って
    /// 解釈され、<b>正しい実座標を復元する手段が失われます</b>。
    /// Play Mode は終了時に Transform 変更を捨てるので安全です。かつての<c>AllowEditModeRebase</c>は、
    /// 保存の瞬間に<c>Origin</c>を0へ戻す仕組みが実装されないまま呼び出し元も無かったため撤去しました。
    /// </para>
    /// <para>
    /// <b>その「欠けていたピース」は今も未実装です。</b><see cref="EditModeRebaseArmed"/> という
    /// フック自体は用意してありますが、Editor アセンブリの Guard
    /// （<c>Omni.Editor.EditModeOriginGuard</c>）は常に <c>false</c> を返す固定値を渡しており、
    /// 「保存直前・アセンブリリロード直前・Play Mode 突入直前・Editor 終了時の4つの境界で
    /// <c>Origin</c> を 0 へ戻す」処理はどこにも存在しません。したがってこのフックを
    /// <c>true</c> にすると上記のデータ整合性の問題がそのまま再発します。
    /// </para>
    /// <para>
    /// そもそも Edit Mode では有効化する必要がありません。Scene View ごとの固定小数点ピボット
    /// （<c>Omni.Editor.SceneViewLogical.SceneViewLogicalViewportController</c> の
    /// <c>ViewportState.LogicalPivot</c>）が、<b>オブジェクトを一切動かさずに</b>同じ問題を
    /// 解決済みだからです。Runtime アセンブリは Editor アセンブリを参照できないため
    /// （<see cref="RadialGlobalRenderSystem.SceneViewDriverProvider"/>と同じ理由・同じ形）、
    /// 委譲は静的な <c>Func&lt;bool&gt;</c> フック越しです。
    /// </para>
    /// </summary>
    public static class LogicalFloatOriginRebaseSystem
    {
        /// <summary>
        /// Edit Mode でもリベース（<see cref="OnOriginChanged"/>による実シフト）を許可するかを返す
        /// フックです。Editor アセンブリの Guard が設定し、保存・アセンブリリロード・Play Mode 突入・
        /// Editor 終了の直前は設定に関わらず強制的に true を返して安全にリベースを完了させます。
        /// <c>null</c>（既定、Editor Guard 未購読時）は常に false（許可しない）扱いです。
        /// </summary>
        public static Func<bool> EditModeRebaseArmed { get; set; }

        /// <summary>
        /// 現在有効な描画時オフセットです。Play中、またはEdit Modeでリベースが武装されている間は
        /// <see cref="LogicalFloatOrigin.Origin"/>、それ以外（通常のEdit Mode）は
        /// <see cref="double3.zero"/> を返します。
        /// <para>
        /// このガードを読む必要がある全ての箇所（GPUワープ中心の解決等）が同じ値を参照するための
        /// 単一の真実の情報源です。<see cref="LogicalTransform.SyncUnityTransform"/>が書く
        /// Unity座標はローカル論理値そのもの（Origin減算なし）なので、こちらは読みません。
        /// 以前はこの三項式が呼び出し側ごとに個別に書かれており（旧<c>LogicalTransform.RenderOrigin</c>
        /// と <c>RadialGlobalRenderSystem.ResolveWarpCenterHiLo</c>）、後者がガードを持たないまま
        /// 無条件で <see cref="LogicalFloatOrigin.Origin"/> を減算していたため、Edit Modeで
        /// <c>Origin</c> が非ゼロのまま残っている間、Wireframe表示（<c>transform.position</c>を
        /// 直接参照）とShading表示（本プロパティ経由のはずが実際は無条件減算）が別々の中心で
        /// ワープし、Shading側だけが実際のカメラ視錐台の外へ飛ぶ回帰が起きていました。
        /// </para>
        /// </summary>
        public static LogicalPosition3 CurrentRenderOrigin =>
            IsRenderOriginArmed ? LogicalFloatOrigin.Origin : LogicalPosition3.Zero;

        /// <summary>
        /// Play中、またはEdit Modeでリベースが武装されている間だけtrueです。
        /// <see cref="CurrentRenderOrigin"/> と <see cref="OnOriginChanged"/> の両方が同じ条件を
        /// 参照するための単一の真実の情報源です。
        /// </summary>
        private static bool IsRenderOriginArmed =>
            Application.isPlaying || (EditModeRebaseArmed?.Invoke() ?? false);

        /// <summary>シフト対象のルート一覧（収集結果）です。</summary>
        private static readonly List<Transform> s_Roots = new();

        private static readonly List<GameObject> s_RootBuffer = new();

        /// <summary>
        /// DontDestroyOnLoad の擬似シーンハンドルを得るための非表示プローブです。
        /// <see cref="TryGetDontDestroyOnLoadScene"/> 参照。
        /// </summary>
        private static GameObject s_DontDestroyOnLoadProbe;

        private static bool s_Dirty = true;
        private static bool s_Subscribed;
        private static int s_LastRootCount = -1;
        private static int s_ExcludedCount;

        /// <summary>
        /// 追従対象がシフト対象に含まれていなかったことを検出したら true になります。
        /// この状態でシフトを続けると世界が飛び去るため、一度検出したら停止します。
        /// </summary>
        private static bool s_FocusNotShiftable;

        /// <summary>
        /// 追従対象の Transform です。シフト対象に含まれているかの検証に使います。
        /// </summary>
        public static Transform Focus { get; set; }

        /// <summary>
        /// ルートを<c>delta</c>だけ動かした直後（<see cref="Physics.SyncTransforms"/>済み）に
        /// 発火します。Cinemachine等、ワールド全体シフトの前提を知らない外部システムが
        /// 自分のキャッシュ済みワールド座標を補正するためのフックです。
        /// </summary>
        public static event Action<Vector3> RootsShifted;

        /// <summary>
        /// true を返す間はリベースの発生源（<see cref="OriginFocus"/>の
        /// <c>TryRebaseIfNeeded</c>/<c>UpdateOriginContinuous</c>呼び出し）が抑止されます。
        /// Cinemachineのブレンド中など、外部システムの内部状態が公開APIでは補正しきれない期間に
        /// <see cref="LogicalFloatOrigin.SetOrigin"/>自体を呼ばせず、Originを動かさないために
        /// 使います（Originを動かしてからShiftRootsだけ見送ると世界が分裂するため、発生源側で
        /// 止める必要があります）。<c>null</c>なら常にfalse（抑止しない）扱いです。
        /// </summary>
        public static Func<bool> RebaseSuppressed { get; set; }

        /// <summary>
        /// <see cref="LogicalFloatOrigin.Origin"/>等と同じ理由（Domain Reload無効化により
        /// staticがPlayセッションをまたいで生き残る）で、こちら側の収集結果・ラッチ・購読状態も
        /// 完全にリセットします。<see cref="LogicalFloatOrigin"/>側のリセットが
        /// <see cref="LogicalFloatOrigin.OriginChanged"/>を<c>null</c>にするため、
        /// <see cref="s_Subscribed"/>を戻さないと<see cref="EnsureSubscribed"/>が
        /// 「既に購読済み」と誤認して再購読せず、以後リベース通知が届かなくなります。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticStateForNewSession()
        {
            s_Roots.Clear();
            s_RootBuffer.Clear();
            s_DontDestroyOnLoadProbe = null;
            s_Dirty = true;
            s_Subscribed = false;
            s_LastRootCount = -1;
            s_ExcludedCount = 0;
            s_FocusNotShiftable = false;
            Focus = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RuntimeInit()
        {
            EnsureSubscribed();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void EditorInit()
        {
            EnsureSubscribed();
        }
#endif

        private static void EnsureSubscribed()
        {
            if (s_Subscribed)
            {
                return;
            }

            s_Subscribed = true;
            LogicalFloatOrigin.OriginChanged -= OnOriginChanged;
            LogicalFloatOrigin.OriginChanged += OnOriginChanged;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;

#if UNITY_EDITOR
            UnityEditor.EditorApplication.hierarchyChanged -= MarkDirty;
            UnityEditor.EditorApplication.hierarchyChanged += MarkDirty;
#endif
        }

        /// <summary>次回参照時にルート一覧を収集し直させます。</summary>
        public static void MarkDirty()
        {
            s_Dirty = true;
        }

        /// <summary>未収集ならルート一覧を収集します。</summary>
        public static void EnsureRootsCollected()
        {
            if (s_Dirty || CountSceneRoots() != s_LastRootCount)
            {
                RefreshRoots();
            }
        }

        /// <summary>
        /// DontDestroyOnLoad の擬似シーンを取得します。<see cref="SceneManager.GetSceneAt"/> では
        /// 列挙されないため、非表示プローブ経由で取得します（Unity既知の制約への標準的な回避策）。
        /// <para>
        /// Edit Mode では意味を持たない（DontDestroyOnLoad は Play Mode の実行時挙動）ため、
        /// Play Mode でのみ試みます。
        /// </para>
        /// </summary>
        private static bool TryGetDontDestroyOnLoadScene(out Scene scene)
        {
            if (!Application.isPlaying)
            {
                scene = default;
                return false;
            }

            if (s_DontDestroyOnLoadProbe != null)
            {
                scene = s_DontDestroyOnLoadProbe.scene;
                if (scene.IsValid())
                {
                    return true;
                }

                // ドメインリロード無効設定でPlay Modeを停止/再開した場合等、古いプローブへの
                // 参照が残ったままシーン所属だけ無効になることがある。作り直す。
                UnityEngine.Object.DestroyImmediate(s_DontDestroyOnLoadProbe);
                s_DontDestroyOnLoadProbe = null;
            }

            s_DontDestroyOnLoadProbe = new GameObject("~OmniDontDestroyOnLoadProbe");
            s_DontDestroyOnLoadProbe.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(s_DontDestroyOnLoadProbe);

            scene = s_DontDestroyOnLoadProbe.scene;
            return scene.IsValid();
        }

        /// <summary>
        /// シーンルートを走査し、シフト対象を収集し直します。通常の読み込み済みシーンに加え、
        /// DontDestroyOnLoad の擬似シーン（<see cref="SceneManager.GetSceneAt"/> では列挙され
        /// ない）も対象にします。プレイヤー等が <c>DontDestroyOnLoad</c> でルートごと移された
        /// ケースを取りこぼすと、Focus がそのオブジェクトの場合に <see cref="VerifyFocusIsShiftable"/>
        /// が発火してリベースが停止するため、両方を走査する必要があります。
        /// </summary>
        internal static void RefreshRoots()
        {
            s_Dirty = false;
            s_Roots.Clear();
            s_ExcludedCount = 0;

            int sceneCount = SceneManager.sceneCount;
            for (int i = 0; i < sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                {
                    continue;
                }

                s_RootBuffer.Clear();
                scene.GetRootGameObjects(s_RootBuffer);
                for (int r = 0; r < s_RootBuffer.Count; r++)
                {
                    GameObject root = s_RootBuffer[r];
                    if (ShouldShiftRoot(root, out _))
                    {
                        s_Roots.Add(root.transform);
                    }
                    else
                    {
                        s_ExcludedCount++;
                    }
                }
            }

            bool ddolFound = TryGetDontDestroyOnLoadScene(out Scene ddolScene);
            if (ddolFound)
            {
                s_RootBuffer.Clear();
                ddolScene.GetRootGameObjects(s_RootBuffer);
                for (int r = 0; r < s_RootBuffer.Count; r++)
                {
                    GameObject root = s_RootBuffer[r];
                    if (ShouldShiftRoot(root, out _))
                    {
                        s_Roots.Add(root.transform);
                    }
                    else
                    {
                        s_ExcludedCount++;
                    }
                }
            }

            s_RootBuffer.Clear();
            s_LastRootCount = CountSceneRoots();
        }

        /// <summary>
        /// このルートを Float Origin のシフト対象にすべきかを判定します。
        /// <para>
        /// Play Mode の副作用（実際のシフト実行）から除外規則そのものを切り離すため、
        /// 純粋関数として独立させています。
        /// </para>
        /// </summary>
        /// <param name="root">判定するシーンルートの GameObject。</param>
        /// <param name="skipReason">除外した理由。対象に含める場合は空文字。</param>
        /// <returns>シフト対象なら true。</returns>
        internal static bool ShouldShiftRoot(GameObject root, out string skipReason)
        {
            // E1: アセットや切り離されたオブジェクト
            if (root == null || !root.scene.IsValid())
            {
                skipReason = OmniL10n.Tr("Does not belong to a scene");
                return false;
            }

            // E2: エディタ用の足場（ギズモの補助オブジェクト等）
            if ((root.hideFlags & HideFlags.DontSave) != 0)
            {
                skipReason = OmniL10n.Tr("HideFlags.DontSave (an editor-only temporary object)");
                return false;
            }

#if UNITY_EDITOR
            // E3: Prefab Stage で編集中のオブジェクトには触らない
            if (UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(root) != null)
            {
                skipReason = OmniL10n.Tr("Being edited in Prefab Stage");
                return false;
            }
#endif

            // E4: 明示的な opt-out
            if (root.TryGetComponent<LogicalFloatOriginIgnore>(out _))
            {
                skipReason = OmniL10n.Tr("Has {0}", nameof(LogicalFloatOriginIgnore));
                return false;
            }

            // E5: LogicalTransform は論理値から再導出するので、シフトすると二重に動く
            if (root.TryGetComponent<LogicalTransform>(out _))
            {
                skipReason = OmniL10n.Tr("{0} re-derives it on its own", nameof(LogicalTransform));
                return false;
            }

            // E6: 画面空間 UI は世界にいない（RectTransform はエンジンが管理する）
            if (root.TryGetComponent(out Canvas canvas) &&
                canvas.renderMode != RenderMode.WorldSpace)
            {
                skipReason = OmniL10n.Tr("A screen-space Canvas (does not belong to the world)");
                return false;
            }

            skipReason = string.Empty;
            return true;
        }

        private static int CountSceneRoots()
        {
            int total = 0;
            int sceneCount = SceneManager.sceneCount;
            for (int i = 0; i < sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded)
                {
                    total += scene.rootCount;
                }
            }

            if (TryGetDontDestroyOnLoadScene(out Scene ddolScene))
            {
                total += ddolScene.rootCount;
            }

            return total;
        }

        private static void OnOriginChanged(int revision)
        {
            // Edit Mode は既定で封じます（クラス doc の「データ消失」参照）。EditModeRebaseArmed が
            // true を返す間（Editor Guard 購読中、または保存・リロード等の境界で強制許可された間）だけ
            // 通します。
            if (!IsRenderOriginArmed)
            {
                return;
            }

            if (s_FocusNotShiftable)
            {
                // 既にシフト不能と判定済み。LogicalFloatOrigin.Suspendedにより通常はここへ
                // 再入しないはずだが、防御的に何もしない（世界の分裂を防ぐ）。
                return;
            }

            // 除外規則（LogicalFloatOriginIgnore が付いている、ルート自身が LogicalTransform
            // を持つ、等）に該当しないシーンルートは常にシフトします。
            if (!LogicalFloatOrigin.TryGetLastShift(out LogicalVector3 shiftVector))
            {
                return;
            }

            double3 shift = shiftVector.ToDouble3();
            if (math.any(shift != double3.zero) && !ShiftRoots(shift))
            {
                // ShiftRootsが拒否したのにOriginだけ動いた状態を残すと世界が分裂するため、
                // Originごと巻き戻す（原子性）。
                LogicalFloatOrigin.RevertLastOrigin();
                return;
            }

            // LogicalTransform はここでは何もしません。そのUnity TransformはOrigin非依存の
            // float実座標スナップショットであり、Runtime描画はLogical/RadialTransformを
            // 直接使うため、Origin変更で同期し直す必要がないためです。
        }

        /// <summary>ルートを実際にシフトします。拒否した場合は<c>false</c>を返します。</summary>
        private static bool ShiftRoots(double3 shift)
        {
            EnsureRootsCollected();

            if (!VerifyFocusIsShiftable())
            {
                return false;
            }

            // UnityPosition = LogicalPosition - Origin なので、Origin が +shift 動いたら
            // Unity 位置は -shift 動きます。
            var delta = new Vector3((float)-shift.x, (float)-shift.y, (float)-shift.z);

            // shift(double)がfloatの表現範囲(±3.4e38)を超えると、キャストは例外を投げずに
            // Infinity へ静かに丸められます。Infinity を含む delta をシーンルートへ加算すると
            // その Transform が恒久的に破壊されます（Cinemachine 等がそれ以降まったく機能しなく
            // なる、実際に踏んだ事故）。1回のOriginジャンプがこれほど大きい状況
            // （例: 互いに far-float 級の距離がある地点間を瞬間移動するツール／テストシーン）では
            // シーンルート一括シフトそのものが前提から外れているため、壊すより中止します。
            if (!IsFinite(delta))
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] The Float Origin shift amount exceeded float's representable range, so " +
                        "the scene root shift was aborted (to prevent destroying scene roots). " +
                        "shift(logical)={0}, computed delta={1}. If a single Origin jump is this large, " +
                        "either attach {2} to roots you don't want affected to exclude them, or bring the " +
                        "Origin closer in stages before reaching the final position.",
                        shift, delta, nameof(LogicalFloatOriginIgnore)));
                return false;
            }

            // delta 自体が有限でも、既存位置と足した結果が float の表現範囲を超えることがある
            // （例: delta がぎりぎり有限な巨大値で、ルートの現在位置も同じ符号方向に離れている場合）。
            // 一部のルートだけ適用してから中止すると世界が分裂するため、実際に書き込む前に
            // 全ルートぶん検証し切ります。
            for (int i = 0; i < s_Roots.Count; i++)
            {
                Transform root = s_Roots[i];
                if (root == null)
                {
                    continue;
                }

                if (!IsFinite(root.position + delta))
                {
                    Debug.LogError(
                        OmniL10n.Tr(
                            "[Omni] '{0}''s position would exceed float's representable range after the " +
                            "shift, so the bulk scene root shift was aborted (to prevent destroying scene " +
                            "roots). delta={1}. If a single Origin jump is this large, either attach {2} " +
                            "to roots you don't want affected to exclude them, or bring the Origin closer " +
                            "in stages before reaching the final position.",
                            root.name, delta, nameof(LogicalFloatOriginIgnore)),
                        root);
                    return false;
                }
            }

            for (int i = s_Roots.Count - 1; i >= 0; i--)
            {
                Transform root = s_Roots[i];
                if (root == null)
                {
                    s_Roots.RemoveAt(i);
                    continue;
                }

                // ルートでは position == localPosition なので、これは親の world 行列を
                // 経由しない直接の書き込みです（子に position を書くと float32 の
                // 行列積を通って再量子化され、量子化で稼いだ厳密性が失われます）。
                root.position += delta;
            }

            // autoSyncTransforms は既定 false なので、明示的に同期しないと
            // 次の FixedUpdate までコライダーが付いてきません。
            Physics.SyncTransforms();

            // 前フレームのワープ中心を生のワールド座標で保持しているキャッシュを補正します。
            // 補正しないとリベースのフレームだけカメラが巨大移動したように見え、
            // TAA/STP が全画面をにじませます。
            RadialGlobalRenderSystem.NotifyOriginShift(delta);

            // URP側もTAA/STPの前フレーム履歴（前フレームのビュー射影行列・オブジェクトの
            // 前フレームワールド行列）をワープ前の値のまま持っている。上のNotifyOriginShiftは
            // Omni自前のキャッシュしか補正しないため、URP側は別途1フレームだけ履歴を破棄する。
            Camera[] cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] != null &&
                    cameras[i].TryGetComponent(out UniversalAdditionalCameraData urpData))
                {
                    urpData.resetHistory = true;
                }
            }

            RootsShifted?.Invoke(delta);
            return true;
        }

        /// <summary>
        /// 追従対象がシフト対象に含まれているかを検証します。
        /// <para>
        /// 含まれていないと、世界だけが毎フレーム動いて<b>飛び去ります</b>
        /// （カメラが動かないのでローカル offset が縮まらず、閾値判定が再発火し続けるため）。
        /// 例外も警告も出ない無言の暴走なので、ここで止めます。
        /// </para>
        /// </summary>
        private static bool VerifyFocusIsShiftable()
        {
            Transform focus = Focus;
            if (focus == null)
            {
                return true;
            }

            Transform root = focus.root;
            if (root == null)
            {
                return true;
            }

            // LogicalTransform 側で再導出されるならシフト対象外で正しい。
            if (root.TryGetComponent<LogicalTransform>(out _) ||
                focus.TryGetComponent<LogicalTransform>(out _))
            {
                return true;
            }

            for (int i = 0; i < s_Roots.Count; i++)
            {
                if (s_Roots[i] == root)
                {
                    return true;
                }
            }

            // キャッシュ済みの s_Roots に無かった。DontDestroyOnLoad への登録や追加シーンの
            // 読込タイミングとの競合で、直前の収集が一瞬だけ不完全だった可能性があるため、
            // 諦める前に一度だけ無条件で強制再収集して再確認する
            // （EnsureRootsCollected と違い、dirtyフラグやルート数の一致判定を経由しない）。
            RefreshRoots();
            for (int i = 0; i < s_Roots.Count; i++)
            {
                if (s_Roots[i] == root)
                {
                    return true;
                }
            }

            ShouldShiftRoot(root.gameObject, out string reason);
            s_FocusNotShiftable = true;

            // 症状（ShiftRootsのスキップ）だけでなく発生源（Originの変化そのもの）を止める。
            // これが無いと、Focus側は毎フレームTryRebaseIfNeeded/UpdateOriginContinuousを
            // 呼び続け、Originだけが動き続けてしまう（世界が分裂したまま増え続ける）。
            LogicalFloatOrigin.Suspended = true;

            Debug.LogError(
                OmniL10n.Tr(
                    "[Omni] Float Origin's follow target '{0}' (root: '{1}') is not included in the " +
                    "shift targets, so rebasing was stopped. Continuing as-is would make only the world " +
                    "keep moving away. Reason: {2}. Place the follow target under a shift-target root, or " +
                    "attach LogicalTransform.",
                    focus.name, root.name, reason),
                focus);
            return false;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            MarkDirty();
            s_FocusNotShiftable = false;
            LogicalFloatOrigin.Suspended = false;
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            s_Roots.Clear();
            MarkDirty();
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                   !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                   !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }
    }
}
