using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Omni.Localization;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>Unity標準GPUDrivenと同じ48 byteのDOTS packed matrixです。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RadialPackedMatrix
    {
        /// <summary>packed matrixの先頭4成分です。</summary>
        public Vector4 Packed0;

        /// <summary>packed matrixの中間4成分です。</summary>
        public Vector4 Packed1;

        /// <summary>packed matrixの末尾4成分です。</summary>
        public Vector4 Packed2;

        /// <summary>UnityのMatrix4x4をDOTS shaderが読む4x3配置へ変換します。</summary>
        public static RadialPackedMatrix FromMatrix(in Matrix4x4 matrix)
        {
            return new RadialPackedMatrix
            {
                Packed0 = new Vector4(matrix.m00, matrix.m10, matrix.m20, matrix.m01),
                Packed1 = new Vector4(matrix.m11, matrix.m21, matrix.m02, matrix.m12),
                Packed2 = new Vector4(matrix.m22, matrix.m03, matrix.m13, matrix.m23)
            };
        }
    }

    /// <summary>
    /// Scene BRGが共有するRaw GraphicsBufferのSoA配置です。
    /// Instance 0は0行列sentinel、実Renderer submeshは1始まりで格納します。
    /// </summary>
    public readonly struct RadialSceneBatchGpuLayout
    {
        /// <summary>Scene residentのper-instance DOTS metadata数です。</summary>
        public const int SceneMetadataCount = 20;

        /// <summary>cameraごとにBRGへ登録する固定packetのVector4数です。</summary>
        public const int CameraPacketVectorCount = 14;

        /// <summary>同時に保持できるBRG camera packet slot数です。</summary>
        public const int CameraPacketCapacity = 64;

        /// <summary>Scene residentとcamera packetを合わせたDOTS metadata数です。</summary>
        public const int MetadataCount = SceneMetadataCount + CameraPacketVectorCount;

        /// <summary>BRGのper-instance metadata bitです。</summary>
        public const uint PerInstanceDataBit = 0x80000000U;

        /// <summary>Unity標準のdefault metadata参照を安全にする先頭ゼロ領域です。</summary>
        public const int HeaderByteCount = 64;

        /// <summary>camera packet 1 slotのbyte数です。</summary>
        public const int CameraPacketByteCount = CameraPacketVectorCount * sizeof(float) * 4;

        private RadialSceneBatchGpuLayout(
            int instanceCapacity,
            int objectToWorldOffset,
            int worldToObjectOffset,
            int previousObjectToWorldOffset,
            int previousWorldToObjectOffset,
            int lightmapScaleOffsetOffset,
            int sphericalHarmonicsOffset,
            int radialUseTransformOffset,
            int radialTransformRelativeOffset,
            int radialTransformExponentsOffset,
            int radialBasisRow0Offset,
            int radialBasisRow1Offset,
            int radialBasisRow2Offset,
            int radialNormalRow0Offset,
            int radialNormalRow1Offset,
            int radialNormalRow2Offset,
            int radialUseRigidAnchorOffset,
            int radialLabelVisibleOffset,
            int cameraRelativeTransformRelativeOffset,
            int cameraRelativeTransformExponentsOffset,
            int facePlaneEyeObjectHighOffset,
            int facePlaneEyeObjectLowOffset,
            int cameraPacketOffset,
            int totalByteCount)
        {
            InstanceCapacity = instanceCapacity;
            ObjectToWorldOffset = objectToWorldOffset;
            WorldToObjectOffset = worldToObjectOffset;
            PreviousObjectToWorldOffset = previousObjectToWorldOffset;
            PreviousWorldToObjectOffset = previousWorldToObjectOffset;
            LightmapScaleOffsetOffset = lightmapScaleOffsetOffset;
            SphericalHarmonicsOffset = sphericalHarmonicsOffset;
            RadialUseTransformOffset = radialUseTransformOffset;
            RadialTransformRelativeOffset = radialTransformRelativeOffset;
            RadialTransformExponentsOffset = radialTransformExponentsOffset;
            RadialBasisRow0Offset = radialBasisRow0Offset;
            RadialBasisRow1Offset = radialBasisRow1Offset;
            RadialBasisRow2Offset = radialBasisRow2Offset;
            RadialNormalRow0Offset = radialNormalRow0Offset;
            RadialNormalRow1Offset = radialNormalRow1Offset;
            RadialNormalRow2Offset = radialNormalRow2Offset;
            RadialUseRigidAnchorOffset = radialUseRigidAnchorOffset;
            RadialLabelVisibleOffset = radialLabelVisibleOffset;
            CameraRelativeTransformRelativeOffset = cameraRelativeTransformRelativeOffset;
            CameraRelativeTransformExponentsOffset = cameraRelativeTransformExponentsOffset;
            FacePlaneEyeObjectHighOffset = facePlaneEyeObjectHighOffset;
            FacePlaneEyeObjectLowOffset = facePlaneEyeObjectLowOffset;
            CameraPacketOffset = cameraPacketOffset;
            TotalByteCount = totalByteCount;
        }

        /// <summary>sentinelを含むinstance slot数です。</summary>
        public int InstanceCapacity { get; }

        /// <summary>現在ObjectToWorld配列のbyte offsetです。</summary>
        public int ObjectToWorldOffset { get; }

        /// <summary>現在WorldToObject配列のbyte offsetです。</summary>
        public int WorldToObjectOffset { get; }

        /// <summary>前フレームObjectToWorld配列のbyte offsetです。</summary>
        public int PreviousObjectToWorldOffset { get; }

        /// <summary>前フレームWorldToObject配列のbyte offsetです。</summary>
        public int PreviousWorldToObjectOffset { get; }

        /// <summary>unity_LightmapST配列のbyte offsetです。</summary>
        public int LightmapScaleOffsetOffset { get; }

        /// <summary>unity_SHCoefficients配列のbyte offsetです。</summary>
        public int SphericalHarmonicsOffset { get; }

        /// <summary>UseRadialTransform配列のbyte offsetです。</summary>
        public int RadialUseTransformOffset { get; }

        /// <summary>RadialTransformRelative配列のbyte offsetです。</summary>
        public int RadialTransformRelativeOffset { get; }

        /// <summary>RadialTransformExponents配列のbyte offsetです。</summary>
        public int RadialTransformExponentsOffset { get; }

        /// <summary>Radial basis row 0配列のbyte offsetです。</summary>
        public int RadialBasisRow0Offset { get; }

        /// <summary>Radial basis row 1配列のbyte offsetです。</summary>
        public int RadialBasisRow1Offset { get; }

        /// <summary>Radial basis row 2配列のbyte offsetです。</summary>
        public int RadialBasisRow2Offset { get; }

        /// <summary>Radial normal row 0配列のbyte offsetです。</summary>
        public int RadialNormalRow0Offset { get; }

        /// <summary>Radial normal row 1配列のbyte offsetです。</summary>
        public int RadialNormalRow1Offset { get; }

        /// <summary>Radial normal row 2配列のbyte offsetです。</summary>
        public int RadialNormalRow2Offset { get; }

        /// <summary>UseRigidAnchor配列のbyte offsetです。</summary>
        public int RadialUseRigidAnchorOffset { get; }

        /// <summary>LabelVisible配列のbyte offsetです。</summary>
        public int RadialLabelVisibleOffset { get; }

        /// <summary>
        /// cameraごとに分離したRadialTransformRelative配列のslot 0先頭byte offsetです。
        /// この領域は巨大な絶対値をGPUで減算せず、Logical中心との差分をCPUで符号化した値を持ちます。
        /// </summary>
        public int CameraRelativeTransformRelativeOffset { get; }

        /// <summary>
        /// cameraごとに分離したRadialTransformExponents配列のslot 0先頭byte offsetです。
        /// </summary>
        public int CameraRelativeTransformExponentsOffset { get; }

        /// <summary>
        /// cameraごとに分離した「描画の中心を物体座標で表した値」の上位 float(xyz、w=使える印)配列の slot 0 先頭 byte offset です。
        /// 交点方式(面と視線の交点)が面までの距離を物体座標で測るために使います(<see cref="Omni.Rendering.Radial.FacePlaneEyeObject"/>)。
        /// </summary>
        public int FacePlaneEyeObjectHighOffset { get; }

        /// <summary>同じ値の下位 float(xyz)配列の slot 0 先頭 byte offset です。</summary>
        public int FacePlaneEyeObjectLowOffset { get; }

        /// <summary>Raw GraphicsBuffer全体のbyte数です。</summary>
        public int TotalByteCount { get; }

        /// <summary>camera packet slot 0のbyte offsetです。</summary>
        public int CameraPacketOffset { get; }

        /// <summary>全DOTS property先頭offsetを列挙します。Editor検証とテスト専用です。</summary>
        public IReadOnlyList<int> PropertyOffsets => new[]
        {
            ObjectToWorldOffset,
            WorldToObjectOffset,
            PreviousObjectToWorldOffset,
            PreviousWorldToObjectOffset,
            LightmapScaleOffsetOffset,
            SphericalHarmonicsOffset,
            RadialUseTransformOffset,
            RadialTransformRelativeOffset,
            RadialTransformExponentsOffset,
            RadialBasisRow0Offset,
            RadialBasisRow1Offset,
            RadialBasisRow2Offset,
            RadialNormalRow0Offset,
            RadialNormalRow1Offset,
            RadialNormalRow2Offset,
            RadialUseRigidAnchorOffset,
            RadialLabelVisibleOffset,
            CameraRelativeTransformRelativeOffset,
            CameraRelativeTransformExponentsOffset,
            FacePlaneEyeObjectHighOffset,
            FacePlaneEyeObjectLowOffset
        };

        /// <summary>instance容量から重複しないSoA配置を構築します。</summary>
        /// <param name="instanceCapacity">sentinelを含む1以上のslot数です。</param>
        public static RadialSceneBatchGpuLayout Create(int instanceCapacity)
        {
            if (instanceCapacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(instanceCapacity));
            }

            int cursor = HeaderByteCount;
            int objectToWorld = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<RadialPackedMatrix>());
            int worldToObject = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<RadialPackedMatrix>());
            int previousObjectToWorld = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<RadialPackedMatrix>());
            int previousWorldToObject = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<RadialPackedMatrix>());
            int lightmap = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int sphericalHarmonics = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<SHCoefficients>());
            int useTransform = Allocate(ref cursor, instanceCapacity, sizeof(float));
            int transformRelative = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int transformExponents = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int basisRow0 = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int basisRow1 = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int basisRow2 = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int normalRow0 = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int normalRow1 = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int normalRow2 = Allocate(ref cursor, instanceCapacity, Marshal.SizeOf<Vector4>());
            int useRigidAnchor = Allocate(ref cursor, instanceCapacity, sizeof(float));
            int labelVisible = Allocate(ref cursor, instanceCapacity, sizeof(float));
            int cameraRelativeTransform = Allocate(
                ref cursor,
                checked(instanceCapacity * CameraPacketCapacity),
                Marshal.SizeOf<Vector4>());
            int cameraRelativeExponents = Allocate(
                ref cursor,
                checked(instanceCapacity * CameraPacketCapacity),
                Marshal.SizeOf<Vector4>());
            int facePlaneEyeObjectHigh = Allocate(
                ref cursor,
                checked(instanceCapacity * CameraPacketCapacity),
                Marshal.SizeOf<Vector4>());
            int facePlaneEyeObjectLow = Allocate(
                ref cursor,
                checked(instanceCapacity * CameraPacketCapacity),
                Marshal.SizeOf<Vector4>());
            int cameraPacketOffset = Align16(cursor);
            int total = checked(cameraPacketOffset +
                checked(CameraPacketCapacity * CameraPacketByteCount));

            return new RadialSceneBatchGpuLayout(
                instanceCapacity,
                objectToWorld,
                worldToObject,
                previousObjectToWorld,
                previousWorldToObject,
                lightmap,
                sphericalHarmonics,
                useTransform,
                transformRelative,
                transformExponents,
                basisRow0,
                basisRow1,
                basisRow2,
                normalRow0,
                normalRow1,
                normalRow2,
                useRigidAnchor,
                labelVisible,
                cameraRelativeTransform,
                cameraRelativeExponents,
                facePlaneEyeObjectHigh,
                facePlaneEyeObjectLow,
                cameraPacketOffset,
                total);
        }

        /// <summary>slot 0のcamera packetを参照するDOTS metadataを構築します。</summary>
        public void WriteMetadata(NativeArray<MetadataValue> metadata)
        {
            WriteMetadata(metadata, cameraPacketSlot: 0);
        }

        /// <summary>
        /// 指定camera packet slotの固定値を参照するDOTS metadataを構築します。
        /// Scene resident値は従来どおりper-instance、camera値は固定アドレスです。
        /// </summary>
        public void WriteMetadata(
            NativeArray<MetadataValue> metadata,
            int cameraPacketSlot)
        {
            if (metadata.Length < MetadataCount)
            {
                throw new ArgumentException("Scene BRG metadata array is too small.", nameof(metadata));
            }

            if (cameraPacketSlot < 0 || cameraPacketSlot >= CameraPacketCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(cameraPacketSlot));
            }

            int index = 0;
            Write(metadata, ref index, "unity_ObjectToWorld", ObjectToWorldOffset);
            Write(metadata, ref index, "unity_WorldToObject", WorldToObjectOffset);
            Write(metadata, ref index, "unity_MatrixPreviousM", PreviousObjectToWorldOffset);
            Write(metadata, ref index, "unity_MatrixPreviousMI", PreviousWorldToObjectOffset);
            Write(metadata, ref index, "unity_LightmapST", LightmapScaleOffsetOffset);
            // lightmapごとに単一sliceのTexture2DArrayを登録するため、常にslice 0を読みます。
            WriteConstant(
                metadata,
                ref index,
                "unity_LightmapIndex",
                HeaderByteCount - Marshal.SizeOf<Vector4>());
            Write(metadata, ref index, "unity_SHCoefficients", SphericalHarmonicsOffset);
            Write(metadata, ref index, "_RadialGlobal_UseRadialTransform", RadialUseTransformOffset);
            Write(metadata, ref index, "_RadialGlobal_RadialTransformRelative",
                GetCameraRelativeTransformRelativeOffset(cameraPacketSlot));
            Write(metadata, ref index, "_RadialGlobal_RadialTransformExponents",
                GetCameraRelativeTransformExponentsOffset(cameraPacketSlot));
            Write(metadata, ref index, "_RadialGlobal_RadialTransformBasisRow0", RadialBasisRow0Offset);
            Write(metadata, ref index, "_RadialGlobal_RadialTransformBasisRow1", RadialBasisRow1Offset);
            Write(metadata, ref index, "_RadialGlobal_RadialTransformBasisRow2", RadialBasisRow2Offset);
            Write(metadata, ref index, "_RadialGlobal_RadialTransformNormalRow0", RadialNormalRow0Offset);
            Write(metadata, ref index, "_RadialGlobal_RadialTransformNormalRow1", RadialNormalRow1Offset);
            Write(metadata, ref index, "_RadialGlobal_RadialTransformNormalRow2", RadialNormalRow2Offset);
            Write(metadata, ref index, "_RadialGlobal_UseRigidAnchor", RadialUseRigidAnchorOffset);
            Write(metadata, ref index, "_RadialGlobal_LabelVisible", RadialLabelVisibleOffset);
            Write(metadata, ref index, "_RadialGlobal_FacePlaneEyeObjectHigh",
                GetFacePlaneEyeObjectHighOffset(cameraPacketSlot));
            Write(metadata, ref index, "_RadialGlobal_FacePlaneEyeObjectLow",
                GetFacePlaneEyeObjectLowOffset(cameraPacketSlot));

            int cameraOffset = GetCameraPacketOffset(cameraPacketSlot);
            WriteConstant(metadata, ref index, "_OmniRadialCamera_State", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_Curve", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_EyeRelative", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_OriginRelative", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_ViewRow0", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_ViewRow1", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_ViewRow2", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_PreviousState", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_PreviousCurve", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_PreviousEyeRelative", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_PreviousCenterShift", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_PreviousViewRow0", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_PreviousViewRow1", cameraOffset);
            cameraOffset += sizeof(float) * 4;
            WriteConstant(metadata, ref index, "_OmniRadialCamera_PreviousViewRow2", cameraOffset);
        }

        /// <summary>camera packet slotの先頭byte offsetを返します。</summary>
        public int GetCameraPacketOffset(int cameraPacketSlot)
        {
            if (cameraPacketSlot < 0 || cameraPacketSlot >= CameraPacketCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(cameraPacketSlot));
            }

            return checked(CameraPacketOffset +
                cameraPacketSlot * CameraPacketByteCount);
        }

        /// <summary>指定camera slotの相対位置配列先頭byte offsetを返します。</summary>
        public int GetCameraRelativeTransformRelativeOffset(int cameraPacketSlot)
        {
            return GetCameraRelativeTransformOffset(
                CameraRelativeTransformRelativeOffset,
                cameraPacketSlot);
        }

        /// <summary>指定camera slotの相対位置指数配列先頭byte offsetを返します。</summary>
        public int GetCameraRelativeTransformExponentsOffset(int cameraPacketSlot)
        {
            return GetCameraRelativeTransformOffset(
                CameraRelativeTransformExponentsOffset,
                cameraPacketSlot);
        }

        /// <summary>指定camera slotの「描画の中心を物体座標で表した値」(上位)配列先頭byte offsetを返します。</summary>
        public int GetFacePlaneEyeObjectHighOffset(int cameraPacketSlot)
        {
            return GetCameraRelativeTransformOffset(
                FacePlaneEyeObjectHighOffset,
                cameraPacketSlot);
        }

        /// <summary>指定camera slotの「描画の中心を物体座標で表した値」(下位)配列先頭byte offsetを返します。</summary>
        public int GetFacePlaneEyeObjectLowOffset(int cameraPacketSlot)
        {
            return GetCameraRelativeTransformOffset(
                FacePlaneEyeObjectLowOffset,
                cameraPacketSlot);
        }

        /// <summary>配置が有限範囲かつ昇順・16 byte整列かを検証します。</summary>
        public bool Validate(out string reason)
        {
            reason = string.Empty;
            if (InstanceCapacity <= 0 || TotalByteCount <= HeaderByteCount ||
                TotalByteCount % 16 != 0 || CameraPacketOffset % 16 != 0)
            {
                reason = OmniL10n.Tr("Scene BRG GPU layout has an invalid capacity or total size.");
                return false;
            }

            int previous = HeaderByteCount - 1;
            foreach (int offset in PropertyOffsets)
            {
                if (offset < HeaderByteCount || offset % 16 != 0 || offset <= previous)
                {
                    reason = OmniL10n.Tr("Scene BRG GPU property offset is invalid: {0}.", offset);
                    return false;
                }

                previous = offset;
            }

            if (CameraPacketOffset <= previous ||
                CameraPacketOffset + CameraPacketCapacity * CameraPacketByteCount != TotalByteCount)
            {
                reason = OmniL10n.Tr("Scene BRG camera packet region is invalid.");
                return false;
            }

            return true;
        }

        private int GetCameraRelativeTransformOffset(
            int baseOffset,
            int cameraPacketSlot)
        {
            if (cameraPacketSlot < 0 || cameraPacketSlot >= CameraPacketCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(cameraPacketSlot));
            }

            return checked(baseOffset +
                cameraPacketSlot * InstanceCapacity * Marshal.SizeOf<Vector4>());
        }

        private static int Allocate(ref int cursor, int count, int elementByteCount)
        {
            cursor = Align16(cursor);
            int offset = cursor;
            cursor = checked(cursor + checked(count * elementByteCount));
            return offset;
        }

        private static void Write(
            NativeArray<MetadataValue> metadata,
            ref int index,
            string propertyName,
            int byteOffset)
        {
            metadata[index++] = new MetadataValue
            {
                NameID = Shader.PropertyToID(propertyName),
                Value = PerInstanceDataBit | (uint)byteOffset
            };
        }

        private static void WriteConstant(
            NativeArray<MetadataValue> metadata,
            ref int index,
            string propertyName,
            int byteOffset)
        {
            metadata[index++] = new MetadataValue
            {
                NameID = Shader.PropertyToID(propertyName),
                Value = (uint)byteOffset
            };
        }

        private static int Align16(int value) => checked((value + 15) & ~15);
    }
}
