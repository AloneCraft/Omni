---
description: "Properties that mean the same as in URP Lit, plus the `_RadialGlobal_*` properties Omni sets internally."
---
`_RadialGlobal_*` are internal values that Omni sets on every draw. They are hidden in the Inspector. Do not change them by hand on a Material.

<!-- members -->

### _BaseMap

The base color texture (Albedo in the Inspector). Same meaning as Base Map in URP Lit.

### _PlanetAlbedoTiles

A 2DArray that holds the color texture of a planet surface split into tiles. Omni's surface generation sets it. Leave it empty on ordinary Materials.

### _PlanetTileLayout

How `_PlanetAlbedoTiles` is split. x and y are the tile counts across and down. z and w are an offset and a scale that keep tile edges from bleeding. Omni sets it, so do not edit it.

### _BaseColor

The base color (Color in the Inspector). Same meaning as the Base Map color in URP Lit.

### _Cutoff

The alpha clip threshold. Same meaning as the Alpha Clipping Threshold in URP Lit.

### _Metallic

Metallic. Same meaning as Metallic in URP Lit.

### _Smoothness

Smoothness. Same meaning as Smoothness in URP Lit.

### _MetallicGlossMap

The metallic and smoothness texture. Same meaning as the Metallic Map in URP Lit.

### _SpecColor

The specular color. Same meaning as Specular Color in URP Lit. It is kept so the value is not lost when you switch shaders.

### _SpecGlossMap

The specular texture. Same meaning as the Specular Map in URP Lit. It is kept so the value is not lost when you switch shaders.

### _SpecularHighlights

Turns specular highlights on or off. Same meaning as Specular Highlights in URP Lit. Hidden in the Inspector.

### _EnvironmentReflections

Turns environment reflections on or off. Same meaning as Environment Reflections in URP Lit. Hidden in the Inspector.

### _BumpMap

The normal map. Same meaning as Normal Map in URP Lit.

### _BumpScale

The normal map strength. Same meaning as the normal map strength in URP Lit.

### _OcclusionMap

The occlusion texture. Same meaning as Occlusion Map in URP Lit.

### _OcclusionStrength

The occlusion strength. Same meaning as the occlusion strength in URP Lit.

### _EmissionMap

The emission texture. Same meaning as Emission Map in URP Lit.

### _EmissionColor

The emission color (HDR). Same meaning as Emission Color in URP Lit. Black means no emission.

### _WorkflowMode

Which workflow is used, metallic or specular. Same meaning as Workflow Mode in URP Lit. Hidden in the Inspector.

### _Surface

Whether the surface is opaque or transparent. Same meaning as Surface Type in URP Lit. Hidden in the Inspector.

### _Blend

The blend type for transparent surfaces. Same meaning as Blending Mode in URP Lit. Hidden in the Inspector.

### _AlphaClip

Turns alpha clipping on or off. Same meaning as Alpha Clipping in URP Lit. Hidden in the Inspector.

### _SrcBlend

The source blend factor. Same meaning as in URP Lit; it follows from Surface and Blend. Hidden in the Inspector.

### _DstBlend

The destination blend factor. Same meaning as in URP Lit; it follows from Surface and Blend. Hidden in the Inspector.

### _Cull

Which faces are not drawn. Same meaning as Render Face in URP Lit. The default is 2 (back faces are not drawn). Hidden in the Inspector.

### _ZWrite

Whether depth is written. Same meaning as Z Write in URP Lit. Hidden in the Inspector.

### _AlphaToMask

Turns Alpha to Coverage on or off. Same meaning as in URP Lit. Hidden in the Inspector.

### _AddPrecomputedVelocity

Whether precomputed velocity is added. Same meaning as in URP Lit; it is used when drawing motion vectors. Hidden in the Inspector.

### _ReceiveShadows

Whether the surface receives shadows. Same meaning as Receive Shadows in URP Lit. Hidden in the Inspector.

### _QueueOffset

How much the render queue is shifted. Same meaning as Priority in URP Lit. Hidden in the Inspector.

### _QueueControl

Whether the render queue is decided by the Material. Same meaning as in URP Lit. Hidden in the Inspector.

### _RadialGlobal_RadialScale

The overall scale of the Radial mapping. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_Mode

A value that selects the kind of Radial mapping. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_LinearRadius

The radius (logical m) around the camera that is drawn linearly. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_Log2ViewScale

log2 of the view scale *M* (the same value as `EffectiveLog2ViewScale`). An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_EyeRelative

The mantissa of the eye position relative to the mapping center (xyz). w tells whether it is valid. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_EyeRelativeExponent

The exponent of `_RadialGlobal_EyeRelative`. Huge coordinates are passed as a mantissa and an exponent so they are not rounded to `float`. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_ViewRow0

Row 1 of the world-to-camera rotation (no translation; it already includes the Unity Z flip). An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_ViewRow1

Row 2 of the world-to-camera rotation. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_ViewRow2

Row 3 of the world-to-camera rotation. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_UseRadialTransform

Tells whether the Radial mapping is used for this draw. 0 means off; -1 is for VFX and reads the shared per-camera values. An internal value that Omni sets on every draw. Do not edit it. A converted shader that declares this name is treated by Omni as Radial-aware.

### _RadialGlobal_RadialTransformRelative

The mantissa of the object position relative to the mapping center. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_RadialTransformExponents

The exponents for the object position. Used together with `_RadialGlobal_RadialTransformRelative`. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_RadialTransformBasisRow0

Row 1 of the object's rotation and scale matrix. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_RadialTransformBasisRow1

Row 2 of the object's rotation and scale matrix. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_RadialTransformBasisRow2

Row 3 of the object's rotation and scale matrix. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_RadialTransformNormalRow0

Row 1 of the matrix that transforms normals. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_RadialTransformNormalRow1

Row 2 of the matrix that transforms normals. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_RadialTransformNormalRow2

Row 3 of the matrix that transforms normals. An internal value that Omni sets on every draw. Do not edit it.

### _RadialGlobal_UseRigidAnchor

Turns the rigid anchor on or off. 0 means it is not used. An internal value that Omni sets on every draw. Do not edit it. The detailed behavior is unconfirmed.
