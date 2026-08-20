using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>画面中央Rayが表面を捉えた経路（3段優先のどれで採用されたか）です。</summary>
    /// <remarks>
    /// <see cref="OmniSurfaceRaycast"/>は前面ヒットを最優先し、無ければ背面、それも無ければ
    /// 論理AABBの近似という3段で採用します。どの段で拾われたかが分からないと、距離が
    /// 想定外だったときに「計算が壊れている」のか「見えていない面を掴んでいる」のか
    /// 「そもそも厳密判定を掛けられていない」のかを切り分けられません。
    /// </remarks>
    internal enum SurfaceHitKind
    {
        /// <summary>Rayがメッシュの外側から当たった面です。通常はこれになります。</summary>
        FrontFace,

        /// <summary>Rayがメッシュの内側から当たった面です。中空構造の内部にいる場合です。</summary>
        BackFace,

        /// <summary>論理AABBへの進入距離で代用しました。厳密判定を掛けられなかった場合です。</summary>
        Approximate,
    }

    /// <summary>画面中央Rayが最初に捉えた表面の情報です。</summary>
    /// <remarks>
    /// 段階2のSurface Anchor（<see cref="SurfaceAnchor"/>）が必要とする項目を最初から揃えて
    /// います。Anchor確定時に同じ走査をやり直さずに済むためです。ただしこの構造体は
    /// 1フレーム限りの一時値で、<see cref="Owner"/>を保持し続けてはいけません
    /// （Anchorは値のコピーだけを持つ契約です。<see cref="SurfaceAnchor"/>のdoc参照）。
    /// </remarks>
    internal readonly struct SurfaceHit
    {
        /// <summary>表面を捉えたかどうかです。</summary>
        internal readonly bool IsValid;

        /// <summary>視点から表面までの論理距離（メートル）です。</summary>
        internal readonly double Distance;

        /// <summary>表面の外向き法線です。<see cref="HasNormal"/>がfalseなら未定義です。</summary>
        internal readonly double3 Normal;

        /// <summary>法線が得られたかどうかです。</summary>
        internal readonly bool HasNormal;

        /// <summary>
        /// 表示用の対象名です。Hierarchyのフルパスです。
        /// </summary>
        /// <remarks>
        /// <c>Transform.name</c>だけでは足りません。<c>CreateShpere</c>が生成する球は
        /// <c>直径2m,距離2.5m</c>のように名前自体が測定値の形をしていて、球本体に当たったのか
        /// その子のTMPラベルに当たったのかを名前だけでは区別できないためです。
        /// </remarks>
        internal readonly string TargetName;

        /// <summary>どの段で採用されたかです。</summary>
        internal readonly SurfaceHitKind Kind;

        /// <summary>この判定で走査した候補の件数です。</summary>
        /// <remarks>
        /// 1件しか無ければ、意図した対象が優先順位で負けたのではなく、そもそも
        /// <c>CollectCandidates</c>の段階で候補に入っていないことが分かります。
        /// 優先順位の問題と候補収集の問題を切り分けるために持ちます。
        /// </remarks>
        internal readonly int CandidateCount;

        /// <summary>
        /// 距離が論理AABBの近似で求められたかどうかです。
        /// </summary>
        /// <remarks>
        /// 三角形の厳密な交差ではなく近似へ落ちるのは、頂点数が予算を超えた場合、
        /// Meshを持たない対象の場合、比較モード（ワープ中心が視点と異なるため画面上の
        /// 直線が論理空間で曲線になる）の場合です。
        /// </remarks>
        internal bool IsApproximate => this.Kind==SurfaceHitKind.Approximate;

        /// <summary>当たった対象です。フレームを跨いで保持しないでください。</summary>
        internal readonly GameObject Owner;

        internal SurfaceHit(
            double distance,in double3 normal,bool hasNormal,string targetName,
            SurfaceHitKind kind,int candidateCount,GameObject owner)
        {
            this.IsValid=true;
            this.Distance=distance;
            this.Normal=normal;
            this.HasNormal=hasNormal;
            this.TargetName=targetName;
            this.Kind=kind;
            this.CandidateCount=candidateCount;
            this.Owner=owner;
        }

        /// <summary>何も捉えていない状態です。</summary>
        internal static SurfaceHit None => default;
    }

    /// <summary>
    /// Scene Viewの画面中央から論理空間へRayを飛ばし、最初に当たる表面を求めます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>Physics.Raycast</c>は使えません。</b>Omniの論理オブジェクトはColliderを持たず、
    /// 持っていても<c>LogicalRenderProxyRegistry.AcquireColliders</c>が安全域外の対象の
    /// Colliderを<c>enabled=false</c>にします。さらにTransformが中立化された対象では
    /// Colliderは原点に潰れています。
    /// </para>
    /// <para>
    /// <b><c>Renderer.bounds</c>も使えません。</b>安全域外では
    /// <c>LogicalRenderProxyRegistry</c>が<c>localBounds</c>を「カメラ中心・半径8mの箱」へ
    /// 差し替えるためです。論理的に正しいAABBはMeshアセットのローカルBoundsを
    /// <c>LogicalRenderPose</c>の基底で変換して作ります。
    /// </para>
    /// <para>
    /// <b>ワープは方向を保存します。</b><c>RadialWarp</c>は
    /// <c>camPos + direction * mappedDist</c>という純粋な放射写像なので、
    /// ワープ中心が視点と一致している限り、画面上の直線は論理空間でも直線です。
    /// したがってRayの方向は<c>camera.transform.forward</c>をそのまま使えて、
    /// 歪むのは距離だけです。<b>例外は比較モード</b>で、ワープ中心が視点と異なるため
    /// 画面上の直線が論理空間では曲線になります。この場合は近似へ落とし
    /// <see cref="SurfaceHit.IsApproximate"/>を立てます。
    /// </para>
    /// <para>
    /// <b>探索は近い順の早期打ち切りです。</b>全対象の全三角形を毎フレーム走査するのは
    /// 現実的ではありません。まず論理AABBとの交差距離で候補を集めて近い順に並べ、
    /// 厳密な交差が得られた時点で「次の候補のAABB進入距離」より近ければ打ち切ります。
    /// 通常は1オブジェクトしか三角形判定に掛かりません。
    /// </para>
    /// </remarks>
    internal static class OmniSurfaceRaycast
    {
        /// <summary>
        /// 1対象あたりの頂点数の上限です。
        /// </summary>
        /// <remarks>
        /// <c>OmniSelectionOutline</c>および<c>LogicalLinearReferenceMeshRenderer</c>の
        /// 同名定数と同値・同意味です。超える対象は論理AABBの近似距離へフォールバックします
        /// （除外はしません。足掛かりが消えるとNavigation Scaleが不定になるためです）。
        /// </remarks>
        private const int MaxVerticesPerObject=20000;

        /// <summary>1フレームあたりに三角形判定へ掛ける頂点数の上限です。</summary>
        private const int MaxVerticesPerFrame=150000;

        private readonly struct Candidate
        {
            internal readonly Renderer Target;
            internal readonly double Entry;
            internal readonly double3 Relative;
            internal readonly double3x3 Basis;

            /// <summary>
            /// 姿勢を固定小数点の正本から解決できたかです。診断ログにだけ使います。
            /// </summary>
            /// <remarks>
            /// falseなら<c>LogicalRenderPose.TryResolve</c>が素のUnity Transformへ
            /// フォールバックしたことを意味します。安全域外の対象はUnity Transformが
            /// 中立化（位置0・スケール1）されているため、この経路に落ちると原点付近の
            /// 極小の物体として解決されます（<c>LogicalRenderPose.IsDegenerate</c>のremarks参照）。
            /// </remarks>
            internal readonly bool PrecisionGuaranteed;

            /// <summary>論理AABBの最小・最大（カメラ相対）です。診断ログにだけ使います。</summary>
            internal readonly double3 Minimum;
            internal readonly double3 Maximum;

            internal Candidate(
                Renderer target,double entry,in double3 relative,in double3x3 basis,
                bool precisionGuaranteed,in double3 minimum,in double3 maximum)
            {
                this.Target=target;
                this.Entry=entry;
                this.Relative=relative;
                this.Basis=basis;
                this.PrecisionGuaranteed=precisionGuaranteed;
                this.Minimum=minimum;
                this.Maximum=maximum;
            }
        }

        private static readonly List<Candidate> Candidates=new();

        /// <summary>1候補の評価結果です。候補リストのログ出力にだけ使います。</summary>
        private readonly struct Probe
        {
            internal readonly int Index;
            internal readonly double Front;
            internal readonly double Back;
            internal readonly bool Exact;

            internal Probe(int index,double front,double back,bool exact)
            {
                this.Index=index;
                this.Front=front;
                this.Back=back;
                this.Exact=exact;
            }
        }

        private static readonly List<Probe> Probes=new();

        /// <summary>
        /// 前回ログへ出した採用対象です。同じ対象が続く間はログを出しません。
        /// </summary>
        /// <remarks>
        /// 飛行中は毎フレーム判定が走るため、変化が無い間も出すとログが溢れて
        /// 肝心の切り替わりが埋もれます。フレームを跨いで持ちますが、比較にしか使わない
        /// 文字列なので<see cref="GameObject"/>参照を保持することにはなりません。
        /// </remarks>
        private static string s_LastLoggedTarget;

        /// <summary>候補リストのログに載せる最大件数です。</summary>
        private const int MaxLoggedCandidates=8;

        /// <summary>
        /// このScene Viewの画面中央が捉えている表面を求めます。
        /// </summary>
        /// <remarks>
        /// Orthographicでは呼ばないでください。仕様上、直交投影のNavigation Scaleは
        /// 表面距離ではなく<c>orthographicSize</c>基準です。
        /// </remarks>
        internal static bool TryRaycastCentre(
            SceneView sceneView,OmniViewState viewState,out SurfaceHit hit)
        {
            hit=SurfaceHit.None;
            if(sceneView==null||sceneView.camera==null||sceneView.camera.orthographic)
            {
                return false;
            }

            if(!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    sceneView,out LogicalPosition3 logicalCamera))
            {
                return false;
            }

            Vector3 forward=sceneView.camera.transform.forward;
            double3 direction=new double3(forward.x,forward.y,forward.z);
            if(!math.all(math.isfinite(direction))||math.lengthsq(direction)<=0.0)
            {
                return false;
            }

            direction=math.normalize(direction);

            // 比較モードはワープ中心が視点と異なり、画面上の直線が論理空間で曲線になります。
            // 厳密な交差を計算しても「画面中央に見えているもの」とは一致しないので、
            // 近似であることを明示して返します。
            bool comparisonMode=viewState!=null&&viewState.ComparisonMode;

            CollectCandidates(sceneView,logicalCamera,direction);
            if(Candidates.Count==0)
            {
                return false;
            }

            Candidates.Sort(CompareByEntry);

            bool logging=OmniEditorSettings.instance.NavigationLogCentreRayCandidates;
            bool resolved=TryResolveNearest(direction,comparisonMode,logging,out hit);
            if(logging)
            {
                LogCandidates(resolved,in hit);
            }

            return resolved;
        }

        /// <summary>
        /// 採用された対象が前回と変わったときだけ、候補リストをEditor.logへ出します。
        /// </summary>
        /// <remarks>
        /// Navigation Scaleが想定外の値になったとき、これで
        /// 「意図した対象が候補に入っているのか」「入っているならAABB進入距離はいくつか」
        /// 「なぜ負けたのか」が1回のログで確定します。
        /// <see cref="OmniEditorSettings.NavigationLogCentreRayCandidates"/>参照。
        /// </remarks>
        private static void LogCandidates(bool resolved,in SurfaceHit hit)
        {
            string adopted=resolved
                ?$"[{DescribeKind(hit.Kind)}] {hit.TargetName} {OmniLengthFormat.Format(hit.Distance,scientific:false)}"
                :"なし";
            if(string.Equals(s_LastLoggedTarget,adopted,System.StringComparison.Ordinal))
            {
                return;
            }

            s_LastLoggedTarget=adopted;

            var builder=new System.Text.StringBuilder();
            builder.Append("[Omni] 中央Ray候補 ").Append(Candidates.Count)
                .Append("件 / 採用: ").Append(adopted);

            int shown=math.min(Candidates.Count,MaxLoggedCandidates);
            for(int i=0;i<shown;i++)
            {
                Candidate candidate=Candidates[i];
                builder.AppendLine().Append("  ").Append(i+1).Append(". entry=")
                    .Append(OmniLengthFormat.Format(candidate.Entry,scientific:false));

                if(TryGetProbe(i,out Probe probe))
                {
                    if(probe.Exact)
                    {
                        builder.Append("  front=").Append(DescribeDistance(probe.Front))
                            .Append("  back=").Append(DescribeDistance(probe.Back));
                    }
                    else
                    {
                        // 厳密判定を掛けられなかった候補です（比較モード・Mesh無し・頂点予算超過）。
                        builder.Append("  近似のみ");
                    }
                }
                else
                {
                    // 前面ヒット確定後の早期打ち切りで評価されなかった候補です。
                    builder.Append("  未評価");
                }

                builder.Append("  ").Append(
                    candidate.Target!=null?GetHierarchyPath(candidate.Target.transform):"<destroyed>");

                // 姿勢そのものを出します。距離が桁で狂うときは、ここのrelative（中心までの
                // カメラ相対ベクトル）とbasisの実効スケールが期待値と合っているかで、
                // 「姿勢解決が壊れている」のか「交差判定が壊れている」のかが即座に分かれます。
                builder.AppendLine().Append("      正本=").Append(candidate.PrecisionGuaranteed?"固定小数点":"Unity Transformフォールバック")
                    .Append("  relative=(").Append(candidate.Relative.x.ToString("G6"))
                    .Append(", ").Append(candidate.Relative.y.ToString("G6"))
                    .Append(", ").Append(candidate.Relative.z.ToString("G6"))
                    .Append(") |relative|=").Append(math.length(candidate.Relative).ToString("G6"));
                builder.AppendLine().Append("      basis実効スケール=(")
                    .Append(math.length(candidate.Basis.c0).ToString("G6")).Append(", ")
                    .Append(math.length(candidate.Basis.c1).ToString("G6")).Append(", ")
                    .Append(math.length(candidate.Basis.c2).ToString("G6")).Append(")")
                    .Append("  AABB min=(").Append(candidate.Minimum.x.ToString("G4"))
                    .Append(", ").Append(candidate.Minimum.y.ToString("G4"))
                    .Append(", ").Append(candidate.Minimum.z.ToString("G4"))
                    .Append(") max=(").Append(candidate.Maximum.x.ToString("G4"))
                    .Append(", ").Append(candidate.Maximum.y.ToString("G4"))
                    .Append(", ").Append(candidate.Maximum.z.ToString("G4")).Append(")");
            }

            if(Candidates.Count>shown)
            {
                builder.AppendLine().Append("  ... 他 ").Append(Candidates.Count-shown).Append("件");
            }

            Debug.Log(builder.ToString());
        }

        private static bool TryGetProbe(int candidateIndex,out Probe probe)
        {
            for(int i=0;i<Probes.Count;i++)
            {
                if(Probes[i].Index==candidateIndex)
                {
                    probe=Probes[i];
                    return true;
                }
            }

            probe=default;
            return false;
        }

        private static string DescribeDistance(double value)
        {
            if(!double.IsFinite(value))
            {
                return "-";
            }

            return OmniLengthFormat.Format(value,scientific:false);
        }

        private static string DescribeKind(SurfaceHitKind kind)
        {
            if(kind==SurfaceHitKind.FrontFace)
            {
                return "F";
            }

            if(kind==SurfaceHitKind.BackFace)
            {
                return "B";
            }

            return "~";
        }

        /// <remarks>
        /// 姿勢の解決には<see cref="RadialGlobalRenderSystem.TryResolveLogicalRenderPose"/>を
        /// 使います。<c>LogicalRenderPose.TryResolve</c>を直接呼ぶと
        /// <see cref="ILogicalRenderPoseProvider"/>（球のTMPラベルを画面へ向けるビルボード等）を
        /// 無視してしまい、実際に描画されている位置とは無関係な姿勢で交差判定することになります。
        /// 安全域外の巨大な球ではUnity Transformが中立化されているため、この不一致が
        /// カメラ直近（ナノメートル級）の見かけの候補を生み、Navigation Scaleを異常な極小値へ
        /// 引きずり込む不具合として実機で確認されました。実際の描画と同じ経路を使うことで
        /// 「見えているものに当たる」を保証します。
        /// </remarks>
        private static void CollectCandidates(
            SceneView sceneView,in LogicalPosition3 logicalCamera,in double3 direction)
        {
            Candidates.Clear();

            SceneViewLogicalRenderContext context=
                SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera);

            IReadOnlyList<Renderer> targets=RadialGlobalRenderSystem.Targets;
            for(int i=0;i<targets.Count;i++)
            {
                Renderer target=targets[i];
                if(target==null)
                {
                    continue;
                }

                if(!LogicalRenderProxyRegistry.TryGetLocalBounds(target,out Bounds localBounds))
                {
                    continue;
                }

                if(!RadialGlobalRenderSystem.TryResolveLogicalRenderPose(
                        target,sceneView.camera,in context,out LogicalRenderPose pose)||
                    !pose.TryGetRelative(logicalCamera,out double3 relative))
                {
                    continue;
                }

                double3x3 basis=pose.Basis;
                if(!OmniSurfaceRaycastMath.TryTransformLocalBounds(
                        basis,relative,localBounds,out double3 minimum,out double3 maximum))
                {
                    continue;
                }

                if(!OmniSurfaceRaycastMath.TryIntersectBounds(
                        double3.zero,direction,minimum,maximum,out double entry))
                {
                    continue;
                }

                Candidates.Add(new Candidate(
                    target,entry,relative,basis,pose.PrecisionGuaranteed,minimum,maximum));
            }
        }

        /// <remarks>
        /// <para>
        /// <b>前面ヒットを最優先し、無いときだけ背面ヒットへフォールバックします。</b>
        /// 画面中央Rayは意図的に背面も当てます（<see cref="OmniSurfaceRaycastMath.IsFrontFace"/>
        /// のdoc参照。中空巨大構造の内部からのナビゲーションが普通に想定されるためです）。
        /// しかし前面と背面を区別せず単純に最近接を採ると、カメラが小さな対象へ偶発的に
        /// 潜り込んだとき、URP Litがカリングして<b>画面には映っていない</b>内壁が、
        /// 画面には映っている遠方の意図した対象より優先されてしまう不具合が実機で
        /// 確認されました。前面（Rayがメッシュの外側から近づいている面）を最優先し、
        /// 前面が1つも見つからないときだけ背面へフォールバックすることで、
        /// 「見えているものに当たる」という設計原則（本クラスのdoc参照）と、
        /// 「中空構造の内部で他に何も無ければ内壁を掴む」という既存の想定シナリオを
        /// 両立させます。
        /// </para>
        /// <para>
        /// 早期打ち切りは前面ヒットが1つ見つかった場合に限ります。前面が未確定のうちは、
        /// より遠いAABB進入距離を持つ候補が最初の前面ヒットになり得るため打ち切れません。
        /// 頂点予算（<see cref="MaxVerticesPerFrame"/>）だけが歯止めになります。
        /// </para>
        /// </remarks>
        private static bool TryResolveNearest(
            in double3 direction,bool comparisonMode,bool record,out SurfaceHit hit)
        {
            hit=SurfaceHit.None;
            Probes.Clear();

            double bestFrontDistance=double.PositiveInfinity;
            double3 bestFrontNormal=double3.zero;
            GameObject bestFrontOwner=null;

            double bestBackDistance=double.PositiveInfinity;
            double3 bestBackNormal=double3.zero;
            GameObject bestBackOwner=null;

            double bestApproximateDistance=double.PositiveInfinity;
            GameObject bestApproximateOwner=null;

            int spentVertices=0;

            for(int i=0;i<Candidates.Count;i++)
            {
                Candidate candidate=Candidates[i];

                // 前面ヒットが見つかっていれば、それより手前から始まらない候補は前面でも
                // 背面でも上回れないので打ち切れます。前面が未確定のうちは、より遠い候補が
                // 最初の前面ヒットになる可能性があるため打ち切れません。
                if(double.IsFinite(bestFrontDistance)&&candidate.Entry>=bestFrontDistance)
                {
                    break;
                }

                if(TryGetTriangleBudget(
                        candidate,comparisonMode,spentVertices,
                        out Vector3[] vertices,out int[] triangles,out Vector3[] normals))
                {
                    spentVertices+=vertices.Length;
                    TryIntersectMesh(
                        direction,candidate,vertices,triangles,normals,
                        out double frontDistance,out double3 frontNormal,
                        out double backDistance,out double3 backNormal);

                    if(record)
                    {
                        Probes.Add(new Probe(i,frontDistance,backDistance,true));
                    }

                    if(frontDistance>0.0&&double.IsFinite(frontDistance)&&
                        frontDistance<bestFrontDistance)
                    {
                        bestFrontDistance=frontDistance;
                        bestFrontNormal=frontNormal;
                        bestFrontOwner=candidate.Target.gameObject;
                    }

                    if(backDistance>0.0&&double.IsFinite(backDistance)&&
                        backDistance<bestBackDistance)
                    {
                        bestBackDistance=backDistance;
                        bestBackNormal=backNormal;
                        bestBackOwner=candidate.Target.gameObject;
                    }
                }
                else
                {
                    // 厳密判定を掛けられない対象（比較モード・Mesh無し・頂点予算超過）は
                    // 論理AABBへの進入距離で代用します。除外はしません。足掛かりが消えると
                    // Navigation Scaleが不定になるためです。
                    double approximateDistance=candidate.Entry;
                    if(record)
                    {
                        Probes.Add(new Probe(
                            i,double.PositiveInfinity,double.PositiveInfinity,false));
                    }

                    if(approximateDistance>0.0&&double.IsFinite(approximateDistance)&&
                        approximateDistance<bestApproximateDistance)
                    {
                        bestApproximateDistance=approximateDistance;
                        bestApproximateOwner=candidate.Target.gameObject;
                    }
                }
            }

            if(bestFrontOwner!=null)
            {
                hit=new SurfaceHit(
                    bestFrontDistance,bestFrontNormal,true,GetHierarchyPath(bestFrontOwner.transform),
                    SurfaceHitKind.FrontFace,Candidates.Count,bestFrontOwner);
                return true;
            }

            if(bestBackOwner!=null)
            {
                hit=new SurfaceHit(
                    bestBackDistance,bestBackNormal,true,GetHierarchyPath(bestBackOwner.transform),
                    SurfaceHitKind.BackFace,Candidates.Count,bestBackOwner);
                return true;
            }

            if(bestApproximateOwner!=null)
            {
                hit=new SurfaceHit(
                    bestApproximateDistance,double3.zero,false,
                    GetHierarchyPath(bestApproximateOwner.transform),
                    SurfaceHitKind.Approximate,Candidates.Count,bestApproximateOwner);
                return true;
            }

            return false;
        }

        /// <summary>Hierarchyのフルパスを組み立てます。</summary>
        /// <remarks>
        /// <c>OmniValidator</c>・<c>RadialBaker</c>にも同名の同じ実装があります。
        /// 3か所目になるので共通化したくなりますが、それぞれ別アセンブリ内の
        /// <c>private static</c>で、共通化には置き場所の設計（<c>Helpers</c>の分類）が要ります。
        /// 今回の切り分けのスコープを超えるため、同じ形を踏襲するに留めます。
        /// </remarks>
        private static string GetHierarchyPath(Transform target)
        {
            string path=target.name;
            while(target.parent!=null)
            {
                target=target.parent;
                path=target.name+"/"+path;
            }

            return path;
        }

        /// <summary>
        /// この候補へ厳密な三角形判定を掛けてよいか判定し、掛けるなら頂点配列を返します。
        /// </summary>
        /// <remarks>
        /// 比較モードではワープ中心が視点と異なり、画面上の直線が論理空間では曲線になります。
        /// 厳密に交差を解いても「画面中央に見えているもの」とは一致しないので、
        /// 計算する意味がありません。
        /// </remarks>
        private static bool TryGetTriangleBudget(
            in Candidate candidate,bool comparisonMode,int spentVertices,
            out Vector3[] vertices,out int[] triangles,out Vector3[] normals)
        {
            vertices=null;
            triangles=null;
            normals=null;
            if(comparisonMode)
            {
                return false;
            }

            if(!TryGetMesh(candidate.Target,out Mesh mesh)||
                !OmniMeshDataCache.TryGetData(mesh,out vertices,out triangles,out normals))
            {
                return false;
            }

            if(vertices.Length>MaxVerticesPerObject||
                spentVertices+vertices.Length>MaxVerticesPerFrame)
            {
                vertices=null;
                triangles=null;
                normals=null;
                return false;
            }

            return true;
        }

        /// <remarks>
        /// 前面（Rayがメッシュの外側から近づいている面）と背面の最近接ヒットを、
        /// 三角形ループ1回でそれぞれ別々に求めます。前面/背面の判定は
        /// <see cref="OmniSurfaceRaycastMath.IsFrontFace"/>参照。法線配列が無い、または
        /// 頂点数と長さが一致しないメッシュ（<see cref="Mesh.normals"/>が空の場合がある）は
        /// 判別できないため、安全側（優先度の低い側）として背面扱いにします。
        /// </remarks>
        private static bool TryIntersectMesh(
            in double3 direction,in Candidate candidate,
            Vector3[] vertices,int[] triangles,Vector3[] normals,
            out double frontDistance,out double3 frontNormal,
            out double backDistance,out double3 backNormal)
        {
            frontDistance=double.PositiveInfinity;
            frontNormal=double3.zero;
            backDistance=double.PositiveInfinity;
            backNormal=double3.zero;
            bool hasNormals=normals!=null&&normals.Length==vertices.Length;
            bool found=false;

            for(int t=0;t+2<triangles.Length;t+=3)
            {
                int i0=triangles[t];
                int i1=triangles[t+1];
                int i2=triangles[t+2];
                if(i0<0||i1<0||i2<0||
                    i0>=vertices.Length||i1>=vertices.Length||i2>=vertices.Length)
                {
                    continue;
                }

                double3 a=OmniSurfaceRaycastMath.ToCameraRelative(
                    candidate.Basis,candidate.Relative,vertices[i0]);
                double3 b=OmniSurfaceRaycastMath.ToCameraRelative(
                    candidate.Basis,candidate.Relative,vertices[i1]);
                double3 c=OmniSurfaceRaycastMath.ToCameraRelative(
                    candidate.Basis,candidate.Relative,vertices[i2]);

                if(!OmniSurfaceRaycastMath.TryIntersectTriangle(
                        double3.zero,direction,a,b,c,
                        out double hitDistance,out double3 hitNormal))
                {
                    continue;
                }

                found=true;
                bool isFront=false;
                if(hasNormals)
                {
                    double3 na=OmniSurfaceRaycastMath.ToCameraRelativeDirection(
                        candidate.Basis,normals[i0]);
                    double3 nb=OmniSurfaceRaycastMath.ToCameraRelativeDirection(
                        candidate.Basis,normals[i1]);
                    double3 nc=OmniSurfaceRaycastMath.ToCameraRelativeDirection(
                        candidate.Basis,normals[i2]);
                    isFront=OmniSurfaceRaycastMath.IsFrontFace(direction,na,nb,nc);
                }

                if(isFront)
                {
                    if(hitDistance<frontDistance)
                    {
                        frontDistance=hitDistance;
                        frontNormal=hitNormal;
                    }
                }
                else
                {
                    if(hitDistance<backDistance)
                    {
                        backDistance=hitDistance;
                        backNormal=hitNormal;
                    }
                }
            }

            return found;
        }

        private static bool TryGetMesh(Renderer renderer,out Mesh mesh)
        {
            mesh=null;
            if(renderer==null)
            {
                return false;
            }

            if(renderer is SkinnedMeshRenderer skinned)
            {
                mesh=skinned.sharedMesh;
                return mesh!=null;
            }

            if(renderer.TryGetComponent(out MeshFilter filter))
            {
                mesh=filter.sharedMesh;
                return mesh!=null;
            }

            return false;
        }

        private static int CompareByEntry(Candidate left,Candidate right)
        {
            return left.Entry.CompareTo(right.Entry);
        }
    }
}
