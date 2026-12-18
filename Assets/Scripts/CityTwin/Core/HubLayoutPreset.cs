using System.Collections.Generic;
using UnityEngine;

namespace CityTwin.Core
{
    /// <summary>
    /// A self-contained hub layout preset. Add ResidentialHubMono instances as children.
    /// Hub-to-hub connections are built automatically via k-nearest neighbors at runtime,
    /// unless <see cref="HubLinks"/> lists them explicitly.
    /// HubLayoutManager activates one preset at random on startup and deactivates the rest.
    /// </summary>
    public class HubLayoutPreset : MonoBehaviour
    {
        [Tooltip("Optional. Exact hub-to-hub roads for this layout, one per entry as \"H1-H2\" (HubIds). " +
                 "When empty, hubs link to their nearest neighbours automatically.")]
        [SerializeField] private List<string> hubLinks = new List<string>();

        [Tooltip("Optional. Map background drawn for this layout. When empty, HubLayoutManager picks one of its shared backgrounds.")]
        [SerializeField] private Sprite background;

        public IReadOnlyList<string> HubLinks => hubLinks;
        public Sprite Background => background;

        /// <summary>True when this preset defines its own hub links.</summary>
        public bool HasExplicitLinks
        {
            get
            {
                if (hubLinks == null) return false;
                foreach (var l in hubLinks) if (!string.IsNullOrWhiteSpace(l)) return true;
                return false;
            }
        }

        /// <summary>Parse one "H1-H2" entry. Returns false for blank or malformed entries.</summary>
        public static bool TryParseLink(string link, out string a, out string b)
        {
            a = b = null;
            if (string.IsNullOrWhiteSpace(link)) return false;
            var parts = link.Split('-');
            if (parts.Length != 2) return false;
            a = parts[0].Trim();
            b = parts[1].Trim();
            return a.Length > 0 && b.Length > 0 && a != b;
        }
    }
}
