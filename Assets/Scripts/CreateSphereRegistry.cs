using System.Collections.Generic;

/// <summary>
/// シーン内に存在する<see cref="CreateSphereBehaviour"/>を自己登録させるレジストリです。
/// </summary>
/// <remarks>
/// ラベルのオーバーレイ描画(Game View・SceneView)は、どの球がどこにあるかをここから
/// 一括で取得します。個々のラベルGameObjectへ専用コンポーネントを付けて回る必要をなくし、
/// 生成器側(<see cref="CreateSphereBehaviour"/>)へ処理を集約するための仕組みです。
/// </remarks>
public static class CreateSphereRegistry
{
    private static readonly List<CreateSphereBehaviour> s_Roots = new();

    /// <summary>現在有効な生成器の一覧です。</summary>
    public static IReadOnlyList<CreateSphereBehaviour> Roots => s_Roots;

    /// <summary>生成器を登録します。同一インスタンスの重複登録は無視します。</summary>
    public static void Register(CreateSphereBehaviour root)
    {
        if (root != null && !s_Roots.Contains(root))
        {
            s_Roots.Add(root);
        }
    }

    /// <summary>生成器の登録を解除します。未登録のインスタンスを渡しても安全です。</summary>
    public static void Unregister(CreateSphereBehaviour root)
    {
        s_Roots.Remove(root);
    }
}
