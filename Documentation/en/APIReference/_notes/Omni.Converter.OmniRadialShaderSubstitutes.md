---
description: "A table (Asset) that registers a URP Shader to use in place of a Shader that Omni cannot convert."
---
`OmniRadialShaderSubstitutes` is a table that registers a URP Shader you prepared as the conversion source in place of a Shader that Omni cannot convert (for example, fixed-function or Built-in-only Shaders). It is a ScriptableObject Asset.

- Create it in the Project window with **Create > Omni > Radial Shader Substitutes**. Each entry is a pair of an original Shader (source) and a replacement Shader (substitute). A project may have more than one table.
- The original Shader and its file are not changed. Only when you switch a Material that uses the original Shader to logarithmic, the logarithmic version made from the replacement Shader is used. Switching back to standard returns to the original Shader.
- The replacement Shader must declare every Property of the original Shader with the same name and the same type (Float and Range count as the same type). It must also pass the normal check for URP Shaders (OmniShaderPipelineValidator). If either condition fails, Omni does not convert. A Shader whose name starts with `Hidden/` cannot be used as a replacement.
- It is Editor-only. For the whole conversion, see [Shader conversion](doc:guide.shader-conversion).

<!-- members -->

### entries

The list of pairs of an original Shader and a replacement Shader. Edit it in the Inspector.

### TryGetSubstitute

Looks up the replacement Shader for `source` in all tables of the project. If one is found and usable, puts it in `substitute` and returns `true`. When nothing is registered it returns `false` and `reason` is empty. When something is registered but unusable it also returns `false`, with the cause in `reason`. A replacement is unusable when tables disagree, when it is empty, the same as the source, or `Hidden/`, or when it does not declare the source's Properties with the same types. If `source` is `null`, it returns `false` and `reason` is empty. Editor-only.
