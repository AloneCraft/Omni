---
id: support.troubleshooting
status: draft
description: A diagnostic flow that takes you from a symptom to its cause (nothing appears, stripes show up, lights do not light objects, the build stops, and so on), with links to the page for each symptom.
translationOf: 18e5d8e8fa14c100
---
# Troubleshooting

When you run into a problem, start from this page. **Look at the symptom, then choose the page to read.** Each page lists, for each symptom, its cause, how to check it, and how to fix it.

Behaviors that also occur in standard Unity are not changed on the Omni side. So these pages describe workarounds.

## Diagnostic flow

The following diagram shows the flow for finding the question that applies, from top to bottom.

![Flow for choosing a page from the symptom. If the answer to any of questions 1 to 4 is yes, go to the page for destination A to D. If all the answers are no, go to destination E.](../../../Shared/Diagrams/troubleshooting-flow.svg)

Check the questions in numerical order. If the answer is yes, read the page in the Destination column. If the answer is no, go to the next question.

| No. | Question | Destination |
| --- | --- | --- |
| 1 | Nothing appears, or yellow-and-black stripes (with a red X) appear. Changing the Material does not change the look. A SpeedTree does not join batch rendering (Scene BRG). | A: [Nothing shows or nothing changes](not-visible.md) |
| 2 | Point lights or spotlights do not light objects. The brightness of Light Probes differs from standard Unity. A large surface covers nearby objects. A huge sphere looks angular. | B: [Rendering and lighting symptoms](rendering-and-lighting.md) |
| 3 | The build stops. You are using an unsupported environment. 2D (such as Sprite) does not become logarithmic. Switching stops when DOTS or Entities Graphics is used. | C: [Build and platform symptoms](build-and-platform.md) |
| 4 | You select logarithmic rendering, but after saving it returns to standard rendering. The first Play right after switching stops. Keys do not work without Play. The Verification Hub shows many Unsupported results. | D: [Operation and state symptoms](operation-and-state.md) |
| None | The symptom does not match any of the above. | E: [Report an issue](report-an-issue.md) |

Symptoms where the build stops are described on two pages. If the cause is a Deferred/Deferred+ Renderer, it is described on page B. If the cause is an unsupported platform, see page C.

## Four things to check first

Before you read a symptom page, checking the following four items makes the cause easier to find.

1. **The notification panel of the Omni Manager**: Check whether any warnings appear. Warnings about Unity or URP versions outside the supported range, and warnings about Materials that cannot be converted, appear here.
2. **Console**: Check whether any lines start with `[Omni]` or `[OmniShaderGen]`. If conversion stopped, the reason is shown here.
3. **Switch back to standard rendering**: Does the appearance return to normal? Select "Standard Rendering" in the Omni Manager and apply it. If it returns to normal, the symptom is related to switching to logarithmic rendering. If it does not, the cause may be something other than Omni.
4. **Are you within the supported environment?** Check the Unity version, URP, Graphics API and platform in the [Compatibility matrix](../Compatibility/index.md).

## Bugs that are not fixed yet

Known bugs whose cause is understood but not yet fixed (such as depth problems with very long objects and the shape of huge spheres) are listed in [Known issues](../KnownIssues/index.md).

## If the problem is still not fixed

If the problem is still not fixed after you read the symptom page, go to [Report an issue](report-an-issue.md). You can capture rendering problems with comparison images and environment information, verify them in an independent project, and then submit them.

## Related

- [Nothing shows or nothing changes](not-visible.md)
- [Rendering and lighting symptoms](rendering-and-lighting.md)
- [Operation and state symptoms](operation-and-state.md)
- [Build and platform symptoms](build-and-platform.md)
- [Report an issue](report-an-issue.md)
- [Known issues](../KnownIssues/index.md)
- [Compatibility matrix](../Compatibility/index.md)
- [Migration guide](../Migration/index.md)
