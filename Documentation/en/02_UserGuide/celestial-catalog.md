---
id: guide.celestial-catalog
status: draft
description: How to make a CelestialCatalogAsset, which keeps the physical constants of celestial bodies (diameter, mass, axial tilt, orbit) in one place, its fields, how to read validation results, and how it is loaded at run time.
translationOf: ba70c07f64933078
---
# Celestial catalog

The celestial catalog (`CelestialCatalogAsset`) is the only asset that holds the physical constants of celestial bodies. Radius, mass, orbit and the like are not copied into Prefabs, Scenes or rendering data; they are placed only in this asset.

## Change the diameter used at runtime

Editing a diameter in the Inspector updates the asset field immediately. If running code has already loaded validated data from the asset, also increase **Revision** and save the asset. The revision number signals that the contents changed. The next time code requests the catalog, it loads the new diameter.

<iframe class="omni-interactive" src="../../Shared/Interactive/authoring-examples/index.html?case=catalog" title="Change the diameter used at runtime" loading="lazy" height="570"></iframe>

## Purpose

To gather the sizes and orbits of celestial bodies into one asset, so that rendering and performances read the same values. The values are kept as decimal strings, and are converted, with validation, to Logical's `Scalar` and the mass type. This is so that constants are not lost to the display precision of the Inspector or to differences in how the OS writes numbers.

## When to use

- When you want to place planets and moons at their real size and real orbits.
- When you want rendering and performances to share the values of the same body.

The operation of "searching for a body, selecting it and moving to it" (the celestial catalog screen of the SolarSystem demo) is a function of Exploration, an experimental feature, and is separate from this asset ([Experimental features](experimental-features.md)).

## Steps

### Create

1. Right-click in the Project window and choose **Create > Omni > Celestial > Catalog**. An asset named `CelestialCatalog` is made.
2. Select the asset and add body records in the Inspector. One body is one record.
3. When you change the contents, increase **Revision**.

To have a Player load it automatically, place the asset at `Resources/Omni/CelestialCatalog` (`Omni/CelestialCatalog` under a `Resources` folder).

### Validate

The contents of the asset are validated when it is loaded. To check from code, do the following.

```csharp
using UnityEngine;
using Omni.Celestial;

public static class CatalogCheck
{
    public static void Check(CelestialCatalogAsset asset)
    {
        if (CelestialCatalogRuntime.TryGetSnapshot(asset, out CelestialCatalogSnapshot snapshot, out string error))
        {
            Debug.Log("天体の数: " + snapshot.Count);
        }
        else
        {
            Debug.LogError(error); // Contains the failed field and the reason
        }
    }
}
```

`CelestialCatalogRuntime.TryGetSnapshot` reuses the previous result for the same asset and the same Revision. **If you change the contents of the asset without increasing Revision, the old result is used while running.**

## Settings

The asset has **Revision** and a list of body records. All the values in a record are written as decimal strings.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Revision | The revision number you increase when you update the contents | 1 | 1 or more |
| Key | The name of the body, unique within the catalog (case-sensitive) | Empty | Not empty, with no spaces at the ends or inside |
| Display Name | The display name used on screens and in credits | Empty | Not empty, with no spaces at the ends |
| Diameter (m) | The equatorial diameter (metres) | Empty | A positive number |
| Mass (kg) | The mass (kilograms) | Empty | A positive number |
| Axial Tilt (degrees) | The tilt of the rotation axis | 0 | A number |
| Has Orbit Record | Whether it has an orbit record | Disabled | Enabled / disabled |
| Orbit Center Key | The Key of the body at the center of the orbit | Empty | The Key of another body in the catalog (not itself) |
| Semi Major Axis (m) | The semi-major axis of the orbit (metres) | Empty | A positive number |
| Orbital Period (seconds) | The period of the orbit | Empty | A positive number |
| Eccentricity | The eccentricity of the orbit | 0 | 0 or more, less than 1 |
| Orbital Inclination (degrees) | The inclination of the orbit | 0 | A number |

The orbit fields are validated when Has Orbit Record is enabled.

The display names of the fields in the Inspector are Unity's standard display. The names in the table above are names to show the meaning, and may differ slightly from what the screen shows.

## How to read validation results

Validation returns all the errors together. Each error has the body's number, its Key and a reason. An error whose number is -1 is an error of the whole catalog.

| Reason (`CelestialCatalogValidationCode`) | Meaning | How to fix |
| --- | --- | --- |
| `InvalidRevision` | Revision is less than 1 | Make it 1 or more |
| `EmptyCatalog` | There are no body records | Add one or more |
| `NullBody` | A record is empty | Delete the record or enter it again |
| `InvalidKey` | The Key is empty, or has spaces at the ends or inside | Use a name without spaces |
| `DuplicateKey` | Keys are duplicated | Make them unique |
| `InvalidDisplayName` | The display name is empty, or has spaces at the ends | Fix it |
| `InvalidDiameter`, `InvalidMass`, `InvalidAxialTilt` | Cannot be read as a number | Write it in decimal digits |
| `NonPositiveDiameter`, `NonPositiveMass` | 0 or less | Make it a positive number |
| `InvalidOrbitCenter` | The Key of the orbit center is empty or has spaces | Fix it |
| `UnknownOrbitCenter` | The orbit center is not in the catalog | Add that body |
| `SelfOrbitCenter` | It makes itself the center of its orbit | Use a different body |
| `InvalidSemiMajorAxis`, `InvalidOrbitalPeriod`, `InvalidEccentricity`, `InvalidOrbitalInclination` | Cannot be read as a number | Write it in decimal digits |
| `NonPositiveSemiMajorAxis`, `NonPositiveOrbitalPeriod` | 0 or less | Make it a positive number |
| `EccentricityOutOfRange` | The eccentricity is not 0 or more and less than 1 | Fix it into the range |

## Result of changing the settings

- An asset that does not pass validation is not used. The reason for the failure appears as an error on the side that loaded it.
- If you change a Key, the bodies that use that body as their orbit center become `UnknownOrbitCenter`. Fix them together.
- Even with the same contents, increasing Revision makes the run-time result be rebuilt.

## Relation to other features

- The values are converted to Logical's `Scalar` and the mass type (they are of the same family of types as the Logical coordinates of [Logical Transform](logical-transform.md)).
- Searching for and moving to bodies is the Exploration of [Experimental features](experimental-features.md).

## Notes

- There is no dedicated window for editing the asset. You edit the array elements in the Inspector.
- The values of celestial bodies are decided by real observations. Omni does not check that the values are correct (it validates only the format and the range).
- The asset used at run time is the one placed at `Resources/Omni/CelestialCatalog`. A mechanism for switching between several catalogs is not covered on this page.

## Related

- [`CelestialCatalogAsset` (API)](../APIReference/CSharp/Runtime/celestial/celestial-catalog-asset.md)
- [`CelestialCatalogRuntime` (API)](../APIReference/CSharp/Runtime/celestial/celestial-catalog-runtime.md)
- [Experimental features](experimental-features.md)
- [Logical Transform](logical-transform.md)
