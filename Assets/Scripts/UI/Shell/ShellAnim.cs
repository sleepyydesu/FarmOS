// Scripts/UI/Shell/ShellAnim.cs
// Tiny coroutine tweens for the OS shell. Unscaled time throughout, so they keep
// running if anything ever sets Time.timeScale = 0 while a menu is up.
using System;
using System.Collections;
using System.Threading.Tasks;
using UnityEngine;

namespace FarmOS.Shell
{
    public static class ShellAnim
    {
        public static float EaseOutCubic(float t) { t = 1f - Mathf.Clamp01(t); return 1f - t * t * t; }
        /// <summary>Overshoots a little, then settles.</summary>
        public static float EaseOutBack(float t)
        {
            t = Mathf.Clamp01(t) - 1f;
            return 1f + t * t * (2.7f * t + 1.7f);
        }
        public static float EaseInOut(float t)    => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));

        /// <summary>Calls <paramref name="step"/> with an eased 0..1 over <paramref name="duration"/>.</summary>
        public static IEnumerator Tween(float duration, Action<float> step, Func<float, float> ease = null)
        {
            ease ??= EaseOutCubic;
            float t = 0f;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                step(ease(t / duration));
                yield return null;
            }
            step(1f);
        }

        public static IEnumerator Fade(CanvasGroup group, float to, float duration)
        {
            if (group == null) yield break;
            float from = group.alpha;
            yield return Tween(duration, k => group.alpha = Mathf.Lerp(from, to, k), EaseInOut);
        }

        public static IEnumerator Wait(float seconds)
        {
            float t = 0f;
            while (t < seconds) { t += Time.unscaledDeltaTime; yield return null; }
        }

        /// <summary>Lets a coroutine wait on a Task. Exceptions are logged, not swallowed.</summary>
        public static IEnumerator Await(Task task)
        {
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) Debug.LogException(task.Exception);
        }

        public static void SetVisible(CanvasGroup group, bool visible)
        {
            if (group == null) return;
            group.alpha          = visible ? 1f : 0f;
            group.interactable   = visible;
            group.blocksRaycasts = visible;
        }
    }
}
