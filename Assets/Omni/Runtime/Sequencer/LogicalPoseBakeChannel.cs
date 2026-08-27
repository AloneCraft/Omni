using System;
using Omni.Core;
using UnityEngine;

namespace Omni.Sequencer{
    /// <summary>1本のベイクチャンネルが何を駆動するかです。</summary>
    public enum LogicalPoseBakeChannelKind{
        /// <summary>カメラの姿勢（位置・回転・画角・クリップ範囲）。</summary>
        CameraPose=0,

        /// <summary>主光源の姿勢（回転・強度・色）。位置は持ちません。</summary>
        LightRotation=1,
    }

    /// <summary>
    /// 1つの対象（カメラ、主光源など）についての時系列サンプル列です。
    /// <para>
    /// Logical値はサンプルごとの<see cref="LogicalScalarField"/>ではなく、チャンネル単位の
    /// 平坦な<c>ulong</c>配列（SoA）へ詰めます。<see cref="LogicalScalarField"/>は
    /// <c>OnBeforeSerialize</c>のたびに<c>ulong[LimbCount]</c>を新規確保するため、
    /// 9000サンプル×11スカラーでは10万個規模の小配列が生まれます。平坦配列なら
    /// チャンネルあたり数本で済み、読み出しも<see cref="ReadOnlySpan{T}"/>経由で
    /// 割り当てなしに行えます。加えてUnityは整数配列をYAMLへ16進ブロブ1行で書くため、
    /// アセットの行数も桁違いに小さくなります。
    /// </para>
    /// <para>
    /// 空間値をfloatやdoubleへ落とした形では一切保存しません。保存されるのは
    /// <see cref="LogicalIntRaw"/>のraw limbそのものです。画角・クリップ・光の強さ・色は
    /// 空間量ではないのでfloatのまま持ちます。
    /// </para>
    /// </summary>
    [Serializable]
    public sealed class LogicalPoseBakeChannel{
        [SerializeField]private string m_TargetPath="";
        [SerializeField]private LogicalPoseBakeChannelKind m_Kind=LogicalPoseBakeChannelKind.CameraPose;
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

        /// <summary>バインド対象を指す安定した識別子（"Camera" / "KeyLight" など）。</summary>
        public string TargetPath{
            get{
                return this.m_TargetPath;
            }
        }

        /// <summary>このチャンネルが駆動する対象の種類。</summary>
        public LogicalPoseBakeChannelKind Kind{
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
                return this.m_PositionLimbs.Length==this.m_SampleCount*VectorComponents*LogicalPrecision.LimbCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>回転サンプルを持つ場合はtrueです。</summary>
        public bool HasRotation{
            get{
                return this.m_RotationLimbs.Length==this.m_SampleCount*QuaternionComponents*LogicalPrecision.LimbCount&&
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
                return this.m_DistanceLimbs.Length==this.m_SampleCount*LogicalPrecision.LimbCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>注視点Logicalオフセットのサンプルを持つ場合はtrueです。</summary>
        public bool HasLookOffset{
            get{
                return this.m_LookOffsetLimbs.Length==this.m_SampleCount*VectorComponents*LogicalPrecision.LimbCount&&
                    this.m_SampleCount>0;
            }
        }

        /// <summary>
        /// ベイク実行時にサンプル配列を確保します。ベイカー以外から呼ぶ想定はありません。
        /// </summary>
        /// <param name="targetPath">バインド対象の安定識別子。</param>
        /// <param name="kind">駆動する対象の種類。</param>
        /// <param name="sampleCount">サンプル数。</param>
        public static LogicalPoseBakeChannel CreateForBake(string targetPath,LogicalPoseBakeChannelKind kind,int sampleCount){
            var channel=new LogicalPoseBakeChannel();
            channel.m_TargetPath=targetPath;
            channel.m_Kind=kind;
            channel.m_SampleCount=sampleCount;
            channel.m_RotationLimbs=new ulong[sampleCount*QuaternionComponents*LogicalPrecision.LimbCount];

            if(kind==LogicalPoseBakeChannelKind.CameraPose){
                channel.m_PositionLimbs=new ulong[sampleCount*VectorComponents*LogicalPrecision.LimbCount];
                channel.m_DistanceLimbs=new ulong[sampleCount*LogicalPrecision.LimbCount];
                channel.m_LookOffsetLimbs=new ulong[sampleCount*VectorComponents*LogicalPrecision.LimbCount];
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
        public void WritePosition(int index,in LogicalPosition3 value){
            int offset=index*VectorComponents*LogicalPrecision.LimbCount;
            WriteScalar(this.m_PositionLimbs,offset,value.Value.X.Raw);
            WriteScalar(this.m_PositionLimbs,offset+LogicalPrecision.LimbCount,value.Value.Y.Raw);
            WriteScalar(this.m_PositionLimbs,offset+2*LogicalPrecision.LimbCount,value.Value.Z.Raw);
        }

        /// <summary>ベイク実行時に1サンプル分の回転を書き込みます。</summary>
        public void WriteRotation(int index,in LogicalQuaternion value){
            int offset=index*QuaternionComponents*LogicalPrecision.LimbCount;
            WriteScalar(this.m_RotationLimbs,offset,value.X.Raw);
            WriteScalar(this.m_RotationLimbs,offset+LogicalPrecision.LimbCount,value.Y.Raw);
            WriteScalar(this.m_RotationLimbs,offset+2*LogicalPrecision.LimbCount,value.Z.Raw);
            WriteScalar(this.m_RotationLimbs,offset+3*LogicalPrecision.LimbCount,value.W.Raw);
        }

        /// <summary>ベイク実行時に1サンプル分のカメラ距離を書き込みます。</summary>
        public void WriteDistance(int index,in LogicalScalar value){
            WriteScalar(this.m_DistanceLimbs,index*LogicalPrecision.LimbCount,value.Raw);
        }

        /// <summary>ベイク実行時に1サンプル分の注視点Logicalオフセットを書き込みます。</summary>
        public void WriteLookOffset(int index,in LogicalVector3 value){
            int offset=index*VectorComponents*LogicalPrecision.LimbCount;
            WriteScalar(this.m_LookOffsetLimbs,offset,value.X.Raw);
            WriteScalar(this.m_LookOffsetLimbs,offset+LogicalPrecision.LimbCount,value.Y.Raw);
            WriteScalar(this.m_LookOffsetLimbs,offset+2*LogicalPrecision.LimbCount,value.Z.Raw);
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
        public bool TryReadPosition(int index,out LogicalPosition3 value){
            value=LogicalPosition3.Zero;
            if(!this.HasPosition||index<0||index>=this.m_SampleCount){
                return false;
            }

            int offset=index*VectorComponents*LogicalPrecision.LimbCount;
            value=new LogicalPosition3(new LogicalVector3(
                ReadScalar(this.m_PositionLimbs,offset),
                ReadScalar(this.m_PositionLimbs,offset+LogicalPrecision.LimbCount),
                ReadScalar(this.m_PositionLimbs,offset+2*LogicalPrecision.LimbCount)));
            return true;
        }

        /// <summary>指定サンプルの回転を復元します。正規化はしません（raw一致検証のため）。</summary>
        public bool TryReadRotation(int index,out LogicalQuaternion value){
            value=LogicalQuaternion.Identity;
            if(!this.HasRotation||index<0||index>=this.m_SampleCount){
                return false;
            }

            int offset=index*QuaternionComponents*LogicalPrecision.LimbCount;
            value=new LogicalQuaternion(
                ReadRotationScalar(this.m_RotationLimbs,offset),
                ReadRotationScalar(this.m_RotationLimbs,offset+LogicalPrecision.LimbCount),
                ReadRotationScalar(this.m_RotationLimbs,offset+2*LogicalPrecision.LimbCount),
                ReadRotationScalar(this.m_RotationLimbs,offset+3*LogicalPrecision.LimbCount));
            return true;
        }

        /// <summary>指定サンプルのカメラ距離を復元します。</summary>
        public bool TryReadDistance(int index,out LogicalScalar value){
            value=LogicalScalar.Zero;
            if(!this.HasDistance||index<0||index>=this.m_SampleCount){
                return false;
            }

            value=ReadScalar(this.m_DistanceLimbs,index*LogicalPrecision.LimbCount);
            return true;
        }

        /// <summary>指定サンプルの注視点Logicalオフセットを復元します。</summary>
        public bool TryReadLookOffset(int index,out LogicalVector3 value){
            value=LogicalVector3.Zero;
            if(!this.HasLookOffset||index<0||index>=this.m_SampleCount){
                return false;
            }

            int offset=index*VectorComponents*LogicalPrecision.LimbCount;
            value=new LogicalVector3(
                ReadScalar(this.m_LookOffsetLimbs,offset),
                ReadScalar(this.m_LookOffsetLimbs,offset+LogicalPrecision.LimbCount),
                ReadScalar(this.m_LookOffsetLimbs,offset+2*LogicalPrecision.LimbCount));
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

            if(this.m_Kind==LogicalPoseBakeChannelKind.CameraPose){
                return this.HasPosition&&this.HasDistance&&this.HasLookOffset&&
                    this.HasTargetIndices&&this.HasFieldOfView&&this.HasClipRange;
            }

            return this.HasLightShading;
        }

        private static void WriteScalar(ulong[] destination,int offset,in LogicalIntRaw raw){
            raw.CopyTo(new Span<ulong>(destination,offset,LogicalPrecision.LimbCount));
        }

        private static LogicalScalar ReadScalar(ulong[] source,int offset){
            return new LogicalScalar(new LogicalIntRaw(
                new ReadOnlySpan<ulong>(source,offset,LogicalPrecision.LimbCount)));
        }

        private static LogicalRotationScalar ReadRotationScalar(ulong[] source,int offset){
            return new LogicalRotationScalar(new LogicalIntRaw(
                new ReadOnlySpan<ulong>(source,offset,LogicalPrecision.LimbCount)));
        }
    }
}
