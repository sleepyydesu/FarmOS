// Scripts/UI/Shell/WorldRow.cs
// One saved world in the Worlds window. The scene holds a single inactive row
// (the template); WorldsWindow clones it per save, so editing the template in
// the Inspector restyles every row.
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class WorldRow : MonoBehaviour
    {
        public Button openButton;
        public Text nameText;
        public Text detailText;
        public Text seedText;
        public Button deleteButton;
        public Text deleteLabel;

        private bool armed;
        private Coroutine disarm;
        private string deleteIdle;

        /// <param name="onPlay">Row clicked.</param>
        /// <param name="onDelete">Delete clicked twice within 3 s.</param>
        public void Bind(SaveHeader world, Action onPlay, Action onDelete)
        {
            nameText.text = world.worldName;
            detailText.text = $"{world.SavedAtLocal:d MMM yyyy, HH:mm}   ·   {world.PlayTimeShort}   ·   " +
                              $"{world.blockCount} blocks   ·   {world.SizeShort}";
            seedText.text = $"Seed {world.seed}  ·  {world.difficulty}";
            deleteIdle = deleteLabel.text;

            openButton.onClick.RemoveAllListeners();
            openButton.onClick.AddListener(() => onPlay());

            // Two-step delete: a save is the only copy of someone's world, so one
            // misclick beside the row you meant to open must not destroy it.
            deleteButton.onClick.RemoveAllListeners();
            deleteButton.onClick.AddListener(() =>
            {
                if (!armed)
                {
                    armed = true;
                    deleteLabel.text = "Confirm";
                    disarm = StartCoroutine(Disarm());
                    return;
                }
                if (disarm != null) StopCoroutine(disarm);
                onDelete();
            });
        }

        private IEnumerator Disarm()
        {
            yield return ShellAnim.Wait(3f);
            armed = false;
            deleteLabel.text = deleteIdle;
        }
    }
}
