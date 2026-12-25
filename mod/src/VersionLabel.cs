using System;
using UnityEngine;
using UnityEngine.UI;

namespace KrosPlus
{
    // The game's version at the bottom left of the loading and login screens gets the KrosPlus
    // version too: "1.17.7.310648 · KrosPlus: 0.1.0". The label is the game's Version component,
    // which writes BuildInfo.Version into its Text once when it wakes.
    public partial class Overlay
    {
        // Version is internal, but it sits in the game's Main.dll beside BuildInfo, which is public.
        static readonly Type versionLabel = typeof(BuildInfo).Assembly.GetType("Version");
        static readonly string suffix = " · KrosPlus: " + typeof(Overlay).Assembly.GetName().Version.ToString(3);
        float nextVersionLook; bool versionMissing;

        void UpdateVersionLabel()
        {
            if (versionLabel == null) { if (!versionMissing) Debug.LogWarning("[KrosPlus] version label: no Version class in the game"); versionMissing = true; return; }
            if (Time.unscaledTime < nextVersionLook) return;
            nextVersionLook = Time.unscaledTime + 1f;
            foreach (var label in FindObjectsOfType(versionLabel))
            {
                var text = (label as Component)?.GetComponent<Text>();
                if (text != null && !string.IsNullOrEmpty(text.text) && !text.text.EndsWith(suffix)) text.text += suffix;
            }
        }
    }
}
