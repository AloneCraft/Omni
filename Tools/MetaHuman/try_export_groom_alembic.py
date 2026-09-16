"""Unrealが登録している自動エクスポーターでGroom Alembic出力を試行する。"""

import os
import unreal


GROOM_PATH = "/Game/Fab/MetaHuman/NomadWaveUndercut/NomadWaveUndercut/Gr_NomadWaveUndercut"
OUTPUT = r"G:/Unity/6.6/Omni/Assets/Development/ReferenceAssets/SharedAssets/Meshes/MetaHuman/NomadWaveUndercut/Hair/Gr_NomadWaveUndercut.abc"


def main():
    os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
    groom = unreal.EditorAssetLibrary.load_asset(GROOM_PATH)
    if not groom:
        raise RuntimeError("Groom asset could not be loaded")

    task = unreal.AssetExportTask()
    task.object = groom
    task.filename = OUTPUT
    task.automated = True
    task.replace_identical = True
    task.prompt = False
    result = unreal.Exporter.run_asset_export_task(task)
    unreal.log("METAHUMAN_GROOM_AUTO_EXPORT|success={0}|exists={1}|path={2}".format(
        result, os.path.exists(OUTPUT), OUTPUT))


if __name__ == "__main__":
    main()
