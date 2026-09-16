using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>GPU補間中に先行生成した子が、進行中の遷移を上書きしないことを検証します。</summary>
    public sealed class SurfaceLodTransitionSchedulingTests{
        [Test]
        public void ReadyChildren_WaitWithoutReplacingPublishedTransition(){
            var owner=new GameObject("Surface transition scheduling test");
            try{
                var lod=owner.AddComponent<PlanetSurfaceLod>();
                Type type=typeof(PlanetSurfaceLod);
                const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
                Type splitType=type.GetNestedType("PendingSplit",BindingFlags.NonPublic);
                Type transitionType=type.GetNestedType("PendingTransition",BindingFlags.NonPublic);
                Assert.That(splitType,Is.Not.Null);Assert.That(transitionType,Is.Not.Null);
                object split=Activator.CreateInstance(splitType,true);
                object transition=Activator.CreateInstance(transitionType,true);
                splitType.GetField("ChildIndex",fields).SetValue(split,4);
                transitionType.GetField("Published",fields).SetValue(transition,true);
                transitionType.GetField("EndTime",fields).SetValue(transition,float.MaxValue);
                FieldInfo splitField=type.GetField("pendingSplit",fields),transitionField=type.GetField("pendingTransition",fields);
                splitField.SetValue(lod,split);transitionField.SetValue(lod,transition);
                MethodInfo advance=type.GetMethod("AdvanceSplit",fields);
                // 両方のトランザクションが同時に存在しても、表示の公開は前の完了まで待機します。
                for(int i=0;i<8;i++){
                    Assert.DoesNotThrow(()=>advance.Invoke(lod,null));
                    Assert.That(splitField.GetValue(lod),Is.SameAs(split));
                    Assert.That(transitionField.GetValue(lod),Is.SameAs(transition));
                    Assert.That(splitType.GetField("ChildIndex",fields).GetValue(split),Is.EqualTo(4));
                }
            }finally{UnityEngine.Object.DestroyImmediate(owner);}
        }
    }
}
