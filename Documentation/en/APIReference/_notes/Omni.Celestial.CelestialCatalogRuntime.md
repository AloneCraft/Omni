---
description: "Provides the shared CelestialCatalogAsset in Resources as a validated snapshot."
---
A static class that reads the shared [CelestialCatalogAsset](api:Omni.Celestial.CelestialCatalogAsset) from `Resources` and provides it as a validated, immutable [CelestialCatalogSnapshot](api:Omni.Celestial.CelestialCatalogSnapshot). The bundled demos (EarthToMoon, SolarSystem) read celestial values from here.

```csharp
using Omni.Celestial;

if (CelestialCatalogRuntime.TryGetSnapshot(out CelestialCatalogSnapshot catalog, out string error) &&
    catalog.TryGet("Moon", out CelestialBodySnapshot moon))
{
    // use moon.Physical.DiameterMeters and so on
}
else
{
    Debug.LogError(error);
}
```

:::caution[Reused results]
While the asset and its `Revision` stay the same, the previous result (a successful snapshot or a failure's error) is returned as is. After changing the asset's values in the Editor, increase `Revision` or call `InvalidateCacheForEditor`.
:::

[Change diameter and revision](doc:guide.celestial-catalog) to observe reuse of both a successful snapshot and a failed validation at the same revision.

<!-- members -->

### ResourcePath

The path relative to `Resources` that is loaded in the Player (`"Omni/CelestialCatalog"`).

### AssetPath

The asset path of the shared catalog (`"Assets/Omni/Resources/Omni/CelestialCatalog.asset"`).

### InvalidateCacheForEditor

Discards the remembered result so that the next `TryGetSnapshot` loads the asset again. Available only in the Editor (`UNITY_EDITOR`). Call it right after updating the asset without changing its revision number.

### TryGetSnapshot(out CelestialCatalogSnapshot, out string)

Loads the shared catalog with `Resources.Load` and returns a validated snapshot. When the asset is missing or its content is invalid, returns `false` with `snapshot` set to `null` and the reason in `error`. On success `error` is an empty string. The leading sentence of `error` is fixed Japanese text. For the same asset and the same revision number, the previous result is returned.

### GetSnapshotOrThrow()

Returns a snapshot in the same way as `TryGetSnapshot`. On failure, throws an `InvalidOperationException` that contains the reason.

### TryGetSnapshot(CelestialCatalogAsset, out CelestialCatalogSnapshot, out string)

Validates the given `asset` and returns a Snapshot. It returns `false` when `asset` is `null` or its content is invalid; `snapshot` is then `null` and `error` holds the reason. While the same `asset` keeps the same `Revision`, it returns the previous result.

### GetSnapshotOrThrow(CelestialCatalogAsset)

Returns a validated Snapshot from the given `asset`. On failure it throws an `InvalidOperationException` that includes the reason.
