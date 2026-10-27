using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Omni.SolarSystem.Tests{
    /// <summary>catalogレビューで見つかった所有権と取消能力の回帰候補。実入力と実Sceneの受入を代替しない。</summary>
    public sealed class SolarCatalogOwnershipReviewTests{
        [Test] public void ReleasingUnfocusedHostKeepsAnotherHostsTextInputGate(){
            var go=new GameObject("Catalog gate ownership review");
            try{
                var director=go.AddComponent<SolarSystemDirector>();
                object first=new object(),second=new object();
                director.SetCatalogTextInputActive(first,true);
                director.SetCatalogTextInputActive(second,false);
                Assert.That(director.CatalogTextInputActive,Is.True,"別hostのPoll/FocusOutは入力中hostの抑止を解除しない");
                director.SetCatalogTextInputActive(second,true);
                director.SetCatalogTextInputActive(second,false);
                Assert.That(director.CatalogTextInputActive,Is.True,"別hostのDisable/再構築でも入力中hostの抑止が残る");
                director.SetCatalogTextInputActive(first,false);
                Assert.That(director.CatalogTextInputActive,Is.False);
            }finally{Object.DestroyImmediate(go);}
        }

        [Test] public void RepeatedFocusNotificationsDoNotLeakTheGate(){
            var go=new GameObject("Catalog gate idempotence review");
            try{
                var director=go.AddComponent<SolarSystemDirector>();
                object owner=new object();
                director.SetCatalogTextInputActive(owner,true);
                director.SetCatalogTextInputActive(owner,true);
                director.SetCatalogTextInputActive(owner,false);
                director.SetCatalogTextInputActive(owner,false);
                Assert.That(director.CatalogTextInputActive,Is.False,"FocusInとPollが重複しても解除1回で所有権を解放する");
            }finally{Object.DestroyImmediate(go);}
        }

        [Test] public void ActivePullBackIsReportedAsNavigationInProgress(){
            var go=new GameObject("Catalog PullBack cancel capability review");
            try{
                var director=go.AddComponent<SolarSystemDirector>();
                Assert.That(director.CatalogNavigationMoving,Is.False);
                FieldInfo start=typeof(SolarSystemDirector).GetField("m_PullBackStart",BindingFlags.Instance|BindingFlags.NonPublic);
                Assert.That(start,Is.Not.Null);
                // 単体gate検査だけの状態注入。名場面起動/実入力/移動取消の受入結果とは区別する。
                start.SetValue(director,Time.realtimeSinceStartupAsDouble);
                Assert.That(director.CatalogNavigationMoving,Is.True,"引きの経路も中断ボタンの能力判定に含める");
                start.SetValue(director,double.NaN);
                Assert.That(director.CatalogNavigationMoving,Is.False);
            }finally{Object.DestroyImmediate(go);}
        }
    }
}
