---
id: developer.ai-shader-conversion
status: draft
description: "When your own Shader does not support logarithmic rendering: the flow of asking an AI to convert it from the Omni Manager, what the status icons mean, how to restore from a backup, and what to check when you receive the result."
translationOf: 259cf9dd6098db9d
---
# Ask an AI to convert a shader

When your own Shader does not support logarithmic rendering, you can ask an AI (ChatGPT, Claude, and others) to rewrite it from the Omni Manager. Omni prepares the request text, receives the AI's reply, and **judges by machine whether it can be converted**.

**Asking an AI is a last resort.** Think about these methods first.

- Make the shader follow the [rules for writing your own shaders](custom-shaders.md) yourself.
- Move it to [Shader Graph](shader-graph.md).
- Register a URP Shader to use in place of the Shader that cannot be converted (the `Omni/Radial Shader Substitutes` Create menu item).

The AI's output has not been compiled in Unity. **Do not trust a reply that says "it works". Use Omni's judgement and a check by eye.**

## Shaders that qualify

These are the Shaders that show a status icon in the Shaders tab of the Omni Manager.

- Your own `.shader` and `.shadergraph` files under `Assets/`.
- The `.shader` and `.shadergraph` files inside packages you can edit (embedded packages and local packages).

Standard URP Shaders, Shaders that Omni handles in its support table, and generated files in `Assets/Radial` are out of scope.

## The flow from request to result

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=ai" title="Asking an AI to convert a shader" loading="lazy" height="360"></iframe>

If the figure does not appear, [open the interactive figure on its own](../../Shared/Interactive/api-map/index.html?area=ai).

1. **Select a Shader.** In the Shaders tab of Omni Manager, select the target row. Choose "AI conversion request" or "Show details" above the list to open the request area. From a selected Material in the Materials tab, choose "Ask AI to Convert in Shaders Tab" to go to the target row.
2. **Look at the state.** Above the area, the state heading and the reason for the first failure are shown.
3. **Copy the prompt.** Choose from these two.

   | Button | When to use it |
   | --- | --- |
   | Copy for Chat | Paste into an AI chat screen. The prompt includes the **full text** of the Shader and the files it includes |
   | Copy for Agent | Hand it to an AI agent that can edit files. Files are passed as **paths only**. The agent is made to write the result to `result.json` |

   When you press it, a confirmation dialog appears. It lists the files included in the prompt, the files not included, and the warnings. Check them and press "Copy", and the prompt goes to the clipboard. At this point the request is recorded and the target files are **backed up** (you can restore them later).
4. **Paste the prompt.** Paste the chat prompt into an AI chat. Paste the agent prompt into Codex or another agent that has the target Unity project open as its workspace. When the agent can safely make the repair within the permitted scope, it edits the files and writes the outcome to the specified `result.json`.
5. **Import the AI's reply.**
   - For chat: open "Import the AI's Reply", paste the whole reply (or only the result JSON), and press "Import Pasted Reply".
   - For an agent: when the agent writes `result.json`, Omni reads it automatically. You can also read it right away with "Read result.json".
   - If import fails, the selected row's actions or the open details show the reason, such as a different target or attempt number.
6. **Open the repair instructions.** When the list shows "Repair instructions received", select that row and choose "Show repair instructions". The popup shows numbered steps and has a "Copy instructions" button. The accepted reply is restored when you reopen the Editor.
7. **Save the repair and wait for judgement.** Omni automatically judges after you save a file named in the request. You can also choose "Judge Again" after following the steps. The Problem column keeps the view-direction warning until a new judgement clears it. Judgement includes conversion and compilation of every Pass.
8. **Check the result and press "Mark as Confirmed".** Once machine judgement passes, check the appearance before marking it confirmed.

You cannot press the request buttons during Play or while compiling. You also cannot press them for a Shader that has already passed the machine judgement.

## Status icons

The following icons appear in the list in the Shaders tab and in the heading of the "AI Conversion" area.

| State | Icon | Meaning | What to do |
| --- | --- | --- | --- |
| Not judged | None | Not judged yet | Update the tab and it will be judged |
| Cannot convert | Red × | The machine judgement failed, and there is no AI request | Make a request, or fix it yourself |
| AI request pending | Yellow spinner | Omni is waiting for a reply or for judgement after an edit | Wait for the result |
| Repair instructions received | Document | Omni imported the instructions for the current request | Choose "Show repair instructions" and make the required edits |
| AI verdict: not applicable | Gray icon | The AI declined to rewrite the shader and supplied no repair instructions | Read the reason and choose another method |
| Still cannot convert after AI edit (attempt n) | Red × with a number | The judgement after the AI's fix also failed | Read the reason, and either make another request or fix it yourself |
| Converted, not confirmed | Blue circle | The machine judgement passed. A person has not confirmed it yet | Check the appearance and press "Mark as Confirmed" |
| Confirmed | Green ✓ | The machine judgement passed, and it matches what a person confirmed | None |

- The "β" at the lower left of the icon shows that you made the request through the experimental route.
- If the Shader or the generated file changes after you confirm it, it goes back to "Converted, not confirmed".
- You can remove a confirmation with "Remove Confirmation".

The record of confirmations is saved in a project asset (`Assets/Settings/Omni`) and shared through version control ([Files created in the project](../APIReference/Configuration/project-files.md)).

## How the AI sorts the Shader

Following the request text, the AI first sorts the Shader into A to H below. **It rewrites only A.** For the others it does not rewrite, and instead reports the reason and the paths you can choose.

| Category | Target | The AI's answer |
| --- | --- | --- |
| A | An ordinary URP HLSL shader | Fixes only the parts that do not follow the rules, as little as possible. If it already follows them, "no change" |
| B | Fixed-function that writes color, or a Built-in style with no URP SubShader | Does not rewrite (not supported). Rewrite it in URP HLSL, or move it to Shader Graph |
| C | A custom Lit that computes lighting itself | Does not rewrite. Move it to Shader Graph's Lit, or rebuild it to use URP's Pass files |
| D | Needs per-pixel depth, or reads the scene depth | Does not rewrite. A person chooses Shader Graph's Fullscreen or similar |
| E | Fixed-function that does not write color (Stencil only, and so on) | Does not rewrite. Omni converts it automatically, but a person checks the actual drawing |
| F | 2D, Deferred-only, HDRP-only | Does not rewrite. Reports the reason |
| G | A TextMesh Pro Shader, or full-screen that uses URP's post-processing header | Does not rewrite. Shows paths such as Shader Graph |
| H | An advanced route that implements the Radial conversion itself | Does not rewrite. Omni neither converts nor validates it |

When `UsePass` or `Dependency` is used, in any category it reports without rewriting.

### For Shader Graph

For Shader Graph (`.shadergraph`), the form of the request is a little different.

- **For chat:** The AI cannot fix a Graph directly, so it returns a procedure for how to fix it. A person fixes the Graph.
- **For an agent, the first time:** The AI edits the Graph directly.
- **When the judgement after a direct edit fails:** From the next request on, it takes the procedure form.

## Machine judgement

Omni judges the actual content of the Shader, not the AI's reply. The judgement includes these checks.

- Is it in a form that the converter can pass as a URP Shader?
- Does the logarithmic warp go into every Pass?
- Is there any way of writing that is drawn without the warp (detection)?
- Can the converted Shader be compiled?

In the "Judgement details" of the area, the result for each Pass and the compile messages are shown.

### Detecting ways of writing that are drawn without the warp

Depending on how it is written, the machine judgement finds places that are drawn with the warp not taking effect. When it finds one, a list appears in the area. For one you have confirmed is a mistake of the checker, you can use "Approve as False Positive". The approval is saved in a project asset and applies **only to that exact code**. You can cancel it with "Revoke Approval".

## Restore from a backup

"Restore from Backup…" puts the files back to the state they were in when you made the last request. Use it when the AI's edit was not what you wanted.

- Files that changed after the request are overwritten with the backed-up contents.
- Files the AI newly created are moved to Unity's trash.
- Files deleted after the request are written back.
- If a person fixed a file by hand after the AI, a warning appears in the confirmation dialog. If you restore, that hand fix is also lost.
- After restoring, the request to the AI is withdrawn.

The backup is saved in `UserSettings/Omni/AiConversion`.

## What to check when you receive the result

The AI's reply comes with a result for each rule (PASS, FAIL, UNKNOWN, N/A). **This is the AI's own report.**

- Do not use a Shader that is marked FAIL.
- Check the UNKNOWN items with your own eyes.
- Check the differences from the original: the names, types, and default values of Properties, keywords, the order of Passes, drawing state, and Tags.
- Search to make sure that no forbidden way of writing remains inside the URP SubShader.
- After the judgement passes, compare the appearance both near and far. Omni does not score the appearance of your own Shaders.

The detailed checklist is in "When you receive the AI's output" in `Documentation/CustomShaderGuide.md`, which is bundled with the package.

## Things to keep in mind

- **What not to give the AI.** Do not put into the prompt the generated files in `Assets/Radial`, Omni's HLSL (such as `RadialInject.hlsl`), or personal paths or machine-specific information.
- **The range the AI may edit.** Only the target Shader and the `.hlsl` files you wrote that it directly includes. It does not edit other Materials, Scenes, or files inside packages.
- **Deferred-only Shaders.** Omni itself does not support Deferred, so normally this is the do-not-rewrite category (F). If you turn on the experimental setting ("Experimental: add a Forward Pass to Deferred-only Shaders (β)"), you can make a request to add a Forward Pass, but Omni cannot judge whether the appearance is the same as the original. When you use it, check it yourself.
- **The prompt is the same whether you leave it to an AI or paste it by hand.** To paste by hand, use `Documentation/CustomShaderAiPrompt.md`, which is bundled with the package.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| How the state is decided and shown | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionState.cs` | `OmniAiConversionStatus`, `OmniAiConversionState.Evaluate`, `OmniAiConversionStatusText` |
| The "AI Conversion" area | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionPanel.cs` | `DrawRequestButtons`, `DrawPaste`, `DrawConfirmAndRestore`, `DescribeRestoreChange`, `RequestDisabledReason` |
| Recording requests and backups | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionStore.cs` | `RelativeBaseDirectory`, `request.json`, `judge.json`, `result.json` |
| Watching for saves | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionWatcher.cs` | `QuietSeconds`, `PollIntervalSeconds` |
| Machine judgement | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniCustomShaderJudge.cs`, `OmniSilentWarpScanner.cs` | Judgement stages (J1 to J6, G1 to G5), `IsUserOwnedCustom` |
| Prompt | `Assets/Omni/Core/Documentation/CustomShaderAiPrompt.md` | Categories A to H, rules 1 to 14 |
| Rules and the checking procedure | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | "When you receive the AI's output" |
| Wording on screen | `Assets/Omni/Core/Localization~/ja.po` | "AI Conversion", "Restore from Backup", and so on |

## Related

- [Make your own shaders work](custom-shaders.md)
- [Working with Shader Graph](shader-graph.md)
- [User guide: managing shaders](../02_UserGuide/omni-manager-shaders.md)
- [Files created in the project](../APIReference/Configuration/project-files.md)
- [Menus and shortcuts](../APIReference/Configuration/editor-menus-and-shortcuts.md)
