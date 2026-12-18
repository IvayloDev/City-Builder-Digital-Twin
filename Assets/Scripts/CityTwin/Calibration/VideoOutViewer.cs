using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.UI;
using Klak.Spout;
using CityTwin.Core;
using Debug = UnityEngine.Debug;

namespace CityTwin.Calibration
{
    /// <summary>
    /// The second window of "Video out": this same program started with -videoWindow. It switches the game scene off
    /// before anything in it starts, receives the four games over Spout and shows them, square with black around, over
    /// the whole monitor the game names (<see cref="VideoOutControl"/>). It closes by itself when the game is gone.
    /// </summary>
    public sealed class VideoOutViewer : MonoBehaviour
    {
        private const string SpoutName = "4 Games";
        private const int TestWindowSize = 900;

        private static SpoutResources _spoutResources;
        private static readonly List<GameObject> SceneRoots = new List<GameObject>();

        private readonly List<DisplayInfo> _displays = new List<DisplayInfo>();
        private SpoutReceiver _receiver;
        private RawImage _picture;
        private AspectRatioFitter _fit;
        private Text _number;
        private Process _game;
        private int _gameId, _processId;
        private string _placedOn;
        private long _identifyUntilMs;
        private float _nextOrder, _nextStatus;
        private bool _moving;

        // The scene is loaded but nothing in it has woken up yet: switched off here, the game never starts.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StopTheGame()
        {
            if (!ProcessRole.IsVideoWindow) return;
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.parent == null) SceneRoots.Add(t.gameObject);
            foreach (var root in SceneRoots)
            {
                var rig = root.GetComponentInChildren<ProjectionOutputRig>(true);
                if (rig != null) _spoutResources = rig.SpoutResources;
                root.SetActive(false);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!ProcessRole.IsVideoWindow) return;
            foreach (var root in SceneRoots)
                if (root != null) Destroy(root);
            SceneRoots.Clear();
            new GameObject("VideoOutViewer").AddComponent<VideoOutViewer>();
        }

        private void Start()
        {
            QualitySettings.vSyncCount = 1;
            Application.runInBackground = true;
            Cursor.visible = false;
            ProcessRole.RenameWindow(Application.productName + " - video out");
            using (var self = Process.GetCurrentProcess()) _processId = self.Id;
            if (int.TryParse(ProcessRole.OptionValue(Environment.GetCommandLineArgs(), ProcessRole.ParentOption), out _gameId))
            {
                try { _game = Process.GetProcessById(_gameId); }
                catch (ArgumentException) { GameQuit.KillProcess(); return; }
            }
            Build();
            Resources.UnloadUnusedAssets();
        }

        private void Build()
        {
            var cam = gameObject.AddComponent<Camera>();
            cam.cullingMask = 0;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowHDR = false;
            cam.allowMSAA = false;

            var canvas = new GameObject("Canvas").AddComponent<Canvas>();
            canvas.transform.SetParent(transform, false);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            _picture = Child<RawImage>("Picture", canvas.transform);
            _picture.enabled = false;
            _fit = _picture.gameObject.AddComponent<AspectRatioFitter>();
            _fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            _fit.aspectRatio = 1f;

            _number = Child<Text>("Number", canvas.transform);
            _number.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _number.alignment = TextAnchor.MiddleCenter;
            _number.horizontalOverflow = HorizontalWrapMode.Overflow;
            _number.verticalOverflow = VerticalWrapMode.Overflow;
            _number.color = new Color(0.016f, 0.757f, 0.996f);
            _number.enabled = false;

            if (_spoutResources == null) Debug.LogError("[VideoOutViewer] No Spout resources in the scene; nothing to show.");
            _receiver = gameObject.AddComponent<SpoutReceiver>();
            _receiver.SetResources(_spoutResources);
            _receiver.sourceName = SpoutName;
        }

        private static T Child<T>(string name, Transform parent) where T : Component
        {
            var component = new GameObject(name).AddComponent<T>();
            var rt = (RectTransform)component.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return component;
        }

        private void Update()
        {
            if (_receiver == null) return;
            var texture = _receiver.receivedTexture;
            _picture.texture = texture;
            _picture.enabled = texture != null;
            if (texture != null) _fit.aspectRatio = (float)texture.width / texture.height;

            _number.enabled = VideoOutFiles.NowMs < _identifyUntilMs;
            if (_number.enabled) _number.fontSize = Mathf.RoundToInt(Screen.height * 0.35f);

            float now = Time.unscaledTime;
            if (now >= _nextOrder)
            {
                _nextOrder = now + 0.25f;
                if (_game != null && _game.HasExited) { GameQuit.KillProcess(); return; }
                FollowOrder();
            }
            if (now >= _nextStatus)
            {
                _nextStatus = now + 0.5f;
                VideoOutFiles.TrySave(VideoOutFiles.StatusPath, VideoOutFiles.Write(
                    ("time", VideoOutFiles.Text(VideoOutFiles.NowMs)),
                    ("pid", VideoOutFiles.Text(_processId)),
                    ("picture", texture != null ? "1" : "0"),
                    ("screen", $"{_placedOn} {Screen.width}x{Screen.height}")));
            }
        }

        private void FollowOrder()
        {
            var order = VideoOutFiles.Read(VideoOutFiles.TryLoad(VideoOutFiles.OrderPath));
            if (order.Count == 0) return;
            _identifyUntilMs = VideoOutFiles.Number(order, "identifyUntil");
            if (order.TryGetValue("number", out string number)) _number.text = number;
            if (!_moving && order.TryGetValue("target", out string target) && target != _placedOn) StartCoroutine(Place(target));
        }

        private IEnumerator Place(string target)
        {
            _moving = true;
            if (target == VideoOutFiles.TestWindow)
            {
                Screen.SetResolution(TestWindowSize, TestWindowSize, FullScreenMode.Windowed);
                _placedOn = target;
            }
            else
            {
                _displays.Clear();
                Screen.GetDisplayLayout(_displays);
                foreach (var d in _displays)
                {
                    if (MonitorInfo.From(d).Key != target) continue;
                    yield return Screen.MoveMainWindowTo(d, Vector2Int.zero);
                    Screen.SetResolution(d.width, d.height, FullScreenMode.FullScreenWindow);
                    _placedOn = target;
                    break;
                }
            }
            yield return null;
            yield return null;
            if (_placedOn == target)
                Debug.Log($"[VideoOutViewer] '{target}': {Screen.width}x{Screen.height} on '{Screen.mainWindowDisplayInfo.name}'.");
            if (_gameId != 0) ProcessRole.Focus(_gameId); // the staff's keyboard stays with the game
            _moving = false;
        }
    }
}
