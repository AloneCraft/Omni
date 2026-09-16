"""MetaHuman のUnity向け中間アセットをUnreal Editorから安全に書き出す。

変換元の .uasset は一切変更せず、Unity プロジェクト内の MetaHuman 専用フォルダに
FBX / TGA / Alembic を出力する。Groom のAlembic出力は Unreal 側のエクスポーターが
利用できる環境に限って実行する。
"""

import os
import unreal


UNITY_ROOT = r"G:/Unity/6.6/Omni/Assets/Development/ReferenceAssets/SharedAssets"
MESH_DIR = os.path.join(UNITY_ROOT, "Meshes", "MetaHuman", "NomadWaveUndercut")
TEXTURE_DIR = os.path.join(UNITY_ROOT, "Textures", "MetaHuman", "NomadWaveUndercut")
HAIR_DIR = os.path.join(UNITY_ROOT, "Meshes", "MetaHuman", "NomadWaveUndercut", "Hair")

ASSETS = {
    "head": "/Game/Fab/MetaHuman/NomadWaveUndercut/Common/Meshes/SK_FemaleHead_BA",
    "head_normal": "/Game/Fab/MetaHuman/NomadWaveUndercut/Common/Textures/T_FemaleHead_N",
    "hair_noise": "/Game/Fab/MetaHuman/NomadWaveUndercut/Demo/Textures/T_TilingNoise_005",
    "hair_black": "/Game/Fab/MetaHuman/NomadWaveUndercut/Demo/Textures/T_Black_Linear",
    "groom": "/Game/Fab/MetaHuman/NomadWaveUndercut/NomadWaveUndercut/Gr_NomadWaveUndercut",
}


def export_asset(asset_path, filename, exporter=None, options=None):
    """指定アセットをUnrealの公式エクスポーターでファイル化する。"""
    asset = unreal.EditorAssetLibrary.load_asset(asset_path)
    if not asset:
        raise RuntimeError("Unable to load asset: {0}".format(asset_path))

    task = unreal.AssetExportTask()
    task.object = asset
    task.filename = filename.replace("\\", "/")
    task.automated = True
    task.replace_identical = True
    task.prompt = False
    if exporter:
        task.exporter = exporter
    if options:
        task.options = options

    result = unreal.Exporter.run_asset_export_task(task)
    unreal.log("METAHUMAN_EXPORT|{0}|{1}|success={2}".format(asset_path, filename, result))
    if not result:
        raise RuntimeError("Export failed: {0}".format(asset_path))


def log_material_parameters(material_path):
    """Unityのマテリアル再構成に必要なインスタンス上書き値を記録する。"""
    material = unreal.EditorAssetLibrary.load_asset(material_path)
    if not material:
        unreal.log_warning("METAHUMAN_MATERIAL|missing|{0}".format(material_path))
        return

    unreal.log("METAHUMAN_MATERIAL|{0}|parent={1}".format(
        material_path, material.get_editor_property("parent")))
    for property_name in ("scalar_parameter_values", "vector_parameter_values", "texture_parameter_values"):
        try:
            for parameter in material.get_editor_property(property_name):
                unreal.log("METAHUMAN_MATERIAL_PARAM|{0}|{1}|{2}".format(
                    property_name, parameter.get_editor_property("parameter_info"), parameter))
        except Exception as exc:
            unreal.log_warning("METAHUMAN_MATERIAL_PARAM_READ_FAILED|{0}|{1}".format(property_name, exc))


def export_groom(groom_path, filename):
    """利用可能ならGroomをAlembicカーブとして書き出す。"""
    exporter_type = getattr(unreal, "GroomExporterAlembic", None)
    if exporter_type is None:
        unreal.log_warning("METAHUMAN_GROOM|Alembic exporter is unavailable; skipped")
        return False

    try:
        export_asset(groom_path, filename, exporter=exporter_type())
        return True
    except Exception as exc:
        unreal.log_warning("METAHUMAN_GROOM|Alembic export failed; skipped|{0}".format(exc))
        return False


def main():
    for directory in (MESH_DIR, TEXTURE_DIR, HAIR_DIR):
        os.makedirs(directory, exist_ok=True)

    fbx_options = unreal.FbxExportOption()
    fbx_options.ascii = False
    fbx_options.export_morph_targets = True
    fbx_options.export_preview_mesh = False
    export_asset(ASSETS["head"], os.path.join(MESH_DIR, "SK_FemaleHead_BA.fbx"), options=fbx_options)

    texture_exporter = unreal.TextureExporterTGA()
    export_asset(ASSETS["head_normal"], os.path.join(TEXTURE_DIR, "T_FemaleHead_N.tga"), exporter=texture_exporter)
    export_asset(ASSETS["hair_noise"], os.path.join(TEXTURE_DIR, "T_TilingNoise_005.tga"), exporter=texture_exporter)
    export_asset(ASSETS["hair_black"], os.path.join(TEXTURE_DIR, "T_Black_Linear.tga"), exporter=texture_exporter)

    log_material_parameters("/Game/Fab/MetaHuman/NomadWaveUndercut/Common/Materials/MI_FemaleHead_BA")
    log_material_parameters("/Game/Fab/MetaHuman/NomadWaveUndercut/Demo/Materials/MI_Hair")
    export_groom(ASSETS["groom"], os.path.join(HAIR_DIR, "Gr_NomadWaveUndercut.abc"))
    unreal.log("METAHUMAN_EXPORT_COMPLETE")


if __name__ == "__main__":
    main()
