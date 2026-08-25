using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewLogical;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自前の選択輪郭（<see cref="OmniSelectionOutline"/>）のテストです。
    /// <para>
    /// この機能の存在理由は「Unity標準のオレンジ輪郭が一定距離で消える」ことでした。
    /// したがって固定すべき性質は見た目ではなく、<b>クリップ面に依存しないこと</b>と
    /// <b>巨大・遠方でも形が潰れないこと</b>の2点です。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class OmniSelectionOutlineTests
    {
        private readonly List<GameObject> m_CreatedObjects = new();
        private readonly List<double3> m_Mapped = new();
        private readonly List<bool> m_Valid = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();
            MeshSilhouetteEdgeCache.Clear();
        }

        /// <summary>
        /// 論理 1e29 m にある直径 5e11 m の対象を、そこから 1e12 m 離れて見たとき、
        /// カメラ相対 double の頂点が対象の広がりを保つことを固定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 「巨大でも離れていれば形は計算できる」の成立条件が<b>カメラ相対の差分を
        /// double で作ること</b>であることを、このテストが表しています。絶対座標を
        /// float で持つと 1e29 m 地点の量子化幅は 1e21 m あり、直径 5e11 m の球は
        /// 全頂点が同一点へ潰れます（下の対照アサーション）。
        /// </para>
        /// <para>
        /// 逆に「カメラも 1e29 m 離れている」場合は double でも差分が潰れますが、
        /// そのとき対象は 5e-18 rad しか張らず1ピクセルにも満たないため、
        /// 輪郭として区別できないのが正しい状態です。
        /// </para>
        /// </remarks>
        [Test]
        public void CameraRelativeVertices_AtExtremeLogicalDistance_KeepObjectExtent()
        {
            const double objectX = 1.0e29;
            const double diameter = 5.0e11;
            const double viewingDistance = 1.0e12;

            GameObject target = CreateLogicalCube(new double3(objectX, 0.0, 0.0), diameter);

            // カメラ位置は固定小数点で足します。double で objectX + viewingDistance を計算すると
            // 1e29 の ulp（約1.8e13）に 1e12 が埋もれて objectX へ戻り、カメラが対象と同じ位置に
            // なってしまいます。この丸めこそ、このテストが防ごうとしている現象そのものです。
            LogicalPosition3 cameraPosition = CreateOffsetPosition(objectX, viewingDistance);

            Assert.That(
                OmniSelectionOutline.TryFillCameraRelativeVertices(
                    target, cameraPosition, RadialSettings.Default, false,
                    UnitCubeVertices(), m_Mapped, m_Valid),
                Is.True);

            double minX = double.MaxValue;
            double maxX = double.MinValue;
            for (int i = 0; i < m_Mapped.Count; i++)
            {
                Assert.That(m_Valid[i], Is.True, $"頂点 {i} が無効になりました。");
                Assert.That(math.all(math.isfinite(m_Mapped[i])), Is.True);
                minX = math.min(minX, m_Mapped[i].x);
                maxX = math.max(maxX, m_Mapped[i].x);
            }

            // カメラは +X 側にいるので、対象はカメラ相対で -X 方向に見えます。
            Assert.That(maxX - minX, Is.EqualTo(diameter).Within(diameter * 1.0e-6),
                "対象の広がりが失われています。カメラ相対doubleで組めていません。");
            Assert.That(
                math.abs((minX + maxX) * 0.5) , Is.EqualTo(viewingDistance)
                    .Within(viewingDistance * 1.0e-6));

            // 対照: 同じ量を絶対座標のfloatで持つと、半径ぶんの差が完全に消えます。
            Assert.That(
                (float)(objectX + (diameter * 0.5)), Is.EqualTo((float)(objectX - (diameter * 0.5))),
                "前提が変わりました。floatでも桁が残るならこのテストの意図を見直してください。");
        }

        /// <summary>
        /// far clip plane を大きく超える距離の点でも投影が成功することを固定します。
        /// </summary>
        /// <remarks>
        /// これが「距離無制限」の実体です。3Dの <c>Handles</c> で描くとカメラのクリップ面で
        /// 切られますが、GUI座標へ落とす経路は同次座標wだけを見てz範囲を見ません。
        /// </remarks>
        [Test]
        public void Projection_IgnoresFarClipPlane()
        {
            Camera camera = CreateCamera();
            var guiRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

            Assert.That(camera.farClipPlane, Is.EqualTo(10000f));
            Assert.That(
                OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                    camera, guiRect, new double3(0.0, 0.0, 1.0e12), out Vector2 gui,
                    out float depth),
                Is.True,
                "far clip plane の外側で投影が失敗しました。");

            Assert.That(gui.x, Is.EqualTo(400.0f).Within(0.5f));
            Assert.That(gui.y, Is.EqualTo(300.0f).Within(0.5f));
            Assert.That(depth, Is.EqualTo(1.0e12f).Within(1.0e6f));
        }

        [Test]
        public void Projection_RejectsPointsBehindCamera()
        {
            Camera camera = CreateCamera();
            var guiRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

            Assert.That(
                OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                    camera, guiRect, new double3(0.0, 0.0, -100.0), out Vector2 _, out float _),
                Is.False);
        }

        /// <summary>
        /// 対数表示の頂点が <see cref="RadialSettings.TryMap"/> の出力と一致することを固定します。
        /// </summary>
        /// <remarks>
        /// CPU側の輪郭とGPUの実描画は同じカーブを通らなければ重なりません。写像の呼び出しを
        /// 独自実装へ差し替えると静かにずれるため、ここで結び付けておきます。
        /// </remarks>
        [Test]
        public void RadialVertices_MatchCurveTryMap()
        {
            var curve = new RadialSettings(RadialMode.ThresholdLinearLog, 10.0, 10.0);
            GameObject target = CreateLogicalCube(new double3(1000.0, 0.0, 0.0), 2.0);
            LogicalPosition3 cameraPosition = CreatePosition(0.0, 0.0, 0.0);
            Vector3[] localVertices = UnitCubeVertices();

            Assert.That(
                OmniSelectionOutline.TryFillCameraRelativeVertices(
                    target, cameraPosition, curve, true, localVertices, m_Mapped, m_Valid),
                Is.True);

            for (int i = 0; i < localVertices.Length; i++)
            {
                var relative = new double3(
                    1000.0 + (localVertices[i].x * 2.0),
                    localVertices[i].y * 2.0,
                    localVertices[i].z * 2.0);
                Assert.That(curve.TryMap(relative, out double3 expected), Is.True);
                Assert.That(m_Valid[i], Is.True);
                Assert.That(m_Mapped[i].x, Is.EqualTo(expected.x).Within(1.0e-9));
                Assert.That(m_Mapped[i].y, Is.EqualTo(expected.y).Within(1.0e-9));
                Assert.That(m_Mapped[i].z, Is.EqualTo(expected.z).Within(1.0e-9));
            }
        }

        /// <summary>通常Transform対象でもGPU本体と独自輪郭が同じカメラ相対変換を使います。</summary>
        [Test]
        public void TransformOnly_RadialTransformAndOutlineUseSameCameraRelativeTransform()
        {
            var target=new GameObject("OmniSelectionOutlineTests TransformOnly");
            m_CreatedObjects.Add(target);
            target.transform.position=new Vector3(120.0f,30.0f,-4.0f);
            target.transform.rotation=Quaternion.Euler(10.0f,25.0f,40.0f);
            target.transform.localScale=new Vector3(2.0f,3.0f,4.0f);

            Assert.That(LogicalFloatOrigin.TryUnityToLogical(
                new double3(20.0,5.0,-1.0),out LogicalPosition3 cameraPosition),Is.True);
            Vector3[] vertices={new Vector3(0.25f,-0.5f,0.75f)};

            Assert.That(
                OmniSelectionOutline.TryFillCameraRelativeVertices(
                    target,cameraPosition,RadialSettings.Default,false,
                    vertices,m_Mapped,m_Valid),
                Is.True);
            Assert.That(
                RadialTransform.TryCreate(
                    cameraPosition,Vector3.zero,target.transform,out RadialTransform gpu),
                Is.True);

            double positionScale=System.Math.Pow(2.0,gpu.RelativePositionExponent);
            double basisScale=System.Math.Pow(2.0,gpu.BasisExponent);
            Vector3 local=vertices[0];
            var expected=new double3(
                gpu.RelativePositionMantissa.x*positionScale+
                    (gpu.BasisRow0.x*local.x+gpu.BasisRow0.y*local.y+
                     gpu.BasisRow0.z*local.z)*basisScale,
                gpu.RelativePositionMantissa.y*positionScale+
                    (gpu.BasisRow1.x*local.x+gpu.BasisRow1.y*local.y+
                     gpu.BasisRow1.z*local.z)*basisScale,
                gpu.RelativePositionMantissa.z*positionScale+
                    (gpu.BasisRow2.x*local.x+gpu.BasisRow2.y*local.y+
                     gpu.BasisRow2.z*local.z)*basisScale);

            Assert.That(m_Valid[0],Is.True);
            Assert.That(m_Mapped[0].x,Is.EqualTo(expected.x).Within(1.0e-5));
            Assert.That(m_Mapped[0].y,Is.EqualTo(expected.y).Within(1.0e-5));
            Assert.That(m_Mapped[0].z,Is.EqualTo(expected.z).Within(1.0e-5));
            Assert.That(target.GetComponent<LogicalTransform>(),Is.Null);
        }

        /// <summary>親を選択した場合は有効な子の通常MeshFilterも輪郭対象に含めます。</summary>
        [Test]
        public void GetSelectionMeshFilters_IncludesActiveTransformOnlyChild()
        {
            var parent=new GameObject("OmniSelectionOutlineTests Parent");
            m_CreatedObjects.Add(parent);
            var child=new GameObject("OmniSelectionOutlineTests Child");
            child.transform.SetParent(parent.transform,false);
            MeshFilter expected=child.AddComponent<MeshFilter>();
            var inactive=new GameObject("OmniSelectionOutlineTests InactiveChild");
            inactive.transform.SetParent(parent.transform,false);
            inactive.AddComponent<MeshFilter>();
            inactive.SetActive(false);

            MeshFilter[] filters=OmniSelectionOutline.GetSelectionMeshFilters(parent);

            Assert.That(filters,Has.Length.EqualTo(1));
            Assert.That(filters[0],Is.SameAs(expected));
            Assert.That(parent.GetComponent<LogicalTransform>(),Is.Null);
            Assert.That(child.GetComponent<LogicalTransform>(),Is.Null);
        }

        /// <summary>
        /// 辺トポロジーの抽出（<see cref="MeshSilhouetteEdgeCache"/>）の回帰です。
        /// </summary>
        [Test]
        public void MeshSilhouetteEdgeCache_GetOrCache()
        {
            {
                // 三角形2つが1辺を共有する四角形。辺は 3+3-1 = 5 本になります。
                Vector3[] vertices =
                {
                    new(0.0f, 0.0f, 0.0f),
                    new(1.0f, 0.0f, 0.0f),
                    new(1.0f, 1.0f, 0.0f),
                    new(0.0f, 1.0f, 0.0f),
                };
                int[] triangles = { 0, 1, 2, 0, 2, 3 };
                var mesh = new Mesh { vertices = vertices };
                mesh.triangles = triangles;

                SilhouetteEdge[] edges =
                    MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);
                Assert.That(edges.Length, Is.EqualTo(5));

                int shared = 0;
                for (int i = 0; i < edges.Length; i++)
                {
                    if (edges[i].TriangleB >= 0)
                    {
                        shared++;
                        // 共有辺は 0-2。両側の三角形が別であることまで見ます。
                        Assert.That(edges[i].VertexA, Is.EqualTo(0));
                        Assert.That(edges[i].VertexB, Is.EqualTo(2));
                        Assert.That(edges[i].TriangleA, Is.Not.EqualTo(edges[i].TriangleB));
                    }
                }

                Assert.That(shared, Is.EqualTo(1), "共有辺は1本だけのはずです。");
                Object.DestroyImmediate(mesh);
            }
            {
                // UV継ぎ目の再現。位置は同じでインデックスだけ別の頂点で辺を共有させます。
                // インデックスで同一視すると継ぎ目が境界辺（＝無条件に描く辺）になり、
                // 球の内側に偽の線が大量に出て「輪郭ではなくワイヤーフレーム」に見えます。
                Vector3[] vertices =
                {
                    new(0.0f, 0.0f, 0.0f),
                    new(1.0f, 0.0f, 0.0f),
                    new(1.0f, 1.0f, 0.0f),
                    new(0.0f, 0.0f, 0.0f),   // 頂点0の複製（継ぎ目）
                    new(1.0f, 1.0f, 0.0f),   // 頂点2の複製（継ぎ目）
                    new(0.0f, 1.0f, 0.0f),
                };
                int[] triangles = { 0, 1, 2, 3, 4, 5 };
                var mesh = new Mesh { vertices = vertices };
                mesh.triangles = triangles;

                SilhouetteEdge[] edges =
                    MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);

                int boundary = 0;
                int shared = 0;
                for (int i = 0; i < edges.Length; i++)
                {
                    if (edges[i].TriangleB < 0)
                    {
                        boundary++;
                    }
                    else
                    {
                        shared++;
                    }
                }

                Assert.That(shared, Is.EqualTo(1),
                    "位置が同じ継ぎ目の辺が共有辺として認識されていません。");
                Assert.That(boundary, Is.EqualTo(4), "外周4辺だけが境界辺のはずです。");
                Object.DestroyImmediate(mesh);
            }
            {
                // 同じMeshを2回問い合わせたら同じ配列が返る（キャッシュが効いている）。
                Vector3[] vertices = UnitCubeVertices();
                int[] triangles = { 0, 1, 2 };
                var mesh = new Mesh { vertices = vertices };
                mesh.triangles = triangles;

                SilhouetteEdge[] first =
                    MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);
                SilhouetteEdge[] second =
                    MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);
                Assert.That(second, Is.SameAs(first));
                Object.DestroyImmediate(mesh);
            }
            {
                // nullは空配列。呼び出し側でnullチェックを重ねなくて済むようにします。
                Assert.That(MeshSilhouetteEdgeCache.GetOrCache(null, null, null), Is.Empty);
            }
        }

        /// <summary>
        /// 閉じたメッシュ（Unity標準のSphere）に境界辺が1本も無いことを固定します。
        /// </summary>
        /// <remarks>
        /// これが崩れると、境界辺は無条件に描かれる規則のせいで内側に線が大量に出ます。
        /// 実測では Unity の Sphere（515頂点・768三角形）で偽の境界辺が252本生まれ、
        /// 本来のシルエット35本を埋もれさせていました。
        /// </remarks>
        [Test]
        public void MeshSilhouetteEdgeCache_ClosedMesh_HasNoBoundaryEdges()
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_CreatedObjects.Add(sphere);

            Mesh mesh = sphere.GetComponent<MeshFilter>().sharedMesh;
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;

            SilhouetteEdge[] edges = MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);

            int boundary = 0;
            for (int i = 0; i < edges.Length; i++)
            {
                if (edges[i].TriangleB < 0)
                {
                    boundary++;
                }
            }

            Assert.That(boundary, Is.EqualTo(0),
                $"閉じた球に境界辺が {boundary} 本あります（UV継ぎ目が溶接されていません）。");

            // 溶接後の辺数はオイラーの多面体定理どおり 3F/2 になります。
            Assert.That(edges.Length, Is.EqualTo(triangles.Length / 2));
        }

        /// <summary>
        /// 環境設定の選択色が「アルファ0」でも、線として見える色になることを固定します。
        /// </summary>
        /// <remarks>
        /// <c>SceneView.selectedOutlineColor</c> の既定値は <c>RGBA(1, 0.4, 0, 0)</c> です。
        /// アルファは Unity 内部では輪郭の内側を塗る不透明度として使われ、線は不透明に
        /// 描かれます。これを線色へそのまま渡すと完全に透明になり、投影も辺の抽出も
        /// 正しく動いているのに 1 ピクセルも表示されません（実際にこの状態になりました）。
        /// </remarks>
        [Test]
        public void ResolveOutlineColor()
        {
            {
                // Unity既定（アルファ0）。色相は保ったまま不透明にする。
                Color resolved = OmniSelectionOutline.ResolveOutlineColor(
                    new Color(1.0f, 0.4f, 0.0f, 0.0f));
                Assert.That(resolved.a, Is.EqualTo(1.0f));
                Assert.That(resolved.r, Is.EqualTo(1.0f));
                Assert.That(resolved.g, Is.EqualTo(0.4f));
                Assert.That(resolved.b, Is.EqualTo(0.0f));
            }
            {
                // ユーザーが不透明度を設定していればそれを尊重する。
                Color resolved = OmniSelectionOutline.ResolveOutlineColor(
                    new Color(0.2f, 0.6f, 1.0f, 0.5f));
                Assert.That(resolved.a, Is.EqualTo(0.5f));
                Assert.That(resolved.r, Is.EqualTo(0.2f));
            }
            {
                // 色が実質未設定なら既定のオレンジへ落とす（黒い線は背景に溶けるため）。
                Color resolved = OmniSelectionOutline.ResolveOutlineColor(
                    new Color(0.0f, 0.0f, 0.0f, 0.0f));
                Assert.That(resolved.a, Is.EqualTo(1.0f));
                Assert.That(resolved.r, Is.GreaterThan(0.0f));
            }
        }

        /// <summary>
        /// Unity標準アウトラインの抑制条件が、対数だけでなく標準（Perspective）でも
        /// 有効になることを固定します。
        /// </summary>
        [Test]
        public void ShouldSuppressSelectionOutline()
        {
            {
                // Perspective は標準モードでも抑制する（自前輪郭と二重にしないため）。
                Camera camera = CreateCamera();
                Assert.That(
                    SceneViewLogicalViewportController.ShouldSuppressSelectionOutline(camera),
                    Is.True);
            }
            {
                // Orthographic も自前輪郭を描くため、Unity標準は二重表示を避けて抑制する。
                Camera camera = CreateCamera();
                camera.orthographic = true;
                Assert.That(
                    SceneViewLogicalViewportController.ShouldSuppressSelectionOutline(camera),
                    Is.True);
            }
            {
                Assert.That(
                    SceneViewLogicalViewportController.ShouldSuppressSelectionOutline(
                        (Camera)null),
                    Is.False);
            }
        }

        /// <summary>
        /// TextMeshProのラベル（実体側の<c>SphereLabelBillboard</c>付き）は輪郭描画から除外され、
        /// 通常のメッシュは除外されないことを固定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// TextMeshProのメッシュは文字ごとに独立した四角ポリゴンで頂点を共有しないため、
        /// 境界辺の判定（隣接三角形が1つしかない辺は輪郭）が全文字の全辺に当たり、
        /// 文字数ぶんのバラバラな四角として描かれてしまいます（実機確認で判明）。
        /// </para>
        /// <para>
        /// 実体の<c>SphereLabelBillboard</c>は<c>Assets/Scripts/</c>（既定Assembly-CSharp）側の
        /// 型で、asmdef側の本テストアセンブリからは参照できません。
        /// <see cref="OmniSelectionOutline.ShouldSkipTarget"/>自体も型名の文字列一致だけで
        /// 判定する設計（コンパイル時依存を作らない）なので、ここではテストアセンブリ内に
        /// 同名のダミー型を定義して同じ判定を検証します。
        /// </para>
        /// </remarks>
        [Test]
        public void ShouldSkipTarget()
        {
            {
                var gameObject = new GameObject("OmniSelectionOutlineTests Label");
                m_CreatedObjects.Add(gameObject);
                gameObject.AddComponent<SphereLabelBillboard>();
                MeshFilter filter = gameObject.AddComponent<MeshFilter>();

                Assert.That(OmniSelectionOutline.ShouldSkipTarget(filter), Is.True);
            }
            {
                var gameObject = new GameObject("OmniSelectionOutlineTests NormalMesh");
                m_CreatedObjects.Add(gameObject);
                MeshFilter filter = gameObject.AddComponent<MeshFilter>();

                Assert.That(OmniSelectionOutline.ShouldSkipTarget(filter), Is.False);
            }
            {
                Assert.That(OmniSelectionOutline.ShouldSkipTarget(null), Is.False);
            }
        }

        // ── ヘルパー ──────────────────────────────────────────────────────

        private Camera CreateCamera()
        {
            var gameObject = new GameObject("OmniSelectionOutlineTests Camera");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = Vector3.zero;
            gameObject.transform.rotation = Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 60.0f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 10000.0f;
            camera.aspect = 800.0f / 600.0f;
            return camera;
        }

        private GameObject CreateLogicalCube(double3 worldPosition, double uniformScale)
        {
            var gameObject = new GameObject("OmniSelectionOutlineTests Cube");
            m_CreatedObjects.Add(gameObject);

            LogicalTransform logical = gameObject.AddComponent<LogicalTransform>();
            Assert.That(LogicalVector3.TryFromDouble3(worldPosition, out LogicalVector3 position), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(uniformScale, out LogicalScalar scale), Is.True);
            Assert.That(
                logical.SetWorldLogicalExact(
                    new LogicalPosition3(position),
                    LogicalQuaternion.Identity,
                    new LogicalVector3(scale, scale, scale)),
                Is.True);
            return gameObject;
        }

        /// <summary>1辺1の立方体の頂点（±0.5）です。スケールを掛ければ直径になります。</summary>
        private static Vector3[] UnitCubeVertices()
        {
            return new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, 0.5f, -0.5f),
                new Vector3(-0.5f, 0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, 0.5f, 0.5f),
                new Vector3(-0.5f, 0.5f, 0.5f),
            };
        }

        /// <summary>X座標だけ、固定小数点のまま <paramref name="offset"/> だけずらした位置を作ります。</summary>
        private static LogicalPosition3 CreateOffsetPosition(double baseX, double offset)
        {
            Assert.That(LogicalScalar.TryFromDouble(baseX, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(offset, out LogicalScalar sOffset), Is.True);
            Assert.That(LogicalScalar.TryAdd(sx, sOffset, out LogicalScalar sum), Is.True);
            return new LogicalPosition3(
                new LogicalVector3(sum, LogicalScalar.Zero, LogicalScalar.Zero));
        }

        private static LogicalPosition3 CreatePosition(double x, double y, double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z, out LogicalScalar sz), Is.True);
            return new LogicalPosition3(new LogicalVector3(sx, sy, sz));
        }
    }

    /// <summary>
    /// <c>Assets/Scripts/SphereLabelBillboard.cs</c>（既定Assembly-CSharp側、本テスト
    /// アセンブリからは参照できない）と同じクラス名だけを持つダミーです。
    /// <see cref="OmniSelectionOutline.ShouldSkipTarget"/>は型名の文字列一致だけで
    /// 判定するため、これで実体と同じ判定結果を再現できます。
    /// </summary>
    internal sealed class SphereLabelBillboard : MonoBehaviour
    {
    }
}
