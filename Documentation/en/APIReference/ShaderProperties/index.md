---
id: api.shader-properties
status: draft
description: The global properties Omni distributes and the properties of Omni's shaders.
translationOf: 1ab4bc120efa9a16
---
# Shader properties

There are two kinds of shader properties.

- **Global properties**: values Omni distributes per camera. Users do not set them; your own shaders read them.
- **Shader properties**: values shown in the Inspector of materials that use Omni's shaders.

Names, types and default values are generated from the source code.

<!-- BEGIN GENERATED:api-index (generated; do not edit) -->
| Page | Description |
| --- | --- |
| [Global properties](./globals.md) | The camera packet read by Radial shaders, the property that marks Radial support, and the defines that change include behavior. |
| [Properties of Omni/RadialGlobalLit](./radial-global-lit.md) | Properties that mean the same as in URP Lit, plus the `_RadialGlobal_*` properties Omni sets internally. |
<!-- END GENERATED:api-index -->
