// FarmOS — auto-starts the laptop runtime in gameplay scenes.
// No scene setup needed: listens for the ToggleLaptop action (Tab) and
// builds the FarmOS desktop on first open.
using FarmOS.OS;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace FarmOS
{
    public class FarmOSBootstrap : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            if (FindFirstObjectByType<FarmOSBootstrap>() != null) return;
            var go = new GameObject("FarmOS Runtime");
            go.AddComponent<FarmOSBootstrap>();
            DontDestroyOnLoad(go);
        }

        private void Update()
        {
            // stay out of menu / loading scenes
            string scene = SceneManager.GetActiveScene().name;
            if (scene.Contains("Menu") || scene.Contains("Loading")) return;

            bool pressed;
            if (InputManager.Instance != null)
                pressed = InputManager.Instance.ToggleLaptopPressed;
            else
                pressed = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;

            if (!pressed) return;

            // Tab while typing in a text field = leave it to the field
            if (LaptopUI.IsTypingField) return;

            FarmDesktop.Ensure().Toggle();
        }
    }
}
