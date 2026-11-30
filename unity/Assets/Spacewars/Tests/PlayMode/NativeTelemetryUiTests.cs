using NUnit.Framework;
using Spacewars.Presentation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Tests.PlayMode
{
    public sealed class NativeTelemetryUiTests
    {
        [Test]
        public void SettingsShowTelemetryAndKeepPreferenceAcrossOpening()
        {
            const string key = "spacewars.telemetry.enabled";
            bool hadKey = PlayerPrefs.HasKey(key);
            int original = PlayerPrefs.GetInt(key);
            var save = NativePreferenceWriter.Flush;
            NativePreferenceWriter.Flush = () => {};
            var host = new GameObject("telemetry settings QA");
            var panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("FoundationTheme");
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = panel;
            var root = document.rootVisualElement;
            using var menu = new NativeMenuNavigation(root);
            try
            {
                PlayerPrefs.DeleteKey(key);
                var settings = NativeSettingsView.Open(root, menu, () => {});
                menu.ActivateElement(settings.Q<Button>("settings-tab-Интерфейс"));
                var toggle = settings.Q<Toggle>("settings-telemetry");
                Assert.That(toggle, Is.Not.Null);
                Assert.That(toggle.value, Is.True);
                Assert.That(toggle.tooltip, Does.Contain("быстрее исправлять ошибки"));
                Assert.That(toggle.tooltip, Does.Contain("не собираем персональные данные"));
                toggle.value = false;
                Assert.That(PlayerPrefs.GetInt(key, 1), Is.Zero);
                settings.RemoveFromHierarchy();
                var reopened = NativeSettingsView.Open(root, menu, () => {});
                Assert.That(reopened.Q<Toggle>("settings-telemetry").value, Is.False);
            }
            finally
            {
                if (hadKey) PlayerPrefs.SetInt(key, original);
                else PlayerPrefs.DeleteKey(key);
                NativePreferenceWriter.Flush = save;
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(panel);
            }
        }
    }
}
