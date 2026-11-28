---
description: "The Editor entry point that gathers a rendering issue report (standard and logarithmic comparison images, environment, anonymous diagnostics) locally."
---
`OmniIssueReport` is the entry point that gathers a rendering issue report entirely on your own computer. It can capture comparison images and environment information, diagnose selected Renderers anonymously, check a reproduction in an isolated project, and write out a folder to submit. You can call from code the same processing as **Report Issue** in Omni Manager.

- A report is saved under `Library/OmniIssueReports/<report ID>/`. Nothing is sent over the network, and no Issue is created.
- Call every operation on the Editor main thread.
- The flow is: capture with [CaptureComparison](api:Omni.Editor.Manager.Issues.OmniIssueReport.CaptureComparison), diagnose with [GetAffectedRenderers](api:Omni.Editor.Manager.Issues.OmniIssueReport.GetAffectedRenderers), create an isolated reproduction project with [CreateReproductionScene](api:Omni.Editor.Manager.Issues.OmniIssueReport.CreateReproductionScene), import the result verified in that project with [ImportValidation](api:Omni.Editor.Manager.Issues.OmniIssueReport.ImportValidation), and write it out with [ExportDiagnosticPackage](api:Omni.Editor.Manager.Issues.OmniIssueReport.ExportDiagnosticPackage).
- The GPU passes that actually ran and the final Shader variants cannot be observed through this API.
- For steps for an external AI to operate a running Editor, see "Editor API and AI" in the guide. For the whole picture, see [Report a rendering issue](doc:support.report-issue).

```csharp
using Omni.Editor.Manager.Issues;
using UnityEngine;

OmniIssueReport report = OmniIssueReport.CaptureComparison();
string environment = report.GetEnvironment();               // environment and render settings (JSON)
string dependencies = report.GetAffectedRenderers(renderers); // anonymous structure and Shader mapping (JSON)
string exported = report.ExportDiagnosticPackage();         // local folder to submit
```

<!-- members -->

### DirectoryPath

The full path of this report's folder, under `Library/OmniIssueReports/<report ID>` in the project.

### CaptureComparison

Captures a comparison of standard and logarithmic rendering and returns a new report. If you omit `camera`, the comparison currently displayed is preferred. An explicit Camera is captured as a same-frame comparison from that Camera's viewpoint (the general-camera path). It throws `InvalidOperationException` while the Editor is compiling or updating assets. Warnings and errors during the capture are recorded in the environment JSON as counts by kind.

### GetEnvironment

Returns, as a JSON string, the environment of this capture and the render settings that were actually used.

### GetAffectedRenderers

Returns, as a JSON string, the anonymous structure of the selected Renderers and their Shader mapping and dependencies. It throws `ArgumentException` when `candidates` is `null` or empty, contains `null`, or contains a Renderer that is not in a loaded Scene.

### CreateReproductionScene

Creates, locally, an anonymous Scene of the selected Renderers and an independent work project. Returns the path of the work project. The argument conditions are the same as [GetAffectedRenderers](api:Omni.Editor.Manager.Issues.OmniIssueReport.GetAffectedRenderers).

### ImportValidation

Checks the repeated-trial result saved in the isolated project and reflects the reproduction verdict in the report. It throws `InvalidOperationException` if [CreateReproductionScene](api:Omni.Editor.Manager.Issues.OmniIssueReport.CreateReproductionScene) has not been called first. It throws `InvalidDataException` when the result does not match the original Scene or the image resolution.

### Resume

Checks the fingerprint saved at capture time, in the Editor that took the capture, and resumes the report. `id` is the report ID (a GUID without hyphens). It returns `null` when the ID has the wrong form or no such report exists. It throws `InvalidDataException` when the fingerprint or file contents differ from what was saved.

### ExportDiagnosticPackage

Writes only the contents you reviewed in the preview into a new local submission folder (`exports/<ID>/OmniBugReport/`) and returns its path. It does not send anything.
