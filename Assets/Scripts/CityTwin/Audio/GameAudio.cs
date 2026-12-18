using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CityTwin.Audio
{
    /// <summary>
    /// The table's sound: one system for all four games, which share the speakers.
    /// <list type="bullet">
    /// <item>Ambient loop (AmbiLOOP, F): plays the whole time, from start-up, and keeps playing through scene reloads
    /// (setup switch, restart).</item>
    /// <item>Pin drop: one of three chords in F (Chord1-3, which sit in the loop's key), picked at random but never the
    /// same twice in a row.</item>
    /// <item>Tile moved: Chord4, quieter, once per move.</item>
    /// <item>Forbidden (negate): a tile put where it can't go, on another building or a city centre.</item>
    /// <item>Not available (Negate2): a tile the budget can't pay for.</item>
    /// </list>
    /// Clips load from Resources/Audio; the object creates itself after the first scene loads. Tune it on the
    /// "Game Audio" object in Play mode, or change the defaults here.
    /// </summary>
    public class GameAudio : MonoBehaviour
    {
        public static GameAudio Instance { get; private set; }

        [Header("Master")]
        [SerializeField] private bool soundOn = true;
        [SerializeField, Range(0f, 1f)] private float masterVolume = 1f;

        [Header("Ambient loop")]
        [SerializeField] private string loopClip = "Audio/AmbiLOOP";
        [SerializeField, Range(0f, 1f)] private float loopVolume = 0.5f;
        [Tooltip("Seconds the loop takes to fade in at start-up.")]
        [SerializeField, Range(0f, 10f)] private float loopFadeIn = 3f;

        [Header("Pin drop: chords in random rotation")]
        [Tooltip("Played in random order, never the same one twice in a row.")]
        [SerializeField] private string[] dropChords = { "Audio/Chord1", "Audio/Chord2", "Audio/Chord3" };
        [SerializeField, Range(0f, 1f)] private float dropVolume = 0.8f;
        [Tooltip("Tiles landing closer together than this (several players at once) play one chord, not a pile-up.")]
        [SerializeField, Range(0f, 0.5f)] private float dropMinGap = 0.08f;

        [Header("Tile moved")]
        [Tooltip("Played once when a placed tile is slid, or lifted and put down somewhere else.")]
        [SerializeField] private string moveClip = "Audio/Chord4";
        [Tooltip("Loudness compared with the pin drop.")]
        [SerializeField, Range(0f, 1f)] private float moveVolume = 0.7f;
        [Tooltip("Moves closer together than this (several players at once) play one chord.")]
        [SerializeField, Range(0f, 2f)] private float moveMinGap = 0.25f;

        [Header("Refused")]
        [Tooltip("Forbidden: a tile put where it can't go (on another building or a city centre).")]
        [SerializeField] private string forbiddenClip = "Audio/negate";
        [Tooltip("Not available: the budget can't pay for the tile.")]
        [SerializeField] private string unavailableClip = "Audio/Negate2";
        [SerializeField, Range(0f, 1f)] private float refusedVolume = 0.7f;
        [Tooltip("The same refusal sound doesn't repeat faster than this.")]
        [SerializeField, Range(0f, 2f)] private float refusedMinGap = 0.35f;

        [Header("Voices")]
        [Tooltip("Sounds that can ring at once (chord tails are 2-3 s). When all are busy the oldest is reused.")]
        [SerializeField, Range(2, 16)] private int voices = 8;

        private AudioSource _loop;
        private readonly List<AudioSource> _voices = new List<AudioSource>();
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        private int _lastChord = -1;
        private float _lastDropAt = -10f, _lastForbiddenAt = -10f, _lastUnavailableAt = -10f, _lastMoveAt = -10f;
        private float _fadeStart;

        public static bool SoundOn
        {
            get => Instance != null && Instance.soundOn;
            set { if (Instance != null) Instance.soundOn = value; }
        }

        /// <summary>A building landed on the table.</summary>
        public static void PinDrop() { if (Instance != null) Instance.PlayDrop(); }

        /// <summary>A tile already on the table was moved. See <see cref="TileMoveWatch"/>.</summary>
        public static void TileMoved() { if (Instance != null) Instance.PlayMove(); }

        /// <summary>A tile was put where it can't go.</summary>
        public static void Forbidden() { if (Instance != null) Instance.PlayRefused(Instance.forbiddenClip, ref Instance._lastForbiddenAt); }

        /// <summary>A tile can't be paid for.</summary>
        public static void Unavailable() { if (Instance != null) Instance.PlayRefused(Instance.unavailableClip, ref Instance._lastUnavailableAt); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateOnStart()
        {
            if (CityTwin.Core.ProcessRole.IsVideoWindow) return;
            if (Instance != null || FindFirstObjectByType<GameAudio>() != null) return;
            new GameObject("Game Audio").AddComponent<GameAudio>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            _loop = gameObject.AddComponent<AudioSource>();
            Setup(_loop);
            _loop.loop = true;
            _loop.priority = 0; // never stolen by the one-shots
            _loop.clip = Load(loopClip);
            _loop.volume = 0f;
            _fadeStart = Time.unscaledTime;
            if (_loop.clip != null) _loop.Play();

            for (int i = 0; i < voices; i++)
            {
                var v = gameObject.AddComponent<AudioSource>();
                Setup(v);
                _voices.Add(v);
            }
            // Load the one-shots now: a first drop shouldn't wait on disk.
            foreach (var c in dropChords) Load(c);
            Load(moveClip);
            Load(forbiddenClip);
            Load(unavailableClip);

            EnsureListener();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureListener();

        private static void Setup(AudioSource s)
        {
            s.playOnAwake = false;
            s.spatialBlend = 0f; // the whole table hears the same sound
            s.dopplerLevel = 0f;
            s.ignoreListenerPause = true;
        }

        private void Update()
        {
            if (_loop == null || _loop.clip == null) return;
            float fade = loopFadeIn > 0f ? Mathf.Clamp01((Time.unscaledTime - _fadeStart) / loopFadeIn) : 1f;
            _loop.volume = soundOn ? loopVolume * masterVolume * fade * fade : 0f;
            if (!_loop.isPlaying && soundOn) _loop.Play();
        }

        private void PlayDrop()
        {
            if (!soundOn || dropChords == null || dropChords.Length == 0) return;
            float now = Time.unscaledTime;
            if (now - _lastDropAt < dropMinGap) return;
            _lastDropAt = now;

            int n = dropChords.Length, pick = Random.Range(0, n);
            if (n > 1 && pick == _lastChord) pick = (pick + 1 + Random.Range(0, n - 1)) % n; // any other one
            _lastChord = pick;
            Play(Load(dropChords[pick]), dropVolume);
        }

        private void PlayMove()
        {
            if (!soundOn) return;
            float now = Time.unscaledTime;
            if (now - _lastMoveAt < moveMinGap) return;
            _lastMoveAt = now;
            Play(Load(moveClip), dropVolume * moveVolume);
        }

        private void PlayRefused(string clip, ref float lastAt)
        {
            if (!soundOn) return;
            float now = Time.unscaledTime;
            if (now - lastAt < refusedMinGap) return;
            lastAt = now;
            Play(Load(clip), refusedVolume);
        }

        private void Play(AudioClip clip, float volume)
        {
            if (clip == null) return;
            AudioSource voice = null;
            foreach (var v in _voices)
                if (!v.isPlaying) { voice = v; break; }
            if (voice == null)
            {
                // All busy: reuse the one furthest into its sound (its tail is the quietest).
                float furthest = -1f;
                foreach (var v in _voices)
                {
                    float progress = v.clip != null && v.clip.length > 0f ? v.time / v.clip.length : 1f;
                    if (progress > furthest) { furthest = progress; voice = v; }
                }
            }
            if (voice == null) return;
            voice.Stop();
            voice.clip = clip;
            voice.volume = volume * masterVolume;
            voice.Play();
        }

        private AudioClip Load(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_clips.TryGetValue(path, out var clip)) return clip;
            clip = Resources.Load<AudioClip>(path);
            if (clip == null) Debug.LogWarning($"[GameAudio] No sound at Resources/{path}.", this);
            _clips[path] = clip;
            return clip;
        }

        // Sound needs exactly one enabled listener; the projection rig's extra cameras don't bring one.
        private void EnsureListener()
        {
            var own = GetComponent<AudioListener>();
            bool sceneHasOne = false;
            foreach (var l in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
                if (l != own && l.isActiveAndEnabled) { sceneHasOne = true; break; }
            if (sceneHasOne) { if (own != null) own.enabled = false; return; }
            if (own == null) own = gameObject.AddComponent<AudioListener>();
            own.enabled = true;
        }
    }
}
