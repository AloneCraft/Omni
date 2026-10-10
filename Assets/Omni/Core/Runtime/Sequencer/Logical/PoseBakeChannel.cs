using System;
using Omni.Core;
using UnityEngine;

namespace Omni.Logical{
    /// <summary>1本のベイクチャンネルが何を駆動するかです。</summary>
    public enum PoseBakeChannelKind{
        /// <summary>カメラの姿勢（位置・回転・画角・クリップ範囲）。</summary>
        CameraPose=0,

        /// <summary>主光源の姿勢（回転・強度・色）。位置は持ちません。</summary>
        LightRotation=1,
    }

    /// <summary>
    /// 1つの対象（カメラ、主光源など）についての時系列サンプル列です。
    /// <para>
    /// Logical値はサンプルごとの<see cref="Omni.Logical.ScalarField"/>ではなく、チャンネル単位の
    /// 平坦な<c>ulong</c>配列（SoA）へ詰めます。<see cref="Omni.Logical.ScalarField"/>は
    /// <c>OnBeforeSerialize</c>のたびに<c>ulong[LimbCount]</c>を新規確保するため、
    /// 9000サンプル×11スカラーでは10万個規模の小配列が生まれます。平坦配列なら
    /// チャンネルあたり数本で済み、読み出しも<see cref="ReadOnlySpan{T}"/>経由で
    /// 割り当てなしに行えます。加えてUnityは整数配列をYAMLへ16進ブロブ1行で書くため、
    /// アセットの行数も桁違いに小さくなります。
    /// </para>
    /// <para>
    /// 空間値をfloatやdoubleへ落とした形では一切保存しません。保存されるのは
    /// <see cref="Omni.Logical.IntRaw"/>のraw limbそのものです。画角・クリップ・光の強さ・色は
    /// 空間量ではないのでfloatのまま持ちます。
    /// </para>
    /// </summary>
    [Serializable]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer", sourceAssembly: null, sourceClassName: "LogicalPoseBakeChannel")]
    public sealed class PoseBakeChannel:ISerializationCallbackReceiver{
        [SerializeField]private string m_TargetPath="";
        [SerializeField]private Omni.Logical.PoseBakeChannelKind m_Kind=Omni.Logical.PoseBakeChannelKind.CameraPose;
        [SerializeField]private int m_SampleCount;
        [SerializeField]private ulong[] m_PositionLimbs=Array.Empty<ulong>();
        [SerializeField]private ulong[] m_RotationLimbs=Array.Empty<ulong>();
        [SerializeField]private ulong[] m_DistanceLimbs=Array.Empty<ulong>();
        [SerializeField]private ulong[] m_LookOffsetLimbs=Array.Empty<ulong>();
        [SerializeField]private int[] m_TargetIndices=Array.Empty<int>();
        [SerializeField]private float[] m_FieldOfView=Array.Empty<float>();
        [SerializeField]private float[] m_NearClip=Array.Empty<float>();
        [SerializeField]private float[] m_FarClip=Array.Empty<float>();
        [SerializeField]private float[] m_LightIntensity=Array.Empty<float>();
        [SerializeField]private Color[] m_LightColor=Array.Empty<Color>();

        /// <summary>Vector1つあたりのlimb数（X/Y/Z）。</summary>
        private const int VectorComponents=3;

        /// <summary>Quaternion1つあたりの成分数（X/Y/Z/W）。</summary>
        private const int QuaternionComponents=4;

        /// <inheritdoc/>
        public void OnBeforeSerialize(){}

        /// <summary>
        /// 旧形式（Logicalが128ビット・小数32ビットだったころの、値ごとに2 limb）の位置・距離・注視点オフセットを、
        /// 同じ数値の現在の形式へ広げます（配布先の既存のベイク資産を読むための互換。回転は128ビットのままで変わりません）。
        /// </summary>
        public void OnAfterDeserialize(){
            this.m_PositionLimbs=WidenLegacy(this.m_PositionLimbs,this.m_SampleCount*VectorComponents);
            this.m_DistanceLimbs=WidenLegacy(this.m_DistanceLimbs,this.m_SampleCount);
            this.m_LookOffsetLimbs=WidenLegacy(this.m_LookOffsetLimbs,this.m_SampleCount*VectorComponents);
        }

        private static ulong[] WidenLegacy(ulong[] limbs,int valueCount){
            if(limbs==null||valueCount<=0||limbs.Length!=valueCount*Omni.Logical.IntRaw.LegacyLimbCount){
                return limbs??Array.Empty<ulong>();
            }

            return Omni.Logical.IntRaw.WidenLegacyLimbArray(limbs,valueCount);
        }

        /// <summary>バインド対象を指す安定した識別子（"Camera" / "KeyLight" など）。</summary>
        public string TargetPath{
            get{
                return this.m_TargetPath;
            }
        }

        /// <summary>このチャンネルが駆動する対象の種類。</summary>
        public Omni.Logical.PoseBakeChannelKind Kind{
            get{
                return this.m_Kind;
            }
        }

        /// <summary>サンプル数。</summary>
        public int SampleCount{
            get{
                return this.m_SampleCount;
            }
        }

        /// <summary>位置サンプルを持つ場合はtrueです。</summary>
        public bool HasPosition{
            get{
                return this.m_PositionLimbs.Length==this.m_SampleCount*VectorComponents*Omni.Logical.Precision.LimbCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>回転サンプルを持つ場合はtrueです。</summary>
        public bool HasRotation{
            get{
                return this.m_RotationLimbs.Length==this.m_SampleCount*QuaternionComponents*Omni.Logical.IntRaw128.LimbCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>画角サンプルを持つ場合はtrueです。</summary>
        public bool HasFieldOfView{
            get{
                return this.m_FieldOfView.Length==this.m_SampleCount&&this.m_SampleCount>0;
            }
        }

        /// <summary>クリップ範囲サンプルを持つ場合はtrueです。</summary>
        public bool HasClipRange{
            get{
                return this.m_NearClip.Length==this.m_SampleCount&&
                    this.m_FarClip.Length==this.m_SampleCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>光の強さ・色サンプルを持つ場合はtrueです。</summary>
        public bool HasLightShading{
            get{
                return this.m_LightIntensity.Length==this.m_SampleCount&&
                    this.m_LightColor.Length==this.m_SampleCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>注視対象の索引サンプルを持つ場合はtrueです。</summary>
        public bool HasTargetIndices{
            get{
                return this.m_TargetIndices.Length==this.m_SampleCount&&this.m_SampleCount>0;
            }
        }

        /// <summary>カメラ距離サンプルを持つ場合はtrueです。</summary>
        public bool HasDistance{
            get{
                return this.m_DistanceLimbs.Length==this.m_SampleCount*Omni.Logical.Precision.LimbCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>注視点Logicalオフセットのサンプルを持つ場合はtrueです。</summary>
        public bool HasLookOffset{
            get{
                return this.m_LookOffsetLimbs.Length==this.m_SampleCount*VectorComponents*Omni.Logical.Precision.LimbCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>
        /// ベイク実行時にサンプル配列を確保します。ベイカー以外から呼ぶ想定はありません。
        /// </summary>
        /// <param name="targetPath">バインド対象の安定識別子。</param>
        /// <param name="kind">駆動する対象の種類。</param>
        /// <param name="sampleCount">サンプル数。</param>
        public static Omni.Logical.PoseBakeChannel CreateForBake(string targetPath,Omni.Logical.PoseBakeChannelKind kind,int sampleCount){
            var channel=new Omni.Logical.PoseBakeChannel();
            channel.m_TargetPath=targetPath;
            channel.m_Kind=kind;
            channel.m_SampleCount=sampleCount;
            channel.m_RotationLimbs=new ulong[sampleCount*QuaternionComponents*Omni.Logical.IntRaw128.LimbCount];

            if(kind==Omni.Logical.PoseBakeChannelKind.CameraPose){
                channel.m_PositionLimbs=new ulong[sampleCount*VectorComponents*Omni.Logical.Precision.LimbCount];
                channel.m_DistanceLimbs=new ulong[sampleCount*Omni.Logical.Precision.LimbCount];
                channel.m_LookOffsetLimbs=new ulong[sampleCount*VectorComponents*Omni.Logical.Precision.LimbCount];
                channel.m_TargetIndices=new int[sampleCount];
                channel.m_FieldOfView=new float[sampleCount];
                channel.m_NearClip=new float[sampleCount];
                channel.m_FarClip=new float[sampleCount];
            }else{
                channel.m_LightIntensity=new float[sampleCount];
                channel.m_LightColor=new Color[sampleCount];
            }

            return channel;
        }

        /// <summary>ベイク実行時に1サンプル分の位置を書き込みます。</summary>
        public void WritePosition(int index,in Omni.Logical.Position3 value){
            int offset=index*VectorComponents*Omni.Logical.Precision.LimbCount;
            WriteScalar(this.m_PositionLimbs,offset,value.Value.X.Raw);
            WriteScalar(this.m_PositionLimbs,offset+Omni.Logical.Precision.LimbCount,value.Value.Y.Raw);
            WriteScalar(this.m_PositionLimbs,offset+2*Omni.Logical.Precision.LimbCount,value.Value.Z.Raw);
        }

        /// <summary>ベイク実行時に1サンプル分の回転を書き込みます。</summary>
        public void WriteRotation(int index,in Omni.Logical.Quaternion value){
            int offset=index*QuaternionComponents*Omni.Logical.IntRaw128.LimbCount;
            WriteRotationScalar(this.m_RotationLimbs,offset,value.X.Raw);
            WriteRotationScalar(this.m_RotationLimbs,offset+Omni.Logical.IntRaw128.LimbCount,value.Y.Raw);
            WriteRotationScalar(this.m_RotationLimbs,offset+2*Omni.Logical.IntRaw128.LimbCount,value.Z.Raw);
            WriteRotationScalar(this.m_RotationLimbs,offset+3*Omni.Logical.IntRaw128.LimbCount,value.W.Raw);
        }

        /// <summary>ベイク実行時に1サンプル分のカメラ距離を書き込みます。</summary>
        public void WriteDistance(int index,in Omni.Logical.Scalar value){
            WriteScalar(this.m_DistanceLimbs,index*Omni.Logical.Precision.LimbCount,value.Raw);
        }

        /// <summary>ベイク実行時に1サンプル分の注視点Logicalオフセットを書き込みます。</summary>
        public void WriteLookOffset(int index,in Omni.Logical.Vector3 value){
            int offset=index*VectorComponents*Omni.Logical.Precision.LimbCount;
            WriteScalar(this.m_LookOffsetLimbs,offset,value.X.Raw);
            WriteScalar(this.m_LookOffsetLimbs,offset+Omni.Logical.Precision.LimbCount,value.Y.Raw);
            WriteScalar(this.m_LookOffsetLimbs,offset+2*Omni.Logical.Precision.LimbCount,value.Z.Raw);
        }

        /// <summary>ベイク実行時に1サンプル分のカメラ設定を書き込みます。</summary>
        public void WriteCameraSettings(int index,int targetIndex,float fieldOfView,float nearClip,float farClip){
            this.m_TargetIndices[index]=targetIndex;
            this.m_FieldOfView[index]=fieldOfView;
            this.m_NearClip[index]=nearClip;
            this.m_FarClip[index]=farClip;
        }

        /// <summary>ベイク実行時に1サンプル分の光の強さ・色を書き込みます。</summary>
        public void WriteLightShading(int index,float intensity,Color color){
            this.m_LightIntensity[index]=intensity;
            this.m_LightColor[index]=color;
        }

        /// <summary>指定サンプルの位置を復元します。</summary>
        public bool TryReadPosition(int index,out Omni.Logical.Position3 value){
            value=Omni.Logical.Position3.Zero;
            if(!this.HasPosition||index<0||index>=this.m_SampleCount){
                return false;
            }

            int offset=index*VectorComponents*Omni.Logical.Precision.LimbCount;
            value=new Omni.Logical.Position3(new Omni.Logical.Vector3(
                ReadScalar(this.m_PositionLimbs,offset),
                ReadScalar(this.m_PositionLimbs,offset+Omni.Logical.Precision.LimbCount),
                ReadScalar(this.m_PositionLimbs,offset+2*Omni.Logical.Precision.LimbCount)));
            return true;
        }

        /// <summary>指定サンプルの回転を復元します。正規化はしません（raw一致検証のため）。</summary>
        public bool TryReadRotation(int index,out Omni.Logical.Quaternion value){
            value=Omni.Logical.Quaternion.Identity;
            if(!this.HasRotation||index<0||index>=this.m_SampleCount){
                return false;
            }

            int offset=index*QuaternionComponents*Omni.Logical.IntRaw128.LimbCount;
            value=new Omni.Logical.Quaternion(
                ReadRotationScalar(this.m_RotationLimbs,offset),
                ReadRotationScalar(this.m_RotationLimbs,offset+Omni.Logical.IntRaw128.LimbCount),
                ReadRotationScalar(this.m_RotationLimbs,offset+2*Omni.Logical.IntRaw128.LimbCount),
                ReadRotationScalar(this.m_RotationLimbs,offset+3*Omni.Logical.IntRaw128.LimbCount));
            return true;
        }

        /// <summary>指定サンプルのカメラ距離を復元します。</summary>
        public bool TryReadDistance(int index,out Omni.Logical.Scalar value){
            value=Omni.Logical.Scalar.Zero;
            if(!this.HasDistance||index<0||index>=this.m_SampleCount){
                return false;
            }

            value=ReadScalar(this.m_DistanceLimbs,index*Omni.Logical.Precision.LimbCount);
            return true;
        }

        /// <summary>指定サンプルの注視点Logicalオフセットを復元します。</summary>
        public bool TryReadLookOffset(int index,out Omni.Logical.Vector3 value){
            value=Omni.Logical.Vector3.Zero;
            if(!this.HasLookOffset||index<0||index>=this.m_SampleCount){
                return false;
            }

            int offset=index*VectorComponents*Omni.Logical.Precision.LimbCount;
            value=new Omni.Logical.Vector3(
                ReadScalar(this.m_LookOffsetLimbs,offset),
                ReadScalar(this.m_LookOffsetLimbs,offset+Omni.Logical.Precision.LimbCount),
                ReadScalar(this.m_LookOffsetLimbs,offset+2*Omni.Logical.Precision.LimbCount));
            return true;
        }

        /// <summary>指定サンプルの注視対象索引を返します。</summary>
        public bool TryReadTargetIndex(int index,out int targetIndex){
            targetIndex=-1;
            if(!this.HasTargetIndices||index<0||index>=this.m_SampleCount){
                return false;
            }

            targetIndex=this.m_TargetIndices[index];
            return true;
        }

        /// <summary>指定サンプルの画角を返します。</summary>
        public bool TryReadFieldOfView(int index,out float fieldOfView){
            fieldOfView=0.0f;
            if(!this.HasFieldOfView||index<0||index>=this.m_SampleCount){
                return false;
            }

            fieldOfView=this.m_FieldOfView[index];
            return true;
        }

        /// <summary>指定サンプルのクリップ範囲を返します。</summary>
        public bool TryReadClipRange(int index,out float nearClip,out float farClip){
            nearClip=0.0f;
            farClip=0.0f;
            if(!this.HasClipRange||index<0||index>=this.m_SampleCount){
                return false;
            }

            nearClip=this.m_NearClip[index];
            farClip=this.m_FarClip[index];
            return true;
        }

        /// <summary>指定サンプルの光の強さ・色を返します。</summary>
        public bool TryReadLightShading(int index,out float intensity,out Color color){
            intensity=0.0f;
            color=Color.white;
            if(!this.HasLightShading||index<0||index>=this.m_SampleCount){
                return false;
            }

            intensity=this.m_LightIntensity[index];
            color=this.m_LightColor[index];
            return true;
        }

        /// <summary>
        /// 宣言したサンプル数と実際の配列長が食い違っていないことを確認します。
        /// 壊れたシリアライズデータを部分的に読み進めて、途中から別サンプルの
        /// limbを混ぜてしまう事故を防ぎます。
        /// </summary>
        public bool IsWellFormed(){
            if(this.m_SampleCount<=0){
                return false;
            }

            if(!this.HasRotation){
                return false;
            }

            if(this.m_Kind==Omni.Logical.PoseBakeChannelKind.CameraPose){
                return this.HasPosition&&this.HasDistance&&this.HasLookOffset&&
                    this.HasTargetIndices&&this.HasFieldOfView&&this.HasClipRange;
            }

            return this.HasLightShading;
        }

        private static void WriteScalar(ulong[] destination,int offset,in Omni.Logical.IntRaw raw){
            raw.CopyTo(new Span<ulong>(destination,offset,Omni.Logical.Precision.LimbCount));
        }

        private static Omni.Logical.Scalar ReadScalar(ulong[] source,int offset){
            return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(
                new ReadOnlySpan<ulong>(source,offset,Omni.Logical.Precision.LimbCount)));
        }

        private static void WriteRotationScalar(ulong[] destination,int offset,in Omni.Logical.IntRaw128 raw){
            raw.CopyTo(new Span<ulong>(destination,offset,Omni.Logical.IntRaw128.LimbCount));
        }

        private static Omni.Logical.RotationScalar ReadRotationScalar(ulong[] source,int offset){
            return new Omni.Logical.RotationScalar(new Omni.Logical.IntRaw128(
                new ReadOnlySpan<ulong>(source,offset,Omni.Logical.IntRaw128.LimbCount)));
        }
    }
}
