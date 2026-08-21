using System;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// 1つのScene Viewが持つスケール非依存ナビゲーションの状態です。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>置き場所。</b><c>OmniViewState.Navigation</c>からぶら下がります。
    /// <c>OmniViewState</c>本体へフィールドを直接並べないのは、あちらのメンバーが
    /// UIの編集対象（<c>Changed</c>通知とSessionState永続化が前提）であるのに対し、
    /// こちらは毎フレーム更新される内部値で通知も永続化も要らないためです。
    /// </para>
    /// <para>
    /// <b>SessionStateへ退避しません。</b><c>OmniViewState</c>のグリッド設定群は
    /// Domain Reloadを生き延びさせるためにSessionStateを使っていますが、ナビゲーション状態は
    /// 仕様上Domain Reloadがリセット契機です。要求が逆なので同じ手法を真似ません。
    /// <c>OmniViewStateRegistry.ClearTransientStates</c>で丸ごと捨てられるのが正しい挙動です。
    /// </para>
    /// <para>
    /// <b>すべて<c>double</c>で持ちます。</b>理由は<see cref="OmniNavigationMath"/>のdocを
    /// 参照してください。固定小数点が要るのは位置の積算だけで、スケール値には要りません。
    /// </para>
    /// </remarks>
    internal sealed class OmniNavigationState
    {
        /// <summary>Project Settingsを読めないときに使う既定のNavigation Scale（m）です。</summary>
        internal const double FallbackDefaultScale=1.0;

        private double m_Current=FallbackDefaultScale;
        private double m_Previous=FallbackDefaultScale;
        private double m_SmoothedLog=Math.Log(FallbackDefaultScale);
        private bool m_IsApproaching;
        private int m_SpeedStep;
        private SurfaceAnchor m_Anchor=SurfaceAnchor.None;
        private OmniLengthUnit m_LastInputUnit=OmniLengthUnit.Metre;
        private bool m_ManualUnitSticky;
        private bool m_TextEntryFocused;
        private bool m_IsFlying;
        private bool m_MoveForward;
        private bool m_MoveBack;
        private bool m_MoveLeft;
        private bool m_MoveRight;
        private bool m_MoveUp;
        private bool m_MoveDown;
        private bool m_Boost;
        private double m_LookDeltaX;
        private double m_LookDeltaY;
        private double m_Yaw;
        private double m_Pitch;
        private double m_LastTime;
        private double m_FrameDeltaTime;
        private int m_CandidateIndex;
        private double m_LastAppliedSpeed;
        private double m_LastNativeLeakSpeed;
        private bool m_HasCentreHit;
        private string m_CentreHitTargetName;
        private SurfaceHitKind m_CentreHitKind;
        private int m_CentreHitCandidateCount;
        private double m_ApproachAnchorDistance;
        private double m_ScrollAccumulator;
        private double m_RampedConstantSpeed;
        private double m_RampStartSpeed;
        private double m_RampElapsedSeconds;
        private double m_RampTargetSpeed;

        /// <summary>WASD移動に使う生のNavigation Scale（論理メートル）です。</summary>
        internal double Current => this.m_Current;

        /// <summary>
        /// 接近開始直前・手入力直前・Fフォーカス直前の基準値です。
        /// </summary>
        /// <remarks>
        /// 1フレーム前の値ではありません。EscapeScaleの計算基準であり、
        /// 表面へ寄り切ったあとで「どこまで戻れば元のスケールか」を覚えておくための値です。
        /// </remarks>
        internal double Previous => this.m_Previous;

        /// <summary>接近・離脱の判定に使う平滑化値の自然対数です。</summary>
        internal double SmoothedLog => this.m_SmoothedLog;

        /// <summary>接近状態かどうかです。仕様上のEscape状態もこのフラグで表します。</summary>
        internal bool IsApproaching => this.m_IsApproaching;

        /// <summary>
        /// ホイールの段数です。上限・下限はありません。Hit中はCurrentへの倍率、
        /// Hit無しのときは<see cref="RampedConstantSpeed"/>の目標速度の段として使われます。
        /// </summary>
        internal int SpeedStep => this.m_SpeedStep;

        /// <summary>確定中の表面Anchorです。</summary>
        internal SurfaceAnchor Anchor => this.m_Anchor;

        /// <summary>直前に手入力で使われた単位です。単位なし入力の解釈に使います。</summary>
        internal OmniLengthUnit LastInputUnit => this.m_LastInputUnit;

        /// <summary>
        /// 手入力した単位を表示側でも維持しているかどうかです。
        /// </summary>
        /// <remarks>
        /// 手入力後はその単位を保ち、自動値でCurrentが上書きされた時点で自動単位表示へ戻ります。
        /// </remarks>
        internal bool ManualUnitSticky => this.m_ManualUnitSticky;

        /// <summary>Current入力欄がキーボードフォーカスを持っているかどうかです。</summary>
        internal bool TextEntryFocused
        {
            get => this.m_TextEntryFocused;
            set => this.m_TextEntryFocused=value;
        }

        /// <summary>右クリックによるFly Navigation中かどうかです。</summary>
        internal bool IsFlying => this.m_IsFlying;

        /// <summary>今フレームの経過秒です。</summary>
        internal double FrameDeltaTime => this.m_FrameDeltaTime;

        /// <summary>水平方向の視点角（度）です。</summary>
        internal double Yaw => this.m_Yaw;

        /// <summary>垂直方向の視点角（度）です。下向きが正です。</summary>
        internal double Pitch => this.m_Pitch;

        /// <summary>今フレームに蓄積したマウス移動量のX成分です。</summary>
        internal double LookDeltaX => this.m_LookDeltaX;

        /// <summary>今フレームに蓄積したマウス移動量のY成分です。</summary>
        internal double LookDeltaY => this.m_LookDeltaY;

        /// <summary>Shift押下による一時加速が有効かどうかです。</summary>
        internal bool Boost => this.m_Boost;

        /// <summary>
        /// 直前フレームで実際に適用した独自並進の速さ（論理メートル毎秒）です。
        /// </summary>
        /// <remarks>
        /// <c>Current × NavigationSpeedRatio</c>という理論値ではなく、
        /// <see cref="SetLastAppliedSpeed"/>で渡された実測値です。Fly Navigation中でない、
        /// または移動キーが押されていないフレームは0になります。理論値ではなく実測値を
        /// Overlayへ出す理由は、実際の挙動が理論値からズレるバグ（Unity標準の並進が
        /// 打ち消しきれず漏れる等）を利用者自身が目視で気づけるようにするためです。
        /// </remarks>
        internal double LastAppliedSpeed => this.m_LastAppliedSpeed;

        /// <summary>
        /// 直前フレームに漏れたUnity標準飛行の速さ（論理メートル毎秒）です。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniNativeFlySuppressor"/>がUnity標準の飛行速度を0にできていれば0になります。
        /// 0でない値が出るなら抑止が効いていない証拠で、その分だけ描画位置が論理位置より
        /// 先行します（押している間は速く見えるのに離すと戻る、という症状になります）。
        /// 推測で切り分けずに済むよう、Overlayへ出せる実測値として保持します。
        /// </remarks>
        internal double LastNativeLeakSpeed => this.m_LastNativeLeakSpeed;

        /// <summary>
        /// 直前フレームの画面中央Rayが表面を捉えたかどうかです。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniFlyCrosshair"/>がクロスヘアの見た目（Hit時は実線、Hit無しは薄い表示）を
        /// 決めるために読みます。Currentの更新元と同じ判定結果を共有するため、
        /// クロスヘア側で別途Rayを飛ばし直すことはしません。
        /// </remarks>
        internal bool HasCentreHit => this.m_HasCentreHit;

        /// <summary>
        /// 直前フレームの画面中央Rayが捉えた対象の表示名です。Hitが無ければnullです。
        /// </summary>
        /// <remarks>
        /// <b>診断のために出しています。</b>「Navigation Scaleが意図と違う値になっている」とき、
        /// 距離の数字だけでは「計算が壊れている」のか「そもそも別の物に当たっている」のかを
        /// 区別できません。対象名を1つ出すだけでこの切り分けが1フレームで済みます。
        /// 仕様のAnchor Label（確定したAnchorの対象名を表示する）でも同じ値を使います。
        /// </remarks>
        internal string CentreHitTargetName => this.m_CentreHitTargetName;

        /// <summary>
        /// 直前フレームのHitが3段優先のどれで採用されたかです。
        /// </summary>
        /// <remarks>
        /// 前面・背面・AABB近似のどれで拾われたかが分からないと、距離が想定外だったときに
        /// 「見えていない内壁を掴んでいる」のか「厳密判定を掛けられていない」のかを
        /// 切り分けられません。表示側で区別できるようにします。
        /// </remarks>
        internal SurfaceHitKind CentreHitKind => this.m_CentreHitKind;

        /// <summary>
        /// 直前フレームの判定で走査した候補の件数です。Hitが無ければ0です。
        /// </summary>
        /// <remarks>
        /// 1件しか無ければ、意図した対象が優先順位で負けたのではなく、そもそも候補収集の
        /// 段階で漏れていることが分かります。優先順位の問題と候補収集の問題を
        /// 表示だけで切り分けるために持ちます。
        /// </remarks>
        internal int CentreHitCandidateCount => this.m_CentreHitCandidateCount;

        /// <summary>
        /// 接近開始時点に固定した基準距離（論理メートル）です。0はアンカー未設定を表します。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniNavigationMath.TryResolveApproachRate"/>の入力です。
        /// 毎フレーム更新される<see cref="Current"/>とは異なり、接近が続く間は固定されます。
        /// </remarks>
        internal double ApproachAnchorDistance => this.m_ApproachAnchorDistance;

        /// <summary>
        /// Hitが無いときの定数速度モードで、現在対数補間中の実速度（m/s）です。
        /// 0は未初期化（まだ定数速度モードに入っていない）を表します。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniNavigationMath.TryResolveRampedSpeed"/>の<c>currentSpeed</c>兼結果です。
        /// Hit→Hit無しへ切り替わった直後は<see cref="LastAppliedSpeed"/>から初期化され、
        /// 以降は毎フレーム目標速度（ホイール段数から求まる値）へ滑らかに近づきます。
        /// </remarks>
        internal double RampedConstantSpeed => this.m_RampedConstantSpeed;

        /// <summary>
        /// 今のランプが始まった瞬間の速度（m/s）です。ランプが続く間は不変です。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniNavigationMath.TryResolveRampedSpeed"/>は「ランプ開始からの累積経過時間」
        /// を受け取る単発の補間関数であり、毎フレームの結果を次フレームの入力へ使い回す
        /// 再帰関数ではありません（そう呼ぶと対数誤差が指数関数的に減衰するだけになり、
        /// 開始値と目標の比が大きいほど収束に際限なく時間がかかります）。開始値をここへ固定し、
        /// 毎回この値と<see cref="RampElapsedSeconds"/>から単発で解決し直します。
        /// </remarks>
        internal double RampStartSpeed => this.m_RampStartSpeed;

        /// <summary>今のランプが始まってからの累積経過時間（秒）です。</summary>
        internal double RampElapsedSeconds => this.m_RampElapsedSeconds;

        /// <summary>
        /// 今のランプが目指している目標速度（m/s）です。前フレームからこの値が変われば
        /// （ホイールで段数を変えた等）、呼び出し側は新しいランプとして開始値・経過時間を
        /// リセットします。
        /// </summary>
        internal double RampTargetSpeed => this.m_RampTargetSpeed;

        /// <summary>
        /// ホイールの1ノッチに満たない<c>Event.delta.y</c>の端数蓄積です。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniEditorSettings.NavigationScrollStepThreshold"/>を跨いだ分だけ
        /// <see cref="AdvanceSpeedStep"/>を呼び、跨いだ分は呼び出し側が差し引きます。
        /// </remarks>
        internal double ScrollAccumulator
        {
            get => this.m_ScrollAccumulator;
            set => this.m_ScrollAccumulator=value;
        }

        /// <summary>重なり候補の順送りインデックスです。段階1では常に0です。</summary>
        internal int CandidateIndex
        {
            get => this.m_CandidateIndex;
            set => this.m_CandidateIndex=value;
        }

        internal bool MoveForward => this.m_MoveForward;

        internal bool MoveBack => this.m_MoveBack;

        internal bool MoveLeft => this.m_MoveLeft;

        internal bool MoveRight => this.m_MoveRight;

        internal bool MoveUp => this.m_MoveUp;

        internal bool MoveDown => this.m_MoveDown;

        /// <summary>ホイールの段数から実際の速度倍率を求めます。</summary>
        internal double ResolveSpeedMultiplier(double stepRatio)
        {
            return OmniNavigationMath.ResolveSpeedMultiplier(this.m_SpeedStep,stepRatio);
        }

        /// <summary>平滑化スケールを実値で返します。</summary>
        internal bool TryGetSmoothedScale(out double smoothedScale)
        {
            return OmniNavigationMath.TryResolveSmoothedScale(
                this.m_SmoothedLog,out smoothedScale);
        }

        /// <summary>CurrentとPreviousの桁数上の中間値を返します。</summary>
        internal bool TryGetEscapeScale(out double escapeScale)
        {
            return OmniNavigationMath.TryComputeEscapeScale(
                this.m_Current,this.m_Previous,out escapeScale);
        }

        /// <summary>
        /// 状態を初期値へ戻します。
        /// </summary>
        /// <remarks>
        /// Scene Viewを閉じた／Sceneを切り替えた／Prefab Stageを切り替えた／Domain Reload／
        /// スクリプト再コンパイルの各契機で呼ばれます。速度倍率も含めて全て戻します
        /// （右クリックを離しただけではリセットしません。そちらは<see cref="EndFly"/>です）。
        /// </remarks>
        /// <param name="defaultScale">Project Settingsの既定Navigation Scale。</param>
        internal void Reset(double defaultScale)
        {
            double scale=defaultScale;
            if(!double.IsFinite(scale)||scale<=0.0)
            {
                scale=FallbackDefaultScale;
            }

            this.m_Current=scale;
            this.m_Previous=scale;
            this.m_SmoothedLog=Math.Log(scale);
            this.m_IsApproaching=false;
            this.m_SpeedStep=0;
            this.m_Anchor=SurfaceAnchor.None;
            this.m_LastInputUnit=OmniLengthUnit.Metre;
            this.m_ManualUnitSticky=false;
            this.m_TextEntryFocused=false;
            this.m_CandidateIndex=0;
            this.m_LastTime=0.0;
            this.m_FrameDeltaTime=0.0;
            this.m_LastAppliedSpeed=0.0;
            this.m_LastNativeLeakSpeed=0.0;
            this.m_HasCentreHit=false;
            this.m_CentreHitTargetName=null;
            this.m_CentreHitKind=SurfaceHitKind.FrontFace;
            this.m_CentreHitCandidateCount=0;
            this.m_ApproachAnchorDistance=0.0;
            this.m_ScrollAccumulator=0.0;
            this.m_RampedConstantSpeed=0.0;
            this.m_RampStartSpeed=0.0;
            this.m_RampElapsedSeconds=0.0;
            this.m_RampTargetSpeed=0.0;
            this.m_Yaw=0.0;
            this.m_Pitch=0.0;
            this.EndFly();
        }

        /// <summary>
        /// Fly Navigationを開始します。視点角は現在のカメラ姿勢から与え直します。
        /// </summary>
        internal void BeginFly(double yaw,double pitch)
        {
            this.m_IsFlying=true;
            this.ClearKeys();
            this.m_LookDeltaX=0.0;
            this.m_LookDeltaY=0.0;
            if(double.IsFinite(yaw)&&double.IsFinite(pitch))
            {
                this.m_Yaw=yaw;
                this.m_Pitch=pitch;
            }
        }

        /// <summary>
        /// Fly Navigationを終了します。
        /// </summary>
        /// <remarks>
        /// Anchorと候補サイクルは解除しますが、Current・Previous・速度倍率は保持します。
        /// 右クリックを離すたびにスケールが戻ると、寄って離してまた寄る操作が成立しません。
        /// </remarks>
        internal void EndFly()
        {
            this.m_IsFlying=false;
            this.m_Anchor=SurfaceAnchor.None;
            this.m_Boost=false;
            this.ClearKeys();
            this.m_LookDeltaX=0.0;
            this.m_LookDeltaY=0.0;
            this.m_LastAppliedSpeed=0.0;
            this.m_LastNativeLeakSpeed=0.0;
            this.m_HasCentreHit=false;
            this.m_CentreHitTargetName=null;
            this.m_CentreHitKind=SurfaceHitKind.FrontFace;
            this.m_CentreHitCandidateCount=0;
            this.m_ApproachAnchorDistance=0.0;
            this.m_ScrollAccumulator=0.0;
            this.m_RampedConstantSpeed=0.0;
            this.m_RampStartSpeed=0.0;
            this.m_RampElapsedSeconds=0.0;
            this.m_RampTargetSpeed=0.0;
        }

        /// <summary>移動キーの押下状態を全て解除します。</summary>
        internal void ClearKeys()
        {
            this.m_MoveForward=false;
            this.m_MoveBack=false;
            this.m_MoveLeft=false;
            this.m_MoveRight=false;
            this.m_MoveUp=false;
            this.m_MoveDown=false;
        }

        /// <summary>移動キーの押下状態を設定します。対象外のキーならfalseを返します。</summary>
        internal bool TrySetMoveKey(NavigationMoveKey key,bool pressed)
        {
            switch(key)
            {
                case NavigationMoveKey.Forward:
                    this.m_MoveForward=pressed;
                    return true;
                case NavigationMoveKey.Back:
                    this.m_MoveBack=pressed;
                    return true;
                case NavigationMoveKey.Left:
                    this.m_MoveLeft=pressed;
                    return true;
                case NavigationMoveKey.Right:
                    this.m_MoveRight=pressed;
                    return true;
                case NavigationMoveKey.Up:
                    this.m_MoveUp=pressed;
                    return true;
                case NavigationMoveKey.Down:
                    this.m_MoveDown=pressed;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Shiftによる一時加速の状態を設定します。</summary>
        internal void SetBoost(bool pressed)
        {
            this.m_Boost=pressed;
        }

        /// <summary>ホイールの段数を1段進めます。</summary>
        internal void AdvanceSpeedStep(bool faster,bool slower,double stepRatio)
        {
            this.m_SpeedStep=OmniNavigationMath.AdvanceSpeedStep(
                this.m_SpeedStep,faster,slower,stepRatio);
        }

        /// <summary>マウス移動量を今フレームぶんとして蓄積します。</summary>
        internal void AccumulateLook(double deltaX,double deltaY)
        {
            if(!double.IsFinite(deltaX)||!double.IsFinite(deltaY))
            {
                return;
            }

            this.m_LookDeltaX+=deltaX;
            this.m_LookDeltaY+=deltaY;
        }

        /// <summary>蓄積したマウス移動量を視点角へ反映し、蓄積を空にします。</summary>
        internal void ApplyAccumulatedLook(double sensitivity,double maximumPitch)
        {
            OmniNavigationMath.ResolveLookAngles(
                this.m_Yaw,this.m_Pitch,
                new Unity.Mathematics.double2(this.m_LookDeltaX,this.m_LookDeltaY),
                sensitivity,maximumPitch,out double yaw,out double pitch);
            this.m_Yaw=yaw;
            this.m_Pitch=pitch;
            this.m_LookDeltaX=0.0;
            this.m_LookDeltaY=0.0;
        }

        /// <summary>
        /// フレーム時計を進めます。Layoutイベントでだけ呼んでください。
        /// </summary>
        /// <remarks>
        /// <c>duringSceneGui</c>は1フレームにLayout・Repaint・MouseMove等で何度も呼ばれます。
        /// Layoutは1フレームに1回だけ来るので、そこで進めれば二重積分が構造的に起きません。
        /// </remarks>
        internal void AdvanceFrameClock(double now,double maximumDelta)
        {
            this.m_FrameDeltaTime=OmniNavigationMath.ResolveDeltaTime(
                now,this.m_LastTime,maximumDelta);
            this.m_LastTime=now;
        }

        /// <summary>
        /// 画面中央のRayが検出した表面距離でCurrentを即時更新します。
        /// </summary>
        /// <remarks>
        /// Previousは動かしません。Previousは接近前・明示変更前の基準であって、
        /// 毎フレームの検出値ではないためです。自動値が来た時点で手入力単位の維持は解除します。
        /// </remarks>
        internal void SetCurrentFromSurface(double metres)
        {
            if(!double.IsFinite(metres)||metres<=0.0)
            {
                return;
            }

            this.m_Current=metres;
            this.m_ManualUnitSticky=false;
        }

        /// <summary>
        /// Currentを手入力で置き換えます。
        /// </summary>
        /// <remarks>
        /// Previousへ入力前のCurrentを退避し、平滑化値を入力値へ揃え、接近状態を解除します。
        /// 手入力は「今このスケールで移動する」という明示的なジャンプなので、
        /// 直前までの接近履歴を引きずらせません。
        /// </remarks>
        internal void SetCurrentManually(double metres,OmniLengthUnit unit)
        {
            if(!double.IsFinite(metres)||metres<=0.0)
            {
                return;
            }

            this.m_Previous=this.m_Current;
            this.m_Current=metres;
            this.m_SmoothedLog=Math.Log(metres);
            this.m_IsApproaching=false;
            this.m_Anchor=SurfaceAnchor.None;
            this.m_LastInputUnit=unit;
            this.m_ManualUnitSticky=true;
        }

        /// <summary>
        /// Fフォーカス後の距離でCurrentを置き換えます。
        /// </summary>
        /// <remarks>
        /// Fは明示的なスケールジャンプとして扱うので、Previousと平滑化値をCurrentへ揃え、
        /// 接近状態を解除します。速度倍率だけは維持します。
        /// </remarks>
        internal void SetCurrentFromFocus(double metres)
        {
            if(!double.IsFinite(metres)||metres<=0.0)
            {
                return;
            }

            this.m_Current=metres;
            this.m_Previous=metres;
            this.m_SmoothedLog=Math.Log(metres);
            this.m_IsApproaching=false;
            this.m_ManualUnitSticky=false;
        }

        /// <summary>平滑化値を1ステップ進めます。</summary>
        internal void UpdateSmoothed(double alpha)
        {
            if(OmniNavigationMath.TryUpdateSmoothedLog(
                    this.m_SmoothedLog,this.m_Current,alpha,out double smoothedLog))
            {
                this.m_SmoothedLog=smoothedLog;
            }
        }

        /// <summary>
        /// 接近状態へ入ります。Previousを接近開始直前の平滑化スケールで固定します。
        /// </summary>
        internal void BeginApproach()
        {
            if(this.m_IsApproaching)
            {
                return;
            }

            this.m_IsApproaching=true;
            if(this.TryGetSmoothedScale(out double smoothedScale))
            {
                this.m_Previous=smoothedScale;
            }
        }

        /// <summary>接近状態を解除し、Previousを現在の安定スケールへ再同期します。</summary>
        internal void EndApproach()
        {
            if(!this.m_IsApproaching)
            {
                return;
            }

            this.m_IsApproaching=false;
            if(this.TryGetSmoothedScale(out double smoothedScale))
            {
                this.m_Previous=smoothedScale;
                return;
            }

            this.m_Previous=this.m_Current;
        }

        /// <summary>表面Anchorを確定します。</summary>
        internal void SetAnchor(in SurfaceAnchor anchor)
        {
            this.m_Anchor=anchor;
        }

        /// <summary>表面Anchorを解除します。</summary>
        internal void ClearAnchor()
        {
            this.m_Anchor=SurfaceAnchor.None;
        }

        /// <summary>
        /// <see cref="LastAppliedSpeed"/>を更新します。<see cref="OmniNavigationDriver"/>専用です。
        /// </summary>
        internal void SetLastAppliedSpeed(double metresPerSecond)
        {
            this.m_LastAppliedSpeed=
                double.IsFinite(metresPerSecond)&&metresPerSecond>=0.0?metresPerSecond:0.0;
        }

        /// <summary>
        /// <see cref="LastNativeLeakSpeed"/>を更新します。<see cref="OmniNavigationDriver"/>専用です。
        /// </summary>
        internal void SetLastNativeLeakSpeed(double metresPerSecond)
        {
            this.m_LastNativeLeakSpeed=
                double.IsFinite(metresPerSecond)&&metresPerSecond>=0.0?metresPerSecond:0.0;
        }

        /// <summary>
        /// 画面中央Rayの判定結果をまとめて更新します。<see cref="OmniNavigationDriver"/>専用です。
        /// </summary>
        /// <remarks>
        /// Hit有無・対象名・採用段・候補数は同じ1回の判定から出る一組の値なので、まとめて渡します。
        /// 個別のsetterへ分けると、一部だけ更新されて前フレームの対象名が残る経路が生まれます。
        /// </remarks>
        internal void SetCentreHit(
            bool hasHit,string targetName,SurfaceHitKind kind,int candidateCount)
        {
            this.m_HasCentreHit=hasHit;
            if(hasHit)
            {
                this.m_CentreHitTargetName=targetName;
                this.m_CentreHitKind=kind;
                this.m_CentreHitCandidateCount=candidateCount;
                return;
            }

            this.m_CentreHitTargetName=null;
            this.m_CentreHitKind=SurfaceHitKind.FrontFace;
            this.m_CentreHitCandidateCount=0;
        }

        /// <summary>
        /// <see cref="ApproachAnchorDistance"/>を更新します。<see cref="OmniNavigationDriver"/>専用です。
        /// </summary>
        internal void SetApproachAnchorDistance(double metres)
        {
            this.m_ApproachAnchorDistance=
                double.IsFinite(metres)&&metres>0.0?metres:0.0;
        }

        /// <summary>
        /// <see cref="RampedConstantSpeed"/>を更新します。<see cref="OmniNavigationDriver"/>専用です。
        /// </summary>
        internal void SetRampedConstantSpeed(double metresPerSecond)
        {
            if(double.IsFinite(metresPerSecond)&&metresPerSecond>0.0)
            {
                this.m_RampedConstantSpeed=metresPerSecond;
            }
            else
            {
                this.m_RampedConstantSpeed=0.0;
            }
        }

        /// <summary>
        /// <see cref="RampStartSpeed"/>・<see cref="RampElapsedSeconds"/>・
        /// <see cref="RampTargetSpeed"/>をまとめて更新します。<see cref="OmniNavigationDriver"/>専用です。
        /// </summary>
        /// <remarks>
        /// 3つは同じランプの状態を表す一組の値なので、個別のsetterへ分けません
        /// （<see cref="SetCentreHit"/>と同じ理由）。
        /// </remarks>
        internal void SetRampState(double startSpeed,double elapsedSeconds,double targetSpeed)
        {
            this.m_RampStartSpeed=
                double.IsFinite(startSpeed)&&startSpeed>0.0?startSpeed:0.0;
            this.m_RampElapsedSeconds=
                double.IsFinite(elapsedSeconds)&&elapsedSeconds>=0.0?elapsedSeconds:0.0;
            this.m_RampTargetSpeed=
                double.IsFinite(targetSpeed)&&targetSpeed>0.0?targetSpeed:0.0;
        }
    }

    /// <summary>WASD・Q/Eが表す移動方向です。</summary>
    internal enum NavigationMoveKey
    {
        /// <summary>対象のキーではありません。</summary>
        None,

        /// <summary>W。カメラ前方。</summary>
        Forward,

        /// <summary>S。カメラ後方。</summary>
        Back,

        /// <summary>A。カメラ左。</summary>
        Left,

        /// <summary>D。カメラ右。</summary>
        Right,

        /// <summary>E。カメラ上。</summary>
        Up,

        /// <summary>Q。カメラ下。</summary>
        Down,
    }
}
