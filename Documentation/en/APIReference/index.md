---
id: api.index
status: draft
description: The scope of the API Reference (what counts as official public API), how to read the pages, and the list of categories.
translationOf: 3fb3c6046b0ac24c
---
# How to read the API reference

The API Reference is for checking the exact specification of Omni's public interfaces. To learn how to use them, read the [Developer Guide](../04_DeveloperGuide/index.md).

## Scope of the public API

**Only the types and members listed here are Omni's official public API.**

The Omni source contains types and members that are `public` in C# only for internal reasons. They are not public API and may change without notice. Something is listed here when:

1. it is described as API in the user documentation, or
2. it appears in Add Component or in the Create menu (a part users handle directly), or
3. it is needed as a parameter or return type of the above.

When only part of a type is public API, its page says "Only some members of this type are official public API".

## How the pages are produced

- Types, members, signatures, attributes, default values and source files are generated from the source code. They are not edited by hand.
- The descriptions are written separately and merged into the pages. Members without a description yet show "(No description yet.)".
- Types marked "Experimental API" may change their names, parameters and behavior.

## Categories

| Category | Content |
| --- | --- |
| [C# Runtime API](CSharp/Runtime/index.md) | Runtime types (components, Logical types, units, rendering integration and more) |
| [C# Editor API](CSharp/Editor/index.md) | Editor types (build, settings, shader conversion, issue reporting) |
| [HLSL API](HLSL/index.md) | Public include files and functions |
| [Shader properties](ShaderProperties/index.md) | Global properties and the properties of Omni's shaders |
| [Shader keywords and defines](ShaderKeywords/index.md) | Keywords and public defines |
| [Shader Graph API](ShaderGraph/index.md) | Custom Function entry points |
| [Shader injection API](ShaderInjection/index.md) | Directives the converter understands and registration assets |
| [Events and callbacks](Events/index.md) | The events and callbacks of the public API |
| [Configuration reference](Configuration/index.md) | Inspector fields, files created in your project, menus |
