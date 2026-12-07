using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 汎用メッシュの VG のフレームの番号(<see cref="VirtualGeometryFrameClock"/>)が、Edit Mode でも進むこと。
    /// Edit Mode では Unity の <see cref="Time.frameCount"/> が進まないことがあり、そのとき地表の読み込みが始まらず、
    /// Play せずに撮った地球が 180 秒待っても描かれなかった(2026-11-22)。
    /// </summary>
    public sealed class VirtualGeometryFrameClockTests{
        [UnityTest]
        public IEnumerator EditModeClockAdvancesAndCallsRegisteredTicks(){
            Assert.That(Application.isPlaying,Is.False,"Edit Mode で確かめる。");
            int calls=0;
            Action tick=()=>calls++;
            int before=VirtualGeometryFrameClock.Current;
            VirtualGeometryFrameClock.AddEditModeTick(tick);
            try{
                for(int i=0;i<10;i++){yield return null;}
            }finally{
                VirtualGeometryFrameClock.RemoveEditModeTick(tick);
            }
            int after=VirtualGeometryFrameClock.Current;
            Assert.That(after,Is.GreaterThan(before),"Edit Mode でも番号が進む。");
            Assert.That(calls,Is.GreaterThan(0),"登録した処理が Editor の更新から呼ばれる。");
            int stopped=calls;
            yield return null;yield return null;
            Assert.That(calls,Is.EqualTo(stopped),"外した処理はもう呼ばれない。");
        }

        [Test]
        public void ClockDoesNotChangeWithinOneUpdate(){
            int first=VirtualGeometryFrameClock.Current;
            Assert.That(VirtualGeometryFrameClock.Current,Is.EqualTo(first),"同じ更新の中では同じ番号(同じフレームの二度目を見分けるため)。");
        }
    }
}
