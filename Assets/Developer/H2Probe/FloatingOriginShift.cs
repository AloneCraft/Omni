using System.Collections.Generic;
using UnityEngine;

// Keeps the tracked transform (the camera) near the origin. When it is farther than the threshold, the root of
// every FloatingOriginTarget and the root of the tracked transform move by the same offset, so relative positions
// do not change. The tracked root is shifted even when it has no marker, because otherwise the camera would stay
// far away and the shift would not bring the view back to the origin.
//
// Shifts are summed in double in TotalOffset. The true world position is transform.position + TotalOffset.
public sealed class FloatingOriginShift : MonoBehaviour
{
    [SerializeField] float threshold = 1000f;

    public (double x, double y, double z) TotalOffset { get; private set; }
    public int ShiftCount { get; private set; }

    void LateUpdate()
    {
        ShiftIfNeeded();
    }

    // Returns true when a shift was applied. Public so that the editor test can run one shift without play mode.
    public bool ShiftIfNeeded()
    {
        Vector3 offset = transform.position;
        if (offset.magnitude <= threshold)
        {
            return false;
        }

        var roots = new HashSet<Transform> { transform.root };
        foreach (FloatingOriginTarget target in FindObjectsByType<FloatingOriginTarget>(FindObjectsInactive.Include))
        {
            roots.Add(target.transform.root);
        }

        foreach (Transform root in roots)
        {
            root.position -= offset;
        }

        TotalOffset = (TotalOffset.x + offset.x, TotalOffset.y + offset.y, TotalOffset.z + offset.z);
        ShiftCount++;
        return true;
    }
}
