// Scripts/UI/Shell/ContinueWidget.cs
// The card in the middle of the desktop. Shows the last-played world with
// Resume / All worlds, or a "start your first world" invitation on a fresh install.
using System;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class ContinueWidget : MonoBehaviour
    {
        [Header("Has a world")]
        public GameObject resumeRoot;
        public Text worldNameText;
        public Text detailText;
        public Button resumeButton;
        public Button allWorldsButton;

        [Header("Fresh install")]
        public GameObject emptyRoot;
        public Button firstWorldButton;

        private Action onResume, onNewWorld, onAllWorlds;

        private void Awake()
        {
            resumeButton.onClick.AddListener(() => onResume?.Invoke());
            firstWorldButton.onClick.AddListener(() => onNewWorld?.Invoke());
            if (allWorldsButton != null) allWorldsButton.onClick.AddListener(() => onAllWorlds?.Invoke());
        }

        public void Bind(SaveHeader recent, Action resume, Action newWorld, Action allWorlds)
        {
            onResume = resume;
            onNewWorld = newWorld;
            onAllWorlds = allWorlds;

            bool has = recent != null;
            resumeRoot.SetActive(has);
            emptyRoot.SetActive(!has);
            if (!has) return;

            worldNameText.text = recent.worldName;
            detailText.text = $"{recent.PlayTimeShort} played  ·  {recent.difficulty}  ·  " +
                              $"last saved {recent.SavedAtLocal:d MMM, HH:mm}";
        }
    }
}
