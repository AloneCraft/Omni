using NUnit.Framework;
using UnityEditor;

namespace Omni.Moon.Tests{
    /// <summary>
    /// 設定資産(と、それを参照する Scene)が MonoScript に結び付いていること。クラスとファイルの名前が違うと(以前は MoonStreaming.cs の中にあった)
    /// m_Script が空になって読み込みが null になり、Player では既定の設定に黙って替わる。
    /// </summary>
    public sealed class MoonSettingsAssetTests{
        [Test]
        public void TheSettingsAssetLoadsAsItsScriptableObject(){
            var settings=AssetDatabase.LoadAssetAtPath<MoonStreamingSettings>(SettingsPath);
            Assert.That(settings,Is.Not.Null,"Assets/Omni/Demos/Shared/Moon/Configuration/MoonStreamingSettings.asset が MoonStreamingSettings として読めません(m_Script の結び付き)。");
            Assert.That(settings.ConcurrentRequests,Is.GreaterThan(0));
        }

        private const string SettingsPath="Assets/Omni/Demos/Shared/Moon/Configuration/MoonStreamingSettings.asset";
    }
}
