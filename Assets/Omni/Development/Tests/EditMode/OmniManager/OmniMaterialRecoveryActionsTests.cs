using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniMaterialRecoveryActionsTests
    {
        [Test]
        public void RecoveryStopsAtConflictAndPreservesRemainingRecords()
        {
            var store=ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            var shader=Shader.Find("Hidden/InternalErrorShader");
            Assert.That(shader,Is.Not.Null);
            var first=new Material(shader); var second=new Material(shader); var third=new Material(shader);
            try
            {
                store.Add(new OmniMaterialShaderMappingStore.Entry { Material=first, RestorePending=true });
                store.Add(new OmniMaterialShaderMappingStore.Entry { Material=second, RestorePending=true });
                store.Add(new OmniMaterialShaderMappingStore.Entry { Material=third, RestorePending=true });
                int calls=0;
                var outcome=OmniMaterialRecoveryActions.Recover(store, material => {
                    calls++;
                    if (material==second) return new OmniMaterialShaderSwitchService.Result(false,0,"conflict");
                    store.Remove(store.Find(material)); return new OmniMaterialShaderSwitchService.Result(true,1,"");
                });
                Assert.That(calls,Is.EqualTo(2)); Assert.That(outcome.Recovered,Is.EqualTo(1));
                Assert.That(outcome.Remaining,Is.EqualTo(2)); Assert.That(outcome.Reason,Is.EqualTo("conflict"));
                Assert.That(store.Find(second).RestorePending,Is.True); Assert.That(store.Find(third).RestorePending,Is.True);
            }
            finally { Object.DestroyImmediate(first); Object.DestroyImmediate(second); Object.DestroyImmediate(third); Object.DestroyImmediate(store); }
        }

        [Test]
        public void MissingMaterialPreservesPendingRecord()
        {
            var store=ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            try
            {
                store.Add(new OmniMaterialShaderMappingStore.Entry { RestorePending=true });
                bool called=false;
                var result=OmniMaterialRecoveryActions.Recover(store, _ => { called=true; return new OmniMaterialShaderSwitchService.Result(true,1,""); });
                Assert.That(called,Is.False); Assert.That(result.Remaining,Is.EqualTo(1)); Assert.That(result.Reason,Is.Not.Empty);
            }
            finally { Object.DestroyImmediate(store); }
        }
    }
}
