using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.Development.DotsRadial.Editor;
using Unity.Entities;
using UnityEditor;
using UnityEditor.SceneManagement;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine.UIElements;

namespace Omni.Development.DotsRadial.Tests
{
    public sealed class DotsRadialSampleTests
    {
        [Test]
        public void ShaderDefinitions_CoverSeventeenUniqueManufacturedShaders()
        {
            IReadOnlyList<DotsRadialShaderDefinition> definitions =
                DotsRadialShaderDefinitions.All;
            Assert.That(definitions.Count, Is.EqualTo(17));
            Assert.That(definitions.Select(value => value.Id).Distinct().Count(), Is.EqualTo(17));
            Assert.That(definitions.Select(value => value.ShaderName).Distinct().Count(), Is.EqualTo(17));
            Assert.That(definitions.Count(value =>
                value.Route == DotsRadialRenderRoute.EntitiesGraphics), Is.EqualTo(6));
            Assert.That(definitions.Count(value =>
                value.Route == DotsRadialRenderRoute.Explicit3D), Is.EqualTo(11));
            Assert.That(definitions.All(value =>
                value.ShaderName.StartsWith("Omni/Radial/", StringComparison.Ordinal)), Is.True);
            foreach (DotsRadialShaderDefinition definition in definitions)
            {
                StringAssert.StartsWith(
                    "Packages/com.unity.render-pipelines.universal/Shaders/",
                    definition.SourceAssetPath,
                    definition.Id);
                Assert.That(
                    AssetDatabase.LoadAssetAtPath<Shader>(definition.SourceAssetPath),
                    Is.Not.Null,
                    definition.SourceAssetPath);
                Assert.That(
                    Omni.Converter.OmniStandardUrpSources.GetRadialShaderName(definition.SourceAssetPath),
                    Is.EqualTo(definition.ShaderName),
                    definition.Id);
            }
        }

        [Test]
        public void ShaderDefinitions_BrgRouteMatchesObservedUnityCompatibility()
        {
            string[] entitiesGraphics = DotsRadialShaderDefinitions.All
                .Where(value => value.Route == DotsRadialRenderRoute.EntitiesGraphics)
                .Select(value => value.DisplayName)
                .ToArray();
            string[] explicitThreeDimensional = DotsRadialShaderDefinitions.All
                .Where(value => value.Route == DotsRadialRenderRoute.Explicit3D)
                .Select(value => value.DisplayName)
                .ToArray();

            CollectionAssert.AreEquivalent(new[]
            {
                "BakedLit", "ComplexLit", "ParticlesLit", "ParticlesSimpleLit",
                "ParticlesUnlit", "SimpleLit",
            }, entitiesGraphics);
            CollectionAssert.AreEquivalent(new[]
            {
                "Lit", "SpeedTree7", "SpeedTree7Billboard", "SpeedTree8",
                "SpatialMappingOcclusion", "SpatialMappingWireframe", "TerrainLit",
                "TerrainLitAdd", "TerrainLitBase", "TerrainLitBasemapGen", "Unlit",
            }, explicitThreeDimensional);
        }

        [Test]
        public void EntitiesGraphicsShaders_KeepPickingAndSelectionPasses()
        {
            DotsRadialShaderDefinition[] entitiesGraphics =
                DotsRadialShaderDefinitions.All
                    .Where(value => value.Route == DotsRadialRenderRoute.EntitiesGraphics)
                    .ToArray();
            Assert.That(entitiesGraphics, Has.Length.EqualTo(6));

            foreach (DotsRadialShaderDefinition definition in entitiesGraphics)
            {
                // 変換で得るRadial版に、Scene ViewのPickingと選択の輪郭のPassが要ります（標準URPのBakedLit等には無く、変換が足す）。
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(definition.SourceAssetPath);
                Assert.That(source, Is.Not.Null, definition.SourceAssetPath);
                Assert.That(
                    Omni.Converter.RadialMaterialPreparationService.TryResolveRadialShader(
                        source, true, out Shader shader, out _, out string reason),
                    Is.True,
                    definition.SourceAssetPath + ": " + reason);
                Assert.That(shader.name, Is.EqualTo(definition.ShaderName), definition.Id);
                string[] passes = Omni.Converter.OmniUrpSubshader.PassNames(shader);
                Assert.That(passes, Does.Contain("ScenePickingPass"),
                    $"{shader.name}: ScenePickingPass is missing.");
                Assert.That(passes, Does.Contain("SceneSelectionPass"),
                    $"{shader.name}: SceneSelectionPass is missing.");
            }
        }

        [Test]
        public void MaterialPropertyComponents_MatchRadialInjectObjectPacket()
        {
            var expected = new Dictionary<Type, string>
            {
                [typeof(DotsRadialUseTransform)] = "_RadialGlobal_UseRadialTransform",
                [typeof(DotsRadialTransformRelative)] = "_RadialGlobal_RadialTransformRelative",
                [typeof(DotsRadialTransformExponents)] = "_RadialGlobal_RadialTransformExponents",
                [typeof(DotsRadialBasisRow0)] = "_RadialGlobal_RadialTransformBasisRow0",
                [typeof(DotsRadialBasisRow1)] = "_RadialGlobal_RadialTransformBasisRow1",
                [typeof(DotsRadialBasisRow2)] = "_RadialGlobal_RadialTransformBasisRow2",
                [typeof(DotsRadialNormalRow0)] = "_RadialGlobal_RadialTransformNormalRow0",
                [typeof(DotsRadialNormalRow1)] = "_RadialGlobal_RadialTransformNormalRow1",
                [typeof(DotsRadialNormalRow2)] = "_RadialGlobal_RadialTransformNormalRow2",
                [typeof(DotsRadialUseRigidAnchor)] = "_RadialGlobal_UseRigidAnchor",
                [typeof(DotsRadialLabelVisible)] = "_RadialGlobal_LabelVisible",
            };

            foreach ((Type type, string property) in expected)
            {
                MaterialPropertyAttribute attribute = type.GetCustomAttribute<MaterialPropertyAttribute>();
                Assert.That(attribute, Is.Not.Null, type.Name);
                Assert.That(attribute.Name, Is.EqualTo(property), type.Name);
            }
        }

        [TestCase(0)]
        [TestCase(70)]
        [TestCase(-1)]
        public void EntityProxyMatchesGameObjectRelativePosition(int exponent)
        {
            var cameraX = Omni.Logical.Scalar.One;
            var objectX = Omni.Logical.Scalar.Zero;
            if (exponent < 0)
            {
                objectX = Omni.Logical.Scalar.MaxValue;
                cameraX = Omni.Logical.Scalar.MinValue;
            }
            else
            {
                Assert.That(Omni.Logical.Scalar.TryScaleByPowerOfTwo(Omni.Logical.Scalar.One,
                    exponent, out cameraX), Is.True);
                Assert.That(Omni.Logical.Scalar.TryAdd(cameraX, Omni.Logical.Scalar.One, out objectX), Is.True);
            }
            var zero = Omni.Logical.Scalar.Zero;
            var position = new Omni.Logical.Position3(new Omni.Logical.Vector3(objectX, zero, zero));
            var eye = new Omni.Logical.Position3(new Omni.Logical.Vector3(cameraX, zero, zero));
            var gameObject = new GameObject("Logical position comparison");
            try
            {
                var transform = Omni.Logical.Transform.AddTo(gameObject);
                transform.LocalPosition = position.Value;
                Assert.That(Omni.Logical.RenderPose.TryResolve(gameObject.transform, out var pose), Is.True);
                bool gameOk = pose.TryGetRelative(eye, out var relative);
                Assert.That(gameOk, Is.EqualTo(exponent >= 0));
                using var world = new Unity.Entities.World("Omni relative position test");
                var manager = world.EntityManager;
                var entity = manager.CreateEntity(typeof(DotsRadialLogicalPose));
                manager.SetComponentData(entity, new DotsRadialLogicalPose { Position = position });
                var entityPosition = manager.GetComponentData<DotsRadialLogicalPose>(entity).Position;
                var settings = Omni.RadialSettings.Default;
                bool entityOk = DotsRadialPacketUtility.TryCreateProxy(entityPosition, eye, settings,
                    Vector3.zero, Vector3.one, out var proxy);
                Assert.That(entityOk, Is.EqualTo(gameOk));
                if (gameOk)
                {
                    Assert.That(relative.X, Is.EqualTo(Omni.Logical.Scalar.One));
                    Assert.That(settings.TryMap(in relative, out float3 expected), Is.True);
                    Assert.That(proxy.Value.c3.xyz, Is.EqualTo(expected));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void CullingProxy_UsesThePhysicalWarpCenter()
        {
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new float3(10f, 20f, 30f), out Omni.Logical.Position3 position), Is.True);
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new float3(1f, 2f, 3f), out Omni.Logical.Position3 cameraPosition), Is.True);
            Omni.RadialSettings settings = Omni.RadialSettings.Default;
            Assert.That(Omni.Logical.Position3.TryDifference(
                position, cameraPosition, out Omni.Logical.Vector3 relative), Is.True);
            Assert.That(settings.TryMap(in relative, out float3 mapped), Is.True);

            var physicalWarpCenter = new Vector3(100f, 200f, 300f);
            Assert.That(DotsRadialPacketUtility.TryCreateProxy(
                in position,
                in cameraPosition,
                in settings,
                physicalWarpCenter,
                Vector3.one,
                out LocalToWorld proxy), Is.True);

            float3 translation = proxy.Value.c3.xyz;
            Assert.That(translation.x, Is.EqualTo(physicalWarpCenter.x + mapped.x).Within(1.0e-4f));
            Assert.That(translation.y, Is.EqualTo(physicalWarpCenter.y + mapped.y).Within(1.0e-4f));
            Assert.That(translation.z, Is.EqualTo(physicalWarpCenter.z + mapped.z).Within(1.0e-4f));
        }

        [Test]
        public void ExplicitDraw_BindsCameraPacketAndPhysicalLightingMatrix()
        {
            // 明示描画のnon-DOTS precise分岐はCamera側の値もblockから読みます。Research Camera
            // の配置で、世界原点・単位View行のMaterial既定値へ縮退しないことを確認します。
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new float3(0f, 10f, -22f), out Omni.Logical.Position3 center), Is.True);
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new float3(6f, 3.4f, 18f), out Omni.Logical.Position3 position), Is.True);
            Assert.That(DotsRadialPacketUtility.TryCreateBasis(
                Vector3.one, out Omni.Logical.Matrix3x3 basis), Is.True);
            var state = new Vector4(1f, 1f, 0.25f, 0f);
            var curve = new Vector4(16.5f, 2f, 24f, -0.5f);
            var eye = new Vector4(0.5f, -0.25f, 0.125f, 3f);
            var viewRow0 = new Vector4(1f, 0f, 0f, 0f);
            var viewRow1 = new Vector4(0f, 0.99279f, 0.11982f, 0f);
            var viewRow2 = new Vector4(0f, 0.11982f, -0.99279f, 0f);
            var block = new MaterialPropertyBlock();

            Assert.That(DotsRadialPacketUtility.TryWriteCameraRelativePropertyBlock(
                block, in position, in basis, in center,
                state, curve, eye, viewRow0, viewRow1, viewRow2,
                out Matrix4x4 physicalObjectToWorld), Is.True);

            // Light・Shadow・Probe・Fogの物理world位置はTransformObjectToWorldで作られるため、
            // 描画行列はidentityではなくLogical姿勢の有限な物理行列です。
            Vector4 translation = physicalObjectToWorld.GetColumn(3);
            Assert.That(translation.x, Is.EqualTo(6f).Within(1.0e-4f));
            Assert.That(translation.y, Is.EqualTo(3.4f).Within(1.0e-4f));
            Assert.That(translation.z, Is.EqualTo(18f).Within(1.0e-4f));
            Assert.That(physicalObjectToWorld.GetColumn(0), Is.EqualTo(new Vector4(1f, 0f, 0f, 0f)));
            Assert.That(physicalObjectToWorld.GetColumn(1), Is.EqualTo(new Vector4(0f, 1f, 0f, 0f)));
            Assert.That(physicalObjectToWorld.GetColumn(2), Is.EqualTo(new Vector4(0f, 0f, 1f, 0f)));

            Vector4 relative = block.GetVector("_RadialGlobal_RadialTransformRelative");
            float scale = Mathf.Pow(
                2f, block.GetVector("_RadialGlobal_RadialTransformExponents").x);
            Assert.That(relative.x * scale, Is.EqualTo(6f).Within(1.0e-4f));
            Assert.That(relative.y * scale, Is.EqualTo(-6.6f).Within(1.0e-4f));
            Assert.That(relative.z * scale, Is.EqualTo(40f).Within(1.0e-4f));
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(1f));
            Assert.That(block.GetFloat("_RadialGlobal_RadialScale"), Is.EqualTo(curve.x));
            Assert.That(block.GetFloat("_RadialGlobal_Mode"), Is.EqualTo(curve.y));
            Assert.That(block.GetFloat("_RadialGlobal_LinearRadius"), Is.EqualTo(curve.z));
            Assert.That(block.GetFloat("_RadialGlobal_Log2ViewScale"), Is.EqualTo(curve.w));
            Assert.That(block.GetVector("_RadialGlobal_EyeRelative"),
                Is.EqualTo(new Vector4(eye.x, eye.y, eye.z, state.z)));
            Assert.That(block.GetFloat("_RadialGlobal_EyeRelativeExponent"), Is.EqualTo(eye.w));
            Assert.That(block.GetVector("_RadialGlobal_ViewRow0"), Is.EqualTo(viewRow0));
            Assert.That(block.GetVector("_RadialGlobal_ViewRow1"), Is.EqualTo(viewRow1));
            Assert.That(block.GetVector("_RadialGlobal_ViewRow2"), Is.EqualTo(viewRow2));

            // CommandBuffer.DrawMeshにはRenderer相当の照明データが渡らないため、
            // メインLight有効・既定Rendering Layer・環境光SHをblockで補います。
            Assert.That(block.GetVector("unity_LightData").z, Is.EqualTo(1f),
                "unity_LightData.z=0ではURPがメインLightを無効化し、展示が黒くなります。");
            Assert.That(math.asuint(block.GetVector("unity_RenderingLayer").x), Is.EqualTo(1u));
            Assert.That(block.HasProperty("unity_SHAr"), Is.True);
            Assert.That(block.HasProperty("unity_SHC"), Is.True);
        }

        [Test]
        public void GalleryObservationBounds_AreFiniteAndKeepTheirWorldExtent()
        {
            var proxy = new LocalToWorld
            {
                Value = float4x4.TRS(
                    new float3(500f, -100f, 30f),
                    quaternion.identity,
                    new float3(0.01f, 2f, 1000f)),
            };
            Assert.That(DotsRadialPacketUtility.TryCreateGalleryObservationBounds(
                in proxy, out RenderBounds localBounds), Is.True);

            AABB worldBounds = AABB.Transform(proxy.Value, localBounds.Value);
            Assert.That(math.all(math.isfinite(worldBounds.Center)), Is.True);
            Assert.That(math.all(math.isfinite(worldBounds.Extents)), Is.True);
            Assert.That(worldBounds.Extents.x,
                Is.GreaterThanOrEqualTo(DotsRadialPacketUtility.GalleryObservationWorldExtent));
            Assert.That(worldBounds.Extents.y,
                Is.GreaterThanOrEqualTo(DotsRadialPacketUtility.GalleryObservationWorldExtent));
            Assert.That(worldBounds.Extents.z,
                Is.GreaterThanOrEqualTo(DotsRadialPacketUtility.GalleryObservationWorldExtent));
            Assert.That(typeof(IComponentData).IsAssignableFrom(
                typeof(DotsRadialGalleryExhibit)), Is.True);
        }

        [Test]
        public void GalleryObservationBounds_CoverFocusedUltraDistantPickingRay()
        {
            // 超遠距離展示をFでフレームしたScene Viewの実測位置から、見えている球へ向かうrayです。
            // Entities GraphicsのPickingは通常描画より狭いfrustumでこのboundsを判定します。
            var proxy = new LocalToWorld
            {
                Value = float4x4.TRS(
                    new float3(-18.6f, 14.2f, 150.3f),
                    quaternion.identity,
                    new float3(23.64f, 23.64f, 23.64f)),
            };
            Assert.That(DotsRadialPacketUtility.TryCreateGalleryObservationBounds(
                in proxy, out RenderBounds localBounds), Is.True);

            AABB worldBounds = AABB.Transform(proxy.Value, localBounds.Value);
            var finiteBounds = new Bounds(worldBounds.Center, worldBounds.Extents * 2f);
            var sceneEye = new Vector3(1006.5f, 413.6f, 12476.4f);
            var target = new Vector3(-1300f, 300f, 12000f);

            Assert.That(finiteBounds.IntersectRay(new Ray(sceneEye, target - sceneEye)),
                Is.True, "F後に可視の超遠距離球をUnity標準Pickingがcullしてはいけません。");
        }

        [Test]
        public void LogicalNavigationBounds_UseMeshBoundsAndLogicalScale()
        {
            var mesh = new Mesh
            {
                bounds = new Bounds(Vector3.zero, new Vector3(2f, 4f, 6f)),
            };
            try
            {
                var scale = new Vector3(2f, 3f, 4f);
                Assert.That(DotsRadialPacketUtility.TryCreateLogicalBounds(
                    mesh, scale, out DotsRadialLogicalBounds bounds), Is.True);
                float expected = 2f * new Vector3(2f, 6f, 12f).magnitude;
                Assert.That(bounds.Diameter, Is.EqualTo(expected).Within(1.0e-5f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void EntitySelectionProxy_ResolvesLogicalNavigationTargetWithoutEntityScan()
        {
            Type proxyType = Type.GetType(
                "Unity.Entities.Editor.EntitySelectionProxy, Unity.Entities.Editor");
            Assert.That(proxyType, Is.Not.Null);
            MethodInfo createProxy = proxyType.GetMethod(
                "CreateInstance", BindingFlags.Static | BindingFlags.Public);
            Assert.That(createProxy, Is.Not.Null);

            using var world = new World("DotsRadial navigation bridge test");
            Entity entity = world.EntityManager.CreateEntity(
                typeof(DotsRadialLogicalPose),
                typeof(DotsRadialLogicalBounds));
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new float3(12f, -3f, 7000f), out Omni.Logical.Position3 expectedPosition), Is.True);
            world.EntityManager.SetComponentData(entity, new DotsRadialLogicalPose
            {
                Position = expectedPosition,
                Basis = Omni.Logical.Matrix3x3.Identity,
                StableId = 42,
            });
            world.EntityManager.SetComponentData(entity, new DotsRadialLogicalBounds
            {
                Diameter = 8.5f,
            });

            var proxy = (UnityEngine.Object)createProxy.Invoke(
                null, new object[] { world, entity });
            try
            {
                Assert.That(DotsRadialEntityNavigationBridge.TryResolveSelection(
                    proxy,
                    out Omni.Logical.Position3 position,
                    out Omni.Logical.Scalar diameter), Is.True);
                Assert.That(position, Is.EqualTo(expectedPosition));
                Assert.That(diameter.TryToFloat(out float finiteDiameter), Is.True);
                Assert.That(finiteDiameter, Is.EqualTo(8.5f));

                Assert.That(DotsRadialEntityNavigationBridge.TryResolveRegisteredSelection(
                    proxy,
                    out Omni.Logical.Position3 registeredPosition,
                    out Omni.Logical.Scalar registeredDiameter), Is.True,
                    "EntitySelectionProxy must resolve through the product navigation registry.");
                Assert.That(registeredPosition, Is.EqualTo(expectedPosition));
                Assert.That(registeredDiameter.TryToFloat(out float registeredFiniteDiameter), Is.True);
                Assert.That(registeredFiniteDiameter, Is.EqualTo(8.5f));

                world.EntityManager.RemoveComponent<DotsRadialLogicalBounds>(entity);
                Assert.That(DotsRadialEntityNavigationBridge.TryResolveSelection(
                    proxy, out _, out _), Is.False,
                    "DotsRadial boundsを持たない一般Entityをサンプルが横取りしてはいけません。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(proxy);
            }
        }

        [Test]
        public void EntitySelectionProxy_InvalidEntityIsMissAndDoesNotDisableBridge()
        {
            Type proxyType = Type.GetType(
                "Unity.Entities.Editor.EntitySelectionProxy, Unity.Entities.Editor");
            Assert.That(proxyType, Is.Not.Null);
            MethodInfo createProxy = proxyType.GetMethod(
                "CreateInstance", BindingFlags.Static | BindingFlags.Public);
            Assert.That(createProxy, Is.Not.Null);

            using var world = new World("DotsRadial stale navigation proxy test");
            Entity validEntity = world.EntityManager.CreateEntity(
                typeof(DotsRadialLogicalPose),
                typeof(DotsRadialLogicalBounds));
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new float3(4f, 5f, 6f), out Omni.Logical.Position3 expectedPosition), Is.True);
            world.EntityManager.SetComponentData(validEntity, new DotsRadialLogicalPose
            {
                Position = expectedPosition,
                Basis = Omni.Logical.Matrix3x3.Identity,
                StableId = 7,
            });
            world.EntityManager.SetComponentData(validEntity, new DotsRadialLogicalBounds
            {
                Diameter = 3f,
            });

            var invalidProxy = (UnityEngine.Object)createProxy.Invoke(
                null, new object[] { world, validEntity });
            var validProxy = (UnityEngine.Object)createProxy.Invoke(
                null, new object[] { world, validEntity });
            try
            {
                var serializedProxy = new SerializedObject(invalidProxy);
                SerializedProperty entityIndex = serializedProxy.FindProperty("entityIndex");
                Assert.That(entityIndex, Is.Not.Null,
                    "Entities Editorのproxy field名が変わった場合はbridge契約を再確認します。");
                foreach (int invalidIndex in new[] { -1, int.MaxValue })
                {
                    serializedProxy.Update();
                    entityIndex.intValue = invalidIndex;
                    serializedProxy.ApplyModifiedPropertiesWithoutUndo();

                    bool invalidResolved = true;
                    Assert.DoesNotThrow(() => invalidResolved =
                        DotsRadialEntityNavigationBridge.TryResolveRegisteredSelection(
                            invalidProxy, out _, out _));
                    Assert.That(invalidResolved, Is.False,
                        $"範囲外Entity Index {invalidIndex}を持つ古いproxyは安全なMissでなければなりません。");
                }

                Assert.That(DotsRadialEntityNavigationBridge.TryResolveRegisteredSelection(
                    validProxy,
                    out Omni.Logical.Position3 resolvedPosition,
                    out Omni.Logical.Scalar resolvedDiameter), Is.True,
                    "古いproxyの直後もbridge resolverを登録状態のまま維持する必要があります。");
                Assert.That(resolvedPosition, Is.EqualTo(expectedPosition));
                Assert.That(resolvedDiameter.TryToFloat(out float diameter), Is.True);
                Assert.That(diameter, Is.EqualTo(3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(invalidProxy);
                UnityEngine.Object.DestroyImmediate(validProxy);
            }
        }

        [Test]
        public void EntitySelectionProxy_DisposedWorldFailsClosed()
        {
            Type proxyType = Type.GetType(
                "Unity.Entities.Editor.EntitySelectionProxy, Unity.Entities.Editor");
            Assert.That(proxyType, Is.Not.Null);
            MethodInfo createProxy = proxyType.GetMethod(
                "CreateInstance", BindingFlags.Static | BindingFlags.Public);
            Assert.That(createProxy, Is.Not.Null);

            var world = new World("DotsRadial disposed selection world test");
            Entity entity = world.EntityManager.CreateEntity(
                typeof(DotsRadialLogicalPose),
                typeof(DotsRadialLogicalBounds));
            world.EntityManager.SetComponentData(entity, new DotsRadialLogicalPose
            {
                Position = Omni.Logical.Position3.Zero,
                Basis = Omni.Logical.Matrix3x3.Identity,
                StableId = 91,
            });
            world.EntityManager.SetComponentData(entity, new DotsRadialLogicalBounds
            {
                Diameter = 2f,
            });
            var proxy = (UnityEngine.Object)createProxy.Invoke(
                null, new object[] { world, entity });
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                Assert.That(
                    DotsRadialEntityNavigationBridge.IsRegisteredSelectionOwned(
                        sceneView, proxy),
                    Is.True,
                    "生存中のDots EntityはStandard表示でもUnity標準Frameへ委譲できます。");
                world.Dispose();

                bool resolved = true;
                Assert.DoesNotThrow(() => resolved =
                    DotsRadialEntityNavigationBridge.TryResolveRegisteredSelection(
                        proxy, out _, out _));
                Assert.That(resolved, Is.False,
                    "破棄済みWorldを保持するProxyは例外を出さずFail Closedする必要があります。");
                Assert.That(
                    DotsRadialEntityNavigationBridge.IsRegisteredSelectionOwned(
                        sceneView, proxy),
                    Is.False,
                    "Standard表示でも破棄済みProxyを所有済みとして遅延フォーカスしてはいけません。");
            }
            finally
            {
                if (world.IsCreated)
                {
                    world.Dispose();
                }

                UnityEngine.Object.DestroyImmediate(sceneView);
                UnityEngine.Object.DestroyImmediate(proxy);
            }
        }

        [Test]
        public void GeneratedCatalog_ReferencesEveryShaderAndOwnsDevelopmentMaterials()
        {
            DotsRadialCatalogAsset catalog =
                AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(
                    DotsRadialSampleBuilder.CatalogPath);
            Assert.That(catalog, Is.Not.Null);
            Assert.That(catalog.Entries.Count, Is.EqualTo(17));
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                DotsRadialShaderDefinition definition = DotsRadialShaderDefinitions.All[index];
                Assert.That(entry.Material, Is.Not.Null, entry.Id);
                Assert.That(entry.Mesh, Is.Not.Null, entry.Id);
                // サンプルは標準URPのShaderで保存します（Radial版へはサンプル専用の変換で切り替える）。
                Assert.That(entry.Material.shader.name, Is.EqualTo(entry.StandardShaderName),
                    entry.Id + ": revert with Window/Omni Development/DOTS Radial/Revert Sample to Standard.");
                Assert.That(entry.Material.shader,
                    Is.EqualTo(AssetDatabase.LoadAssetAtPath<Shader>(definition.SourceAssetPath)), entry.Id);
                Assert.That(entry.Route, Is.EqualTo(definition.Route), entry.Id);
                Assert.That(entry.Material.enableInstancing,
                    Is.EqualTo(definition.Route == DotsRadialRenderRoute.EntitiesGraphics),
                    entry.Id);
                string materialPath = AssetDatabase.GetAssetPath(entry.Material);
                StringAssert.StartsWith(
                    "Assets/Omni/Experimental/Demos/Dots/Generated/Materials/",
                    materialPath,
                    entry.Id);
            }
        }

        [Test]
        public void GeneratedScenes_AreEntityOwnedAndRendererContractsArePresent()
        {
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                string report = DotsRadialSampleBuilder.Validate();
                StringAssert.Contains("catalog=17", report);
            }
            finally
            {
                if (setup.Any(value => !string.IsNullOrEmpty(value.path)))
                {
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                }
                else
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
            }
        }

        [Test]
        public void GeneratedRenderers_UseProductCameraPacketAndContainNoMissingFeatures()
        {
            UniversalRendererData forward =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(
                    DotsRadialSampleBuilder.ForwardPlusRendererPath);

            Assert.That(forward, Is.Not.Null);
            Assert.That(forward.rendererFeatures, Has.None.Null);
            Assert.That(forward.rendererFeatures.Count(feature =>
                feature is DotsRadialExplicitRendererFeature), Is.EqualTo(1));
            Assert.That(forward.rendererFeatures.Select(feature => feature.name),
                Does.Not.Contain("DOTS Radial Camera Packet"));
        }

        [Test]
        public void DevelopmentSample_RemainsOutsideProductAssetRoot()
        {
            string fullPath = Path.GetFullPath(DotsRadialSampleBuilder.Root);
            string productPath = Path.GetFullPath(OmniProductPaths.DevelopmentRoot);
            Assert.That(fullPath.StartsWith(productPath, StringComparison.OrdinalIgnoreCase), Is.False);
            Assert.That(DotsRadialSampleBuilder.Root, Does.StartWith("Assets/Omni/Experimental/"));
        }

        [Test]
        public void RenderAdapter_AcceptsOnlyItsConfiguredGameCamera()
        {
            var owner = new GameObject("Render camera ownership test");
            owner.SetActive(false);
            var configuredCameraObject = new GameObject("Configured camera");
            var otherCameraObject = new GameObject("Other camera");
            try
            {
                Camera configuredCamera = configuredCameraObject.AddComponent<Camera>();
                Camera otherCamera = otherCameraObject.AddComponent<Camera>();
                Assert.That(configuredCamera.cameraType, Is.EqualTo(CameraType.Game));

                DotsRadialBootstrap threeDimensional =
                    owner.AddComponent<DotsRadialBootstrap>();
                threeDimensional.Configure(
                    null, configuredCamera, DotsRadialLoadPreset.Gallery);
                Assert.That(threeDimensional.IsTargetCamera(configuredCamera), Is.True);
                Assert.That(threeDimensional.IsTargetCamera(otherCamera), Is.False);
                Assert.That(threeDimensional.IsTargetCamera(null), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
                UnityEngine.Object.DestroyImmediate(configuredCameraObject);
                UnityEngine.Object.DestroyImmediate(otherCameraObject);
            }
        }

        [Test]
        public void ExplanationCatalog_CoversAllShadersWithReadableCopy()
        {
            IReadOnlyList<DotsRadialExplanationCopy> explanations =
                DotsRadialExplanationCatalog.All;
            Assert.That(explanations.Count, Is.EqualTo(17));
            CollectionAssert.AreEqual(
                DotsRadialShaderDefinitions.All.Select(value => value.Id).ToArray(),
                explanations.Select(value => value.Id).ToArray());
            foreach (DotsRadialExplanationCopy explanation in explanations)
            {
                Assert.That(explanation.Summary, Is.Not.Null.And.Not.Empty, explanation.Id);
                Assert.That(explanation.Detail, Is.Not.Null.And.Not.Empty, explanation.Id);
                Assert.That(explanation.MeshLabel, Is.Not.Null.And.Not.Empty, explanation.Id);
            }
        }

        [Test]
        public void ExplanationTargets_AreBoundedIndependentlyOfLoadEntityCount()
        {
            DotsRadialCatalogAsset catalog =
                AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(
                    DotsRadialSampleBuilder.CatalogPath);
            Assert.That(catalog, Is.Not.Null);
            var targets = new List<DotsRadialExplanationTarget>();
            var owner = new GameObject("Explanation target test");
            owner.SetActive(false);
            try
            {
                DotsRadialBootstrap threeDimensional =
                    owner.AddComponent<DotsRadialBootstrap>();
                threeDimensional.Configure(
                    catalog, null, DotsRadialLoadPreset.Gallery);
                threeDimensional.CollectExplanationTargets(targets);
                Assert.That(targets.Count, Is.EqualTo(21));

                PropertyInfo loadCount = typeof(DotsRadialBootstrap).GetProperty(
                    nameof(DotsRadialBootstrap.LoadEntityCount),
                    BindingFlags.Instance | BindingFlags.Public);
                Assert.That(loadCount?.GetSetMethod(true), Is.Not.Null);
                loadCount.GetSetMethod(true).Invoke(threeDimensional, new object[] { 65536 });
                threeDimensional.SetUpdateRatio(1f);
                threeDimensional.CollectExplanationTargets(targets);
                Assert.That(targets.Count, Is.EqualTo(22));
                Assert.That(targets.Count(value =>
                    value.Kind == DotsRadialExplanationKind.LoadGroup), Is.EqualTo(1));
                Assert.That(targets.Single(value =>
                    value.Kind == DotsRadialExplanationKind.LoadGroup).Detail,
                    Does.Contain("100"));

            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void ExplanationSelection_PrioritizesExhibitsAndIgnoresOffscreenTargets()
        {
            var projected = new List<DotsRadialProjectedExplanationTarget>
            {
                new(2, "load", new Vector2(100f, 100f), 40f, 3f, 2, true),
                new(1, "architecture", new Vector2(100f, 100f), 40f, 2f, 1, true),
                new(0, "shader", new Vector2(100f, 100f), 40f, 4f, 0, true),
                new(3, "offscreen", new Vector2(100f, 100f), 40f, 1f, 0, false),
            };
            var hits = new List<int>();
            DotsRadialExplanationProjection.CollectHits(
                projected, new Vector2(100f, 100f), hits);
            Assert.That(hits.Select(index => projected[index].TargetIndex),
                Is.EqualTo(new[] { 0, 1, 2 }));
        }

        [Test]
        public void ExplanationBubble_ClampsToPanelAndAvoidsHud()
        {
            Vector2 position = DotsRadialExplanationProjection.ClampBubble(
                new Vector2(100f, 30f),
                new Vector2(350f, 200f),
                new Vector2(1080f, 720f),
                new Rect(12f, 12f, 560f, 380f));
            Assert.That(position.x, Is.GreaterThanOrEqualTo(582f));
            Assert.That(position.y, Is.InRange(10f, 510f));
        }

        [Test]
        public void HudUxml_ContainsExplanationInteractionElements()
        {
            VisualTreeAsset asset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                DotsRadialSampleBuilder.UxmlPath);
            Assert.That(asset, Is.Not.Null);
            TemplateContainer root = asset.CloneTree();
            foreach (string name in new[]
                     {
                         "interaction-surface", "target-marker",
                         "callout", "callout-title", "callout-summary", "callout-details",
                         "callout-close", "callout-next",
                     })
            {
                Assert.That(root.Q<VisualElement>(name), Is.Not.Null, name);
            }
        }
    }
}
