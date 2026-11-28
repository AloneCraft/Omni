---
description: "A table (Asset) that records Shader Graphs with a view-direction warning that you checked and marked as acknowledged."
---
`OmniRadialGraphWarningAcknowledgements` is a table that records, as "acknowledged", the Shader Graphs that show a view-direction warning when converted to Radial (uses of View Direction and similar that the converter cannot fix) and that you either fixed by hand or confirmed to be fine. It is a ScriptableObject Asset and can be shared through Git.

- Create it in the Project window with **Create > Omni > Radial Graph Warning Acknowledgements**. If no table exists when you acknowledge a Graph, one is created at `Assets/Settings/Omni/OmniRadialGraphWarningAcknowledgements.asset`.
- An entry holds the original Graph and a fingerprint of the Graph's contents at the time of recording. If you change the Graph, the fingerprint no longer matches and the warning comes back.
- You acknowledge or remove an acknowledgement from the Shaders tab of Omni Manager (one Graph or all). In the Inspector of this Asset, you can also remove all of them and delete entries.
- It is Editor-only; call it on the Editor main thread. For Shader Graph conversion, see [Shader Graph](doc:guide.shader-graph).

```csharp
using Omni.Converter;
using UnityEditor;
using UnityEngine;

string path = AssetDatabase.GetAssetPath(graph);
string text = System.IO.File.ReadAllText(path);
OmniRadialGraphWarningAcknowledgements.Acknowledge(graph, text);
```

<!-- members -->

### DefaultAssetPath

The place where acknowledging creates a table when none exists: `Assets/Settings/Omni/OmniRadialGraphWarningAcknowledgements.asset`.

### entries

The list of acknowledged Graphs and the fingerprint of their contents at the time of recording. You can edit it in the Inspector.

### Changed

An event raised when the contents of any table change (acknowledge, remove, edit in the Inspector, Undo and Redo). The Shaders tab of Omni Manager uses it to keep the warning count and details in line with the tables, whichever way they were changed.

### ComputeContentHash

Returns the fingerprint of a Graph's contents (a SHA-256 as a lowercase hexadecimal string). Line endings are converted to LF first, so that Git line-ending conversion does not change the fingerprint of the same Graph. `null` is treated as an empty string.

### GetState

Finds the acknowledgement state of a Graph across all tables of the project. Returns `None` (no record), `Acknowledged` (a record exists and the fingerprint matches the current contents; the warning is suppressed), or `Changed` (the Graph changed after the record; the warning comes back). It returns `None` if `graph` is `null`. `graphText` is the current contents of the Graph.

### Acknowledge

Marks the Graph as acknowledged with its current contents. If a record already exists, its fingerprint is overwritten; otherwise one is added to the first table. If no table exists, one is created at [DefaultAssetPath](api:Omni.Converter.OmniRadialGraphWarningAcknowledgements.DefaultAssetPath). Supports Undo. Returns the table that was written. It throws if `graph` is `null`.

### Unacknowledge

Removes the acknowledgement of the Graph from all tables (the warning comes back). Supports Undo. Returns the number of records removed.

### UnacknowledgeAll

Removes the acknowledgements in all tables (all warnings come back). Supports Undo. Returns the number of records removed.

### Clear

Removes all acknowledgements in this table. Supports Undo. Returns the number of records removed.

### CountAll

The total number of acknowledgement records in all tables of the project.
