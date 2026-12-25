---
id: api.hlsl
status: draft
description: The list of public include files and HLSL functions.
translationOf: b62415202f613c11
---
# HLSL API

Omni's public include files are in `Assets/Omni/Core/Runtime/Sharders` (in `Runtime/Sharders` of the package when installed as a package).

Function signatures and source files are generated from the source code. Always distinguish **unmapped (logical space)** from **mapped (render space)** coordinates. Mixing the two gives wrong positions and depth.

For usage, see [Using the HLSL functions](../../04_DeveloperGuide/hlsl-functions.md) in the Developer Guide.

<!-- BEGIN GENERATED:api-index (generated; do not edit) -->
| Page | Description |
| --- | --- |
| [Include files](./includes.md) | The public include files in Packages/com.alonecraft.omni/Runtime/Sharders, and which one to use where. |
| [Mapping functions (RadialWarp.hlsl)](./radial-warp.md) | Functions in the shared shader include (RadialWarp.hlsl) that hold the Radial mapping formulas. |
<!-- END GENERATED:api-index -->
