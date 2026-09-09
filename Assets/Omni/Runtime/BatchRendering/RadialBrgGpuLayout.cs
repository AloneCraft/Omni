using System;
using System.Runtime.InteropServices;
using Omni;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>
    /// CameraごとのBRG RawBuffer先頭に置く208 byteのヘッダーです。
    /// <para>
    /// 各viewは同じResident粒子recordを持っても、このヘッダーだけはCamera固有です。
    /// そのためGame View→Scene View→Game ViewでShader.SetGlobal*の競合を起こさず、
    /// Saturnシーンの比較Cameraが互いの投影行列を上書きしません。
    /// </para>
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct RadialBrgViewHeader
    {
        /// <summary>camera-relative mapped座標をclip座標へ変換するGPU投影行列です。</summary>
        public Matrix4x4 Projection;

        /// <summary>camera-relative mapped座標をview空間へ回す1行目です。</summary>
        public Vector4 ViewRow0;

        /// <summary>camera-relative mapped座標をview空間へ回す2行目です。</summary>
        public Vector4 ViewRow1;

        /// <summary>camera-relative mapped座標をview空間へ回す3行目です。</summary>
        public Vector4 ViewRow2;

        /// <summary>RadialScale、mode、linearRadius、log2ViewScaleの順に並べた値です。</summary>
        public Vector4 RadialSettings;

        /// <summary>warp中心から見たlogical eyeのmantissa xyzとexponent wです。</summary>
        public Vector4 EyeRelative;

        /// <summary>
        /// Saturn ringのorbit local座標をRadial warpが受け取るworld logical座標へ変換する行列です。
        /// 平行移動は粒子中心に、3x3部分はquadのoffsetへ適用します。
        /// </summary>
        public Matrix4x4 OrbitLocalToWorld;

        /// <summary>
        /// 最小のidentityヘッダーを返します。BRG単体のdiagnostic sceneで使い、
        /// 実際のSaturn描画ではRadialViewSnapshotから作成した値へ必ず置き換えます。
        /// </summary>
        public static RadialBrgViewHeader Identity
        {
            get
            {
                return new RadialBrgViewHeader
                {
                    Projection = Matrix4x4.identity,
                    ViewRow0 = new Vector4(1f, 0f, 0f, 0f),
                    ViewRow1 = new Vector4(0f, 1f, 0f, 0f),
                    ViewRow2 = new Vector4(0f, 0f, 1f, 0f),
                    RadialSettings = new Vector4(1f, -1f, 1f, 0f),
                    EyeRelative = Vector4.zero,
                    OrbitLocalToWorld = Matrix4x4.identity
                };
            }
        }

        /// <summary>全フィールドがGPUへ安全に渡せる有限値かを返します。</summary>
        public bool IsFinite()
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!float.IsFinite(this.Projection[row, column]))
                    {
                        return false;
                    }
                }
            }

            return IsFinite(this.ViewRow0) &&
                   IsFinite(this.ViewRow1) &&
                   IsFinite(this.ViewRow2) &&
                   IsFinite(this.RadialSettings) &&
                   IsFinite(this.EyeRelative) &&
                   IsFinite(this.OrbitLocalToWorld);
        }

        /// <summary>
        /// 公開済みのCamera SnapshotとGPU投影行列からCamera固有headerを作成します。
        /// Saturnシーンの <c>SaturnMesoBatchRenderer</c> が各Camera描画前に呼び、
        /// Shader.SetGlobal*を経由せずper-view RawBufferへ渡します。
        /// </summary>
        /// <param name="snapshot">RadialViewRegistryが同じCamera viewへ公開した不変Snapshotです。</param>
        /// <param name="gpuProjection">Camera.projectionMatrixをGPU座標へ変換した有限の行列です。</param>
        /// <param name="orbitLocalToWorld">orbit localをworld logical座標へ変換する有限行列です。</param>
        /// <param name="header">成功時の208 byte header。失敗時はIdentityで、呼び出し側は全Resident可視へ倒します。</param>
        /// <returns>Camera限定のBRG描画に安全なheaderを作れた場合はtrueです。</returns>
        public static bool TryCreate(
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            Matrix4x4 gpuProjection,
            Matrix4x4 orbitLocalToWorld,
            out RadialBrgViewHeader header)
        {
            header = Identity;
            if (!snapshot.IsBatchCameraView || !snapshot.GpuFrame.IsUsable)
            {
                return false;
            }

            Omni.Rendering.Radial.GpuFrame frame = snapshot.GpuFrame;
            header = new RadialBrgViewHeader
            {
                Projection = gpuProjection,
                ViewRow0 = frame.ViewRow0,
                ViewRow1 = frame.ViewRow1,
                ViewRow2 = frame.ViewRow2,
                RadialSettings = new Vector4(
                    frame.RadialScale,
                    frame.Mode,
                    frame.LinearRadius,
                    frame.Log2ViewScale),
                EyeRelative = new Vector4(
                    frame.EyeRelative.x,
                    frame.EyeRelative.y,
                    frame.EyeRelative.z,
                    frame.EyeRelativeExponent),
                OrbitLocalToWorld = orbitLocalToWorld
            };
            return header.IsFinite();
        }
        /// <summary>
        /// 互換用にidentityのorbit local変換でheaderを作成します。
        /// 実際のSaturn描画では、orbit originの <see cref="Transform.localToWorldMatrix"/> を渡す
        /// 4引数版を使わなければなりません。
        /// </summary>
        /// <param name="snapshot">RadialViewRegistryが同じCamera viewへ公開した不変Snapshotです。</param>
        /// <param name="gpuProjection">Camera.projectionMatrixをGPU座標へ変換した有限の行列です。</param>
        /// <param name="header">成功時の208 byte headerです。</param>
        /// <returns>Camera限定のBRG描画に安全なheaderを作れた場合はtrueです。</returns>
        public static bool TryCreate(
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            Matrix4x4 gpuProjection,
            out RadialBrgViewHeader header)
        {
            return TryCreate(in snapshot, gpuProjection, Matrix4x4.identity, out header);
        }


        private static bool IsFinite(Vector4 value)
        {
            return float.IsFinite(value.x) &&
                   float.IsFinite(value.y) &&
                   float.IsFinite(value.z) &&
                   float.IsFinite(value.w);
        }

        private static bool IsFinite(Matrix4x4 value)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!float.IsFinite(value[row, column]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Saturn Meso粒子の32 byte recordとBRG RawBufferの固定レイアウトです。
    /// <para>
    /// record自体の生成責務はSaturn Coreにあり、この型はDOTS metadataとbyte offsetだけを唯一の
    /// 真実源として管理します。Shaderは同じoffsetをRadialBrgParticle.hlslから読むため、
    /// C#とHLSLのlayoutずれを検出できます。
    /// </para>
    /// </summary>
    public static class RadialBrgGpuLayout
    {
        /// <summary>1粒子recordの固定byte数です。</summary>
        public const int ParticleRecordByteSize = 32;

        /// <summary>Camera固有ヘッダーの固定byte数です。</summary>
        public const int HeaderByteSize = 208;

        /// <summary>粒子recordを <c>GraphicsBuffer.SetData&lt;uint&gt;</c> で書き込む先頭word indexです。</summary>
        public const int ParticleDataOffsetWords = HeaderByteSize / sizeof(uint);

        /// <summary>orbit local→world行列のRawBuffer byte offsetです。</summary>
        public const uint OrbitLocalToWorldOffset = 144U;

        /// <summary>DOTS metadataでper-instance offsetを有効化するbitです。</summary>
        public const uint PerInstanceDataBit = 0x80000000U;

        /// <summary>BRG batchへ渡すmetadata数です。</summary>
        public const int MetadataCount = 8;

        private static readonly int s_ProjectionId = Shader.PropertyToID("_RadialBrgProjection");
        private static readonly int s_ViewRow0Id = Shader.PropertyToID("_RadialBrgViewRow0");
        private static readonly int s_ViewRow1Id = Shader.PropertyToID("_RadialBrgViewRow1");
        private static readonly int s_ViewRow2Id = Shader.PropertyToID("_RadialBrgViewRow2");
        private static readonly int s_RadialSettingsId = Shader.PropertyToID("_RadialBrgRadialSettings");
        private static readonly int s_EyeRelativeId = Shader.PropertyToID("_RadialBrgEyeRelative");
        private static readonly int s_OrbitLocalToWorldId = Shader.PropertyToID("_RadialBrgOrbitLocalToWorld");
        private static readonly int s_ParticleAddressId = Shader.PropertyToID("_RadialBrgParticleAddress");

        /// <summary>
        /// このlayoutがC#側で想定したbyte数と一致するかを返します。
        /// Sceneの初期化時にfalseならBRGを使わずMacroOnlyへ縮退します。
        /// </summary>
        public static bool IsHeaderLayoutValid()
        {
            return UnsafeUtility.SizeOf<RadialBrgViewHeader>() == HeaderByteSize;
        }

        /// <summary>
        /// RawBuffer向けのDOTS metadataをadapter所有の一時NativeArrayへ書き込みます。
        /// <param name="metadata">長さ8以上のadapter確保済み配列。null相当または短い配列には書き込みません。</param>
        /// </summary>
        public static void WriteMetadata(NativeArray<MetadataValue> metadata)
        {
            if (!metadata.IsCreated || metadata.Length < MetadataCount)
            {
                throw new ArgumentException("Radial BRG metadata requires eight entries.", nameof(metadata));
            }

            metadata[0] = new MetadataValue
            {
                NameID = s_ProjectionId,
                Value = 0U
            };
            metadata[1] = new MetadataValue
            {
                NameID = s_ViewRow0Id,
                Value = 64U
            };
            metadata[2] = new MetadataValue
            {
                NameID = s_ViewRow1Id,
                Value = 80U
            };
            metadata[3] = new MetadataValue
            {
                NameID = s_ViewRow2Id,
                Value = 96U
            };
            metadata[4] = new MetadataValue
            {
                NameID = s_RadialSettingsId,
                Value = 112U
            };
            metadata[5] = new MetadataValue
            {
                NameID = s_EyeRelativeId,
                Value = 128U
            };
            metadata[6] = new MetadataValue
            {
                NameID = s_OrbitLocalToWorldId,
                Value = OrbitLocalToWorldOffset
            };
            metadata[7] = new MetadataValue
            {
                NameID = s_ParticleAddressId,
                Value = HeaderByteSize
            };
        }
    }
}
