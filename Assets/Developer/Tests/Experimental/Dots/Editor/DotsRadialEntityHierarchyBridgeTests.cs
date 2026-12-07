using System;
using NUnit.Framework;
using Omni.Development.DotsRadial.Editor;

namespace Omni.Development.DotsRadial.Tests
{
    /// <summary>Unity Entities標準Hierarchyとの限定Reflection契約を検証します。</summary>
    public sealed class DotsRadialEntityHierarchyBridgeTests
    {
        [Test]
        public void Unity66HierarchyEntityHandler_HasExpectedO1NodeLookupContract()
        {
            Type handlerType = Type.GetType(
                "Unity.Entities.Editor.HierarchyEntityHandler, Unity.Entities.Editor");

            Assert.That(handlerType, Is.Not.Null,
                "Entities packageのHierarchy handler型が変わった場合は逆同期契約を再確認します。");
            Assert.That(
                DotsRadialEntityNavigationBridge.HierarchyHandlerContractMatches(handlerType),
                Is.True,
                "internal GetNode(Entity)とEntity→World mapの型を厳密に確認し、別Worldへの誤同期やEntity配列・表示行の走査を防ぎます。");
        }

        [Test]
        public void Unity66EntitySelectionProxy_HasExpectedPublicSelectionContract()
        {
            Type proxyType = Type.GetType(
                "Unity.Entities.Editor.EntitySelectionProxy, Unity.Entities.Editor");

            Assert.That(proxyType, Is.Not.Null,
                "Entities packageの選択Proxy型が変わった場合は連携契約を再確認します。");
            Assert.That(
                DotsRadialEntityNavigationBridge.ProxyContractMatches(proxyType),
                Is.True,
                "World／Entity／Existsの公開getterを厳密に確認し、内部fieldへ依存しません。");
        }

        [Test]
        public void UnrelatedHandlerType_IsRejected()
        {
            Assert.That(
                DotsRadialEntityNavigationBridge.HierarchyHandlerContractMatches(typeof(object)),
                Is.False,
                "似た署名を持つ別型をEntities handlerとして扱ってはいけません。");
            Assert.That(
                DotsRadialEntityNavigationBridge.ProxyContractMatches(typeof(object)),
                Is.False,
                "同名propertyを持ち得る無関係な型をEntity選択Proxyとして扱ってはいけません。");
        }
    }
}
