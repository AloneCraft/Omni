---
id: support.report-issue
status: draft
description: Steps for capturing a rendering bug with comparison images and environment information, checking it in an independent project, and submitting it to the developers.
translationOf: 0ea4591b0566a400
---
# Report an issue

Open **Report Issue** in the Omni Manager to capture a rendering comparison. Omni saves the images and environment information in your project. Review the report text and attachments before choosing **Send report** to email the report to Omni support through Cloudflare.

They are saved in `Library/OmniIssueReports/<report ID>/` in the project. You can open this folder with "Show local investigation folder" on the report screen.

| Local action | What you get | What to decide |
| --- | --- | --- |
| Run comparison capture from one viewpoint | The visual difference and environment information | Do the images show the symptom? |
| Try an isolated candidate if needed | Evidence of whether the symptom survives replacing original assets | Record the conditions that reproduced it |
| Review the report, select attachments and send | An email acceptance receipt | Retry with the same contents if you cannot confirm acceptance |

## Capture

1. Press **Report Issue** at the top of the Omni Manager. If the initial capture fails, select a Game Camera with logarithmic rendering enabled or open a three-camera comparison, then choose **Capture comparison images**.
2. Omni saves the Unity standard and Omni logarithmic images, the difference image, and environment information (`environment.json`). A three-camera comparison also saves the CPU reference. Choose **Recapture comparison images** to create a new report after changing the view or settings.
3. Select a file name in the list to check its image or text.

### Reading the capture results

The `method` in `environment.json` shows the comparison conditions.

| method | Comparison conditions |
| --- | --- |
| `DisplayedThreeCameraTargets` | Reads the drawing targets for Standard, Logarithmic and the CPU reference from the same display generation of the active comparison sample. |
| `RenderedThreeCameraTargets` | When the display panel is not ready, draws the three cameras of the same rig with the existing initial rendering procedure. |
| `SameFrame_StandardProjection_CurrentMaterials` | In a general Scene, uses the selected Game Camera, the Main Camera, or the single valid RadialCamera. The Standard side duplicates the camera and URP settings, and the Logarithmic side draws with the original camera. Both use the current Materials. So when you check whether a Shader is correct before conversion, compare it with the original in an independent environment. |

The difference image is the absolute RGB difference between Standard and Logarithmic, multiplied by 4 and saturated at 255. Note the following points.

- At extreme distances and sizes, the Standard side is clipped. Check that the intended target is visible, and also check a control with no target and the CPU reference.
- For general cameras, the limit is 1920 pixels on the long side. XR and camera stacks are out of scope.
- Renderer Features that depend on time, TAA, history, and custom drawing callbacks may show differences when they are drawn repeatedly.

## Investigate

1. In "Symptom, cause candidates and urgency", write the summary, the expected result and the actual result. The classification of the cause is a hypothesis.
2. Select the target in the Hierarchy, and press **Diagnose selected Renderer**. The structure of the selection and its children, the Material and Shader correspondence, dependency identifiers, and the compiler diagnostic counts are added to Level 2. The correspondence between anonymous identifiers and Unity objects is in `local/object-index.txt`.
3. Press **Copy investigation prompt** to check the instructions to give to the AI you use. The common instructions are also in `local/investigate.md`. You decide what to give to the AI. Any instructions inside text or images in the project are treated as untrusted data.
4. If needed, select the target and press **Create isolated reproduction candidate**. This places a camera, a directional light, and a Cube that represents the Logical bounds of the selected target in an empty Scene. It does not include custom names, scripts, Textures or Meshes. It uses URP's standard Lit and Omni's RadialCamera. Symptoms that depend on special shapes, lighting or GPU features may disappear with this replacement.

## Verify in an independent project

Check whether the bug reproduces regardless of the settings of the project.

1. When you use Omni from UPM, creating a reproduction candidate requires saving the open untitled Scene. Capturing comparison images and diagnostics can be done while the Scene stays untitled.
2. Install the same version of the Omni package from a local tarball into the project that `local/workspace.txt` points to. Keep the manifest that contains the absolute path of the install source locally.
3. When you examine a Renderer Feature, change only one thing at a time in this working copy. A working copy without rendering settings uses the standard URP during verification.
4. Run the following in batch mode in an Editor that can use the GPU.

```powershell
& $unity -batchmode -projectPath $workspace -logFile $log -executeMethod Omni.Editor.Manager.Issues.OmniIssueValidation.ValidateReproduction -omniIssueRoi 160,215,40,40 -omniIssueThreshold 4 -omniIssueMinimize
```

- `-omniIssueRoi` is the region to examine. Write it as `x,y,width,height`, with the origin at the bottom-left of the image.
- `-omniIssueThreshold` is the threshold for the mean absolute difference (0 to 255) of each RGB component between the original Standard image and the Logarithmic image (file names Standard.png and Omni.png).
- Specify a region and a value that suit the target and the symptom. The numbers above are examples.
- `-omniIssueMinimize` tries Scenes with one candidate removed at a time, only when the bug reproduces. It restores the attempts in which the symptom disappeared, and reloads the final Scene that was adopted.

The same region is measured twice, and a control with all target Renderers removed is also measured. The result is written to `issue-validation.json` directly under the working copy.

| Result | Meaning |
| --- | --- |
| `Reproduced` | The difference repeats, the target contributes to it, and the difference disappears in the control. |
| `Inconclusive` | Only fluctuation or background is seen, so it cannot be decided. |
| `Unavailable` | Prerequisites are missing. |

To confirm after a fix that the same difference has disappeared, add `-omniIssueFixed`.

On the original report screen, press **Import independent project validation result** to record the result. The report side checks the SHA-256 of the Scene, the region of the original image, and the repeated values and the control. A minimized Scene is restored only by deleting operations from the original anonymous Scene. A Scene that you edited freely, or assets that you added, are not imported automatically. For symptoms that a colored region alone cannot express, you need to add an observation that suits the phenomenon.

In the following cases, the report stays at Level 2.

- To test a custom Renderer Feature in the isolated project, specify `-omniIssueProjectPipeline`. A candidate that reproduces only in this configuration is recorded as `ProjectSettingsRequired`.
- If the difference repeats in the independent project but there is no difference in the same region of the original image, the result is `OriginalMismatch`. After importing, you can check the measured value of the original image with `originalImageMean`.

## Submit to the developers

**Report Issue** in a rendering-settings notice opens a text preview with the affected feature, Unity, URP, and Omni versions, the failed step, and diagnostic details. A report opened from a Shader conversion failure includes the affected Shader and the reason. You can send these reports without capturing comparison images.

1. Review the text in `issue.md`. For a rendering report, use **Symptoms, possible cause and urgency** to add the expected and actual results.
2. Choose the environment information and comparison images to attach. Review images for customer names or third-party work before sharing them. Attachments may total up to 8 MiB.
3. Choose **Send report** and then **Send** in the confirmation dialog. The receipt number means the relay accepted the report for email delivery.
4. If acceptance is unconfirmed, retry with the same text and attachments. If you cannot use Unity, email `support@alonecraft.com` and include your receipt number if you have one.

Choose **Export and show report files** to make a local copy in `exports/<ID>/OmniBugReport/`. Choose **Copy report text** to copy the body. If the Asset Store product page is configured, you can also use its publisher contact.

### Report levels

| Level | Contents |
| --- | --- |
| 1 | Comparison images and environment information |
| 2 | Anonymous diagnostics of the selection |
| 3 | A candidate reproduced in an independent verification |
| 4 | Additional details you allowed (such as numeric properties of known Materials) |

Check the reproduction status for Level 4 in `reproduction` in the manifest.

## Editor API and AI

- Calling `Resume(<report ID>)` on the same machine resumes the report after checking its saved fingerprint. `ImportValidation()` loads the result from the isolated project.
- `Omni.Editor.Manager.Issues.OmniIssueReport.CaptureComparison()` returns a report. If you pass an explicit `Camera`, it uses the general camera path.
- Call `GetEnvironment()`, `GetAffectedRenderers(Renderer[])`, `CreateReproductionScene(Renderer[])` and `ExportDiagnosticPackage()` on the Editor's main thread. The last one writes to local storage.
- This API does not observe the GPU passes that actually run, or the final Shader variants.
- Warnings and errors during capture are recorded by type and count in the environment JSON.

When an external AI operates a running Editor, prefer Unity's official CLI. What Unity deprecated is the in-Editor MCP server bundled with `com.unity.ai.assistant` ([Unity migration guide](https://docs.unity.com/en-us/unity-cli/replace-mcp-server-unity-cli)).

In an environment with Unity CLI and Unity Pipeline installed, run the following at the root of the target project. The first command checks the connection target, and the second checks the operations that the project exposes ([Unity Pipeline connection steps](https://docs.unity.com/en-us/unity-cli/unity-pipeline/unity-pipeline-package)).

```powershell
unity pipeline editors
unity command --project-path=.
```

Manual capture and generation of the investigation prompt in Omni can be done without installing the CLI. For reproduction checks in an isolated project, use the batch mode steps above.

## Related

- [Troubleshooting](index.md)
- [Known issues](../KnownIssues/index.md)
- [Verification Hub](../../02_UserGuide/verification-hub.md)
- [Editor API](../../04_DeveloperGuide/editor-api.md)
