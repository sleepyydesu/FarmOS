// FarmOS — Upgrades app: unlock drone functions as progression.
// (Unlocks are free while the game is in development; later they can cost
// resources / research points.)
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class UpgradesApp : MonoBehaviour
    {
        private static UpgradesApp instance;

        public static void Open(FarmDesktop desktop)
        {
            if (instance != null) { instance.window.Restore(); return; }
            FarmWindow win = desktop.CreateWindow("▲", "Upgrades", new Vector2(640f, 620f));
            instance = win.Content.gameObject.AddComponent<UpgradesApp>();
            instance.window = win;
            win.Closed += () =>
            {
                UnlockManager.Changed -= instance.Refresh;
                instance = null;
            };
            instance.Build();
        }

        private FarmWindow window;
        private RectTransform listContent;
        private ScrollRect listScroll;

        private void Build()
        {
            Transform c = window.Content;

            Text header = FarmUI.Label(c, "Header", "Drone function modules", 16, FarmUI.Text,
                                       TextAnchor.MiddleLeft, FontStyle.Bold);
            FarmUI.Place((RectTransform)header.transform, new Vector2(0f, 1f), new Vector2(4f, -4f), new Vector2(400f, 24f));
            Text sub = FarmUI.Label(c, "Sub", "Unlocked functions become available in your Python scripts right away.",
                                    13, FarmUI.TextMuted);
            FarmUI.Place((RectTransform)sub.transform, new Vector2(0f, 1f), new Vector2(4f, -28f), new Vector2(600f, 18f));

            (listScroll, listContent) = FarmUI.ScrollView(c, "List", FarmUI.PanelBg, 8);
            var rt = (RectTransform)listScroll.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = new Vector2(0f, -52f);

            UnlockManager.Changed += Refresh;
            Refresh();
        }

        private void Refresh()
        {
            if (listContent == null) return;
            foreach (Transform child in listContent) Destroy(child.gameObject);

            float y = -10f;
            var byTier = new SortedDictionary<int, List<UnlockDef>>();
            foreach (UnlockDef d in UnlockManager.Definitions)
            {
                if (!byTier.TryGetValue(d.Tier, out var list)) byTier[d.Tier] = list = new List<UnlockDef>();
                list.Add(d);
            }

            foreach (var kv in byTier)
            {
                Text tier = FarmUI.Label(listContent, "Tier", $"— Tier {kv.Key} —", 13, FarmUI.TextMuted,
                                         TextAnchor.MiddleCenter);
                var trt = (RectTransform)tier.transform;
                trt.anchorMin = new Vector2(0f, 1f);
                trt.anchorMax = new Vector2(1f, 1f);
                trt.pivot = new Vector2(0.5f, 1f);
                trt.offsetMin = new Vector2(0f, y - 20f);
                trt.offsetMax = new Vector2(0f, y);
                y -= 28f;

                foreach (UnlockDef def in kv.Value)
                    AddCard(def, ref y);
            }

            listContent.sizeDelta = new Vector2(0f, -y + 10f);
        }

        private void AddCard(UnlockDef def, ref float y)
        {
            bool unlocked = UnlockManager.IsUnlocked(def.Id);
            const float H = 108f;

            Image card = FarmUI.Panel(listContent, "Card " + def.Id, FarmUI.WindowBg, 10);
            var rt = (RectTransform)card.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(12f, y - H);
            rt.offsetMax = new Vector2(-12f, y);
            card.raycastTarget = false;

            Text title = FarmUI.Label(card.transform, "Title", def.Title, 15,
                unlocked ? FarmUI.Accent : FarmUI.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            FarmUI.Place((RectTransform)title.transform, new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(300f, 20f));

            Text sig = FarmUI.Label(card.transform, "Sig", def.Signature, 13,
                FarmUI.Blue, TextAnchor.MiddleLeft, FontStyle.Normal, mono: true);
            FarmUI.Place((RectTransform)sig.transform, new Vector2(0f, 1f), new Vector2(14f, -32f), new Vector2(300f, 18f));

            Text desc = FarmUI.Label(card.transform, "Desc", def.Description, 13, FarmUI.TextMuted, TextAnchor.UpperLeft);
            desc.horizontalOverflow = HorizontalWrapMode.Wrap;
            var drt = (RectTransform)desc.transform;
            drt.anchorMin = new Vector2(0f, 0f);
            drt.anchorMax = new Vector2(1f, 1f);
            drt.offsetMin = new Vector2(14f, 8f);
            drt.offsetMax = new Vector2(-150f, -54f);

            if (unlocked)
            {
                Image badge = FarmUI.Panel(card.transform, "Badge", new Color(FarmUI.Accent.r, FarmUI.Accent.g, FarmUI.Accent.b, 0.15f), 6);
                FarmUI.Place((RectTransform)badge.transform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(120f, 30f));
                badge.raycastTarget = false;
                Text b = FarmUI.Label(badge.transform, "T", "UNLOCKED", 12, FarmUI.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
                FarmUI.Fill((RectTransform)b.transform);
            }
            else
            {
                Button unlock = FarmUI.TextButton(card.transform, "Unlock", "Unlock", 13,
                    FarmUI.AccentDim, FarmUI.Text, () => UnlockManager.Unlock(def.Id), 6);
                FarmUI.Place((RectTransform)unlock.transform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(120f, 30f));
            }

            y -= H + 10f;
        }
    }
}
