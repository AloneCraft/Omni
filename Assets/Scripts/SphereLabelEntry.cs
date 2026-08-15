using UnityEngine;

/// <summary>球1体分のラベル表示データです。</summary>
public readonly struct SphereLabelEntry
{
    public SphereLabelEntry(Transform sphere, string text)
    {
        Sphere = sphere;
        Text = text;
    }

    /// <summary>ラベルの表示位置を求める対象の球です。</summary>
    public Transform Sphere { get; }

    /// <summary>直径・距離を表す表示テキストです。</summary>
    public string Text { get; }
}
