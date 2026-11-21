using UnityEngine;
using UnityEngine.InputSystem;

namespace CityTwin.UI
{
    /// <summary>
    /// Frame rate in the centre of the main window (the empty middle of the ring of games), drawn over everything.
    /// Averaged over half a second, with the slowest frame of that window so stutters show. F8 hides / shows it.
    /// </summary>
    public sealed class FpsMeter : MonoBehaviour
    {
        private const float Window = 0.5f;
        private static bool _visible = true;

        private float _accum, _worst;
        private int _frames;
        private string _text = "";
        private GUIStyle _style, _shadow;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (FindFirstObjectByType<FpsMeter>() != null) return;
            var go = new GameObject("FpsMeter");
            DontDestroyOnLoad(go);
            go.AddComponent<FpsMeter>();
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f8Key.wasPressedThisFrame) _visible = !_visible;

            float dt = Time.unscaledDeltaTime;
            _accum += dt;
            _worst = Mathf.Max(_worst, dt);
            _frames++;
            if (_accum < Window) return;
            float fps = _frames / _accum;
            _text = $"{fps:0} FPS\n{_accum / _frames * 1000f:0.0} ms  (max {_worst * 1000f:0})";
            _accum = 0f;
            _worst = 0f;
            _frames = 0;
        }

        private void OnGUI()
        {
            if (!_visible || string.IsNullOrEmpty(_text)) return;
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = false };
                _shadow = new GUIStyle(_style);
                _shadow.normal.textColor = Color.black;
            }
            GUI.depth = -1000; // over the calibration menu and everything else
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            int size = Mathf.Max(11, Mathf.RoundToInt(Screen.height / 80f));
            _style.fontSize = _shadow.fontSize = size;
            _style.normal.textColor = Color.green;
            var r = new Rect(Screen.width * 0.5f - 150f, Screen.height * 0.5f - size * 2.5f, 300f, size * 3f);
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), _text, _shadow);
            GUI.Label(r, _text, _style);
            GUI.matrix = previous;
        }
    }
}
