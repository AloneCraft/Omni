"""Unreal Engine 内の MetaHuman アセット種別を列挙する調査用スクリプト。

このスクリプトは読み取り専用です。指定した Fab/MetaHuman パスにある
アセットの Unreal クラス名と Object Path を標準出力へ記録します。
"""

import unreal


SOURCE_PATH = "/Game/Fab/MetaHuman"


def main():
    asset_registry = unreal.AssetRegistryHelpers.get_asset_registry()
    asset_registry.scan_paths_synchronous([SOURCE_PATH], True)

    assets = asset_registry.get_assets_by_path(SOURCE_PATH, recursive=True)
    unreal.log("METAHUMAN_INSPECT_BEGIN")
    for asset_data in sorted(assets, key=lambda item: str(item.package_name)):
        unreal.log(
            "METAHUMAN_ASSET|{0}|{1}|{2}".format(
                asset_data.asset_class_path.asset_name,
                asset_data.package_name,
                asset_data.asset_name,
            )
        )
    unreal.log("METAHUMAN_INSPECT_END|count={0}".format(len(assets)))


if __name__ == "__main__":
    main()
