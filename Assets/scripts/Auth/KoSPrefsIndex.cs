using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Siege.Auth
{
    /// <summary>
    /// Finds and reads the PlayerPrefs that make up a player's progress, so the whole save can be
    /// copied to and from Firestore without touching any existing script. On Android every stored key
    /// is discovered through KoSPrefsReader.java; elsewhere a fixed list plus previously seen keys is used.
    /// </summary>
    public static class KoSPrefsIndex
    {
        private const string INDEX_KEY = "KoS_Cloud_KeyIndex";

        /// <summary>Keys that always belong to the save (used when the device can't list its prefs).</summary>
        private static readonly string[] KnownKeys =
        {
            "PlayerCoins", "PlayerGems", "trophies", "PUN_PlayerNickName",
            "KoS_ProfileTag", "KoS_ProfileAvatar", "KoS_ProfileBestTrophies",
            "KoS_ClanName", "KoS_ClanRole", "KoS_ClanTrophies", "KoS_ClanBadge",
            "KoS_ProfileWins", "KoS_ProfileLosses", "KoS_ProfileDraws", "KoS_ProfileThreeStars",
            "KoS_CardInventory_v2",
            "KoS_Tutorial_Stage", "KoS_Tutorial_Rewarded",
            "KoS_Daily_Claimed", "KoS_Daily_LastClaim",
            "KoS_Shop_DailyCycleStartUtc", "KoS_Shop_DailyCycleIndex", "KoS_Shop_PurchasedThisCycle",
            "KoS_Season_Points",
            "KoS_Inv_ChestKey", "KoS_Inv_SilverChest", "KoS_Inv_GoldChest",
            "KoS_MusicVol", "KoS_SfxVol", "KoS_MusicPrev", "KoS_SfxPrev", "KoS_Vibration",
        };

        /// <summary>Only keys starting with one of these (or listed above) are synced.</summary>
        private static readonly string[] IncludePrefixes = { "KoS_", "CardCopies_", "PowerCopies_" };

        /// <summary>Device-only or internal keys that never go to the cloud.</summary>
        private static readonly string[] ExcludePrefixes =
        {
            "KoS_Cloud_", "KoS_Auth_", "KoS_Graphics", "KoS_Fps",
            "KoS_LiveOps_", "KoS_FirstLaunchUtc",
        };

        private static readonly HashSet<string> knownSet = new HashSet<string>(KnownKeys);
        private static HashSet<string> discovered;

        public static bool IsSyncable(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            foreach (var p in ExcludePrefixes) if (key.StartsWith(p, StringComparison.Ordinal)) return false;
            if (knownSet.Contains(key)) return true;
            foreach (var p in IncludePrefixes) if (key.StartsWith(p, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Remembers keys that arrived from the cloud so they are included on this device too.</summary>
        public static void Remember(IEnumerable<string> keys)
        {
            LoadIndex();
            bool changed = false;
            foreach (var k in keys) if (IsSyncable(k) && discovered.Add(k)) changed = true;
            if (changed) SaveIndex();
        }

        /// <summary>All syncable keys currently stored on this device.</summary>
        public static List<string> CurrentKeys()
        {
            LoadIndex();
            var keys = new HashSet<string>();
            bool changed = false;

            foreach (var k in DeviceKeys())
            {
                if (!IsSyncable(k)) continue;
                keys.Add(k);
                if (discovered.Add(k)) changed = true;
            }
            foreach (var k in KnownKeys) if (PlayerPrefs.HasKey(k)) keys.Add(k);
            foreach (var k in discovered) if (PlayerPrefs.HasKey(k)) keys.Add(k);
            if (changed) SaveIndex();

            var list = new List<string>(keys);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        /// <summary>Reads every syncable pref: int -> long, float -> double, string -> string (Firestore types).</summary>
        public static SortedDictionary<string, object> Capture()
        {
            var map = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var k in CurrentKeys())
            {
                if (TryRead(k, out object v)) map[k] = v;
            }
            return map;
        }

        /// <summary>Stable text form of a capture, used to detect changes and compare saves.</summary>
        public static string Fingerprint(IDictionary<string, object> map)
        {
            var sb = new StringBuilder(4096);
            var keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var k in keys)
            {
                sb.Append(k).Append('=');
                object v = map[k];
                if (v is double d) sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                else if (v is float f) sb.Append(((double)f).ToString("R", CultureInfo.InvariantCulture));
                else sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Replaces this device's progress with a cloud save.</summary>
        public static void Apply(IDictionary<string, object> cloud)
        {
            foreach (var k in CurrentKeys()) PlayerPrefs.DeleteKey(k);
            foreach (var kv in cloud)
            {
                if (!IsSyncable(kv.Key)) continue;
                switch (kv.Value)
                {
                    case long l: PlayerPrefs.SetInt(kv.Key, (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, l))); break;
                    case int i: PlayerPrefs.SetInt(kv.Key, i); break;
                    case double d: PlayerPrefs.SetFloat(kv.Key, (float)d); break;
                    case float f: PlayerPrefs.SetFloat(kv.Key, f); break;
                    case string s: PlayerPrefs.SetString(kv.Key, s); break;
                    case bool b: PlayerPrefs.SetInt(kv.Key, b ? 1 : 0); break;
                }
            }
            Remember(cloud.Keys);
            PlayerPrefs.Save();
        }

        /// <summary>Deletes every syncable key (fresh account on a shared phone).</summary>
        public static void Wipe()
        {
            foreach (var k in CurrentKeys()) PlayerPrefs.DeleteKey(k);
            PlayerPrefs.Save();
        }

        // ───────────────────────────── internals ─────────────────────────────

        private static bool TryRead(string key, out object value)
        {
            value = null;
            if (!PlayerPrefs.HasKey(key)) return false;
            // PlayerPrefs returns the default when the stored type differs, so probe each type.
            const string NoStr = "\u0001__none__";
            string s = PlayerPrefs.GetString(key, NoStr);
            if (s != NoStr) { value = s; return true; }
            int i = PlayerPrefs.GetInt(key, int.MinValue);
            if (i != int.MinValue) { value = (long)i; return true; }
            float f = PlayerPrefs.GetFloat(key, float.NaN);
            if (!float.IsNaN(f)) { value = (double)f; return true; }
            if (PlayerPrefs.GetInt(key, 0) == int.MinValue) { value = (long)int.MinValue; return true; }
            return false;
        }

        private static IEnumerable<string> DeviceKeys()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            string dump = null;
            try
            {
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var reader = new AndroidJavaClass("com.kingsofsiege.auth.KoSPrefsReader"))
                {
                    dump = reader.CallStatic<string>("dump", unity.GetStatic<AndroidJavaObject>("currentActivity"));
                }
            }
            catch (Exception e) { Debug.LogWarning("[KoSCloudSave] Can't list prefs: " + e.Message); }
            if (!string.IsNullOrEmpty(dump))
            {
                foreach (var line in dump.Split('\n'))
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0) yield return line.Substring(tab + 1);
                }
            }
#else
            yield break;
#endif
        }

        private static void LoadIndex()
        {
            if (discovered != null) return;
            discovered = new HashSet<string>();
            string raw = PlayerPrefs.GetString(INDEX_KEY, "");
            if (string.IsNullOrEmpty(raw)) return;
            foreach (var k in raw.Split('\n')) if (k.Length > 0) discovered.Add(k);
        }

        private static void SaveIndex()
        {
            PlayerPrefs.SetString(INDEX_KEY, string.Join("\n", discovered));
        }
    }
}

// bust
