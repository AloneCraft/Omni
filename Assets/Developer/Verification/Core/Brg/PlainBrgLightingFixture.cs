using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification
{
    /// <summary>
    /// Omni を通さない、素の BatchRendererGroup で標準の URP/Lit を描く検証用の部品です。
    /// 「Forward の Renderer では BRG（DOTS instancing）の物体に追加ライトが当たらない」という制限が、Omni に固有ではなく
    /// 標準の URP でも同じかを確かめるために使います。Radial も Scene BRG も使いません。
    /// 各 <see cref="Item"/> は、Mesh・Material・位置を決める Transform の組で、1つの BRG instance として描かれます。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PlainBrgLightingFixture : MonoBehaviour
    {
        [Serializable]
        public struct Item
        {
            public Mesh mesh;
            public Material material;
            /// <summary>この物体の位置・向き・大きさを決める Transform（Renderer は持たない空のObject）。</summary>
            public Transform anchor;
            public bool castShadows;
            public bool receiveShadows;
        }

        // DOTS instancing の float3x4 は 12 float（48 byte）。BRG の Raw buffer の先頭 64 byte はゼロ行列で、
        // その後ろに instance ごとの配列を置く（per-instance の印は最上位 bit）。
        private const int MatrixBytes = 48;
        private const int ZeroHeaderBytes = 64;
        private const uint PerInstanceDataBit = 0x80000000U;

        [SerializeField] private Item[] items = Array.Empty<Item>();

        private BatchRendererGroup m_Group;
        private GraphicsBuffer m_Buffer;
        private BatchID m_Batch;
        private BatchMeshID[] m_Meshes;
        private BatchMaterialID[] m_Materials;
        private int m_CameraCulls;
        private int m_LightCulls;
        private int m_LastDrawCommandCount;
        private bool m_RebuildRequested;
        private bool m_ShadowCastersEnabled = true;

        /// <summary>この部品が BRG で描く物体の数。</summary>
        public int ItemCount => items == null ? 0 : items.Length;

        /// <summary>BRG が Camera の視点で呼ばれた回数（描かれたことの証拠）。</summary>
        public int CameraCullCount => m_CameraCulls;

        /// <summary>BRG が影（Light の視点）で呼ばれた回数。</summary>
        public int LightCullCount => m_LightCulls;

        /// <summary>直近の呼び出しで返した描画命令の数。</summary>
        public int LastDrawCommandCount => m_LastDrawCommandCount;

        public bool IsBuilt => m_Group != null;

        /// <summary>
        /// false にすると、全 instance が影を落とさなくなります（影の有無を ON/OFF の差で測るため）。
        /// 描画命令は毎回の呼び出しで作るので、作り直しは要りません。
        /// </summary>
        public bool ShadowCastersEnabled
        {
            get => m_ShadowCastersEnabled;
            set => m_ShadowCastersEnabled = value;
        }

        public void SetItems(Item[] value)
        {
            items = value ?? Array.Empty<Item>();
            m_RebuildRequested = true;
            if (isActiveAndEnabled)
            {
                Rebuild();
            }
        }

        public void ResetCounters()
        {
            m_CameraCulls = 0;
            m_LightCulls = 0;
            m_LastDrawCommandCount = 0;
        }

        private void OnEnable()
        {
            Rebuild();
        }

        private void OnDisable()
        {
            Release();
        }

        private void OnValidate()
        {
            m_RebuildRequested = true;
        }

        private void Update()
        {
            // 位置が動いたときも、Inspector で並びを変えたときも、同じ経路で作り直す。
            if (m_RebuildRequested && isActiveAndEnabled)
            {
                Rebuild();
            }
        }

        /// <summary>全 instance の行列を読み直して BRG を作り直します。</summary>
        public void Rebuild()
        {
            Release();
            m_RebuildRequested = false;
            int count = ItemCount;
            if (count == 0)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                if (items[i].mesh == null || items[i].material == null)
                {
                    throw new InvalidOperationException(
                        name + ": BRG item " + i + " needs a Mesh and a Material.");
                }
            }

            int objectToWorldOffset = ZeroHeaderBytes;
            int worldToObjectOffset = ZeroHeaderBytes + count * MatrixBytes;
            int totalBytes = ZeroHeaderBytes + count * MatrixBytes * 2;
            var data = new float[totalBytes / sizeof(float)];
            for (int i = 0; i < count; i++)
            {
                Matrix4x4 objectToWorld = items[i].anchor != null
                    ? items[i].anchor.localToWorldMatrix
                    : Matrix4x4.identity;
                WriteMatrix(data, objectToWorldOffset + i * MatrixBytes, objectToWorld);
                WriteMatrix(data, worldToObjectOffset + i * MatrixBytes, objectToWorld.inverse);
            }

            m_Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Raw, data.Length, sizeof(float));
            m_Buffer.SetData(data);
            m_Group = new BatchRendererGroup(new BatchRendererGroupCreateInfo
            {
                cullingCallback = Cull,
                userContext = IntPtr.Zero
            });
            m_Group.SetEnabledViewTypes(new[] { BatchCullingViewType.Camera, BatchCullingViewType.Light });
            m_Group.SetGlobalBounds(new Bounds(Vector3.zero, Vector3.one * 100000f));

            m_Meshes = new BatchMeshID[count];
            m_Materials = new BatchMaterialID[count];
            for (int i = 0; i < count; i++)
            {
                m_Meshes[i] = m_Group.RegisterMesh(items[i].mesh);
                m_Materials[i] = m_Group.RegisterMaterial(items[i].material);
            }

            using var metadata = new NativeArray<MetadataValue>(new[]
            {
                new MetadataValue
                {
                    NameID = Shader.PropertyToID("unity_ObjectToWorld"),
                    Value = PerInstanceDataBit | (uint)objectToWorldOffset
                },
                new MetadataValue
                {
                    NameID = Shader.PropertyToID("unity_WorldToObject"),
                    Value = PerInstanceDataBit | (uint)worldToObjectOffset
                }
            }, Allocator.Temp);
            m_Batch = m_Group.AddBatch(metadata, m_Buffer.bufferHandle);
        }

        private void Release()
        {
            if (m_Group != null)
            {
                m_Group.Dispose();
                m_Group = null;
            }

            if (m_Buffer != null)
            {
                m_Buffer.Dispose();
                m_Buffer = null;
            }

            m_Meshes = null;
            m_Materials = null;
        }

        // Unity の DOTS float3x4 は列優先で、4列目（平行移動）まで 12 float。
        private static void WriteMatrix(float[] data, int byteOffset, Matrix4x4 m)
        {
            int o = byteOffset / sizeof(float);
            data[o + 0] = m.m00; data[o + 1] = m.m10; data[o + 2] = m.m20;
            data[o + 3] = m.m01; data[o + 4] = m.m11; data[o + 5] = m.m21;
            data[o + 6] = m.m02; data[o + 7] = m.m12; data[o + 8] = m.m22;
            data[o + 9] = m.m03; data[o + 10] = m.m13; data[o + 11] = m.m23;
        }

        private unsafe JobHandle Cull(
            BatchRendererGroup group,
            BatchCullingContext context,
            BatchCullingOutput output,
            IntPtr userContext)
        {
            int count = ItemCount;
            if (count == 0 || m_Meshes == null)
            {
                return default;
            }

            if (context.viewType == BatchCullingViewType.Light)
            {
                m_LightCulls++;
            }
            else
            {
                m_CameraCulls++;
            }

            byte layer = (byte)gameObject.layer;
            if ((context.cullingLayerMask & (1u << layer)) == 0)
            {
                return default;
            }

            var commands = Allocate<BatchDrawCommand>(count);
            var ranges = Allocate<BatchDrawRange>(count);
            var visible = Allocate<int>(count);
            for (int i = 0; i < count; i++)
            {
                visible[i] = i;
                commands[i] = new BatchDrawCommand
                {
                    visibleOffset = (uint)i,
                    visibleCount = 1,
                    batchID = m_Batch,
                    materialID = m_Materials[i],
                    meshID = m_Meshes[i],
                    submeshIndex = 0,
                    splitVisibilityMask = 0xff,
                    flags = BatchDrawCommandFlags.None,
                    lightmapIndex = ushort.MaxValue,
                    sortingPosition = 0
                };
                ranges[i] = new BatchDrawRange
                {
                    drawCommandsType = BatchDrawCommandType.Direct,
                    drawCommandsBegin = (uint)i,
                    drawCommandsCount = 1,
                    filterSettings = new BatchFilterSettings
                    {
                        layer = layer,
                        renderingLayerMask = 0xffffffffu,
                        motionMode = MotionVectorGenerationMode.Camera,
                        shadowCastingMode = items[i].castShadows && m_ShadowCastersEnabled
                            ? ShadowCastingMode.On
                            : ShadowCastingMode.Off,
                        receiveShadows = items[i].receiveShadows,
                        staticShadowCaster = false,
                        allDepthSorted = false,
                        sceneCullingMask = ulong.MaxValue
                    }
                };
            }

            var destination = (BatchCullingOutputDrawCommands*)output.drawCommands.GetUnsafePtr();
            *destination = new BatchCullingOutputDrawCommands
            {
                drawCommands = commands,
                drawCommandCount = count,
                drawRanges = ranges,
                drawRangeCount = count,
                visibleInstances = visible,
                visibleInstanceCount = count
            };
            m_LastDrawCommandCount = count;
            return default;
        }

        private static unsafe T* Allocate<T>(int count) where T : unmanaged
        {
            return (T*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<T>() * count, UnsafeUtility.AlignOf<T>(), Allocator.TempJob);
        }
    }
}
