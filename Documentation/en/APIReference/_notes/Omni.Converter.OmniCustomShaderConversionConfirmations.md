---
description: "A table (Asset) that records custom Shader AI conversions you marked as confirmed, and machine-check detections you approved as false alarms."
---
`OmniCustomShaderConversionConfirmations` is a table for AI conversion of custom Shaders (.shader and .shadergraph that you can edit). It keeps records of results that passed the machine check and that you marked as confirmed, and records of machine-check detections that you approved as "this detection is a false alarm". It is a ScriptableObject Asset and can be shared through Git. It is built the same way as [OmniRadialGraphWarningAcknowledgements](api:Omni.Converter.OmniRadialGraphWarningAcknowledgements).

- Create it in the Project window with **Create > Omni > Custom Shader Conversion Confirmations**. If no table exists when you confirm or approve, one is created at `Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset`.
- An entry holds the original Shader plus the fingerprints of the original and the output at the time of confirmation. If the original or the output changes, the fingerprints no longer match, and the state goes back from "confirmed" to "converted, not confirmed".
- Approved detections are kept per original Shader as a list of fingerprints of the detected locations. You can approve before confirming.
- You can also do these operations from the Shaders tab of Omni Manager. Operations that support Undo are saved to the file right away. It is Editor-only; call it on the Editor main thread. For the flow, see [Convert Shaders with AI](doc:developer.ai-shader-conversion).

<!-- members -->

### DefaultAssetPath

The place where confirming or approving creates a table when none exists: `Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset`.

### CurrentJudgeSchema

The version of the machine-check specification. Raise it when the rules (J1 to J6, G1 to G5) change so that past passes can no longer be trusted. An entry with a different recorded version gets the state `Changed`, and you must confirm again.

### KindShaderLab

A value for the `kind` argument that means a Shader written in ShaderLab (.shader). The value is `shaderlab`.

### KindGraph

A value for the `kind` argument that means a Shader Graph. The value is `graph`.

### entries

The list of confirmation records and approved detections. You can edit it in the Inspector.

### Changed

An event raised when the contents of any table change (confirm, unconfirm, approve, edit in the Inspector, Undo and Redo). The Shaders tab of Omni Manager uses it to keep its state display in line with the tables, whichever way they were changed.

### Evaluate(Shader, string, string)

Finds the confirmation state of an original Shader across all tables of the project and returns `None` (no record), `Confirmed` (a record exists and the fingerprints match), or `Changed` (the original, the output, or the judge version changed after the record). When `currentOutputFingerprint` is empty (no output yet, for example right after a clone), only the original fingerprint and the judge version are compared. It returns `None` if `source` is `null`.

### Evaluate(string, string, string)

The version of `Evaluate(Shader, string, string)` that takes the original Shader as an Asset path. It returns `None` if no Shader can be loaded from the path.

### Confirm

Marks the original Shader as confirmed with the current fingerprints. If an entry already exists it is overwritten (approved detections are kept); otherwise one is added to the first table. If no table exists, one is created at [DefaultAssetPath](api:Omni.Converter.OmniCustomShaderConversionConfirmations.DefaultAssetPath). Supports Undo. Returns the table that was written. It throws if `source` is `null` or `sourceFingerprint` is empty.

### Unconfirm

Removes the confirmation of the original Shader from all tables (its state goes back to "no record"). Approved detections are kept. Supports Undo. Returns the number of confirmations removed.

### UnconfirmAll

Removes the confirmations in all tables. Approved detections are kept. Supports Undo. Returns the number of confirmations removed.

### ClearConfirmations

Removes all confirmations in this table (approved detections are kept). Supports Undo. Returns the number of confirmations removed.

### Clear

Deletes all entries in this table (confirmations and approvals). Supports Undo. Returns the number of entries deleted.

### ApproveSilentHit

Approves a machine-check detection (the fingerprint `hitFingerprint` of an OmniJudgeSilentHit) as a false alarm. It can be recorded even when the Shader is not confirmed. Returns `true` when a new approval was recorded. It does nothing and returns `false` when the detection is already approved or the fingerprint is empty. Supports Undo. It throws if `source` is `null`.

### RevokeSilentHit

Cancels an approved detection (the detection comes back). Returns `true` if it was canceled and `false` if nothing matched. Supports Undo.

### TryGetApprovedFingerprints

Collects the fingerprints of approved detections for the original Shader (given as an Asset path) into `fingerprints`, as a set you can pass to `JudgeOptions.approvedSilentHits` of the machine check. Returns `false` with an empty set when there are no approvals or the Shader cannot be loaded.

### CountAll

The total number of entries (confirmations and approvals) in all tables of the project.
