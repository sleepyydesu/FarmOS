// FarmOS — one drone upgrade in the Upgrades app.
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class UpgradeCard : MonoBehaviour
    {
        public Text title, signature, description;
        public Button unlockButton;
        public GameObject unlockedTag;

        public void Bind(UnlockDef def)
        {
            title.text = def.Title;
            signature.text = def.Signature;
            description.text = def.Description;
            unlockButton.onClick.RemoveAllListeners();
            unlockButton.onClick.AddListener(() => UnlockManager.Unlock(def.Id));
            Refresh(def);
        }

        public void Refresh(UnlockDef def)
        {
            bool have = UnlockManager.IsUnlocked(def.Id);
            unlockButton.gameObject.SetActive(!have);
            unlockedTag.SetActive(have);
        }
    }
}
