using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.Development.WindowCapture;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>LargeWorld の比較用の窓を、クリックのイベントで操作します。OS のマウスは動かしません。</summary>
    public sealed class H2PlateWindowTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const int Tabs = 10;

        [TearDown]
        public void Close()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<H2PlateWindow>()) window.Close();
        }

        [UnityTest]
        public IEnumerator Tabs_ClicksSelectEveryViewAndSurviveReload()
        {
            H2PlateWindow window = Show();
            yield return null;
            yield return null;
            for (int tab = Tabs - 1; tab >= 0; tab--)
            {
                // 1段目は記録の再読込の帯、2段目が10個の切り替え。
                Click(window, new Vector2((tab + .5f) * window.position.width / Tabs, 31));
                yield return null;
                Assert.That(Current(window), Is.EqualTo(tab), $"Clicked tab {tab}. {window.position} {window.rootVisualElement.worldBound}");
                Save(window, tab);
            }

            Click(window, new Vector2(window.position.width - 35, 10));
            yield return null;
            Assert.That(Current(window), Is.Zero, "Reload must keep the selected view");

            EditorUtility.RequestScriptReload();
            yield return new WaitForDomainReload();
            var restored = Resources.FindObjectsOfTypeAll<H2PlateWindow>();
            Assert.That(restored, Has.Length.EqualTo(1), "The window must survive a domain reload");
            yield return null;
            Click(restored[0], new Vector2(8.5f * restored[0].position.width / Tabs, 31));
            yield return null;
            Assert.That(Current(restored[0]), Is.EqualTo(8), "Tabs must work after a domain reload");
        }

        private static H2PlateWindow Show()
        {
            var window = EditorWindow.CreateInstance<H2PlateWindow>();
            window.position = new Rect(100, 100, 1100, 700);
            window.Show();
            return window;
        }

        private static void Click(EditorWindow window, Vector2 point)
        {
            // 送る位置は、窓の見出しを含む外枠が基準。
            point += window.rootVisualElement.worldBound.position;
            window.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = point });
            window.SendEvent(new Event { type = EventType.MouseUp, button = 0, clickCount = 1, mousePosition = point });
        }

        private static int Current(H2PlateWindow window)
        {
            object comparison = typeof(H2PlateWindow).GetField("comparison", Any).GetValue(window);
            T Read<T>(string name) => (T)comparison.GetType().GetField(name, Any).GetValue(comparison);
            return Read<bool>("performance") ? 8 : Read<bool>("flicker") ? 9 : Read<bool>("overview") ? 0 : Read<int>("tab") + 1;
        }

        // -captureWindow を付けたときだけ、見た目を確かめる絵を残す。
        private static void Save(EditorWindow window, int tab)
        {
            if (!Environment.GetCommandLineArgs().Contains("-captureWindow")) return;
            window.Repaint();
            TestContext.WriteLine(OmniWindowCapture.SaveWindow(window, Path.GetFullPath($"TestResults/H2PlateWindow/tab{tab}.png")));
        }
    }
}
