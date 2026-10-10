using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// テストが使うLogical値（Scalar / Vector3 / Position3）の生成と、Matrix4x4の比較を一元化します。
    /// 各テストは文字列から値を作るだけで、float経由の丸めを持ち込みません。
    /// </summary>
    internal static class LogicalTestValues
    {
        internal static Omni.Logical.Scalar Scalar(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True,
                $"Logical.Scalarとして解析できません: {text}");
            return value;
        }

        internal static Omni.Logical.Vector3 Vector(string x, string y, string z) =>
            new Omni.Logical.Vector3(Scalar(x), Scalar(y), Scalar(z));

        internal static Omni.Logical.Position3 Position(string x, string y, string z) =>
            new Omni.Logical.Position3(Vector(x, y, z));

        internal static bool IsFinite(Matrix4x4 matrix)
        {
            for (int i = 0; i < 16; i++)
            {
                if (!float.IsFinite(matrix[i])) return false;
            }
            return true;
        }

        internal static bool MatricesAreApproximatelyEqual(Matrix4x4 a, Matrix4x4 b)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!Mathf.Approximately(a[row, column], b[row, column])) return false;
                }
            }
            return true;
        }
    }
}
