using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Spawns a peasant when a UI Button is clicked.
/// Add this to a scene GameObject, assign the prefab and spawn point,
/// then connect the Button's On Click() to SpawnPeasant().
/// </summary>
public class PeasantButtonSpawner : MonoBehaviour
{
    [Header("Prefab and Spawn Points")]
    [SerializeField] private GameObject[] peasantPrefabs;
    [SerializeField] private Transform[] spawnPoints;
    [SerializeField] private bool randomizeSpawnPoint = true;

    [Header("Team")]
    [SerializeField] private int teamId = 0;

    [Header("Spawn Limits")]
    [Tooltip("Set to 0 for unlimited living peasants.")]
    [SerializeField, Min(0f)] private float spawnRadius = 2f;
    [SerializeField, Min(0f)] private float spawnCooldown = 0.5f;

    [Header("Optional UI")]
    [SerializeField] private Button spawnButton;
    [SerializeField] private TMP_Text statusText;

    [Header("NavMesh")]
    [SerializeField, Min(0.1f)] private float navMeshSampleDistance = 3f;

    // Squad deployment (set by BattleDeckLoader from the card library; off = one unit per card).
    private bool useSquadDeployment = false;
    private int[] squadCounts;
    private float[] squadHP, squadDamage, squadInterval;
    private bool[] squadLine;
    private GameObject lastSpawned;
    private const float SquadSpacing = 1.2f;

    public void SetSquadConfig(bool enabled, int[] counts, float[] hp, float[] damage, float[] interval, bool[] lineFormation)
    {
        useSquadDeployment = enabled;
        squadCounts = counts; squadHP = hp; squadDamage = damage; squadInterval = interval; squadLine = lineFormation;
    }

    private static T At<T>(T[] arr, int i, T fallback) => arr != null && i >= 0 && i < arr.Length ? arr[i] : fallback;

    public static Vector3 FormationOffset(int count, int i, bool line, float s)
    {
        if (count <= 1) return Vector3.zero;
        if (count == 4 && !line) return new Vector3((i % 2 == 0 ? -0.5f : 0.5f) * s, 0f, (i < 2 ? 0.5f : -0.5f) * s); // 2x2
        float spread = count == 3 ? s * 1.25f : s;                                                              // archers spread apart
        return new Vector3((i - (count - 1) * 0.5f) * spread, 0f, 0f);                                          // side by side / line
    }

    private float nextSpawnTime;
    private int currentSpawnIndex = 0;

    private void Awake()
    {
    
    }

    private void OnDestroy()
    {

    }

    public void SetTeamId(int newTeamId)
    {
        teamId = newTeamId;
    }

    public void SetSpawnPoints(Transform[] newPoints)
    {
        if (newPoints != null && newPoints.Length > 0)
        {
            spawnPoints = newPoints;
        }
    }

    public Transform[] GetSpawnPoints() => spawnPoints;

    /// <summary>Connect this public method to the UI Button's On Click() event.</summary>
    public void SpawnPeasant(int index)
    {
        if (GameManager.MatchDecided) return;

        if (!MatchReadyScreen.IsMatchStarted)
        {
            SetStatus("Waiting for all players to be ready...");
            return;
        }

        Siege.Analytics.KoSAnalytics.UnitPlayed(index, peasantPrefabs != null && index >= 0 && index < peasantPrefabs.Length && peasantPrefabs[index] != null
            ? peasantPrefabs[index].name : "slot_" + index);

        // In multiplayer, delegate spawn request through NetworkBattleBridge RPC
        if (NetworkBattleBridge.Instance != null && NetworkBattleBridge.Instance.IsMultiplayer)
        {
            NetworkBattleBridge.Instance.RequestSpawnUnit(index);
            return;
        }

        SpawnPeasantDirect(teamId, index);
    }

    public void SpawnPeasantDirect(int targetTeam, int index)
    {
        if (GameManager.MatchDecided) return;
        EnsurePrefabsLoaded();
        Transform targetSpawnPoint = GetSpawnPoint();
        if (targetSpawnPoint == null) return;

        Vector3 spawnPos = targetSpawnPoint.position;
        if (spawnRadius > 0f)
        {
            Vector2 offset = Random.insideUnitCircle * spawnRadius;
            spawnPos += new Vector3(offset.x, 0f, offset.y);
        }

        if (NavMesh.SamplePosition(spawnPos, out NavMeshHit hit, navMeshSampleDistance, NavMesh.AllAreas))
        {
            spawnPos = hit.position;
        }

        bool isMultiplayer = NetworkBattleBridge.Instance != null && NetworkBattleBridge.Instance.IsMultiplayer;
        if (!useSquadDeployment || isMultiplayer)
        {
            SpawnAtExactLocation(targetTeam, index, spawnPos, targetSpawnPoint.rotation, 0);
            return;
        }

        // Squad deployment: elixir was already paid once by the button; spawn N independent units in formation.
        int count = Mathf.Max(1, At(squadCounts, index, 1));
        bool line = At(squadLine, index, false);
        Quaternion rot = targetSpawnPoint.rotation;
        for (int i = 0; i < count; i++)
        {
            Vector3 p = spawnPos + rot * FormationOffset(count, i, line, SquadSpacing);
            if (NavMesh.SamplePosition(p, out NavMeshHit squadHit, navMeshSampleDistance, NavMesh.AllAreas)) p = squadHit.position;

            lastSpawned = null;
            SpawnAtExactLocation(targetTeam, index, p, rot, 0);
            if (lastSpawned == null) continue;
            var unit = lastSpawned.GetComponentInChildren<PeasantUnitController>();
            if (unit != null) unit.ApplyCardStats(At(squadHP, index, 0f), At(squadDamage, index, 0f), At(squadInterval, index, 0f));
        }
    }

    /// <summary>
    /// Spawns a unit at the exact world position and rotation provided across the network.
    /// Eliminates random seed and NavMesh sampling discrepancies between machines.
    /// </summary>
    public void SpawnAtExactLocation(int targetTeam, int index, Vector3 exactPos, Quaternion exactRot, int netId)
    {
        if (GameManager.MatchDecided) return;
        EnsurePrefabsLoaded();

        if (peasantPrefabs == null || peasantPrefabs.Length == 0) return;
        if (index < 0 || index >= peasantPrefabs.Length) index = 0;
        if (peasantPrefabs[index] == null) return;
        SpawnPrefabExact(targetTeam, peasantPrefabs[index], exactPos, exactRot, netId);
    }

    /// <summary>
    /// Online: spawns a unit by CARD ID (not deck slot), so every device spawns the same card
    /// whatever its own deck is. Applies the card's Level 1 squad stats when squad deployment is on.
    /// </summary>
    public void SpawnCardExact(int targetTeam, string cardId, Vector3 exactPos, Quaternion exactRot, int netId)
    {
        if (GameManager.MatchDecided) return;
        GameObject prefab = BattleDeckLoader.PrefabForCard(cardId);
        if (prefab == null) { Debug.LogWarning("[PeasantButtonSpawner] No prefab for card " + cardId); return; }
        GameObject spawned = SpawnPrefabExact(targetTeam, prefab, exactPos, exactRot, netId);
        if (spawned == null) return;

        var lib = BattleDeckLoader.GetBattleLibrary();
        var card = lib != null ? lib.GetCard(cardId) : null;
        if (card != null && lib.UseSquadDeployment)
        {
            var unit = spawned.GetComponentInChildren<PeasantUnitController>();
            if (unit != null) unit.ApplyCardStats(card.baseHP, card.damagePerHit, card.attackInterval);
        }
    }

    /// <summary>Spawns one unit prefab at an exact position for a team and registers its network id.</summary>
    public GameObject SpawnPrefabExact(int targetTeam, GameObject prefab, Vector3 exactPos, Quaternion exactRot, int netId)
    {
        if (GameManager.MatchDecided || prefab == null) return null;

        GameObject spawned = Instantiate(prefab, exactPos, exactRot);
        lastSpawned = spawned;

        PeasantUnitController controller = spawned.GetComponentInChildren<PeasantUnitController>();
        bool isMachine = (controller != null && controller.IsMachine) ||
                         spawned.name.IndexOf("ballista", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                         spawned.name.IndexOf("catapult", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                         spawned.name.IndexOf("ram", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                         spawned.name.IndexOf("wagon", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                         spawned.name.IndexOf("cart", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                         spawned.name.IndexOf("siege", System.StringComparison.OrdinalIgnoreCase) >= 0;

        spawned.transform.localScale = (controller != null) ? controller.DeployedScale : (isMachine ? Vector3.one : new Vector3(0.77f, 0.77f, 0.77f));
        if (controller != null)
        {
            controller.SetTeamId(targetTeam);

            if (NetworkBattleBridge.Instance != null && netId > 0)
            {
                NetworkBattleBridge.Instance.RegisterUnit(netId, controller);
            }
        }
        else
        {
            Debug.LogWarning("[PeasantButtonSpawner] The prefab has no PeasantUnitController.", spawned);
        }

        nextSpawnTime = Time.time + spawnCooldown;
        SetStatus("Unit spawned for Team " + targetTeam + "!");
        return spawned;
    }

    private void EnsurePrefabsLoaded()
    {
        if (peasantPrefabs == null || peasantPrefabs.Length == 0)
        {
            GameObject fallback = Resources.Load<GameObject>("Powerups/TT_Halberdier");
            if (fallback != null)
            {
                peasantPrefabs = new GameObject[] { fallback };
            }
            if (peasantPrefabs == null || peasantPrefabs.Length == 0)
            {
                string[] guids = RuntimeAssets.FindAssets("t:Prefab TT_Halberdier");
                if (guids == null || guids.Length == 0) guids = RuntimeAssets.FindAssets("t:Prefab Peasant");
                if (guids != null && guids.Length > 0)
                {
                    peasantPrefabs = new GameObject[] { RuntimeAssets.LoadAssetAtPath<GameObject>(RuntimeAssets.GUIDToAssetPath(guids[0])) };
                }
            }
        }
    }

    public void SetPeasantPrefabs(GameObject[] prefabs)
    {
        peasantPrefabs = prefabs;
    }

    public GameObject[] PeasantPrefabs => peasantPrefabs;

    private Transform GetSpawnPoint()
    {
        if (spawnPoints == null || spawnPoints.Length == 0) return null;

        if (randomizeSpawnPoint)
        {
            int randomIndex = Random.Range(0, spawnPoints.Length);
            for (int i = 0; i < spawnPoints.Length; i++)
            {
                int index = (randomIndex + i) % spawnPoints.Length;
                if (spawnPoints[index] != null) return spawnPoints[index];
            }
        }
        else
        {
            for (int i = 0; i < spawnPoints.Length; i++)
            {
                int index = (currentSpawnIndex + i) % spawnPoints.Length;
                if (spawnPoints[index] != null)
                {
                    currentSpawnIndex = (index + 1) % spawnPoints.Length;
                    return spawnPoints[index];
                }
            }
        }

        return null;
    }

    private int CountAlivePeasants()
    {
        PeasantUnitController[] units = FindObjectsByType<PeasantUnitController>(FindObjectsSortMode.None);
        int count = 0;

        foreach (PeasantUnitController unit in units)
        {
            if (unit != null && !unit.IsDead && unit.TeamId == teamId)
                count++;
        }

        return count;
    }

    private void SetStatus(string message)
    {
        Debug.Log("[PeasantButtonSpawner] " + message, this);
        if (statusText != null)
            statusText.text = message;
    }
}
