using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Firebase.Firestore;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Siege.Auth
{
    /// <summary>
    /// Saves the signed-in player's progress to Firestore (players/{uid}) and loads it on login.
    ///
    /// The game keeps its progress in PlayerPrefs (coins, gems, trophies, cards and decks, profile,
    /// tutorial, missions, daily rewards...). This component watches those prefs and uploads a copy
    /// a few seconds after anything changes, when the app goes to the background, and on quit.
    /// Firestore queues writes while offline and sends them when the connection is back.
    ///
    /// On login it decides which save wins:
    ///  - no cloud save yet -> this device's progress is uploaded (guest progress carries over);
    ///  - same account, device changed since the last sync -> upload; cloud newer -> download;
    ///  - guest progress AND an existing cloud save -> the player picks one (ConflictResolver).
    /// </summary>
    public class KoSCloudSave : MonoBehaviour
    {
        public const string COLLECTION = "players";
        private const string OWNER_KEY = "KoS_Cloud_OwnerUid";
        private const string LOCAL_CHANGED_KEY = "KoS_Cloud_LocalChangedMs";
        private const string LAST_SYNC_KEY = "KoS_Cloud_LastSyncMs";
        private const int SAVE_VERSION = 1;

        public enum State { Off, Loading, Idle, Pending, Saving, Saved, Offline, Error }

        public struct SaveSummary
        {
            public int trophies, coins, gems, wins, cards;
            public string name;
            public long savedMs;
        }

        /// <summary>Asked when guest progress meets an existing cloud save. Return true to keep the cloud save.</summary>
        public static Func<SaveSummary, SaveSummary, Task<bool>> ConflictResolver;

        /// <summary>Set by an explicit sign-in: if this phone has progress that differs from the account's
        /// cloud save, ask the player which one to keep instead of silently loading the cloud.</summary>
        public static bool AskBeforeReplacingDevice;

        /// <summary>Stops saving (sign out / delete in progress).</summary>
        public static void Suspend()
        {
            if (Instance == null) return;
            Instance.suspended = true;
            Instance.syncedUid = null;
            Instance.saveAt = -1f;
        }

        public static void Resume()
        {
            if (Instance == null) return;
            Instance.suspended = false;
        }

        /// <summary>Forgets which account owns this phone's progress (after the progress was wiped).</summary>
        public static void ForgetDevice()
        {
            PlayerPrefs.DeleteKey(OWNER_KEY);
            PlayerPrefs.DeleteKey(LOCAL_CHANGED_KEY);
            PlayerPrefs.DeleteKey(LAST_SYNC_KEY);
            PlayerPrefs.Save();
            if (Instance != null) { Instance.baseline = null; Instance.suspended = false; }
            SetStatus(State.Off);
        }

        /// <summary>Deletes players/{uid}.</summary>
        public static Task DeleteCloudSave(string uid) => Doc(uid).DeleteAsync();

        public static KoSCloudSave Instance { get; private set; }
        public static State Status { get; private set; } = State.Off;
        public static DateTime LastSyncUtc =>
            DateTimeOffset.FromUnixTimeMilliseconds(Math.Max(0, long.Parse(PlayerPrefs.GetString(LAST_SYNC_KEY, "0")))).UtcDateTime;
        public static bool HasSynced => PlayerPrefs.GetString(LAST_SYNC_KEY, "0") != "0";
        public static event Action OnStatusChanged;
        /// <summary>True while the login sync runs (the login screen shows a loading state).</summary>
        public static bool Syncing { get; private set; }

        [Tooltip("Seconds between checks for changed progress.")]
        public float checkInterval = 3f;
        [Tooltip("Wait this long after the last change before uploading.")]
        public float debounce = 4f;
        [Tooltip("Never upload more often than this (seconds).")]
        public float minUploadGap = 10f;

        private string baseline;          // fingerprint of the last uploaded / downloaded save
        private float nextCheck, saveAt = -1f, lastUpload = -999f;
        private bool uploading;
        private float retryAt = -1f;
        private bool suspended;
        private string syncedUid;

        private static FirebaseFirestore db;

        public static void EnsureInstance()
        {
            if (Instance != null) return;
            var go = new GameObject("[KoSCloudSave]");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<KoSCloudSave>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            KoSAuth.OnAuthChanged += OnAuthChanged;
        }

        private async void Start()
        {
            await KoSAuth.InitAsync();
            if (KoSAuth.SignedIn && syncedUid != KoSAuth.Uid) await SyncOnLogin();
        }

        private void OnDestroy()
        {
            KoSAuth.OnAuthChanged -= OnAuthChanged;
            if (Instance == this) Instance = null;
        }

        private async void OnAuthChanged()
        {
            if (!KoSAuth.SignedIn)
            {
                syncedUid = null;
                baseline = null;
                SetStatus(State.Off);
                return;
            }
            if (syncedUid != KoSAuth.Uid) await SyncOnLogin();
        }

        private static FirebaseFirestore Db => db ??= FirebaseFirestore.DefaultInstance;
        private static DocumentReference Doc(string uid) => Db.Collection(COLLECTION).Document(uid);
        private static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        private static long LocalChangedMs
        {
            get => long.TryParse(PlayerPrefs.GetString(LOCAL_CHANGED_KEY, "0"), out long v) ? v : 0;
            set => PlayerPrefs.SetString(LOCAL_CHANGED_KEY, value.ToString());
        }

        // ───────────────────────────── Login sync ─────────────────────────────

        private Task runningSync;

        /// <summary>Completes once the current user's save has been loaded or uploaded (starts the sync if needed).</summary>
        public static Task EnsureSynced()
        {
            EnsureInstance();
            var i = Instance;
            if (!KoSAuth.SignedIn || i.syncedUid == KoSAuth.Uid) return Task.CompletedTask;
            if (i.runningSync != null && !i.runningSync.IsCompleted) return i.runningSync;
            return i.SyncOnLogin();
        }

        /// <summary>Loads or uploads the save for the current user. Safe to call again.</summary>
        public Task SyncOnLogin()
        {
            if (runningSync != null && !runningSync.IsCompleted) return runningSync;
            runningSync = DoSyncOnLogin();
            return runningSync;
        }

        private async Task DoSyncOnLogin()
        {
            string uid = KoSAuth.Uid;
            if (uid == null) return;
            suspended = false;
            Syncing = true;
            SetStatus(State.Loading);
            try
            {
                var snap = await Doc(uid).GetSnapshotAsync();
                if (KoSAuth.Uid != uid) return;   // signed out meanwhile

                string owner = PlayerPrefs.GetString(OWNER_KEY, "");
                var local = KoSPrefsIndex.Capture();
                string localFp = KoSPrefsIndex.Fingerprint(local);

                if (!snap.Exists)
                {
                    if (!string.IsNullOrEmpty(owner) && owner != uid && !AskBeforeReplacingDevice)
                    {
                        // Another account's progress is on this phone: start this account fresh.
                        Debug.Log("[KoSCloudSave] New account on a shared device: starting fresh.");
                        KoSPrefsIndex.Wipe();
                        ApplyNameFromAccount(force: true);
                        ReloadGame();
                    }
                    else ApplyNameFromAccount(force: false);
                    ClaimOwner(uid);
                    await Upload("first save");
                    return;
                }

                var data = snap.ToDictionary();
                var cloud = ReadPrefsMap(data);
                long cloudMs = ReadLong(data, "clientSavedMs");
                string cloudFp = KoSPrefsIndex.Fingerprint(cloud);
                KoSPrefsIndex.Remember(cloud.Keys);

                bool useCloud;
                if (cloudFp == localFp) useCloud = false;
                else if (owner == uid) useCloud = cloudMs > LocalChangedMs;
                else if ((string.IsNullOrEmpty(owner) || AskBeforeReplacingDevice) && HasProgress(local) && ConflictResolver != null)
                {
                    Syncing = false;   // let the UI take input
                    useCloud = await ConflictResolver(Summarize(cloud, cloudMs), Summarize(local, LocalChangedMs));
                    Syncing = true;
                    if (KoSAuth.Uid != uid) return;
                }
                else useCloud = true;

                ClaimOwner(uid);
                if (useCloud)
                {
                    Debug.Log("[KoSCloudSave] Loading cloud save (" + cloud.Count + " values).");
                    KoSPrefsIndex.Apply(cloud);
                    LocalChangedMs = cloudMs;
                    baseline = KoSPrefsIndex.Fingerprint(KoSPrefsIndex.Capture());
                    MarkSynced();
                    ReloadGame();
                }
                else if (cloudFp != localFp)
                {
                    await Upload("device is newer");
                }
                else
                {
                    baseline = localFp;
                    MarkSynced();
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KoSCloudSave] Login sync failed: " + e.Message);
                SetStatus(State.Offline);
                // Same account as last time: keep saving (Firestore queues writes offline).
                // Otherwise retry the login sync later, so a cloud save is never overwritten blindly.
                syncedUid = PlayerPrefs.GetString(OWNER_KEY, "") == uid ? uid : null;
                if (syncedUid != null && baseline == null) baseline = KoSPrefsIndex.Fingerprint(KoSPrefsIndex.Capture());
                retryAt = Time.unscaledTime + 15f;
            }
            finally
            {
                AskBeforeReplacingDevice = false;
                Syncing = false;
                if (Status == State.Loading) SetStatus(State.Idle);
            }
        }

        private void ClaimOwner(string uid)
        {
            PlayerPrefs.SetString(OWNER_KEY, uid);
            PlayerPrefs.Save();
            syncedUid = uid;
        }

        /// <summary>Uses the Google / account name as the commander name when the player never picked one.</summary>
        private static void ApplyNameFromAccount(bool force)
        {
            string acc = KoSAuth.DisplayName;
            if (string.IsNullOrWhiteSpace(acc)) return;
            string cur = PlayerPrefs.GetString("PUN_PlayerNickName", "");
            bool isDefault = string.IsNullOrWhiteSpace(cur) || cur.StartsWith("Commander_", StringComparison.Ordinal) || cur.StartsWith("King_", StringComparison.Ordinal);
            if (!force && !isDefault) return;
            string n = acc.Trim();
            if (n.Length > 16) n = n.Substring(0, 16);
            Siege.Profile.PlayerProfileData.TrySetPlayerName(n, out _);
        }

        // ───────────────────────────── Saving ─────────────────────────────

        private void Update()
        {
            if (syncedUid == null && retryAt >= 0f && Time.unscaledTime >= retryAt && KoSAuth.SignedIn && !Syncing)
            {
                retryAt = -1f;
                _ = SyncOnLogin();
            }
            if (suspended || syncedUid == null || Syncing || !KoSAuth.SignedIn || syncedUid != KoSAuth.Uid) return;
            float now = Time.unscaledTime;

            if (now >= nextCheck)
            {
                nextCheck = now + checkInterval;
                string fp = KoSPrefsIndex.Fingerprint(KoSPrefsIndex.Capture());
                if (fp != baseline && saveAt < 0f)
                {
                    LocalChangedMs = NowMs;
                    saveAt = now + debounce;
                    SetStatus(State.Pending);
                }
            }

            if (saveAt >= 0f && now >= saveAt && now - lastUpload >= minUploadGap && !uploading)
            {
                saveAt = -1f;
                _ = Upload("changed");
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) _ = SaveNow("pause");
        }

        private void OnApplicationQuit()
        {
            _ = SaveNow("quit");
        }

        /// <summary>Uploads now if anything changed since the last save.</summary>
        public static async Task SaveNow(string reason)
        {
            if (Instance == null || Instance.suspended || Instance.syncedUid == null || !KoSAuth.SignedIn || Syncing) return;
            string fp = KoSPrefsIndex.Fingerprint(KoSPrefsIndex.Capture());
            if (fp == Instance.baseline && reason != "manual") return;
            if (fp != Instance.baseline) LocalChangedMs = NowMs;
            await Instance.Upload(reason);
        }

        private async Task Upload(string reason)
        {
            string uid = KoSAuth.Uid;
            if (uid == null) return;
            uploading = true;
            lastUpload = Time.unscaledTime;
            SetStatus(State.Saving);
            try
            {
                PlayerPrefs.Save();
                var prefs = KoSPrefsIndex.Capture();
                string fp = KoSPrefsIndex.Fingerprint(prefs);
                long changed = LocalChangedMs > 0 ? LocalChangedMs : NowMs;
                LocalChangedMs = changed;

                var prefsMap = new Dictionary<string, object>();
                foreach (var kv in prefs) prefsMap[kv.Key] = kv.Value;

                var s = Summarize(prefs, changed);
                var doc = new Dictionary<string, object>
                {
                    { "prefs", prefsMap },
                    { "clientSavedMs", changed },
                    { "updatedAt", FieldValue.ServerTimestamp },
                    { "saveVersion", SAVE_VERSION },
                    { "platform", Application.platform.ToString() },
                    { "device", SystemInfo.deviceModel },
                    { "appVersion", Application.version },
                    { "profile", new Dictionary<string, object>
                        {
                            { "name", s.name ?? "" },
                            { "trophies", s.trophies },
                            { "coins", s.coins },
                            { "gems", s.gems },
                            { "wins", s.wins },
                            { "cards", s.cards },
                            { "email", KoSAuth.Email ?? "" },
                            { "provider", KoSAuth.ProviderLabel },
                        }
                    },
                };

                await Doc(uid).SetAsync(doc);
                baseline = fp;
                MarkSynced();
                Debug.Log("[KoSCloudSave] Saved " + prefs.Count + " values (" + reason + ").");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KoSCloudSave] Save failed (" + reason + "): " + e.Message);
                SetStatus(State.Offline);
                saveAt = Time.unscaledTime + 20f;   // retry later
            }
            finally { uploading = false; }
        }

        private void MarkSynced()
        {
            PlayerPrefs.SetString(LAST_SYNC_KEY, NowMs.ToString());
            PlayerPrefs.Save();
            SetStatus(State.Saved);
        }

        private static void SetStatus(State s)
        {
            if (Status == s) return;
            Status = s;
            OnStatusChanged?.Invoke();
        }

        // ───────────────────────────── Helpers ─────────────────────────────

        /// <summary>Reloads systems that cache progress in memory, then the main menu.</summary>
        public static void ReloadGame()
        {
            var inv = Siege.Cards.CardInventoryManager.Instance;
            if (inv != null)
            {
                var m = typeof(Siege.Cards.CardInventoryManager).GetMethod("LoadData", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                try { m?.Invoke(inv, null); } catch (Exception e) { Debug.LogWarning("[KoSCloudSave] Inventory reload: " + e.Message); }
            }
            var scene = SceneManager.GetActiveScene();
            if (scene.name == "MainMenu") SceneManager.LoadScene(scene.name);
        }

        private static SortedDictionary<string, object> ReadPrefsMap(Dictionary<string, object> data)
        {
            var map = new SortedDictionary<string, object>(StringComparer.Ordinal);
            if (data != null && data.TryGetValue("prefs", out object raw) && raw is IDictionary<string, object> prefs)
            {
                foreach (var kv in prefs)
                {
                    object v = kv.Value;
                    if (v is int i) v = (long)i;
                    else if (v is float f) v = (double)f;
                    if (v is long || v is double || v is string) map[kv.Key] = v;
                }
            }
            return map;
        }

        private static long ReadLong(Dictionary<string, object> data, string key)
        {
            if (data != null && data.TryGetValue(key, out object v))
            {
                try { return Convert.ToInt64(v); } catch (Exception) { }
            }
            return 0;
        }

        private static int Int(IDictionary<string, object> map, string key)
        {
            if (map.TryGetValue(key, out object v))
            {
                try { return Convert.ToInt32(v); } catch (Exception) { }
            }
            return 0;
        }

        private static bool HasProgress(IDictionary<string, object> map)
            => Int(map, "trophies") > 0 || Int(map, "KoS_ProfileWins") + Int(map, "KoS_ProfileLosses") + Int(map, "KoS_ProfileDraws") > 0;

        public static SaveSummary Summarize(IDictionary<string, object> map, long savedMs)
        {
            var s = new SaveSummary
            {
                trophies = Int(map, "trophies"),
                coins = map.ContainsKey("PlayerCoins") ? Int(map, "PlayerCoins") : 12500,
                gems = map.ContainsKey("PlayerGems") ? Int(map, "PlayerGems") : 1280,
                wins = Int(map, "KoS_ProfileWins"),
                name = map.TryGetValue("PUN_PlayerNickName", out object n) ? n as string : null,
                savedMs = savedMs,
            };
            if (map.TryGetValue("KoS_CardInventory_v2", out object inv) && inv is string json)
            {
                int c = 0, idx = 0;
                while ((idx = json.IndexOf("\"cardId\"", idx, StringComparison.Ordinal)) >= 0) { c++; idx += 8; }
                s.cards = c;
            }
            return s;
        }
    }
}

// bust
