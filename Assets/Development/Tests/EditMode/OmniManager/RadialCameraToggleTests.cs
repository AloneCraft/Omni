using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// RadialCameraToggleの公開APIが、対象RadialCameraのenabledだけを切り替え、状態変化を1回ずつ
    /// 通知することを検証します。画面上のボタンはPlay中にだけ作られるため、実入力で別途確認します。
    /// </summary>
    public sealed class RadialCameraToggleTests
    {
        private GameObject m_Owner;
        private GameObject m_Other;

        [TearDown]
        public void TearDown()
        {
            if (m_Owner != null)
            {
                Object.DestroyImmediate(m_Owner);
            }

            if (m_Other != null)
            {
                Object.DestroyImmediate(m_Other);
            }
        }

        [Test]
        public void Target()
        {
            {
                //未指定なら同じGameObjectのRadialCameraを使うテスト
                RadialCameraToggle toggle = CreateToggle(out RadialCamera radial);
                Assert.That(toggle.Target, Is.SameAs(radial));
            }
            {
                //明示したRadialCameraを優先するテスト
                RadialCameraToggle toggle = m_Owner.GetComponent<RadialCameraToggle>();
                m_Other = new GameObject("Other Radial Camera");
                m_Other.AddComponent<Camera>();
                RadialCamera other = m_Other.AddComponent<RadialCamera>();
                var serialized = new SerializedObject(toggle);
                serialized.FindProperty("m_Target").objectReferenceValue = other;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(toggle.Target, Is.SameAs(other));
            }
        }

        [Test]
        public void RadialEnabled()
        {
            {
                //対象RadialCameraのenabledをそのまま返すテスト
                RadialCameraToggle toggle = CreateToggle(out RadialCamera radial);
                radial.enabled = false;
                Assert.That(toggle.RadialEnabled, Is.False);
                radial.enabled = true;
                Assert.That(toggle.RadialEnabled, Is.True);
            }
            {
                //対象が無ければfalseを返すテスト
                Object.DestroyImmediate(m_Owner);
                m_Owner = new GameObject("Toggle Without Radial");
                RadialCameraToggle toggle = m_Owner.AddComponent<RadialCameraToggle>();
                Assert.That(toggle.RadialEnabled, Is.False);
            }
        }

        [Test]
        public void SetRadialEnabled()
        {
            {
                //状態が変わったときだけ通知し、enabledを書き換えるテスト
                RadialCameraToggle toggle = CreateToggle(out RadialCamera radial);
                int notifications = 0;
                bool last = true;
                toggle.RadialEnabledChanged += value =>
                {
                    notifications++;
                    last = value;
                };
                Assert.That(toggle.SetRadialEnabled(false), Is.True);
                Assert.That(radial.enabled, Is.False);
                Assert.That(notifications, Is.EqualTo(1));
                Assert.That(last, Is.False);
                Assert.That(toggle.SetRadialEnabled(false), Is.True);
                Assert.That(notifications, Is.EqualTo(1));
                Assert.That(toggle.SetRadialEnabled(true), Is.True);
                Assert.That(radial.enabled, Is.True);
                Assert.That(notifications, Is.EqualTo(2));
                Assert.That(last, Is.True);
            }
            {
                //対象が無ければ何も変えずfalseを返すテスト
                Object.DestroyImmediate(m_Owner);
                m_Owner = new GameObject("Toggle Without Radial");
                RadialCameraToggle toggle = m_Owner.AddComponent<RadialCameraToggle>();
                Assert.That(toggle.SetRadialEnabled(true), Is.False);
            }
        }

        [Test]
        public void Toggle()
        {
            //呼ぶたびに有効と無効を入れ替えるテスト
            RadialCameraToggle toggle = CreateToggle(out RadialCamera radial);
            radial.enabled = true;
            Assert.That(toggle.Toggle(), Is.True);
            Assert.That(radial.enabled, Is.False);
            Assert.That(toggle.Toggle(), Is.True);
            Assert.That(radial.enabled, Is.True);
        }

        private RadialCameraToggle CreateToggle(out RadialCamera radial)
        {
            m_Owner = new GameObject("Radial Camera Toggle Test");
            m_Owner.AddComponent<Camera>();
            radial = m_Owner.AddComponent<RadialCamera>();
            return m_Owner.AddComponent<RadialCameraToggle>();
        }
    }
}
