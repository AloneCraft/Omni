---
id: developer.index
status: draft
description: "How to read the developer guide: the scope of the official public API, the conventions used in code examples, how experimental APIs are treated, and a list of the pages."
translationOf: 90b458c8c3398790
---
# How to use this guide

The developer guide gives procedures and code examples for using Omni from C# and from shaders. For the exact specification of each type and member, check the [API reference](../APIReference/index.md).

## The scope of the official public API

In this guide, the public API means only the types and members listed in the API reference.

- A member marked C# `public` is not part of the public API if it is public only for internal reasons. It may change without notice.
- A member is listed if it meets any one of these three criteria: it is described as an API in the user documentation; it appears in the Add Component menu or the Create menu; or it is needed as an argument or return value of a public API.

## How to read the code examples

- The code examples use the public API. An example that uses a type not listed in the API reference says so.
- Type names are written from the namespace, as in `Omni.Logical.Transform`.
- To add a Logical Transform from code, do not call `AddComponent` directly. Use `Omni.Logical.Transform.AddTo(gameObject)`. With `AddComponent`, if the parent has no Logical Transform, the Editor can show a confirmation dialog and stop. `AddTo` adds the missing parents in order, starting from the root.

## Experimental APIs

- A type that the API reference marks as "This is an experimental API" may change its name, arguments, or behavior.
- Code that uses experimental features may need to be rewritten in a future version.

## List of pages

### Use from C#

- [Control Omni from C#](csharp-control.md)
- [Using the runtime API](runtime-api.md)
- [Using the editor API](editor-api.md)
- [Working with logical and render coordinates](logical-and-render-coordinates.md)

### Shaders

- [Make your own shaders work](custom-shaders.md)
- [Ask an AI to convert a shader](ai-shader-conversion.md)
- [Using the HLSL functions](hlsl-functions.md)
- [Working with Shader Graph](shader-graph.md)
- [Using the shader conversion and injection system](shader-injection.md)

### Connect to drawing and other systems

- [Connect your own GPU-driven drawing](external-draw-paths.md)
- [Integrate with an existing rendering setup](renderer-features.md)
- [Connect procedural terrain generation](procedural-terrain.md) (experimental)
- [Working with physics](physics.md) (under verification)
- [Working with ECS (DOTS)](ecs.md) (not supported)
- [Working with third-party assets](third-party-assets.md)
- [Using the Sequencer from code](sequencer-api.md)
- [Build your own editor extensions](editor-extensions.md) (under verification)
