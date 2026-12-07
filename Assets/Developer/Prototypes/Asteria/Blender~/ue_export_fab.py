# -*- coding: utf-8 -*-
"""
Fab の UE 専用資産（Launcher で UE のプロジェクトへ追加したもの）を、Blender で読める FBX と PNG に書き出す（DevelopmentDocs/Plans/AsteriaNightStreet.md「目標の画」）。

  UnrealEditor-Cmd.exe <project.uproject> -run=pythonscript -script="<this file>" -unattended -nop4 -nosplash -AllowCommandletRendering
  -AllowCommandletRendering は必須。無いと RHI が立たず、SkeletalMesh の FBX 書き出しが SkinnedMeshComponent の MeshObject アサーションで落ちる。
  書き出し先は環境変数 ASTERIA_FAB_OUT（既定 G:\\Fab\\UEExport）。/Game 以下の構造をそのまま写す。

対象: SkeletalMesh・StaticMesh・AnimSequence（FBX）と Texture2D（PNG）。ASTERIA_FAB_KINDS（カンマ区切りのクラス名）で絞れる。材質（UE の材質グラフ）は書き出せないので、Blender でテクスチャから組み直す。
元のデータはリポジトリに入れない（Fab の標準ライセンス）。
"""
import os
import unreal

OUT = os.environ.get('ASTERIA_FAB_OUT') or r'G:\Fab\UEExport'
ROOT = os.environ.get('ASTERIA_FAB_ROOT') or '/Game'

registry = unreal.AssetRegistryHelpers.get_asset_registry()
assets = registry.get_assets_by_path(ROOT, recursive=True)
kinds = {'SkeletalMesh': '.fbx', 'StaticMesh': '.fbx', 'Texture2D': '.png', 'AnimSequence': '.fbx'}
only = os.environ.get('ASTERIA_FAB_KINDS')   # 例: AnimSequence（カンマ区切り。再書き出しを絞る）
if only:
    kinds = {k: v for k, v in kinds.items() if k in only.split(',')}
done, failed = 0, 0
for data in assets:
    cls = str(data.asset_class_path.asset_name)
    if cls not in kinds:
        continue
    package = str(data.package_name)
    rel = package[len(ROOT):].lstrip('/')
    path = os.path.join(OUT, *rel.split('/')) + kinds[cls]
    os.makedirs(os.path.dirname(path), exist_ok=True)
    task = unreal.AssetExportTask()
    task.object = data.get_asset()
    if cls == 'AnimSequence':
        unreal.log('ASTERIA_FAB anim %s skeleton=%s' % (package, task.object.get_editor_property('skeleton')))
    task.filename = path
    task.automated = True
    task.prompt = False
    task.replace_identical = True
    if kinds[cls] == '.fbx':
        options = unreal.FbxExportOption()
        options.collision = False
        options.level_of_detail = False      # LOD0 だけ（LOD は Blender と Unity で作り直す）
        options.vertex_color = True
        task.options = options
    if unreal.Exporter.run_asset_export_task(task):
        done += 1
    else:
        failed += 1
        unreal.log_warning('ASTERIA_FAB export failed: %s' % package)
unreal.log('ASTERIA_FAB exported=%d failed=%d out=%s' % (done, failed, OUT))
