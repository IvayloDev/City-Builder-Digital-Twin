using System.Collections.Generic;
using UnityEngine;

namespace CityTwin.Audio
{
    /// <summary>
    /// Tells a real move of a placed tile from camera jitter, and reports each move once: when the tile has left its spot.
    /// The next report needs the tile to rest first, so one long slide is one move.
    /// </summary>
    public sealed class TileMoveWatch
    {
        /// <summary>How far a tile must go to count as moved, in table units (0-1).</summary>
        public const float Distance = 0.02f;
        /// <summary>Seconds without movement that end a move.</summary>
        public const float RestSeconds = 0.4f;

        private struct Spot { public Vector2 At; public float LastMove; public bool Moving; }
        private readonly Dictionary<string, Spot> _spots = new Dictionary<string, Spot>();

        public void Placed(string id, Vector2 at)
        {
            if (!string.IsNullOrEmpty(id)) _spots[id] = new Spot { At = at };
        }

        public void Clear() => _spots.Clear();

        /// <summary>New position of a tile. True when this starts a new move.</summary>
        public bool Moved(string id, Vector2 at, float now)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (!_spots.TryGetValue(id, out Spot s)) { Placed(id, at); return false; }

            float gone = (at - s.At).magnitude;
            if (s.Moving)
            {
                if (gone < Distance * 0.25f) return false;
                if (now - s.LastMove <= RestSeconds)
                {
                    s.At = at;
                    s.LastMove = now;
                    _spots[id] = s;
                    return false;
                }
                s.Moving = false; // it rested at s.At
            }
            bool moved = gone > Distance;
            if (moved) s = new Spot { At = at, LastMove = now, Moving = true };
            _spots[id] = s;
            return moved;
        }
    }
}
