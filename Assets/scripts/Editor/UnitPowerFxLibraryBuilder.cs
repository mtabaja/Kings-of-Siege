#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds Assets/Resources/UnitPowerFxLibrary.asset, wiring each unit power to an existing
/// JMO Cartoon FX Remaster or Polygon Particles prefab. Safe to run again (keeps the same asset).
/// </summary>
public static class UnitPowerFxLibraryBuilder
{
    const string CFXR = "Assets/JMO Assets/Cartoon FX Remaster/CFXR Prefabs/";
    const string POLY = "Assets/PolygonParticles/Prefabs/";
    const string HOVL = "Assets/Hovl Studio/Magic effects pack/Prefabs/";
    const string AssetPath = "Assets/Resources/UnitPowerFxLibrary.asset";

    // key, prefab path, scale, lifetime, minInterval, yOffset
    static readonly object[][] Map =
    {
        new object[] { "charge_hit",       HOVL + "Slash effects/Charge slash red.prefab",           0.8f, 1.5f, 0f,    0.05f },
        new object[] { "charge_text",      CFXR + "Texts/CFXR2 _WHAM_ 3.prefab",                     0.6f, 1.5f, 0.6f,  1.6f },
        new object[] { "charge_dust",      HOVL + "Sparks/Sparks yellow.prefab",                     0.7f, 1.5f, 0f,    0.05f },
        new object[] { "overrun_hit",      HOVL + "Hits and explosions/Stones hit.prefab",           0.7f, 1.5f, 0f,    0.8f },
        new object[] { "brace_hit",        HOVL + "Slash effects/Stone slash.prefab",          0.6f, 1.5f, 0f,    0.9f },
        new object[] { "shield_up",        HOVL + "Magic shields/Magic shield blue.prefab",          0.7f, 1.5f, 0f,    0.9f },
        new object[] { "shield_hold",      HOVL + "Magic shields/Magic shield blue.prefab",          0.6f, 4f,   0f,    0.9f },
        new object[] { "shield_block",     HOVL + "Magic shields/Magic shield pink.prefab",          0.5f, 1.2f, 0f,    1.0f },
        new object[] { "volley_hit",       HOVL + "Hits and explosions/Green hit.prefab",            0.6f, 1.2f, 0f,    0.9f },
        new object[] { "sweep",            HOVL + "AoE effects/AoE slash green.prefab",              0.65f, 1.2f, 0f,   0.7f },
        new object[] { "heal_target",      HOVL + "Character auras/Healing.prefab",                  0.45f, 1.6f, 1.2f,    0.1f },
        new object[] { "bless_aura",       HOVL + "Character auras/Buff.prefab",                     0.9f, 2.5f, 2f,    0.05f },
        new object[] { "bless_target",     HOVL + "Hits and explosions/Holy hit.prefab",             0.6f, 2f,   0.5f,    1.6f },
        new object[] { "frost_hit",        HOVL + "Hits and explosions/Snow hit.prefab",             0.5f, 1.5f, 0f,    0.9f },
        new object[] { "frost_text",       CFXR + "Texts/CFXR4 _FROZEN_.prefab",                     0.45f, 1.5f, 1.5f, 1.7f },
        new object[] { "lightning_hit",    HOVL + "Hits and explosions/Electro hit.prefab",          0.7f, 1.5f, 0f,    1.0f },
        new object[] { "lightning_charge", HOVL + "Character auras/Lightning aura.prefab",           0.6f, 1.0f, 0f,    0.1f },
        new object[] { "lightning_shock",  HOVL + "Slash effects/Electro slash.prefab",              0.65f, 1.2f, 0f,   0.6f },
        new object[] { "battlecry",        HOVL + "Character auras/Buff.prefab",                     1.0f, 1.6f, 2f,    0.05f },
        new object[] { "battlecry_text",   CFXR + "Texts/CFXR3 _WOW_.prefab",                        0.6f, 1.5f, 1f,    2.0f },
        new object[] { "battlecry_target", HOVL + "Hits and explosions/Holy hit.prefab",             0.6f, 1.2f, 0f,    1.0f },
        new object[] { "rally",            HOVL + "Character auras/Star aura.prefab",                0.8f, 1.5f, 0f,    0.6f },
        new object[] { "crew_repair",      HOVL + "Sparks/Sparks explode yellow.prefab",             0.6f, 1.5f, 0f,    1.0f },
        // Ground rings (scale = prefab size per metre of radius, tune after a look in play mode)
        new object[] { "ring_cry",         HOVL + "Sparks/Sparks explode red.prefab",                0.3f, 1f, 0f,    0.05f },
        new object[] { "ring_shield",      HOVL + "Magic circles/Magic circle.prefab",               0.45f, 1f, 0f,    0.05f },
        new object[] { "ring_charge",      HOVL + "Sparks/Sparks explode yellow.prefab",             0.3f, 1f, 0f,    0.05f },
        new object[] { "ring_lightning",   HOVL + "Sparks/Sparks explode blue.prefab",               0.3f, 1f, 0f,    0.1f },
        new object[] { "ring_crew",        HOVL + "Sparks/Sparks explode yellow.prefab",             0.25f, 1f, 0f,    0.05f },
        new object[] { "ring_default",     HOVL + "Sparks/Sparks explode white.prefab",              0.3f, 1f, 0f,    0.05f },
    };

    [MenuItem("Kings of Siege/Unit Powers/Build FX Library")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            AssetDatabase.CreateFolder("Assets", "Resources");

        var lib = AssetDatabase.LoadAssetAtPath<UnitPowerFxLibrary>(AssetPath);
        if (lib == null)
        {
            lib = ScriptableObject.CreateInstance<UnitPowerFxLibrary>();
            AssetDatabase.CreateAsset(lib, AssetPath);
        }

        lib.ringTexture  = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/PolygonParticles/Textures/PolygonParticles_RitualCircle_01.png");
        lib.pulseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/PolygonParticles/Textures/PolygonParticles_Ring_02.png");
        lib.glowTexture  = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/PolygonParticles/Textures/PolygonParticles_Circle_02.png");
        if (lib.ringTexture == null || lib.pulseTexture == null) Debug.LogWarning("[UnitPowerFx] Ring textures not found, falling back to line rings.");

        lib.entries.Clear();
        int missing = 0;
        foreach (var row in Map)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>((string)row[1]);
            if (prefab == null) { missing++; Debug.LogWarning("[UnitPowerFx] Missing prefab: " + row[1]); }
            lib.entries.Add(new UnitPowerFxLibrary.Entry
            {
                key = (string)row[0],
                prefab = prefab,
                scale = (float)row[2],
                lifetime = (float)row[3],
                minInterval = (float)row[4],
                yOffset = (float)row[5],
            });
        }
        EditorUtility.SetDirty(lib);
        AssetDatabase.SaveAssets();
        Debug.Log("[UnitPowerFx] Library built with " + (Map.Length - missing) + "/" + Map.Length + " effects at " + AssetPath);
    }
}
#endif
// bust13 fresh
