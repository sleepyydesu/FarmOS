// FarmOS — Upgrades app: unlock drone functions as progression.
// (Unlocks are free while the game is in development; later they can cost
// resources / research points.)
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class UpgradesApp : MonoBehaviour
    {
        public RectTransform list;
        public Text tierTemplate;
        public UpgradeCard cardTemplate;

        private readonly List<(UnlockDef def, UpgradeCard card)> cards = new List<(UnlockDef, UpgradeCard)>();

        private void Start()
        {
            foreach (var tier in UnlockManager.Definitions.GroupBy(d => d.Tier).OrderBy(g => g.Key))
            {
                Text heading = Instantiate(tierTemplate, list, false);
                heading.text = tier.Key == 0 ? "Built in" : $"Tier {tier.Key}";
                heading.gameObject.SetActive(true);
                foreach (UnlockDef def in tier)
                {
                    UpgradeCard card = Instantiate(cardTemplate, list, false);
                    card.name = def.Title;
                    card.Bind(def);
                    card.gameObject.SetActive(true);
                    cards.Add((def, card));
                }
            }
            UnlockManager.Changed += Refresh;
        }

        private void OnDestroy() => UnlockManager.Changed -= Refresh;

        private void Refresh()
        {
            foreach (var (def, card) in cards) card.Refresh(def);
        }
    }
}
