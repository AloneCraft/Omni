"""Check the authored dependencies used by the Decals and SSAO fixtures."""

import json
from pathlib import Path
import re


POLICY = Path(__file__).with_name("sample_dependency_policy.json")
REFERENCE = re.compile(rb"\bguid:[ \t]*([a-f0-9]{32})\b")
META_GUID = re.compile(rb"(?m)^guid:[ \t]*([a-f0-9]{32})[ \t]*\r?$")


def inspect(sources, urp):
    policy = json.loads(POLICY.read_text(encoding="utf-8"))
    assets = policy["assets"]
    asset_root = policy["assetRoot"].format(urp=urp)
    scenes = []
    for sample, root in sorted(sources.items()):
        for scene in policy["scenes"]:
            path = root / scene
            if not path.is_file():
                continue
            checks = []
            pending = [(scene, path, ())]
            seen = set()
            while pending:
                owner, reference_file, known_references = pending.pop()
                guids = set(known_references)
                if reference_file.is_file():
                    guids.update(value.decode("ascii") for value in REFERENCE.findall(reference_file.read_bytes()))
                for guid in sorted(guids.intersection(assets) - seen):
                    seen.add(guid)
                    relative = f"{asset_root}/{assets[guid]}"
                    asset = root / relative
                    meta = asset.with_name(asset.name + ".meta")
                    has_asset, has_meta = asset.is_file(), meta.is_file()
                    missing = []
                    if not has_asset:
                        missing.append(relative)
                    if not has_meta:
                        missing.append(relative + ".meta")
                    found = META_GUID.search(meta.read_bytes()) if has_meta else None
                    observed = found[1].decode("ascii") if found else None
                    if missing:
                        outcome = "MissingFile"
                    elif observed != guid:
                        outcome = "GuidMismatch"
                    else:
                        outcome = "Passed"
                    checks.append({"referencedBy": owner, "guid": guid, "asset": relative,
                                   "missingFiles": missing, "observedGuid": observed, "outcome": outcome})
                    pending.append((relative, asset, policy["missingAssetReferences"].get(guid, ())))
            scenes.append({"sample": sample, "scene": scene, "checks": checks})
    failures = sum(check["outcome"] != "Passed" for scene in scenes for check in scene["checks"])
    status = "Passed" if any(scene["checks"] for scene in scenes) else "NotApplicable"
    return {"status": "Unavailable" if failures else status, "urp": urp,
            "failedReferences": failures, "scenes": scenes}
