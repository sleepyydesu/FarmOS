// Scripts/UI/Shell/WorldsWindow.cs
// Lists saved worlds (rebuilt every time it opens — saves change from many
// places: the session you just left, a file dropped in, a delete from here).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class WorldsWindow : MonoBehaviour
    {
        public ShellWindow window;
        public RectTransform listContent;   // VerticalLayoutGroup + ContentSizeFitter
        public WorldRow rowTemplate;        // inactive child of listContent
        public GameObject emptyState;
        public Text statusText;
        public Button newWorldButton;

        public event Action<string> PlayRequested;
        public event Action NewWorldRequested;

        private void Awake()
        {
            newWorldButton.onClick.AddListener(() => NewWorldRequested?.Invoke());
            rowTemplate.gameObject.SetActive(false);
        }

        public void Open()
        {
            SetStatus("");
            Refresh();
            window.Open();
        }

        public void SetStatus(string message) => statusText.text = message ?? "";

        public void Refresh()
        {
            for (int i = listContent.childCount - 1; i >= 0; i--)
            {
                Transform child = listContent.GetChild(i);
                if (child == rowTemplate.transform) continue;
                // Detach before Destroy (deferred to end of frame) so old rows
                // don't draw for a frame or get counted if this runs twice.
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }

            List<SaveHeader> worlds = SaveSlots.List();
            emptyState.SetActive(worlds.Count == 0);

            foreach (SaveHeader world in worlds)
            {
                WorldRow row = Instantiate(rowTemplate, listContent);
                row.name = "World_" + world.slotId;
                row.gameObject.SetActive(true);
                SaveHeader w = world;
                row.Bind(w,
                    onPlay: () => PlayRequested?.Invoke(w.slotId),
                    onDelete: () =>
                    {
                        SetStatus(SaveSlots.Delete(w.slotId)
                            ? $"Deleted \"{w.worldName}\"."
                            : "Couldn't delete that world.");
                        Refresh();
                    });
            }
        }
    }
}
