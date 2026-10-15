using System;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>
    /// HUD の左の天体ツリーの並び（太陽系 ▸ 内惑星・外惑星・準惑星 ▸ 惑星 ▸ 衛星）。詳しく描く天体は <see cref="SolarBody"/>、
    /// 点で描く小天体は <see cref="SolarMinorBodyTable"/> の名前で指定します。並びだけを持つ純粋な表で、HUD はこれから行を作り、
    /// テストは全天体が一度ずつ現れることを検査します。
    /// </summary>
    public static class SolarSystemTree{
        public static readonly SolarBody[] Inner={SolarBody.Mercury,SolarBody.Venus,SolarBody.Earth,SolarBody.Mars};
        public static readonly SolarBody[] Outer={SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune};
        public static readonly SolarBody[] Dwarfs={SolarBody.Ceres,SolarBody.Pluto};
        /// <summary>球では描かず点で表す準惑星（太陽を回る）。表の名前。</summary>
        public static readonly string[] DwarfPoints={"Eris","Haumea","Makemake"};
        /// <summary>球では描かず点で表す衛星と、その親の惑星。表の名前。詳しく描く衛星の後ろに並べます。</summary>
        public static readonly (SolarBody planet,string name)[] PointMoons={
            (SolarBody.Jupiter,"Amalthea"),(SolarBody.Jupiter,"Himalia"),
            (SolarBody.Neptune,"Proteus"),(SolarBody.Neptune,"Nereid"),
        };

        /// <summary>確認されている衛星の数（下限、惑星の行に添える値）。衛星を持たない天体は 0。</summary>
        public static int MoonCount(SolarBody planet)=>planet switch{
            SolarBody.Jupiter=>90,
            SolarBody.Saturn=>140,
            SolarBody.Uranus=>20,
            SolarBody.Neptune=>10,
            _=>0,
        };

        /// <summary>衛星の補足説明の文言 ID（無ければ null）。</summary>
        public static string NoteId(SolarBody body)=>body switch{
            SolarBody.Ganymede=>"note.galileanLargest",
            SolarBody.Io or SolarBody.Europa or SolarBody.Callisto=>"note.galilean",
            SolarBody.Titan=>"note.titan",
            SolarBody.Enceladus=>"note.geyser",
            SolarBody.Triton=>"note.retrograde",
            _=>null,
        };
    }
}
