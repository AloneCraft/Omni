using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// 画面中央Rayと表面の交差判定だけを取り出した純関数群です。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="UnityEditor.SceneView"/>やシーン内容へ触れないので、Scene Viewを生成せずに
    /// EditModeテストで全経路を検証できます。<see cref="OmniNavigationMath"/>と同じ方針です。
    /// </para>
    /// <para>
    /// <b>すべて<c>double</c>で扱います。</b>
    /// <c>LogicalLinearReferenceMeshRenderer.TryIntersectTriangle</c>に同じ判定の
    /// <c>float</c>版が既にありますが、あちらは比較表示のクリック選択用で
    /// 「どのGameObjectか」しか要りません。こちらは論理距離そのものをNavigation Scaleに
    /// 使うため、1e29m級で桁が潰れる<c>float</c>では足りません。
    /// </para>
    /// <para>
    /// <b>原点はカメラです。</b>呼び出し側はカメラ相対の論理座標
    /// （<c>RadialTransform.TryResolveCameraRelative</c>が返す<c>basis * vertexOS + relative</c>）を
    /// 渡してください。固定小数点のまま減算してからdoubleへ落とすので、絶対座標が
    /// 1e29mでもカメラ近傍の分解能が保たれます。
    /// </para>
    /// </remarks>
    internal static class OmniSurfaceRaycastMath
    {
        /// <summary>
        /// レイと三角形の交差をMöller–Trumbore法で判定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>裏面も当てます。</b>Omniが扱う対象には片面表示のメッシュや、内側から見ている
        /// 巨大球が普通に含まれます。表面カリングすると「見えているのに当たらない」面が出て、
        /// Navigation Scaleが不定になります。
        /// </para>
        /// <para>
        /// <paramref name="normal"/>はレイに向かい合う側へ揃えて返します。幾何法線の向きは
        /// 三角形の巻き順で決まりますが、脱出処理（仕様のEscapeScale）が必要とするのは
        /// 「視点から見て外向き」であって巻き順ではないためです。
        /// </para>
        /// </remarks>
        /// <param name="origin">レイの始点。カメラ相対ならゼロ。</param>
        /// <param name="direction">正規化済みのレイ方向。</param>
        /// <param name="distance">始点から交点までの距離。</param>
        /// <param name="normal">レイに向かい合う側へ揃えた単位法線。</param>
        internal static bool TryIntersectTriangle(
            in double3 origin,in double3 direction,
            in double3 a,in double3 b,in double3 c,
            out double distance,out double3 normal)
        {
            distance=0.0;
            normal=double3.zero;
            if(!IsFinite(origin)||!IsFinite(direction)||
                !IsFinite(a)||!IsFinite(b)||!IsFinite(c))
            {
                return false;
            }

            double3 edge1=b-a;
            double3 edge2=c-a;
            double3 pv=math.cross(direction,edge2);
            double determinant=math.dot(edge1,pv);

            // レイと三角形が平行、または三角形が退化しています。閾値を絶対値で置くと
            // スケールに依存してしまうため、辺の大きさに対する相対量で判定します。
            double scale=math.max(math.lengthsq(edge1),math.lengthsq(edge2));
            if(!(scale>0.0)||!double.IsFinite(scale))
            {
                return false;
            }

            if(math.abs(determinant)<=scale*ParallelEpsilon)
            {
                return false;
            }

            double inverse=1.0/determinant;
            double3 tv=origin-a;
            double u=math.dot(tv,pv)*inverse;
            if(u<0.0||u>1.0)
            {
                return false;
            }

            double3 qv=math.cross(tv,edge1);
            double v=math.dot(direction,qv)*inverse;
            if(v<0.0||u+v>1.0)
            {
                return false;
            }

            double candidate=math.dot(edge2,qv)*inverse;
            if(!double.IsFinite(candidate)||!(candidate>0.0))
            {
                return false;
            }

            if(!TryNormalize(math.cross(edge1,edge2),out double3 geometric))
            {
                return false;
            }

            if(math.dot(geometric,direction)>0.0)
            {
                geometric=-geometric;
            }

            distance=candidate;
            normal=geometric;
            return true;
        }

        /// <summary>
        /// レイと軸平行境界ボックスの交差をスラブ法で判定します。粗い棄却に使います。
        /// </summary>
        /// <remarks>
        /// 始点がボックスの内側にある場合は<paramref name="entry"/>に0を返します。
        /// 「対象の中に入り込んでいる」状態は巨大球へ潜り込んだときに普通に起きるので、
        /// 棄却してはいけません。
        /// </remarks>
        /// <param name="entry">ボックスへ入る距離。内側なら0。</param>
        internal static bool TryIntersectBounds(
            in double3 origin,in double3 direction,
            in double3 minimum,in double3 maximum,out double entry)
        {
            entry=0.0;
            if(!IsFinite(origin)||!IsFinite(direction)||
                !IsFinite(minimum)||!IsFinite(maximum))
            {
                return false;
            }

            double near=double.NegativeInfinity;
            double far=double.PositiveInfinity;
            for(int axis=0;axis<3;axis++)
            {
                double start=origin[axis];
                double step=direction[axis];
                double low=minimum[axis];
                double high=maximum[axis];
                if(low>high)
                {
                    return false;
                }

                if(step==0.0)
                {
                    // この軸に進まないので、最初から範囲内でなければ永遠に当たりません。
                    if(start<low||start>high)
                    {
                        return false;
                    }

                    continue;
                }

                double first=(low-start)/step;
                double second=(high-start)/step;
                if(first>second)
                {
                    double swap=first;
                    first=second;
                    second=swap;
                }

                if(first>near)
                {
                    near=first;
                }

                if(second<far)
                {
                    far=second;
                }

                if(near>far)
                {
                    return false;
                }
            }

            if(far<0.0)
            {
                return false;
            }

            if(near>0.0)
            {
                entry=near;
            }

            return double.IsFinite(entry);
        }

        /// <summary>
        /// オブジェクトローカルのBoundsを、カメラ相対の論理空間へ包む軸平行ボックスにします。
        /// </summary>
        /// <remarks>
        /// 基底に回転が入っていると変換後は軸平行でなくなるため、8隅を変換してその
        /// 最小・最大を取ります。厳密なOBB判定より緩い（＝棄却が甘い）代わりに、
        /// 後段の三角形判定が正しさを担保するので実害がありません。
        /// </remarks>
        /// <param name="basis">object-to-logicalの基底。</param>
        /// <param name="relative">カメラ相対の対象中心。</param>
        internal static bool TryTransformLocalBounds(
            in double3x3 basis,in double3 relative,in Bounds localBounds,
            out double3 minimum,out double3 maximum)
        {
            minimum=double3.zero;
            maximum=double3.zero;

            Vector3 center=localBounds.center;
            Vector3 extents=localBounds.extents;
            if(!IsFinite(relative)||!IsFinite(basis)||
                !IsFinite(center)||!IsFinite(extents))
            {
                return false;
            }

            double3 low=new double3(double.PositiveInfinity);
            double3 high=new double3(double.NegativeInfinity);
            for(int corner=0;corner<8;corner++)
            {
                double signX=1.0;
                if((corner&1)==0)
                {
                    signX=-1.0;
                }

                double signY=1.0;
                if((corner&2)==0)
                {
                    signY=-1.0;
                }

                double signZ=1.0;
                if((corner&4)==0)
                {
                    signZ=-1.0;
                }

                double3 local=new double3(
                    center.x+extents.x*signX,
                    center.y+extents.y*signY,
                    center.z+extents.z*signZ);
                double3 world=math.mul(basis,local)+relative;
                if(!IsFinite(world))
                {
                    return false;
                }

                low=math.min(low,world);
                high=math.max(high,world);
            }

            minimum=low;
            maximum=high;
            return true;
        }

        /// <summary>オブジェクトローカルの頂点をカメラ相対の論理座標へ移します。</summary>
        internal static double3 ToCameraRelative(
            in double3x3 basis,in double3 relative,Vector3 localVertex)
        {
            double3 local=new double3(localVertex.x,localVertex.y,localVertex.z);
            return math.mul(basis,local)+relative;
        }

        /// <summary>
        /// オブジェクトローカルの向き（法線など）をカメラ相対の論理空間へ回します。
        /// </summary>
        /// <remarks>
        /// <see cref="ToCameraRelative"/>と同じ基底を使いますが、平行移動（<c>relative</c>）は
        /// 向きには効かないため加えません。
        /// </remarks>
        internal static double3 ToCameraRelativeDirection(in double3x3 basis,Vector3 localDirection)
        {
            double3 local=new double3(localDirection.x,localDirection.y,localDirection.z);
            return math.mul(basis,local);
        }

        /// <summary>
        /// 三角形の3頂点の法線から、Rayが表側（前面）から当たっているかを判定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>巻き順ではなくMeshの法線を使います。</b>Möller–Trumbore法の判定式の符号から
        /// 前面/背面を判定する方法もありますが、Unityの巻き順とカリングの向きの規約を
        /// 確証なしに仮定すると符号を取り違えるリスクがあります。取り違えると
        /// <see cref="OmniSurfaceRaycast"/>の前面優先ロジックが丸ごと逆転し、現状より
        /// 悪化します。Meshの頂点法線はアーティスト側/インポート時に「表側」を指すよう
        /// 確定済みのデータなので、巻き順の規約に依存せずに判定できます。
        /// </para>
        /// <para>
        /// 3頂点の法線を平均するだけで十分です。1枚の三角形の3頂点が指す向きは
        /// 通常ほぼ同じ半球内に収まるため、前面/背面の二値判定には厳密な補間は要りません。
        /// </para>
        /// </remarks>
        /// <param name="direction">正規化済みのレイ方向。</param>
        /// <param name="na">頂点aの法線（カメラ相対の論理空間）。</param>
        /// <param name="nb">頂点bの法線（カメラ相対の論理空間）。</param>
        /// <param name="nc">頂点cの法線（カメラ相対の論理空間）。</param>
        internal static bool IsFrontFace(in double3 direction,in double3 na,in double3 nb,in double3 nc)
        {
            double3 sum=na+nb+nc;
            return math.dot(sum,direction)<=0.0;
        }

        /// <summary>
        /// 三角形が退化しているとみなす、辺の大きさに対する行列式の相対閾値です。
        /// </summary>
        private const double ParallelEpsilon=1e-15;

        private static bool TryNormalize(in double3 value,out double3 normalized)
        {
            normalized=double3.zero;
            if(!IsFinite(value))
            {
                return false;
            }

            double lengthSquared=math.lengthsq(value);
            if(!(lengthSquared>0.0)||!double.IsFinite(lengthSquared))
            {
                return false;
            }

            double length=math.sqrt(lengthSquared);
            if(!(length>0.0)||!double.IsFinite(length))
            {
                return false;
            }

            normalized=value/length;
            return true;
        }

        private static bool IsFinite(in double3 value)
        {
            return double.IsFinite(value.x)&&double.IsFinite(value.y)&&
                double.IsFinite(value.z);
        }

        private static bool IsFinite(in double3x3 value)
        {
            return IsFinite(value.c0)&&IsFinite(value.c1)&&IsFinite(value.c2);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&
                float.IsFinite(value.z);
        }
    }
}
