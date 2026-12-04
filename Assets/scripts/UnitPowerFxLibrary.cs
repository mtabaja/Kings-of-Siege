using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Which particle prefab (JMO Cartoon FX Remaster / Polygon Particles) each unit power plays.
/// Lives at Assets/Resources/UnitPowerFxLibrary.asset so it loads at runtime and the prefabs
/// are included in builds. Rebuild it with: Kings of Siege > Unit Powers > Build FX Library.
/// Swap any prefab, scale or lifetime in the Inspector to restyle a power.
/// </summary>
[CreateAssetMenu(menuName = "Kings of Siege/Unit Power FX Library", fileName = "UnitPowerFxLibrary")]
public class UnitPowerFxLibrary : ScriptableObject
{
    [System.Serializable]
    public class Entry
    {
        public string key;
        public GameObject prefab;
        [Min(0.05f)] public float scale = 1f;
        [Tooltip("Seconds before the effect is cleaned up. Looping effects stop emitting near the end.")]
        [Min(0.1f)] public float lifetime = 2f;
        [Tooltip("Minimum seconds between two spawns of this key anywhere on the map (keeps big fights readable).")]
        [Min(0f)] public float minInterval = 0f;
        [Tooltip("Height offset above the given position.")]
        public float yOffset = 0f;
    }

    public List<Entry> entries = new List<Entry>();

    [Header("Ground rings")]
    [Tooltip("Texture for rings that stay on a unit (shield, frost, blessing, poison). Spins slowly.")]
    public Texture2D ringTexture;
    [Tooltip("Texture for rings that burst outward (heal pulse, battle cry, impacts).")]
    public Texture2D pulseTexture;
    [Tooltip("Soft filled glow drawn under every ring. Leave empty for none.")]
    public Texture2D glowTexture;
    [Range(0.5f, 2f)] public float ringBrightness = 1f;

    private Dictionary<string, Entry> lookup;

    public Entry Find(string key)
    {
        if (lookup == null || lookup.Count != entries.Count)
        {
            lookup = new Dictionary<string, Entry>();
            for (int i = 0; i < entries.Count; i++)
                if (entries[i] != null && !string.IsNullOrEmpty(entries[i].key) && entries[i].prefab != null)
                    lookup[entries[i].key] = entries[i];
        }
        Entry e;
        return lookup.TryGetValue(key, out e) ? e : null;
    }

    private static UnitPowerFxLibrary s_instance;
    private static bool s_loaded;

    public static UnitPowerFxLibrary Instance
    {
        get
        {
            if (!s_loaded)
            {
                s_loaded = true;
                s_instance = Resources.Load<UnitPowerFxLibrary>("UnitPowerFxLibrary");
            }
            return s_instance;
        }
    }
}
