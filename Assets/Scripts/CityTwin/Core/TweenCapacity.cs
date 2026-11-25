using DG.Tweening;
using UnityEngine;

namespace CityTwin.Core
{
    /// <summary>
    /// Four games run their reveal, tutorial and marker tweens at once, which outgrows DOTween's default capacity (200)
    /// and made it log a warning while it resized. Start with enough room instead.
    /// </summary>
    public static class TweenCapacity
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init() => DOTween.SetTweensCapacity(800, 100);
    }
}
