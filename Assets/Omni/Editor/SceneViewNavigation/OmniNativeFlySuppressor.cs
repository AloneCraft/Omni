using System;
using System.Reflection;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity標準のScene View飛行による並進を、発生源で無効化します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>なぜ発生源で止めるしかないのか。</b><c>SceneView.DoOnGUI</c>の実行順は
    /// <c>SetupCamera</c>→<c>DoDrawCamera</c>（シーン描画）→<c>CallOnSceneGUI</c>
    /// （<c>duringSceneGui</c>）→<c>SceneViewMotion.DoViewTool</c>です。
    /// <c>DoViewTool</c>が<c>sceneView.pivot += sceneView.rotation * GetMovementDirection(sceneView)</c>
    /// を実行するのは我々のコードより後で、描画はその前に済んでいます。したがって
    /// <c>duringSceneGui</c>で事後に差分を打ち消しても、打ち消し前の位置が既に1フレーム描画された後です。
    /// Unity標準は加速し続けるのでこのズレ自体が増大し、「押している間は加速して見えるのに、
    /// 離すと正しい位置へ戻る」という症状になります（実機で確認済み）。
    /// </para>
    /// <para>
    /// <b>なぜbacking fieldへ直接書くのか。</b><c>GetMovementDirection</c>は
    /// <c>cameraSettings.speed</c>をクランプなしで移動量へ乗算するので、0にすれば飛行が完全に止まります。
    /// しかしpublic setterは<c>set_speed(v)</c>→
    /// <c>set_speedNormalized(InverseLerp(m_SpeedMin,m_SpeedMax,v))</c>→
    /// <c>m_Speed=Lerp(m_SpeedMin,m_SpeedMax,Clamp01(...))</c>と経由するため、
    /// 到達できる最小値は<c>m_SpeedMin</c>（既定0.01）で0にはできません。
    /// </para>
    /// <para>
    /// <b>復元値を退避しません。再計算します。</b>ここが設計の要点です。書き換えるのは
    /// <c>m_Speed</c>だけで、<c>m_SpeedNormalized</c>/<c>m_SpeedMin</c>/<c>m_SpeedMax</c>には
    /// 一切触れません。Unity自身の<c>set_speedNormalized</c>が
    /// <c>m_Speed=Lerp(m_SpeedMin,m_SpeedMax,m_SpeedNormalized)</c>で両者を同時に書いているため、
    /// この式でいつでも正しい値を再構成できます。退避用の辞書もキャプチャ済みフラグも要らなくなり、
    /// <b>「復元漏れ」という状態そのものが存在しなくなります</b>。
    /// </para>
    /// <para>
    /// <b>毎フレーム書き戻す必要があります。</b><c>SceneViewMotion.HandleScrollWheel</c>
    /// （飛行中のホイール操作）と<c>SceneViewCameraWindow.Draw</c>（カメラ設定ポップアップ）が
    /// <c>set_speedNormalized</c>/<c>set_speed</c>を呼んで0を壊します。
    /// <c>SceneViewLogicalViewportController.SyncClippingPlanes</c>が<c>dynamicClip</c>を
    /// 毎フレーム潰し続けているのと同じ理由・同じ形です。
    /// </para>
    /// <para>
    /// <b>永続化のリスクと自動修復。</b><c>m_Speed</c>は<c>[SerializeField]</c>で、
    /// <c>SceneView</c>は<c>EditorWindow</c>です。つまり0がDomain Reloadとウィンドウレイアウト保存を
    /// またいで生き残り、復元漏れはユーザーのScene Viewが恒久的に飛べなくなることを意味します。
    /// そこで<see cref="HealLeakedSuppression"/>が起動時に全Scene Viewを走査し、
    /// <c>m_Speed &lt;= 0</c>なら復元します。0はpublic API経由では到達不能な値なので、
    /// <b>0であること自体が「抑止が漏れた」の一意な痕跡</b>として使えます。
    /// クラッシュや強制終了で通常の復元経路をすり抜けても、次のDomain Reloadで自動的に治ります。
    /// </para>
    /// <para>
    /// <b>リフレクションの作法。</b><see cref="OmniSceneNavigationInputBridge"/>の完成形を
    /// そのまま踏襲します。1回だけ遅延解決し、型が見つからなければ例外を投げずに
    /// <see cref="IsAvailable"/>がfalseを返すだけにします。その場合はUnity標準の飛行がそのまま
    /// 効いてしまいますが、静かに壊れるよりは<see cref="Diagnostic"/>で理由を示せる方が
    /// 切り分けやすいためです。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniNativeFlySuppressor
    {
        private const string CameraSettingsTypeName = "CameraSettings";

        private static bool s_Resolved;
        private static FieldInfo s_Speed;
        private static FieldInfo s_SpeedNormalized;
        private static FieldInfo s_SpeedMin;
        private static FieldInfo s_SpeedMax;
        private static string s_Diagnostic = OmniL10n.Tr("unresolved");

        static OmniNativeFlySuppressor()
        {
            // 前回のEditorセッションがクラッシュや強制終了で復元経路をすり抜けていた場合に備えます。
            // Domain Reloadのたびに走るので、再コンパイルやPlay Mode入りで自動的に治ります。
            EditorApplication.delayCall -= HealLeakedSuppression;
            EditorApplication.delayCall += HealLeakedSuppression;
        }

        /// <summary>Unity標準飛行の抑止が可能かどうかです。</summary>
        internal static bool IsAvailable
        {
            get
            {
                EnsureResolved();
                return s_Speed != null;
            }
        }

        /// <summary>解決結果の説明です。Overlayや診断ログに出します。</summary>
        internal static string Diagnostic
        {
            get
            {
                EnsureResolved();
                return s_Diagnostic;
            }
        }

        /// <summary>
        /// このScene ViewのUnity標準飛行速度を0にします。飛行中は毎フレーム呼んでください。
        /// </summary>
        internal static void Suppress(SceneView sceneView)
        {
            if (!TryGetCameraSettings(sceneView, out object settings))
            {
                return;
            }

            if (!TryReadFloat(s_Speed, settings, out float current) || current == 0.0f)
            {
                return;
            }

            TryWriteFloat(s_Speed, settings, 0.0f);
        }

        /// <summary>
        /// このScene Viewの飛行速度を、Unity自身と同じ式で再構成して戻します。
        /// </summary>
        internal static void Restore(SceneView sceneView)
        {
            if (!TryGetCameraSettings(sceneView, out object settings))
            {
                return;
            }

            RestoreSettings(settings);
        }

        /// <summary>
        /// このScene ViewのUnity純正飛行速度(<c>cameraSettings.speed</c>)を診断用に読みます。
        /// </summary>
        /// <remarks>
        /// 抑止漏れ（マウスがScene View外へ出た瞬間に<see cref="Restore"/>が呼ばれ、
        /// <c>Tools.viewTool</c>がまだ<c>ViewTool.FPS</c>のまま残っている状況）を実機で
        /// 切り分けるための読み取り専用API です。書き込みは行いません。
        /// </remarks>
        internal static bool TryReadCurrentSpeed(SceneView sceneView, out float speed)
        {
            speed = 0.0f;
            return TryGetCameraSettings(sceneView, out object settings) &&
                TryReadFloat(s_Speed, settings, out speed);
        }

        /// <summary>開いている全Scene Viewの飛行速度を戻します。</summary>
        internal static void RestoreAll()
        {
            EnsureResolved();
            if (s_Speed == null)
            {
                return;
            }

            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                Restore(sceneView);
            }
        }

        /// <summary>
        /// 復元経路をすり抜けて0のまま残った飛行速度を修復します。
        /// </summary>
        /// <remarks>
        /// 0はpublic API経由では到達不能（最小でも<c>m_SpeedMin</c>）なので、
        /// 0であること自体を「我々の抑止が漏れた」の痕跡として扱えます。
        /// ユーザーが正当に設定した値を書き換えてしまう心配はありません。
        /// </remarks>
        private static void HealLeakedSuppression()
        {
            EnsureResolved();
            if (s_Speed == null)
            {
                return;
            }

            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                if (TryGetCameraSettings(sceneView, out object settings) &&
                    TryReadFloat(s_Speed, settings, out float speed) && speed <= 0.0f)
                {
                    RestoreSettings(settings);
                }
            }
        }

        private static void RestoreSettings(object settings)
        {
            if (!TryReadFloat(s_SpeedNormalized, settings, out float normalized) ||
                !TryReadFloat(s_SpeedMin, settings, out float minimum) ||
                !TryReadFloat(s_SpeedMax, settings, out float maximum))
            {
                return;
            }

            // Unityのset_speedNormalizedと同じ式です。m_SpeedNormalized/Min/Maxには
            // 一切触れていないので、これで元の値がそのまま再構成されます。
            float restored = Mathf.Lerp(minimum, maximum, Mathf.Clamp01(normalized));
            if (!float.IsFinite(restored) || restored <= 0.0f)
            {
                return;
            }

            if (TryReadFloat(s_Speed, settings, out float current) && current == restored)
            {
                return;
            }

            TryWriteFloat(s_Speed, settings, restored);
        }

        private static bool TryGetCameraSettings(SceneView sceneView, out object settings)
        {
            settings = null;
            EnsureResolved();
            if (sceneView == null || s_Speed == null)
            {
                return false;
            }

            settings = sceneView.cameraSettings;
            return settings != null;
        }

        private static bool TryReadFloat(FieldInfo field, object instance, out float value)
        {
            value = 0.0f;
            if (field == null)
            {
                return false;
            }

            try
            {
                if (field.GetValue(instance) is float candidate && float.IsFinite(candidate))
                {
                    value = candidate;
                    return true;
                }
            }
            catch (Exception exception)
            {
                Disable(OmniL10n.Tr("An exception occurred while reading the field: {0}", exception.Message));
            }

            return false;
        }

        private static void TryWriteFloat(FieldInfo field, object instance, float value)
        {
            if (field == null)
            {
                return;
            }

            try
            {
                field.SetValue(instance, value);
            }
            catch (Exception exception)
            {
                Disable(OmniL10n.Tr("An exception occurred while writing the field: {0}", exception.Message));
            }
        }

        /// <summary>
        /// 以後この機能を使わないようにします。Unity標準の飛行へ委ねる縮退です。
        /// </summary>
        private static void Disable(string reason)
        {
            s_Speed = null;
            s_SpeedNormalized = null;
            s_SpeedMin = null;
            s_SpeedMax = null;
            s_Diagnostic = reason;
        }

        private static void EnsureResolved()
        {
            if (s_Resolved)
            {
                return;
            }

            // 解決処理より前にフラグを立てます。失敗しても再試行ループになりません。
            s_Resolved = true;

            Type type = typeof(SceneView).GetNestedType(
                CameraSettingsTypeName, BindingFlags.Public | BindingFlags.NonPublic);
            if (type == null)
            {
                s_Diagnostic = OmniL10n.Tr(
                    "Type SceneView.{0} was not found (deferring to Unity's standard flight).",
                    CameraSettingsTypeName);
                return;
            }

            if (type.IsValueType)
            {
                // 値型ならsceneView.cameraSettingsが返すのはコピーで、書き込んでも反映されません。
                s_Diagnostic = OmniL10n.Tr(
                    "{0} is a value type, so field writes are not reflected.", type.FullName);
                return;
            }

            s_Speed = ResolveFloatField(type, "m_Speed");
            s_SpeedNormalized = ResolveFloatField(type, "m_SpeedNormalized");
            s_SpeedMin = ResolveFloatField(type, "m_SpeedMin");
            s_SpeedMax = ResolveFloatField(type, "m_SpeedMax");

            if (s_Speed == null || s_SpeedNormalized == null ||
                s_SpeedMin == null || s_SpeedMax == null)
            {
                // 復元に必要なフィールドが1つでも欠けるなら、抑止そのものを行いません。
                // 戻せない抑止は、Scene Viewが恒久的に飛べなくなる不具合そのものだからです。
                Disable(OmniL10n.Tr(
                    "Could not resolve the full set of speed fields on {0} " +
                    "(one of m_Speed/m_SpeedNormalized/m_SpeedMin/m_SpeedMax is missing).",
                    type.FullName));
                return;
            }

            s_Diagnostic = OmniL10n.Tr("Suppressing by setting {0}.m_Speed to 0.", type.FullName);
        }

        private static FieldInfo ResolveFloatField(Type type, string name)
        {
            FieldInfo field = type.GetField(
                name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || field.FieldType != typeof(float))
            {
                return null;
            }

            return field;
        }
    }
}
