using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using UnityEditor.PackageManager;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <b>インストール済みパッケージ</b>に対して事実を主張するテストです。自分のコードではなく
    /// 上流（URP / ShaderGraph）を検査します。
    /// <para>
    /// マクロ乗っ取り方式は、上流の関数名・引数個数・呼び出し経路という 3 つの前提の上に
    /// 成り立っています。これらは Unity のバージョンアップで黙って変わり得ますが、変わっても
    /// <b>コンパイルは通ってしまい、ワープだけが静かに壊れます</b>。それを検出するのが
    /// このテストの唯一の役目です。
    /// </para>
    /// <para>
    /// 失敗したら URP のソースを読み、<see cref="RadialPipelineProfile"/> と
    /// <c>RadialVertexInject.hlsl</c> を新しい経路に合わせて更新してください。
    /// </para>
    /// </summary>
    [TestFixture]
    public class UpstreamContractTests
    {
        private const string Core = "Packages/com.unity.render-pipelines.core/";
        private const string Urp = "Packages/com.unity.render-pipelines.universal/";

        private static string Read(string logicalPath)
        {
            string full = Path.GetFullPath(logicalPath);
            Assert.IsTrue(File.Exists(full),
                $"上流ファイルが見つかりません: {logicalPath}\n{VersionNote()}");
            return File.ReadAllText(full);
        }

        private static string VersionNote()
        {
            PackageInfo info = PackageInfo.FindForAssetPath(Urp + "package.json");
            return info != null
                ? $"解決済み URP バージョン: {info.version} ({info.resolvedPath})"
                : "URP パッケージ情報を取得できませんでした。";
        }

        /// <summary>
        /// RadialGlobalLit の PBR ライティングが、Logical有効時にMappedラスタ座標を使わず、
        /// 物理world位置・Logical法線・Logical視線方向を使う契約を検査します。
        /// 対数投影を変えても球の明暗境界・ハイライトをUnity標準へ一致させる回帰テストです。
        /// </summary>
        [Test]
        public void RadialGlobalLit_SeparatesRasterAndPhysicalLightingSpaces()
        {
            const string shaderPath = "Assets/Developer/Verification/Core/Shaders/RadialGlobalLit.shader";
            string shader = ReadProjectFile(shaderPath);

            StringAssert.Contains("if (OmniRadialUsesLogicalTransform())", shader,
                "LogicalなRadial描画へ切り替える分岐がありません。");
            StringAssert.Contains("OmniRadialObjectToCameraRelative(positionOS);", shader,
                "頂点がobjectMapped-eyeMappedのcamera-relative座標へ変換されていません。");
            StringAssert.Contains("float3 mappedPosition =", shader,
                "camera-relativeなラスタ専用座標が物理world座標から分離されていません。");
            StringAssert.Contains("OmniRadialCameraRelativeToHClip(mappedPosition);", shader,
                "camera-relative座標が回転のみView変換とProjectionを通っていません。");
            StringAssert.Contains("inputData.positionWS = input.trueWS;", shader,
                "PBR ライティングの位置へ元の物理world座標を渡していません。");
            StringAssert.Contains("float3 logicalViewDirectionWS : TEXCOORD6;", shader,
                "物理ライティング用の論理視線方向varyingがありません。");
            StringAssert.Contains("OmniGetLogicalViewDirection(positionOS)", shader,
                "論理視線方向がMapped positionWSから導出されてはいけません。");
            StringAssert.Contains("inputData.viewDirectionWS = normalize(input.logicalViewDirectionWS);", shader,
                "PBR ライティングの視線方向が論理空間のvaryingを使っていません。");
            StringAssert.DoesNotContain("inputData.positionWS = input.positionWS;", shader,
                "Mapped raster座標をPBRライティング位置へ渡してはいけません。");
            StringAssert.Contains("inputData.shadowCoord = TransformWorldToShadowCoord(input.trueWS);", shader,
                "非ワープのShadowCaster契約に必要な物理world影座標が失われています。");
            StringAssert.Contains("out float outputDepth : SV_Depth", shader,
                "非線形Radial深度をフラグメント単位で出力する契約がありません。");
            StringAssert.Contains("OmniRadialResolveFragmentDepth(", shader,
                "表示パスが共通のフラグメント深度補正を使用していません。");
        }

        [Test]
        public void RadialPickingPass_UsesTheSameNonlinearFragmentDepthAsVisibleRendering()
        {
            string picking = ReadProjectFile(
                "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl");

            StringAssert.Contains("out float depth : SV_Depth", picking,
                "Picking Passがフラグメント深度を出力していません。");
            Assert.That(
                Regex.Matches(
                    picking,
                    @"depth\s*=\s*OMNI_PICKING_FRAGMENT_DEPTH\s*\(").Count,
                Is.EqualTo(2),
                "PickingとSceneSelectionの両方が表示と同じ深度補正を使う必要があります。");
            StringAssert.Contains("#define OMNI_PICKING_FRAGMENT_DEPTH(position, raster) OmniRadialResolveFragmentDepth(position, raster)",picking,
                "通常深度と明示的Conservativeの双方を同じCore入口へ接続すること。");
            StringAssert.Contains("color = unity_SelectionID;", picking,
                "Entities Graphics Pickingはunity_EntityIdからEntityごとのselection IDを返す必要があります。");
        }

        [Test]
        public void RadialVertexHooks_UsesCameraRelativeWarpContract()
        {
            string text = ReadProjectFile("Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl");

            StringAssert.Contains("if (!OmniRadialUsesAnyTransform())", text,
                "precise Logical/shared Unity変換を作れない場合のnative縮退分岐がありません。");
            StringAssert.Contains("OmniRadialObjectMappedRelativeFromSample(positionOS, sample) -", text,
                "保存済み頂点sampleからmapped相対値が作られていません。");
            StringAssert.Contains("OmniRadialEyeSample().mappedRelative", text,
                "mapped相対値からeyeのmapped値を引いていません。");
            StringAssert.Contains("o.positionWS = cameraRelative;", text,
                "ラスタ入力のpositionWSがcamera-relative mapped座標になっていません。");
            StringAssert.Contains("OmniGetLogicalVertexNormalInputs", text,
                "物理ライティング用の論理法線/TBN入口がありません。");
            StringAssert.Contains("OmniGetLogicalViewDirection", text,
                "物理ライティング用の論理視線方向入口がありません。");
            StringAssert.Contains("OmniRadialObjectToLogicalViewDirection", text,
                "論理視線がMapped位置から導出されない共通helperへ接続されていません。");
            StringAssert.Contains("o.positionVS = OmniRadialCameraRelativeToView(cameraRelative);", text,
                "camera-relative座標が回転のみView変換を通っていません。");
            StringAssert.Contains("o.positionCS = OmniRadialCameraRelativeToHClip(cameraRelative);", text,
                "camera-relative座標がProjectionへ渡されていません。");
            StringAssert.Contains("OMNI_RADIAL_SHADERGRAPH_PATH", text,
                "ShaderGraph の二重ワープ防止分岐がありません。");
            StringAssert.Contains("OmniWarpWorldToHClip", text,
                "ShaderGraph のcamera-relative mapped positionWSを再投影する共通経路がありません。");
        }

        [Test]
        public void RadialVertexHooks_GenericNormalInputsUsePhysicalBasis()
        {
            string text = ReadProjectFile("Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl");
            Match oneArgument = Regex.Match(
                text,
                @"VertexNormalInputs\s+OmniGetVertexNormalInputs\(float3 normalOS\)\s*\{(?<body>.*?)\}",
                RegexOptions.Singleline);
            Match twoArguments = Regex.Match(
                text,
                @"VertexNormalInputs\s+OmniGetVertexNormalInputs\(float3 normalOS, float4 tangentOS\)\s*\{(?<body>.*?)\}",
                RegexOptions.Singleline);
            Match mapped = Regex.Match(
                text,
                @"VertexNormalInputs\s+OmniGetMappedVertexNormalInputs\(float3 normalOS, float4 tangentOS\)\s*\{(?<body>.*?)\}",
                RegexOptions.Singleline);

            Assert.IsTrue(oneArgument.Success, "汎用1引数のPhysical法線入口が見つかりません。");
            Assert.IsTrue(twoArguments.Success, "汎用2引数のPhysical TBN入口が見つかりません。");
            Assert.IsTrue(mapped.Success, "診断用Mapped TBN入口が見つかりません。");
            StringAssert.Contains("OmniGetLogicalVertexNormalInputs(normalOS)", oneArgument.Groups["body"].Value,
                "汎用法線入口はLogical/Physical基底へ接続してください。");
            StringAssert.Contains("OmniGetLogicalVertexNormalInputs(normalOS, tangentOS)", twoArguments.Groups["body"].Value,
                "汎用TBN入口はLogical/Physical基底へ接続してください。");
            StringAssert.DoesNotContain("RadialApplyJacobian", oneArgument.Groups["body"].Value,
                "PBRの汎用法線入口へJacobianを戻してはいけません。");
            StringAssert.DoesNotContain("RadialApplyJacobian", twoArguments.Groups["body"].Value,
                "PBRの汎用TBN入口へJacobianを戻してはいけません。");
            StringAssert.Contains("RadialApplyJacobian", ExtractMethodBody(text, "OmniGetMappedVertexNormalInputs", "VertexNormalInputs "),
                "Jacobian版は診断用Mapped入口として明示的に残してください。");
        }
        /// <summary>
        /// Scene View比較表示がCPU頂点生成へ戻らず、WireframeはGPU即時描画、
        /// Shadingは両側ともURPの通常描画経路を使う契約を検査します。
        /// </summary>
        /// <remarks>
        /// Shadingを <c>Material.SetPass</c> ＋ <c>Graphics.DrawMeshNow</c> で描くと、URPの
        /// ライト定数（<c>_MainLightPosition</c>、<c>UnityPerDraw</c>の環境光SH、Forward+の
        /// クラスタバッファ、ライト関連キーワード）がどれも束縛されないため必ず真っ黒になります。
        /// シーンのライトを増やしても直らない種類の不具合なので、経路そのものを契約で固定します。
        /// </remarks>
        [Test]
        public void SceneViewComparison_UsesGpuForWireframeAndShading()
        {
            string text = ReadProjectFile(
                "Assets/Omni/Core/Editor/Overlay/Logical/LinearReferenceMeshRenderer.cs");
            string wireShader = ReadProjectFile(
                "Assets/Omni/Core/Editor/Sharders/RadialWireDebug.shader");
            string connectionShader = ReadProjectFile(
                "Assets/Omni/Core/Editor/Sharders/RadialConnectionWireDebug.shader");

            StringAssert.Contains("DrawWireframeGpu", text,
                "WireframeがGPU描画経路から外れています。");
            StringAssert.Contains("Graphics.DrawMeshNow(mesh, Matrix4x4.identity)", text,
                "比較メッシュがLogical packet用のidentity行列で描画されていません。");
            StringAssert.Contains("GL.wireframe = true", text,
                "WireframeがGPUラスタライザ経路を使っていません。");
            StringAssert.Contains("TryCreateComparisonDrawPacket", text,
                "Wireframe/接続線がShadingと同じcamera-relative packetを構築していません。");
            StringAssert.Contains("WriteComparisonDrawPacket", text,
                "比較用Logical packetがShaderへ書かれていません。");
            StringAssert.DoesNotContain("Graphics.DrawMeshNow(mesh, target.LocalToWorld", text,
                "巨大な絶対float localToWorldをWireframeへ直接渡してはいけません。");
            StringAssert.DoesNotContain("_WarpCamPos", wireShader,
                "Wireframe Shaderへ絶対floatのwarp camera位置を戻してはいけません。");
            StringAssert.DoesNotContain("_ObjectToWorld", connectionShader,
                "接続線Shaderへ絶対float object-to-world行列を戻してはいけません。");
            StringAssert.Contains("_ComparisonTransformRelative", wireShader,
                "Wireframe ShaderがLogical相対位置packetを受け取っていません。");
            StringAssert.Contains("RadialAddExponentVectors", wireShader,
                "Wireframe Shaderが仮数・指数のまま対象位置を合成していません。");
            StringAssert.Contains("_StandardTransformRelative", connectionShader,
                "接続線のStandard端点がLogical相対packetを使っていません。");
            StringAssert.Contains("_RadialTransformRelative", connectionShader,
                "接続線のRadial端点がLogical相対packetを使っていません。");
            StringAssert.Contains("_ComparisonEyeRelative.w < -0.5f", wireShader,
                "Radial Wireframeが比較中の物理Scene View視点を保持していません。");
            StringAssert.Contains("eyeRelative.w < -0.5f", connectionShader,
                "対応線が比較中の物理Scene View視点を保持していません。");
            StringAssert.Contains("EnsureStandardProxy(target, warpCamera, sceneView);", text,
                "Standard ShadingがURPの通常描画経路（プロキシ）から外れています。");
            StringAssert.DoesNotContain("GetOrCreateRadialPreviewMaterial", text,
                "Radial Litの即時プレビューマテリアル経路が残っています。");
            StringAssert.DoesNotContain("GetOrCreateProxyMaterial", text,
                "Standard Shadingが元マテリアルではなくURP/Litのコピー材へ戻っています。");
            StringAssert.DoesNotContain("DrawShadingImmediate", text,
                "ShadingがGraphics.DrawMeshNowの即時描画へ戻っています（必ず黒化します）。");

            // Standardプロキシは元マテリアルのまま置き、Scene View自己中心の
            // Radial packetと収集除外を必ず対で使う。絶対floatの恒等表示へ戻すと
            // 巨大・超遠方の変形前表示が安全域外になり、比較が成立しなくなる。
            StringAssert.Contains("renderer.sharedMaterials = sourceMaterials;", text,
                "Standardプロキシが元マテリアルをそのまま使っていません。");
            StringAssert.Contains(
                "TryCreateCameraRelativeWarpParameters", text,
                "StandardプロキシがScene View Eye基準のcamera-relative frameを作っていません。");
            StringAssert.Contains(
                "identity: side == MeshSide.Standard", text,
                "Standard Wireframeが物理位置P-Eの恒等表示になっていません。");
            // 変形前の表示は、目を中心に距離だけを縮める。目から出る向きは変わらないので、画面上の形と位置は同じ。
            // 恒等にすると、描画の間の遠い側より遠い変形前が切り取られる。
            string standardProxyFrame = TestSourceText.Slice(text,
                "private static bool TryCreateStandardProxyPacketFrame(",
                "private static bool ProxyMaterialsEqual(");
            StringAssert.Contains("RadialWarpSource.SelfCentered(", standardProxyFrame,
                "Standard Shadingが、Scene Viewの目を中心にしていません。");
            StringAssert.Contains("identity: false", standardProxyFrame,
                "Standard Shadingが恒等表示へ戻っています（遠い変形前が切り取られます）。");
            StringAssert.DoesNotContain("identity: true", standardProxyFrame);
            StringAssert.Contains(
                "TryCreateCameraScopedRadialTransform", text,
                "StandardプロキシがLogical姿勢をcamera-relative packetへ変換していません。");
            StringAssert.DoesNotContain(
                "RadialGlobalRenderSystem.WriteIdentityWarpParameters", text,
                "Standardプロキシを絶対floatの恒等表示へ戻してはいけません。");
            StringAssert.Contains("RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);", text,
                "Standardプロキシをワープ対象の収集から除外していません。");

            // 実物の隠蔽は、Scene Viewの階層（SceneVisibilityManager）へ永続状態を書く旧方式
            // （SyncSceneViewHiding。cde6a036で撤廃）ではなく、カメラ単位の抑止で行う。旧方式へ戻すと
            // 隠蔽がGame Viewへ漏れ、階層に状態が残る。「両方Noneでも実物が復活しない」というふるまいは、
            // 描画で確かめるLogDepthSceneViewTests.Demo_ReferenceCameraComparison_BothNoneHidesLegacy*が守る。
            StringAssert.DoesNotContain("SyncSceneViewHiding", text,
                "実物の隠蔽が、階層へ永続状態を書く旧方式へ戻っています。");

            int shadingBlock = text.IndexOf(
                "case OmniMeshDisplayMode.Shading:", StringComparison.Ordinal);
            Assert.GreaterOrEqual(shadingBlock, 0,
                "Shading描画ケースが見つかりません。");
            int shadingBlockEnd = text.IndexOf(
                "private static void DrawWireframeGpu(", shadingBlock, StringComparison.Ordinal);
            Assert.Greater(shadingBlockEnd, shadingBlock,
                "Shading描画ケースの終端が見つかりません。");
            string shadingCase = text.Substring(shadingBlock, shadingBlockEnd - shadingBlock);
            StringAssert.DoesNotContain("SetPass", shadingCase,
                "Shadingケースが即時描画を再実行しています（ライト定数が無く黒化します）。");
        }

        /// <summary>
        /// 全Radial Cameraの描画入口がUnity標準のcullingMatrixへ統一されていることを検査します。
        /// </summary>
        /// <remarks>
        /// ワープ後の描画位置を包む保守BoundsをRendererへ適用する設計では、Owner、SelfCentered、
        /// Observer、論理Scene ViewのいずれもCamera.cullingMatrixを独自行列へ差し替えません。
        /// 旧行列構築関数は診断・数学回帰の純粋関数として残せますが、実描画の入口から呼ばれると
        /// Unityのnear/farと投影行列が食い違い、GUIViewのフラスタム警告を再発させます。
        /// </remarks>
        [Test]
        public void RadialRenderEntrypoint_DoesNotCallLegacyCullingMatrixWriters()
        {
            string source = ReadProjectFile(
                "Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs");
            string entrypoint = ExtractMethodBody(source, "OnBeginCameraRenderingCore");
            string executable = StripCommentsAndStringLiterals(entrypoint);

            StringAssert.Contains(
                "ResetStandardCullingMatrix(camera)",
                executable,
                "描画入口で前回の独自cullingMatrixをUnity標準状態へ戻していません。");

            string[] legacyWriters =
            {
                "UpdateCullingMatrix(",
                "UpdateObserverCullingMatrix(",
                "ApplyFailOpenCullingMatrix(",
                "BuildRadialCullingMatrix(",
                "RadialObserverCulling.TryBuildCullingMatrix(",
                "RadialObserverCulling.BuildFailOpenCullingMatrix("
            };
            foreach (string legacyWriter in legacyWriters)
            {
                StringAssert.DoesNotContain(
                    legacyWriter,
                    executable,
                    $"実描画入口が旧cullingMatrix writer {legacyWriter} を呼んでいます。" +
                    "保守BoundsとUnity標準カリングの経路へ統一してください。");
            }

            Assert.That(
                Regex.IsMatch(executable, @"\bcamera\s*\.\s*cullingMatrix\s*="),
                Is.False,
                "実描画入口でCamera.cullingMatrixを直接代入しています。" +
                "行列構築関数は診断・互換テスト専用に留めてください。");
        }

        /// <summary>
        /// 診断・互換用に残す<see cref="RadialObserverCulling.TryBuildCullingMatrix"/>が、
        /// 視錐台を包む球と三角不等式による安全な上限を使う設計になっている契約です。
        /// </summary>
        /// <remarks>
        /// 旧実装はコーナーごとに「driverからの距離」を個別に逆写像しており、描画カメラが
        /// driverから大きく離れる場合（Scene Viewの通常の使い方）にシーン全体を誤って
        /// カリングする不具合が実測で確認された。三角不等式ベースの設計は描画カメラと
        /// driverの位置関係に依存せず数学的に安全（詳細はTryBuildCullingMatrixのremarks参照）。
        /// </remarks>
        [Test]
        public void RadialObserverCulling_UsesTriangleInequalityBound()
        {
            string text = ReadProjectFile(
                "Assets/Omni/Core/Runtime/Render/RadialObserverCulling.cs");

            StringAssert.Contains(
                "TryComputeFrustumBoundingSphere(",
                text,
                "視錐台を包む球の計算が見つかりません。");
            StringAssert.Contains(
                "float maxRealDistanceInFrustum = distDriverToSphere + sphereRadius;",
                text,
                "三角不等式による安全な上限（球の中心とdriverの距離＋半径）が見つかりません。");
        }

        private static string ReadProjectFile(string logicalPath)
        {
            string full = Path.GetFullPath(logicalPath);
            Assert.IsTrue(File.Exists(full), $"プロジェクトファイルが見つかりません: {logicalPath}");
            return File.ReadAllText(full);
        }

        /// <summary>
        /// 指定したprivateメソッドの本体だけを取り出します。上流契約テストでは、診断用の
        /// 旧実装がファイル内に残っていても、実描画入口から到達しないことだけを検証します。
        /// </summary>
        private static string ExtractMethodBody(string source, string methodName, string signaturePrefix = "private static void ")
        {
            int signature = source.IndexOf(
                signaturePrefix + methodName,
                StringComparison.Ordinal);
            Assert.GreaterOrEqual(signature, 0, $"{methodName} が見つかりません。");

            int openingBrace = source.IndexOf('{', signature);
            Assert.GreaterOrEqual(openingBrace, 0, $"{methodName} の開始波括弧が見つかりません。");

            int depth = 0;
            for (int index = openingBrace; index < source.Length; index++)
            {
                char current = source[index];
                if (current == '{')
                {
                    depth++;
                }
                else if (current == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return source.Substring(openingBrace + 1, index - openingBrace - 1);
                    }
                }
            }

            Assert.Fail($"{methodName} の終端波括弧が見つかりません。");
            return string.Empty;
        }

        /// <summary>
        /// 実行コードだけを検査するため、コメントと通常文字列を除去します。
        /// Radialの旧経路名を説明コメントに残しても、実描画への再導入を見逃さないための
        /// 最小限のソース正規化です。
        /// </summary>
        private static string StripCommentsAndStringLiterals(string source)
        {
            string withoutBlockComments = Regex.Replace(
                source,
                @"/\*.*?\*/",
                string.Empty,
                RegexOptions.Singleline);
            string withoutLineComments = Regex.Replace(
                withoutBlockComments,
                @"//[^\r\n]*",
                string.Empty);
            return Regex.Replace(
                withoutLineComments,
                "\"(?:\\\\.|[^\"\\\\])*\"",
                string.Empty);
        }

        [Test]
        public void CoreHlsl_DefinesGuardMacro()
        {
            string text = Read(Urp + "ShaderLibrary/Core.hlsl");
            StringAssert.Contains("#define " + RadialPipelineProfile.Universal.GuardMacro, text,
                "Core.hlsl がガードマクロを定義しなくなりました。挿入位置の判定根拠が失われます。\n" +
                VersionNote());
        }

        /// <summary>
        /// 乗っ取り対象がすべて<b>引数 1 個</b>で宣言されていること。
        /// <para>
        /// 関数形式マクロは呼び出し側の引数個数と一致しないと展開されません。上流が既定引数や
        /// オーバーロードを入れると、マクロが素通りしてワープが静かに無効になります
        /// （<c>SpaceTransforms.hlsl</c> には <c>TransformObjectToWorldDir(float3, bool doNormalize = true)</c>
        /// という既定引数つきの実例が既にあります）。
        /// </para>
        /// </summary>
        [Test]
        public void HookSymbols_AreDeclaredWithSingleParameter()
        {
            string spaceTransforms = Read(Core + "ShaderLibrary/SpaceTransforms.hlsl");
            string shaderVarFuncs = Read(Urp + "ShaderLibrary/ShaderVariablesFunctions.hlsl");

            AssertSingleParameterDeclaration(shaderVarFuncs, "GetVertexPositionInputs");
            AssertSingleParameterDeclaration(spaceTransforms, "TransformObjectToHClip");
            AssertSingleParameterDeclaration(spaceTransforms, "TransformWorldToHClip");
        }

        private static void AssertSingleParameterDeclaration(string text, string symbol)
        {
            int at = -1;
            int from = 0;
            while (true)
            {
                int i = text.IndexOf(symbol + "(", from, StringComparison.Ordinal);
                if (i < 0) break;
                // 直前が識別子文字なら別のシンボル（例: OmniGetVertexPositionInputs）
                if (i == 0 || !IsIdentPart(text[i - 1])) { at = i; break; }
                from = i + 1;
            }

            Assert.GreaterOrEqual(at, 0, $"{symbol} の宣言が見つかりません。\n{VersionNote()}");

            int open = at + symbol.Length;
            int depth = 0;
            int commas = 0;
            int close = -1;
            for (int i = open; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(') depth++;
                else if (c == ')') { depth--; if (depth == 0) { close = i; break; } }
                else if (c == ',' && depth == 1) commas++;
            }

            Assert.GreaterOrEqual(close, 0, $"{symbol} の引数リストが閉じていません。");
            string parameters = text.Substring(open + 1, close - open - 1);

            Assert.AreEqual(0, commas,
                $"{symbol} の引数が 1 個ではなくなりました（'{parameters}'）。" +
                $"関数形式マクロは引数個数が一致しないと展開されないため、ワープが静かに無効になります。\n" +
                VersionNote());

            Assert.IsFalse(parameters.Contains("="),
                $"{symbol} に既定引数が入りました（'{parameters}'）。マクロ乗っ取りが成立しません。\n" +
                VersionNote());
        }

        private static bool IsIdentPart(char c) =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';

        /// <summary>
        /// ShaderGraph の頂点経路が「GetVertexPositionInputs でワープ後座標を得て、
        /// positionCS をその座標から作る」形のままであること。
        /// <para>
        /// この 2 つが揃って初めて「positionWS と positionCS は同じワープ後座標」が成立します。
        /// 片方でも変わるとワープが 0 回または 2 回になります。86 個の <c>.shadergraph</c>
        /// すべてがこの経路に乗っているため、影響範囲が最も大きい前提です。
        /// </para>
        /// </summary>
        [Test]
        public void ShaderGraph_VertexPath_StillGoesThroughHookedSymbols()
        {
            string varyings = Read(Urp + "Editor/ShaderGraph/Includes/Varyings.hlsl");

            StringAssert.Contains("GetVertexPositionInputs(", varyings,
                "ShaderGraph の BuildVaryings が GetVertexPositionInputs を経由しなくなりました。\n" +
                VersionNote());

            StringAssert.Contains("TransformWorldToHClip(positionWS)", varyings,
                "ShaderGraph の BuildVaryings が positionCS を TransformWorldToHClip で作らなくなりました。" +
                "ワープ回数が変わっている可能性があります。\n" + VersionNote());
        }

        /// <summary>
        /// Decal Projector の頂点関数 Vert が、最後に <c>PackVaryings(output)</c> を呼ぶ形のままであること。
        /// <para>
        /// RadialWarpNode.hlsl は、この1箇所の呼び出しを <c>#define PackVaryings(input)</c> で差し替え、
        /// Projector の立方体のクリップ z を far 面へ固定します（写像後の depth buffer に対し、
        /// URP 固定の ZTest Greater が M の大きい領域で全面棄却するのを避けるため）。
        /// 呼び出しの形が変わると、この差し替えが黙って効かなくなり、Decal が M の大きい領域で消えます。
        /// </para>
        /// </summary>
        [Test]
        public void DecalProjector_VertexPath_StillCallsPackVaryings()
        {
            string decalPass = Read(Urp + "Editor/ShaderGraph/Includes/ShaderPassDecal.hlsl");

            StringAssert.Contains("PackedVaryings Vert(", decalPass,
                "Decal の頂点関数 Vert の形が変わりました。\n" + VersionNote());

            StringAssert.Contains("PackVaryings(output)", decalPass,
                "Decal の Vert が PackVaryings(output) を呼ばなくなりました。" +
                "RadialWarpNode.hlsl の PackVaryings 差し替え（clip z の far 固定）が効かなくなります。\n" +
                VersionNote());

            // 差し替えた PackVaryings は、Vert の引数 inputMesh から Object 空間の頂点を受け取ります
            // （E≠C の間だけ cube を画面全体の四角形にするため）。
            StringAssert.Contains("PackedVaryings Vert(Attributes inputMesh)", decalPass,
                "Decal の Vert の引数名が inputMesh ではなくなりました。" +
                "RadialWarpNode.hlsl の PackVaryings 差し替えがコンパイルできなくなります。\n" + VersionNote());
        }

        /// <summary>
        /// Decal Projector の復元が、目の項を camera packet から読むこと。
        /// Decal Projector は Renderer ではなく MPB が届かないため、Material の目（既定 0）を読むと、
        /// 客観の比較表示（E≠C）で E−C が抜けて復元位置が誤ります。
        /// </summary>
        [Test]
        public void DecalProjectorReconstruction_ReadsEyeFromCameraPacket()
        {
            string text = ReadProjectFile("Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl");
            Match method = Regex.Match(
                text,
                @"float3 OmniRadialReconstructProjectorWorldPosition\(\s*float3 mappedCameraRelative\)\s*\{(?<body>.*?)\n\}",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);
            Assert.IsTrue(method.Success, "Decal Projector の復元関数が見つかりません。");
            StringAssert.Contains("OmniRadialCameraEyeSample()", method.Groups["body"].Value,
                "Decal Projector の復元は、目の項を camera packet（OmniRadialCameraEyeSample）から読んでください。");
            StringAssert.DoesNotContain("OmniRadialEyeSample()", method.Groups["body"].Value,
                "Material の目を読む OmniRadialEyeSample を、Decal Projector の復元に使ってはいけません。");
        }

        /// <summary>
        /// 注入ヘッダ自身が、位置アサーションと ShadowCaster/Meta 自己スキップを持っていること。
        /// この 2 つが「黙って壊れる」経路を塞いでいます。
        /// </summary>
        [Test]
        public void InjectHeader_HasAssertionAndSelfSkip()
        {
            string text = Read(RadialPipelineProfile.Universal.InjectIncludePath);

            StringAssert.Contains(RadialPipelineProfile.Universal.ExpectActiveMacro, text,
                "位置アサーションが失われています。挿入位置を外しても検出できなくなります。");
            StringAssert.Contains("#error", text, "位置アサーションの #error が失われています。");
            StringAssert.Contains("SHADERPASS_SHADOWCASTER", text,
                "ShadowCaster の自己スキップが失われています。");
            StringAssert.Contains("SHADERPASS_META", text,
                "Meta の自己スキップが失われています。");
        }

        /// <summary>
        /// 標準の Lit と SimpleLit の変換が目印にする元の行が、導入済みの URP に、期待した数だけあること。
        /// 影の座標の代入（頂点側 1 か所、画素側 2 か所）も、この表に入っています。
        /// <para>
        /// 失敗したら URP の新しい形を確認し、<see cref="HlslRewriteRules.Urp177LitEdits"/> か
        /// <see cref="HlslForwardFamilyRewrite.Urp177SimpleLitEdits"/> と
        /// <c>Assets/Omni/Core/Runtime/Sharders/RadialShadowSpace.hlsl</c> を合わせて更新してください。
        /// </para>
        /// </summary>
        [TestCase("LitForwardPass.hlsl", TestName = "LitForwardPass_ShadowCoordSites_StillHaveTheExpectedShape")]
        [TestCase("SimpleLitForwardPass.hlsl", TestName = "SimpleLitForwardPass_ShadowCoordSites_StillHaveTheExpectedShape")]
        public void ForwardPass_ConversionAnchors_StillHaveTheExpectedShape(string fileName)
        {
            string text = Read(Urp + "Shaders/" + fileName);

            // 17.7 の形として扱うかどうかを決める 2 つの目印。無くなると、古い URP 用の処理へ進む。
            StringAssert.Contains("#if USE_VERTEX_SHADOW_COORD_INTERPOLATOR", text, VersionNote());
            StringAssert.Contains("ShadowCoordInterpolatorAvailable()", text, VersionNote());

            var changed = new System.Collections.Generic.List<string>();
            foreach ((string before, string _, int expected) in UrpEditsOf(fileName))
            {
                int found = TestSourceText.CountOccurrences(text, before);
                if (found != expected) changed.Add($"期待 {expected} / 実際 {found}: {before}");
            }
            Assert.That(changed, Is.Empty,
                "変換の目印にする行が変わりました。\n" + string.Join("\n", changed) + "\n" + VersionNote());
        }

        private static (string Before, string After, int ExpectedCount)[] UrpEditsOf(string fileName) =>
            fileName == "LitForwardPass.hlsl"
                ? HlslRewriteRules.Urp177LitEdits
                : HlslForwardFamilyRewrite.Urp177SimpleLitEdits;

        private static HlslRewriteRules.RuleResult ApplyLighting(string fileName, string source) =>
            fileName == "LitForwardPass.hlsl"
                ? HlslRewriteRules.ApplyAllRadialLightingSpaceRules(source)
                : HlslForwardFamilyRewrite.Apply(Urp + "Shaders/" + fileName, source);

        /// <summary>
        /// <c>RadialShadowSpace.hlsl</c> の位置アサーション（<c>#error</c>）が検査する、
        /// 「<c>Shadows.hlsl</c> が読み込まれるとこのマクロが定義される」という前提です。
        /// </summary>
        [Test]
        public void ShadowsHlsl_DefinesTheGuardMacroThatRadialShadowSpaceAssertsOn()
        {
            string text = Read(Urp + "ShaderLibrary/Shadows.hlsl");
            StringAssert.Contains("#define UNIVERSAL_SHADOWS_INCLUDED", text,
                "Shadows.hlsl のインクルードガード名が変わりました。" +
                "RadialShadowSpace.hlsl の位置アサーションが常に発火するようになります。\n" + VersionNote());
        }

        [Test]
        public void LitForwardPass_RadialRewrite_SeparatesRasterAndPhysicalLightingData()
        {
            string source = Read(Urp + "Shaders/LitForwardPass.hlsl");
            HlslRewriteRules.RuleResult result =
                HlslRewriteRules.ApplyAllRadialLightingSpaceRules(source);

            Assert.IsFalse(result.Failed, result.FailureReason);
            // 画素側: 位置、視線、影、霧を、画素ごとに復元した物理の位置から求める。
            StringAssert.Contains(
                "OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)",
                result.Text,
                "巨大三角形の物理world位置を頂点値の線形補間へ戻してはいけません。");
            StringAssert.Contains(
                "inputData.positionWS = omniFragmentPositionWSTrue;",
                result.Text);
            StringAssert.Contains(
                "half3 viewDirWS = (half3)OmniRadialReconstructLogicalViewDirection(input.omniDepthPositionOS);",
                result.Text,
                "視線方向も画素の同次物理位置から復元する必要があります。");
            Assert.AreEqual(2, TestSourceText.CountOccurrences(result.Text,
                    "OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS, IsSurfaceTypeTransparent())"),
                "影座標は、補間子を使う構成と使わない構成の両方で、画素ごとの物理world位置から計算する必要があります。");
            StringAssert.Contains(HlslRewriteRules.Urp177PhysicalFog, result.Text,
                "霧の奥行きは、写像後の画面の位置ではなく物理の位置から求める必要があります。");

            // 頂点側: 照明へ渡す値を、物理の位置、法線、視線から求める。
            StringAssert.Contains("float3 omniPositionWSTrue = _OmniRadialTrueWS;", result.Text);
            StringAssert.Contains("output.positionWS = omniPositionWSTrue;", result.Text);
            StringAssert.Contains(
                "VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs(",
                result.Text);
            StringAssert.Contains("VertexLighting(omniPositionWSTrue, normalInput.normalWS)", result.Text);
            Assert.AreEqual(2, TestSourceText.CountOccurrences(result.Text,
                "SampleProbeSHVertex(omniPositionWSTrue, output.normalWS.xyz, viewDirWS"));
            StringAssert.Contains("OmniGetShadowCoordTrue(vertexInput, IsSurfaceTypeTransparent())", result.Text);

            // ラスタ用の写像後の位置が、照明の計算に 1 つも残っていないこと。
            // SV_POSITION だけは、写像後の位置のまま使う。
            foreach (string mapped in new[]
                     {
                         "vertexInput.positionWS", "input.positionWS", "TransformWorldToShadowCoord(",
                         "GetWorldSpaceNormalizeViewDir(", "GetWorldSpaceViewDir(",
                         HlslRewriteRules.Urp177ScreenFog,
                     })
                StringAssert.DoesNotContain(mapped, result.Text);
            StringAssert.Contains("output.positionCS = vertexInput.positionCS;", result.Text);

            HlslRewriteRules.RuleResult second =
                HlslRewriteRules.ApplyAllRadialLightingSpaceRules(result.Text);
            Assert.IsFalse(second.Failed, second.FailureReason);
            Assert.AreEqual(result.Text, second.Text, "同じsidecarへ再適用して内容が変わりました。");
        }
        [Test]
        public void RadialInject_ViewDirectionUsesSurfaceToCameraSign()
        {
            string text = ReadProjectFile("Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl");
            StringAssert.Contains("return OmniRadialSafeNormalize(-differenceMantissa, fallback);", text,
                "論理視線方向はsurface-to-cameraの符号でなければなりません。");
            StringAssert.Contains("OmniRadialSafeNormalize(viewRow2, float3(0.0f, 0.0f, -1.0f))", text,
                "正投影の論理視線fallbackがcamera forward規約と一致していません。");
        }

        [Test]
        public void RadialInject_ReconstructsPhysicalWorldPositionFromHomogeneousSurfacePoint()
        {
            string text = ReadProjectFile("Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl");
            StringAssert.Contains(
                "float3 OmniRadialReconstructPhysicalWorldPosition(", text);
            StringAssert.Contains("homogeneousPositionOS.xyz /", text);
            StringAssert.Contains(
                "max(homogeneousPositionOS.w, 1.0e-30f)", text,
                "SV_Depthと同じ同次補間子から面上のobject座標を復元してください。");
        }

        [Test]
        public void RadialVertexHooks_UsesPhysicalViewInFragmentAndTransformMacros()
        {
            string text = ReadProjectFile("Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl");
            StringAssert.Contains("#define TransformObjectToWorldNormal OmniGetLogicalObjectToWorldNormal", text);
            StringAssert.Contains("#define TransformObjectToWorldDir OmniGetLogicalObjectToWorldDir", text);
            StringAssert.Contains("OmniGetPhysicalNormalizeViewDir", text);

            Match method = Regex.Match(
                text,
                @"float3 OmniGetRadialAwareNormalizeViewDir\(float3 positionWS\)\s*\{(?<body>.*?)\n\}",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);
            Assert.IsTrue(method.Success, "Radial-aware view helperが見つかりません。");
            StringAssert.Contains("defined(OMNI_RADIAL_SHADERGRAPH_PATH) && defined(SHADER_STAGE_VERTEX)",
                method.Groups["body"].Value,
                "Graphのstatic論理視線は頂点ステージに限定してください。");
            StringAssert.Contains("OmniGetPhysicalNormalizeViewDir(positionWS)",
                method.Groups["body"].Value,
                "フラグメント視線を頂点static値から復元してはいけません。");
            // URPのShader GraphはVertexDescriptionFunction（View Directionノード）をGetVertexPositionInputsより
            // 先に評価します。その時点のstatic論理視線は未設定の0ベクトルなので、保存済みの印が立つまでは
            // 物理視線へ縮退しないと、Custom Interpolator経由のFog等が標準と食い違います。
            StringAssert.Contains("_OmniRadialGraphLogicalViewDirectionValid > 0.5f",
                method.Groups["body"].Value,
                "頂点ステージのstatic論理視線は、保存済みのときだけ使ってください。");
            StringAssert.Contains("_OmniRadialGraphLogicalViewDirectionValid = 1.0f;", text,
                "GetVertexPositionInputsで論理視線を保存したら、保存済みの印を立ててください。");
        }

        [TestCase("LitForwardPass.hlsl")]
        [TestCase("SimpleLitForwardPass.hlsl")]
        public void RadialLightingRewrite_RejectsPartiallyTransformedSidecar(string fileName)
        {
            string source = Read(Urp + "Shaders/" + fileName);
            HlslRewriteRules.RuleResult result =
                ApplyLighting(fileName, source);
            Assert.IsFalse(result.Failed, result.FailureReason);

            // 置き換えを 1 か所ずつ元へ戻し、どれが欠けても失敗になることを確かめます。
            var missed = new System.Collections.Generic.List<string>();
            foreach ((string before, string after, int _) in UrpEditsOf(fileName))
            {
                int at = result.Text.IndexOf(after, System.StringComparison.Ordinal);
                Assert.That(at, Is.GreaterThanOrEqualTo(0), "前提: 変換した結果に置き換えがありません: " + after);
                string partial = result.Text.Substring(0, at) + before + result.Text.Substring(at + after.Length);
                Assert.That(partial, Is.Not.EqualTo(result.Text), "前提: 何も欠けさせていません。");
                if (!ApplyLighting(fileName, partial).Failed) missed.Add(after);
            }
            Assert.That(missed, Is.Empty,
                "物理ライティング契約の一部が欠落したsidecarを完了済みとして扱っています:\n" + string.Join("\n", missed));
        }

        /// <summary>全部そろった物は、元の行をコメントで残した形でも変換済みと判定し、内容を変えないこと。</summary>
        [Test]
        public void RadialLightingRewrite_AcceptsCompleteSidecar(
            [Values("LitForwardPass.hlsl", "SimpleLitForwardPass.hlsl")] string fileName,
            [Values(false, true)] bool annotate)
        {
            string source = Read(Urp + "Shaders/" + fileName);
            HlslRewriteRules.RuleResult result = ApplyLighting(fileName, source);
            Assert.IsFalse(result.Failed, result.FailureReason);
            Assert.That(result.MatchCount, Is.GreaterThan(0), "まだ変換していない物を、変換済みと判定しています。");
            string complete = result.Text;
            if (annotate)
            {
                var annotations = new ShaderConversionAnnotations(source);
                complete = ApplyLighting(fileName, annotations.Source).Text;
                annotations.Track(complete, "0.1.0", "Keep forward lighting and shadow coordinates in physical space.");
                complete = annotations.Render();
                StringAssert.Contains("Removed in Omni", complete);
            }
            HlslRewriteRules.RuleResult retry = ApplyLighting(fileName, complete);
            Assert.IsFalse(retry.Failed, retry.FailureReason);
            Assert.That(retry.MatchCount, Is.Zero);
            Assert.That(retry.Text, Is.EqualTo(complete));
        }

        [Test]
        public void RadialObjectMotionVectors_ReconstructsCurrentAndPreviousRadialPositions()
        {
            string text = ReadProjectFile(
                "Assets/Omni/Core/Runtime/Sharders/RadialObjectMotionVectors.hlsl") +
                ReadProjectFile("Assets/Omni/Core/Runtime/Sharders/RadialMotionSpace.hlsl");

            StringAssert.Contains("OmniRadialObjectToCameraRelative(input.position.xyz)", text,
                "現在フレームのRadial位置を個別に再構成してください。");
            StringAssert.Contains("OmniRadialPreviousCameraRelative(previousPosition.xyz)", text,
                "前フレームのRadial位置を個別に再構成してください。");
            StringAssert.Contains("UNITY_PREV_MATRIX_M", text,
                "通常Unity Transformの前回Object行列を保持してください。");
            StringAssert.Contains("OmniRadialCameraPreviousCurveValue", text);
            StringAssert.Contains("OmniRadialCameraPreviousEyeRelativeValue", text);
            StringAssert.Contains("OmniRadialCameraPreviousCenterShiftValue", text);
            StringAssert.Contains("OmniRadialCameraPreviousViewRow2Value", text);
            StringAssert.Contains("_PrevViewProjMatrix, float4(cameraRelative, 0.0f)", text,
                "透視投影の前回VPへ巨大な絶対world位置を渡してはいけません。");
            StringAssert.DoesNotContain(
                "output.previousPositionCSNoJitter = vertexInput.positionCS;", text,
                "現在と前回を無条件に同値へ固定すると全Object motionがゼロになります。");
        }

        [Test]
        public void RadialCameraMotionVectors_UnmapsDepthAndRemapsPreviousCameraPacket()
        {
            string text = ReadProjectFile(
                "Assets/Omni/Core/Runtime/Sharders/RadialCameraMotionVectors.shader");

            StringAssert.Contains("RadialUnmapRelativeExponent(", text,
                "Radial depthから得たmapped位置を論理相対位置へ戻してください。");
            StringAssert.Contains("OmniRadialCameraPreviousCenterShiftValue", text,
                "前回warp center基準へは、centerの移動量（CPUがLogical精度で求めた差）を1回足して移してください。");
            StringAssert.DoesNotContain("OmniRadialCameraOriginRelativeValue", text,
                "world originを中継すると、原点から遠いとき近い物体の位置がfloat仮数から消えます（静止カメラのMotion Blurが破綻した）。");
            StringAssert.Contains("OmniRadialCameraPreviousCurveValue", text);
            StringAssert.Contains("OmniRadialCameraPreviousEyeRelativeValue", text);
            StringAssert.Contains("OmniRadialCameraPreviousViewRow2Value", text,
                "正投影でも前フレームのcamera rotationを復元してください。");
            StringAssert.Contains("RadialMapRelativeExponent(", text,
                "同じ論理点を前フレームのcurveで再写像してください。");
            StringAssert.Contains("_PrevViewProjMatrix", text);
            StringAssert.Contains("if (OmniRadialCameraStateValue().x > 0.5f)", text,
                "共有resourceを使う通常CameraはURP標準経路へ戻せなければなりません。");
            StringAssert.Contains(
                "posCS = mul(_NonJitteredViewProjMatrix, float4(posWS, 1.0f));",
                text);
        }

        [Test]
        public void UrpParticleShaders_DoNotInventUnsupportedMotionVectorPasses()
        {
            string[] paths =
            {
                Urp + "Shaders/Particles/ParticlesLit.shader",
                Urp + "Shaders/Particles/ParticlesSimpleLit.shader",
                Urp + "Shaders/Particles/ParticlesUnlit.shader",
            };

            foreach (string path in paths)
            {
                string text = Read(path);
                StringAssert.DoesNotContain("\"LightMode\" = \"MotionVectors\"", text,
                    path + " の上流契約が変わりました。Particle MotionVectorsを明示評価してください。\n" +
                    VersionNote());
                StringAssert.DoesNotContain("ObjectMotionVectors.hlsl", text,
                    path + " がObject MotionVectors helperを参照するようになりました。\n" +
                    VersionNote());
            }
        }
    }
}
