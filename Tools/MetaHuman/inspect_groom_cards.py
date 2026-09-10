"""Groom内に既に保存されたヘアカード用Static Mesh参照があるかを調べる。"""

import unreal


GROOM_PATH = "/Game/Fab/MetaHuman/NomadWaveUndercut/NomadWaveUndercut/Gr_NomadWaveUndercut"


def main():
    groom = unreal.EditorAssetLibrary.load_asset(GROOM_PATH)
    cards = groom.get_editor_property("hair_groups_cards")
    unreal.log("METAHUMAN_GROOM_CARDS|count={0}".format(len(cards)))
    for index, card in enumerate(cards):
        mesh = card.get_editor_property("imported_mesh")
        info = card.get_editor_property("cards_info")
        unreal.log("METAHUMAN_GROOM_CARD|index={0}|mesh={1}|info={2}".format(index, mesh, info))


if __name__ == "__main__":
    main()
