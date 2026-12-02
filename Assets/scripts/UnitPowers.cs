using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// The special power types a unit can have on top of its basic melee / archer attack.
/// </summary>
public enum UnitPowerType
{
    None = 0,
    Charge,          // Cavalry: big first hit + faster run while charge is ready
    Brace,           // Spear / halberd: take less and deal more damage vs cavalry
    ShieldWall,      // Heavy infantry: raises shields when hit (blocks most arrow damage)
    Volley,          // Archer / crossbow: every 3rd shot pierces through a line of enemies
    Sweep,           // Swordman / halberd: hits also cleave one enemy beside the target
    HealAura,        // Priests: heal nearby friendly units
    Blessing,        // Paladins: short damage boost for nearby friends
    FrostTouch,      // Mages: hits slow the target
    ChainLightning,  // Mage / commander: every 3rd hit jumps to nearby enemies
    BattleCry,       // King / commander: damage + speed boost for nearby friends
    Rally,           // Commander / light infantry: nearby friends move faster
    Overrun,         // Heavy cavalry / mounted knight: barge through and knock small units aside
    SiegeCrew        // Catapult / ram / ballista: repairs + hits harder with a friendly unit beside it
}

/// <summary>
/// Gives a unit its special powers. Added automatically by PeasantUnitController.Start()
/// based on the character name (TT_Spearman, TT_Priest, ...). You can also add it to a
/// prefab by hand and pick powers in the Inspector (untick Auto Assign From Name).
///
/// All gameplay effects run only on the authority (offline, or the Photon master client),
/// the same rule PeasantUnitController.TakeDamage already uses.
/// </summary>
[DisallowMultipleComponent]
public class UnitPowers : MonoBehaviour
{
    /// <summary>Master switch, e.g. for a settings toggle or debugging.</summary>
    public static bool Enabled = true;

    [SerializeField] private bool autoAssignFromName = true;
    [SerializeField] private List<UnitPowerType> powers = new List<UnitPowerType>();

    [Header("Charge")]
    [SerializeField] private float chargeDamageMultiplier = 2.5f;
    [SerializeField] private float chargeRechargeTime = 2.5f;      // seconds without attacking before charge is ready again
    [SerializeField] private float chargeRunSpeedBonus = 1.5f;

    [Header("Brace")]
    [SerializeField] private float braceDamageVsCavalry = 1.6f;
    [SerializeField] private float braceDamageTakenFromCavalry = 0.6f;

    [Header("Shield Wall")]
    [SerializeField] private float shieldDuration = 4f;
    [SerializeField] private float shieldCooldown = 12f;
    [SerializeField] private float shieldMeleeDamageTaken = 0.5f;
    [SerializeField] private float shieldRangedDamageTaken = 0.35f;
    [SerializeField] private float shieldMoveSpeed = 0.75f;

    [Header("Volley")]
    [SerializeField] private int volleyEveryNthHit = 3;
    [SerializeField] private float volleyPierceLength = 4f;
    [SerializeField] private float volleyPierceWidth = 0.9f;
    [SerializeField] private float volleyPierceDamage = 0.8f;

    [Header("Sweep")]
    [SerializeField] private float sweepRadius = 1.8f;
    [SerializeField] private float sweepDamage = 0.7f;

    [Header("Heal Aura")]
    [SerializeField] private float healRadius = 4.5f;
    [SerializeField] private float healPerSecond = 8f;

    [Header("Blessing")]
    [SerializeField] private float blessingRadius = 4.5f;
    [SerializeField] private float blessingInterval = 9f;
    [SerializeField] private float blessingDuration = 4f;
    [SerializeField] private float blessingDamage = 1.4f;

    [Header("Frost Touch")]
    [SerializeField] private float frostSlow = 0.6f;
    [SerializeField] private float frostDuration = 2f;

    [Header("Chain Lightning")]
    [SerializeField] private int chainEveryNthHit = 2;
    [SerializeField] private int chainJumps = 3;
    [SerializeField] private float chainJumpRadius = 4f;
    [SerializeField] private float chainDamage = 0.7f;
    [SerializeField] private float zapRange = 10f;       // Mage: long-range zap, so it can answer archers
    [SerializeField] private float zapInterval = 3.5f;
    [SerializeField] private float zapWindup = 0.7f;
    [SerializeField] private float zapRecovery = 0.5f;
    [SerializeField] private float zapDamage = 0.8f;


    [Header("Battle Cry")]
    [SerializeField] private float battleCryRadius = 6f;
    [SerializeField] private float battleCryInterval = 12f;
    [SerializeField] private float battleCryDuration = 5f;
    [SerializeField] private float battleCryDamage = 1.4f;
    [SerializeField] private float battleCrySpeed = 1.25f;

    [Header("Rally")]
    [SerializeField] private float rallyRadius = 4f;
    [SerializeField] private float rallySpeed = 1.35f;

    [Header("Overrun")]
    [SerializeField] private float overrunRadius = 1.3f;
    [SerializeField] private float overrunPush = 1.2f;
    [SerializeField] private float overrunDamage = 0.5f;
    [SerializeField] private float overrunPerVictimCooldown = 1.5f;

    [Header("Siege Crew")]
    [SerializeField] private float crewRadius = 4f;
    [SerializeField] private float crewDamageBonus = 1.25f;
    [SerializeField] private float crewRepairPercentPerSecond = 0.015f;

    // Colours used by the ground rings / bolts
    public static readonly Color HealColor     = new Color(0.25f, 1f, 0.35f);
    public static readonly Color BlessColor    = new Color(1f, 0.8f, 0.15f);
    public static readonly Color CryColor      = new Color(1f, 0.55f, 0.15f);
    public static readonly Color FrostColor    = new Color(0.5f, 0.85f, 1f);
    public static readonly Color PoisonColor   = new Color(0.55f, 1f, 0.2f);
    public static readonly Color ShieldColor   = new Color(0.25f, 0.6f, 1f);
    public static readonly Color ChargeColor   = new Color(1f, 0.45f, 0.15f);
    public static readonly Color LightningColor= new Color(0.45f, 0.75f, 1f);
    public static readonly Color RallyColor    = new Color(1f, 1f, 0.6f);
    public static readonly Color CrewColor     = new Color(0.95f, 0.75f, 0.45f);
    public static readonly Color OverrunColor  = new Color(0.8f, 0.4f, 0.2f);

    public IReadOnlyList<UnitPowerType> Powers => powers;
    public bool Has(UnitPowerType p) => powers.Contains(p);
    public bool IsShieldWallUp => shieldActiveUntil > Time.time;
    public bool IsChargeReady => Has(UnitPowerType.Charge) && Time.time - lastAttackTime >= chargeRechargeTime;

    private PeasantUnitController unit;
    private float lastAttackTime = -999f;
    private float shieldActiveUntil = -1f;
    private float shieldReadyTime = 0f;
    private int volleyCounter;
    private int chainCounter;
    private float nextFastTick;
    private float nextSlowTick;
    private float nextBlessingTime;
    private float nextBattleCryTime;
    private bool crewed;
    private float nextZapTime;
    private bool zapRanged;
    private bool inProc; // stops power hits from triggering more power hits
    private float nextBlockFxTime;
    private float nextDustTime;
    private float nextRallyFxTime;
    private readonly Dictionary<int, float> overrunCooldowns = new Dictionary<int, float>();

    private static readonly Collider[] s_hits = new Collider[64];
    private static readonly List<PeasantUnitController> s_units = new List<PeasantUnitController>(32);
    private static readonly HashSet<PeasantUnitController> s_seen = new HashSet<PeasantUnitController>();

    // ------------------------------------------------------------------ setup

    /// <summary>Called from PeasantUnitController.Start(). Returns null when the unit has no powers.</summary>
    public static UnitPowers Attach(PeasantUnitController u)
    {
        if (u == null) return null;
        UnitPowers existing = u.GetComponent<UnitPowers>();
        if (existing != null)
        {
            if (existing.autoAssignFromName && existing.powers.Count == 0)
                existing.powers = ResolveFromName(u);
            existing.Init(u);
            return existing;
        }

        List<UnitPowerType> list = ResolveFromName(u);
        if (list.Count == 0) return null;

        UnitPowers p = u.gameObject.AddComponent<UnitPowers>();
        p.powers = list;
        p.Init(u);
        return p;
    }

    private void Init(PeasantUnitController u)
    {
        unit = u;
        chainCounter = Mathf.Max(0, chainEveryNthHit - 1);
        string zk = NameKey(u);
        zapRanged = zk.Contains("mage") || zk.Contains("wizard");
        nextZapTime = Time.time + Random.Range(0.3f, 1f);
        float t = Time.time;
        // Stagger the first pulses so a group spawned together does not flash all at once.
        nextBlessingTime = t + Random.Range(1f, 2.5f);
        nextBattleCryTime = t + Random.Range(1f, 2.5f);
        nextFastTick = t + Random.Range(0f, 0.25f);
        nextSlowTick = t + Random.Range(0f, 1f);
    }

    private static string NameKey(PeasantUnitController u)
    {
        string n = (u.gameObject.name + " " + u.UnitName).ToLowerInvariant();
        return n.Replace("(clone)", "").Replace("_", "").Replace(" ", "").Replace("-", "");
    }

    /// <summary>Which powers each character gets. Longer names are checked first.</summary>
    public static List<UnitPowerType> ResolveFromName(PeasantUnitController u)
    {
        var list = new List<UnitPowerType>(3);
        if (u.IsMachine) { list.Add(UnitPowerType.SiegeCrew); return list; }

        string k = NameKey(u);
        if      (k.Contains("mountedknight"))  { list.Add(UnitPowerType.Charge); list.Add(UnitPowerType.Overrun); }
        else if (k.Contains("heavycavalry"))   { list.Add(UnitPowerType.Charge); list.Add(UnitPowerType.Overrun); }
        else if (k.Contains("lightcavalry"))   { list.Add(UnitPowerType.Charge); }
        else if (k.Contains("mountedpaladin")) { list.Add(UnitPowerType.Blessing); }
        else if (k.Contains("mountedpriest"))  { list.Add(UnitPowerType.HealAura); }
        else if (k.Contains("mountedmage"))    { list.Add(UnitPowerType.FrostTouch); }
        else if (k.Contains("mountedking"))    { list.Add(UnitPowerType.BattleCry); }
        else if (k.Contains("highpriest"))     { list.Add(UnitPowerType.HealAura); }
        else if (k.Contains("priest"))         { list.Add(UnitPowerType.HealAura); }
        else if (k.Contains("paladin"))        { list.Add(UnitPowerType.Blessing); }
        else if (k.Contains("commander"))      { list.Add(UnitPowerType.BattleCry); list.Add(UnitPowerType.Rally); list.Add(UnitPowerType.ChainLightning); }
        else if (k.Contains("mage") || k.Contains("wizard")) { list.Add(UnitPowerType.FrostTouch); list.Add(UnitPowerType.ChainLightning); }
        else if (k.Contains("king"))           { list.Add(UnitPowerType.BattleCry); }
        else if (k.Contains("halberd"))        { list.Add(UnitPowerType.Brace); list.Add(UnitPowerType.Sweep); }
        else if (k.Contains("spear"))          { list.Add(UnitPowerType.Brace); }
        else if (k.Contains("heavyinfantry") || k.Contains("knight")) { list.Add(UnitPowerType.ShieldWall); }
        else if (k.Contains("heavyswordman") || k.Contains("heavyswordsman")) { list.Add(UnitPowerType.ShieldWall); }
        else if (k.Contains("swordman") || k.Contains("swordsman")) { list.Add(UnitPowerType.Sweep); }
        else if (k.Contains("crossbow"))       { list.Add(UnitPowerType.Volley); }
        else if (k.Contains("archer"))         { list.Add(UnitPowerType.Volley); }
        else if (k.Contains("scout"))          { list.Add(UnitPowerType.Sweep); }
        else if (k.Contains("lightinfantry"))  { list.Add(UnitPowerType.Rally); }
        return list;
    }

    public static bool IsCavalry(PeasantUnitController u)
    {
        if (u == null) return false;
        string k = NameKey(u);
        return k.Contains("cavalry") || k.Contains("mounted") || k.Contains("horse");
    }

    private static bool IsAuthority
    {
        get
        {
            NetworkBattleBridge nb = NetworkBattleBridge.Instance;
            return nb == null || !nb.IsMultiplayer || Photon.Pun.PhotonNetwork.IsMasterClient;
        }
    }

    private static bool MatchRunning
    {
        get { return MatchReadyScreen.Instance == null || MatchReadyScreen.IsMatchStarted; }
    }

    // ------------------------------------------------------------------ hooks from PeasantUnitController

    /// <summary>Called when this unit lands (melee) or releases (ranged) an attack.</summary>
    public float ModifyOutgoingDamage(float damage, Transform target)
    {
        if (!Enabled || unit == null) return damage;
        float t = Time.time;
        PeasantUnitController victim = target != null ? target.GetComponentInParent<PeasantUnitController>() : null;

        if (Has(UnitPowerType.Charge) && t - lastAttackTime >= chargeRechargeTime)
        {
            damage *= chargeDamageMultiplier;
            Vector3 at = target != null ? target.position : unit.transform.position;
            UnitPowerFx.Ring(at, 1.8f, ChargeColor, 0.5f);
            UnitPowerFx.Play("charge_hit", at);
            UnitPowerFx.Play("charge_text", at);
            KoSAudio.Play("stone_impact", at, 0.6f);
        }

        if (Has(UnitPowerType.Brace) && IsCavalry(victim))
        {
            damage *= braceDamageVsCavalry;
            UnitPowerFx.Play("brace_hit", victim.transform.position);
        }

        if (Has(UnitPowerType.SiegeCrew) && crewed)
            damage *= crewDamageBonus;

        lastAttackTime = t;
        return damage;
    }

    /// <summary>Called on the victim before damage is applied.</summary>
    public float ModifyIncomingDamage(float amount, PeasantUnitController attacker)
    {
        if (!Enabled || unit == null) return amount;
        float t = Time.time;

        if (Has(UnitPowerType.Brace) && IsCavalry(attacker))
            amount *= braceDamageTakenFromCavalry;

        if (Has(UnitPowerType.ShieldWall))
        {
            if (shieldActiveUntil <= t && t >= shieldReadyTime && attacker != null)
            {
                shieldActiveUntil = t + shieldDuration;
                shieldReadyTime = t + shieldCooldown;
                UnitBuffReceiver.Get(unit).Apply("shieldwall", BuffKind.Speed, shieldMoveSpeed, shieldDuration);
                UnitPowerFx.Ring(unit.transform.position, 1.1f, ShieldColor, shieldDuration, unit.transform, false, 0.16f);
                UnitPowerFx.Ring(unit.transform.position, 1.6f, ShieldColor, 0.45f);
                UnitPowerFx.Play("shield_up", unit.transform.position, unit.transform);
                UnitPowerFx.Play("shield_hold", unit.transform.position, unit.transform);
                KoSAudio.Play("shield_up", unit.transform.position, 0.7f);
            }
            if (shieldActiveUntil > t)
            {
                bool ranged = attacker == null || attacker.IsArcher;
                amount *= ranged ? shieldRangedDamageTaken : shieldMeleeDamageTaken;
                if (t >= nextBlockFxTime)
                {
                    nextBlockFxTime = t + 0.35f;
                    UnitPowerFx.Play("shield_block", unit.transform.position);
                }
            }
        }
        return amount;
    }

    /// <summary>Called after this unit's hit landed on a victim (melee and arrows).</summary>
    public void OnDealtDamage(PeasantUnitController victim, float amount)
    {
        if (!Enabled || unit == null || victim == null || inProc) return;
        inProc = true;
        try
        {
            Vector3 vPos = victim.transform.position;

            if (Has(UnitPowerType.Volley) && unit.IsArcher)
            {
                volleyCounter++;
                if (volleyCounter >= Mathf.Max(1, volleyEveryNthHit))
                {
                    volleyCounter = 0;
                    DoPierce(victim, amount * volleyPierceDamage);
                }
            }

            if (Has(UnitPowerType.Sweep) && !unit.IsArcher)
            {
                PeasantUnitController other = NearestEnemy(vPos, sweepRadius, victim);
                if (other != null)
                {
                    other.TakeDamage(amount * sweepDamage, unit);
                    UnitPowerFx.Ring(vPos, sweepRadius * 0.8f, new Color(1f, 0.95f, 0.85f), 0.3f, null, true, 0.08f);
                    UnitPowerFx.Play("sweep", unit.transform.position);
                }
            }

            if (Has(UnitPowerType.FrostTouch) && !victim.IsDead && !victim.IsSlowed && !victim.IsStationary)
            {
                victim.ApplySlow(frostSlow, frostDuration);
                UnitPowerFx.Ring(vPos, 0.9f, FrostColor, frostDuration, victim.transform, false, 0.1f);
                UnitPowerFx.Play("frost_hit", vPos);
                UnitPowerFx.Play("frost_text", vPos);
            }

            if (Has(UnitPowerType.ChainLightning))
            {
                chainCounter++;
                if (chainCounter >= Mathf.Max(1, chainEveryNthHit))
                {
                    chainCounter = 0;
                    DoChain(victim, amount * chainDamage, zapRanged ? CastPoint() : (Vector3?)null);
                }
            }
        }
        finally { inProc = false; }
    }

    // ------------------------------------------------------------------ per-frame auras

    private void Update()
    {
        if (!Enabled || unit == null || unit.IsDead || !MatchRunning || !IsAuthority) return;
        float t = Time.time;

        if (t >= nextFastTick)
        {
            nextFastTick = t + 0.25f;
            FastTick(t);
        }
        if (t >= nextSlowTick)
        {
            nextSlowTick = t + 1f;
            SlowTick(t);
        }
    }

    private void FastTick(float t)
    {
        // Mage: zap the nearest enemy from long range (melee hits still chain as before)
        if (zapRanged && !zapping && Has(UnitPowerType.ChainLightning) && t >= nextZapTime)
        {
            PeasantUnitController tgt = NearestEnemy(unit.transform.position, zapRange, null);
            if (tgt != null && (tgt.transform.position - unit.transform.position).magnitude > unit.AttackRange + 1.5f)
            {
                nextZapTime = t + zapInterval;
                StartCoroutine(ZapRoutine(tgt));
            }
        }

        // Charge: run faster while the charge is ready
        if (Has(UnitPowerType.Charge))
        {
            bool ready = t - lastAttackTime >= chargeRechargeTime;
            if (ready && unit.IsRunning)
            {
                UnitBuffReceiver.Get(unit).Apply("charge", BuffKind.Speed, chargeRunSpeedBonus, 0.4f);
                if (t >= nextDustTime)
                {
                    nextDustTime = t + 0.5f;
                    UnitPowerFx.Play("charge_dust", unit.transform.position);
                }
            }
        }

        // Rally: friends around move faster
        if (Has(UnitPowerType.Rally))
        {
            Gather(unit.transform.position, rallyRadius, unit.TeamId, true);
            for (int i = 0; i < s_units.Count; i++)
            {
                if (s_units[i].IsMachine) continue;
                UnitBuffReceiver.Get(s_units[i]).Apply("rally", BuffKind.Speed, rallySpeed, 0.5f);
            }
            if (unit.IsRunning && s_units.Count > 1 && t >= nextRallyFxTime)
            {
                nextRallyFxTime = t + 2.5f;
                UnitPowerFx.Play("rally", unit.transform.position, unit.transform);
            }
        }

        // Overrun: knock smaller enemies aside while riding through
        if (Has(UnitPowerType.Overrun) && unit.IsRunning)
        {
            Gather(unit.transform.position, overrunRadius, unit.TeamId, false);
            for (int i = 0; i < s_units.Count; i++)
            {
                PeasantUnitController e = s_units[i];
                if (e.IsMachine || IsCavalry(e)) continue;
                int id = e.GetInstanceID();
                if (overrunCooldowns.TryGetValue(id, out float until) && until > t) continue;
                overrunCooldowns[id] = t + overrunPerVictimCooldown;

                Vector3 away = e.transform.position - unit.transform.position;
                away.y = 0f;
                Vector3 side = Vector3.Cross(Vector3.up, unit.transform.forward);
                if (Vector3.Dot(side, away) < 0f) side = -side;
                StartCoroutine(PushRoutine(e, (side + unit.transform.forward * 0.5f).normalized * overrunPush));

                inProc = true;
                try { e.TakeDamage(unit.EffectiveAttackDamage * overrunDamage, unit); }
                finally { inProc = false; }
                UnitPowerFx.Ring(e.transform.position, 0.8f, ChargeColor, 0.3f, null, true, 0.08f);
                UnitPowerFx.Play("overrun_hit", e.transform.position);
            }
        }
    }

    private void SlowTick(float t)
    {
        Vector3 pos = unit.transform.position;

        if (Has(UnitPowerType.HealAura))
        {
            float heal = healPerSecond * unit.PowerMultiplier;
            bool healedAny = false;
            Gather(pos, healRadius, unit.TeamId, true);
            for (int i = 0; i < s_units.Count; i++)
            {
                PeasantUnitController f = s_units[i];
                if (f.IsMachine || f.CurrentHealth >= f.MaxHealth - 0.01f) continue;
                f.Heal(f == unit ? heal * 0.5f : heal);
                UnitPowerFx.Ring(f.transform.position, 0.6f, HealColor, 0.5f, f.transform, true, 0.07f);
                UnitPowerFx.Play("heal_target", f.transform.position, f.transform);
                healedAny = true;
            }
            if (healedAny)
            {
                UnitPowerFx.Ring(pos, healRadius, HealColor, 0.8f, null, true, 0.1f);
                UnitPowerFx.Play("heal_pulse", pos, unit.transform);
            }
        }

        if (Has(UnitPowerType.Blessing) && t >= nextBlessingTime)
        {
            Gather(pos, blessingRadius, unit.TeamId, true);
            if (s_units.Count > 1 || EnemyNear(pos, unit.DetectionRange))
            {
                nextBlessingTime = t + blessingInterval;
                for (int i = 0; i < s_units.Count; i++)
                {
                    UnitBuffReceiver.Get(s_units[i]).Apply("blessing", BuffKind.Damage, blessingDamage, blessingDuration);
                    UnitPowerFx.Ring(s_units[i].transform.position, 0.7f, BlessColor, blessingDuration, s_units[i].transform, false, 0.06f);
                    if (s_units[i] != unit) UnitPowerFx.Play("bless_target", s_units[i].transform.position, s_units[i].transform);
                }
                UnitPowerFx.Play("bless_aura", pos, unit.transform);
                UnitPowerFx.Ring(pos, blessingRadius, BlessColor, 0.8f, null, true, 0.12f);
                KoSAudio.Play("shield_up", pos, 0.5f);
            }
        }

        if (Has(UnitPowerType.BattleCry) && t >= nextBattleCryTime && EnemyNear(pos, Mathf.Max(7f, unit.DetectionRange)))
        {
            nextBattleCryTime = t + battleCryInterval;
            Gather(pos, battleCryRadius, unit.TeamId, true);
            for (int i = 0; i < s_units.Count; i++)
            {
                UnitBuffReceiver r = UnitBuffReceiver.Get(s_units[i]);
                r.Apply("battlecry", BuffKind.Damage, battleCryDamage, battleCryDuration);
                if (!s_units[i].IsMachine) r.Apply("battlecry", BuffKind.Speed, battleCrySpeed, battleCryDuration);
                if (s_units[i] != unit) UnitPowerFx.Play("battlecry_target", s_units[i].transform.position);
            }
            UnitPowerFx.Play("battlecry", pos);
            UnitPowerFx.Play("battlecry_text", pos);
            UnitPowerFx.Ring(pos, battleCryRadius, CryColor, 1f, null, true, 0.18f);
            UnitPowerFx.Ring(pos, battleCryRadius * 0.6f, CryColor, 0.8f, null, true, 0.12f);
            KoSAudio.Play("banner_gong", pos, 0.45f);
        }

        if (Has(UnitPowerType.SiegeCrew))
        {
            bool wasCrewed = crewed;
            crewed = false;
            Gather(pos, crewRadius, unit.TeamId, false /*exclude self*/ );
            for (int i = 0; i < s_units.Count; i++)
                if (!s_units[i].IsMachine) { crewed = true; break; }

            if (crewed)
            {
                if (unit.CurrentHealth < unit.MaxHealth - 0.01f)
                {
                    unit.Heal(unit.MaxHealth * crewRepairPercentPerSecond);
                    UnitPowerFx.Ring(pos, 1.6f, CrewColor, 0.5f, null, true, 0.08f);
                    UnitPowerFx.Play("crew_repair", pos);
                }
                else if (!wasCrewed)
                {
                    UnitPowerFx.Ring(pos, 1.8f, CrewColor, 0.6f, null, true, 0.1f);
                }
            }
        }
    }

    // ------------------------------------------------------------------ power actions

    private bool zapping;
    private Transform staff;
    private bool staffSearched;

    /// <summary>Top of the staff (or a spot above the head) where lightning should leave the caster.</summary>
    private Vector3 CastPoint()
    {
        if (!staffSearched)
        {
            staffSearched = true;
            foreach (Transform c in unit.GetComponentsInChildren<Transform>(false))
            {
                string n = c.name.ToLowerInvariant();
                if ((n.StartsWith("w_staff") || n.Contains("wand")) && c.GetComponentInChildren<Renderer>() != null) { staff = c; break; }
            }
        }
        if (staff != null)
        {
            Renderer r = staff.GetComponentInChildren<Renderer>();
            if (r != null) return r.bounds.center + Vector3.up * r.bounds.extents.y;
        }
        return unit.transform.position + Vector3.up * 1.6f + unit.transform.forward * 0.4f;
    }

    private IEnumerator ZapRoutine(PeasantUnitController tgt)
    {
        zapping = true;
        NavMeshAgent ag = unit.Agent;
        Animator anim = unit.GetComponentInChildren<Animator>();

        // Freeze the unit completely: its controller (movement, run animation, melee) is switched off while casting.
        unit.enabled = false;
        if (ag != null && ag.enabled && ag.isOnNavMesh) { ag.isStopped = true; ag.velocity = Vector3.zero; }
        if (anim != null)
        {
            anim.SetBool(unit.RunningBoolName, false);
            anim.ResetTrigger(unit.AttackTriggerName);
            anim.SetTrigger(unit.AttackTriggerName);
        }
        NetworkBattleBridge nbNet = NetworkBattleBridge.Instance;
        if (nbNet != null && nbNet.IsMultiplayer) nbNet.BroadcastPowerAnim(unit);
        UnitPowerFx.Play("lightning_charge", unit.transform.position, unit.transform);
        KoSAudio.Play("trap_snap", unit.transform.position, 0.35f);

        // Plant, turn to the target and charge the staff
        float end = Time.time + zapWindup;
        while (Time.time < end && unit != null && !unit.IsDead)
        {
            if (tgt != null)
            {
                Vector3 d = tgt.transform.position - unit.transform.position; d.y = 0f;
                if (d.sqrMagnitude > 0.01f)
                    unit.transform.rotation = Quaternion.RotateTowards(unit.transform.rotation, Quaternion.LookRotation(d), 720f * Time.deltaTime);
            }
            if (ag != null && ag.enabled && ag.isOnNavMesh) ag.velocity = Vector3.zero;
            yield return null;
        }

        // Strike
        if (unit != null && !unit.IsDead && tgt != null && !tgt.IsDead)
        {
            float dmg = unit.EffectiveAttackDamage * zapDamage;
            inProc = true;
            try { tgt.TakeDamage(dmg, unit); }
            finally { inProc = false; }
            DoChain(tgt, dmg * chainDamage, CastPoint());
        }

        // Short recovery so the cast animation finishes before the unit moves again
        end = Time.time + zapRecovery;
        while (Time.time < end && unit != null && !unit.IsDead) yield return null;

        if (unit != null && !unit.IsDead)
        {
            unit.enabled = true;
            if (ag != null && ag.enabled && ag.isOnNavMesh) ag.isStopped = false;
        }
        zapping = false;
    }

    private void DoPierce(PeasantUnitController victim, float damage)
    {
        Vector3 from = unit.transform.position;
        Vector3 to = victim.transform.position;
        Vector3 dir = to - from; dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f) return;
        dir.Normalize();
        Vector3 end = to + dir * volleyPierceLength;

        Gather(to + dir * (volleyPierceLength * 0.5f), volleyPierceLength * 0.5f + volleyPierceWidth, unit.TeamId, false);
        int hits = 0;
        for (int i = 0; i < s_units.Count && hits < 3; i++)
        {
            PeasantUnitController e = s_units[i];
            if (e == victim) continue;
            Vector3 rel = e.transform.position - to; rel.y = 0f;
            float along = Vector3.Dot(rel, dir);
            if (along < 0f || along > volleyPierceLength) continue;
            if ((rel - dir * along).magnitude > volleyPierceWidth) continue;
            e.TakeDamage(damage, unit);
            UnitPowerFx.Play("volley_hit", e.transform.position);
            hits++;
        }
        UnitPowerFx.Streak(to + Vector3.up, end + Vector3.up, new Color(1f, 0.95f, 0.7f), 0.3f);
    }

    private void DoChain(PeasantUnitController first, float damage, Vector3? origin = null)
    {
        Vector3 src = origin ?? (unit.transform.position + Vector3.up * 1.6f);
        PeasantUnitController current = first;
        s_seen.Clear();
        s_seen.Add(first);

        // Opening strike from the caster's staff into the first target
        UnitPowerFx.Bolt(src, first.transform.position + Vector3.up * 1.0f, LightningColor, 0.7f);
        UnitPowerFx.Ring(first.transform.position, 1.0f, LightningColor, 0.35f, null, true, 0.14f);
        UnitPowerFx.Play("lightning_hit", first.transform.position);
        UnitPowerFx.Play("lightning_shock", first.transform.position, first.transform);
        UnitPowerFx.Play("lightning_hit", src);

        for (int j = 0; j < chainJumps; j++)
        {
            PeasantUnitController next = NearestEnemy(current.transform.position, chainJumpRadius, null, s_seen);
            if (next == null) break;
            s_seen.Add(next);
            UnitPowerFx.Bolt(current.transform.position + Vector3.up * 1.0f, next.transform.position + Vector3.up * 1.0f, LightningColor, 0.7f + 0.08f * j);
            UnitPowerFx.Ring(next.transform.position, 1.0f, LightningColor, 0.35f, null, true, 0.14f);
            UnitPowerFx.Play("lightning_hit", next.transform.position);
            UnitPowerFx.Play("lightning_shock", next.transform.position, next.transform);
            next.TakeDamage(damage, unit);
            current = next;
        }
        KoSAudio.Play("trap_snap", first.transform.position, 0.6f);
    }

    private IEnumerator PushRoutine(PeasantUnitController e, Vector3 offset)
    {
        NavMeshAgent a = e != null ? e.GetComponent<NavMeshAgent>() : null;
        const float dur = 0.2f;
        float elapsed = 0f;
        while (elapsed < dur && e != null && !e.IsDead)
        {
            float dt = Time.deltaTime;
            elapsed += dt;
            Vector3 step = offset * (dt / dur);
            if (a != null && a.enabled && a.isOnNavMesh) a.Move(step);
            yield return null;
        }
    }

    // ------------------------------------------------------------------ queries

    /// <summary>Fills s_units with living units of a team (sameTeam) or its enemies (!sameTeam) inside a radius.</summary>
    private void Gather(Vector3 center, float radius, int team, bool sameTeam)
    {
        s_units.Clear();
        int n = Physics.OverlapSphereNonAlloc(center, radius, s_hits, ~0, QueryTriggerInteraction.Collide);
        s_seen.Clear();
        for (int i = 0; i < n; i++)
        {
            PeasantUnitController u = s_hits[i].GetComponentInParent<PeasantUnitController>();
            if (u == null || u.IsDead || !s_seen.Add(u)) continue;
            if ((u.TeamId == team) != sameTeam) continue;
            Vector3 d = u.transform.position - center; d.y = 0f;
            if (d.sqrMagnitude > radius * radius) continue;
            s_units.Add(u);
        }
        s_seen.Clear();
    }

    private PeasantUnitController NearestEnemy(Vector3 center, float radius, PeasantUnitController exclude, HashSet<PeasantUnitController> excludeSet = null)
    {
        // Copy the exclude set because Gather() reuses s_seen.
        List<PeasantUnitController> skip = null;
        if (excludeSet != null) skip = new List<PeasantUnitController>(excludeSet);

        Gather(center, radius, unit.TeamId, false);
        PeasantUnitController best = null;
        float bestSq = float.MaxValue;
        for (int i = 0; i < s_units.Count; i++)
        {
            PeasantUnitController u = s_units[i];
            if (u == exclude || (skip != null && skip.Contains(u))) continue;
            float sq = (u.transform.position - center).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = u; }
        }

        if (excludeSet != null) { excludeSet.Clear(); for (int i = 0; i < skip.Count; i++) excludeSet.Add(skip[i]); }
        return best;
    }

    private bool EnemyNear(Vector3 center, float radius)
    {
        int n = Physics.OverlapSphereNonAlloc(center, radius, s_hits, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < n; i++)
        {
            PeasantUnitController u = s_hits[i].GetComponentInParent<PeasantUnitController>();
            if (u != null && !u.IsDead && u.TeamId != unit.TeamId) return true;
        }
        return false;
    }
}

public enum BuffKind { Speed, Damage }

/// <summary>
/// Holds timed speed / damage buffs and poison on any unit (added on demand),
/// and pushes the combined result into PeasantUnitController.
/// Buffs of the same kind don't stack: the strongest boost and the strongest slow apply.
/// </summary>
[DisallowMultipleComponent]
public class UnitBuffReceiver : MonoBehaviour
{
    private class Entry { public BuffKind kind; public float factor; public float until; }

    private PeasantUnitController unit;
    private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
    private readonly List<string> expired = new List<string>();

    private float poisonPerTick;
    private int poisonTicksLeft;
    private float nextPoisonTick;

    public static UnitBuffReceiver Get(PeasantUnitController u)
    {
        UnitBuffReceiver r = u.GetComponent<UnitBuffReceiver>();
        if (r == null) r = u.gameObject.AddComponent<UnitBuffReceiver>();
        r.unit = u;
        return r;
    }

    public void Apply(string key, BuffKind kind, float factor, float duration)
    {
        string k = key + (kind == BuffKind.Speed ? "#s" : "#d");
        float until = Time.time + duration;
        if (entries.TryGetValue(k, out Entry e))
        {
            e.factor = factor;
            e.until = Mathf.Max(e.until, until);
        }
        else
        {
            entries[k] = new Entry { kind = kind, factor = factor, until = until };
        }
        Recalculate();
    }

    /// <summary>Poison refreshes rather than stacks; the stronger tick wins.</summary>
    public void ApplyPoison(float damagePerTick, int ticks)
    {
        if (damagePerTick <= 0f || ticks <= 0) return;
        bool fresh = poisonTicksLeft <= 0;
        poisonPerTick = Mathf.Max(fresh ? 0f : poisonPerTick, damagePerTick);
        poisonTicksLeft = Mathf.Max(poisonTicksLeft, ticks);
        if (fresh)
        {
            nextPoisonTick = Time.time + 1f;
            UnitPowerFx.Ring(transform.position, 0.8f, UnitPowers.PoisonColor, ticks, transform, false, 0.08f);
            UnitPowerFx.Play("poison_apply", transform.position, transform);
            UnitPowerFx.Play("poison_text", transform.position);
        }
    }

    private void Update()
    {
        if (unit == null) { unit = GetComponent<PeasantUnitController>(); if (unit == null) return; }
        if (unit.IsDead) { enabled = false; return; }
        float t = Time.time;

        if (entries.Count > 0)
        {
            expired.Clear();
            foreach (var kv in entries) if (kv.Value.until <= t) expired.Add(kv.Key);
            if (expired.Count > 0)
            {
                for (int i = 0; i < expired.Count; i++) entries.Remove(expired[i]);
                Recalculate();
            }
        }

        if (poisonTicksLeft > 0 && t >= nextPoisonTick)
        {
            nextPoisonTick = t + 1f;
            poisonTicksLeft--;
            unit.TakeTickDamage(poisonPerTick, null);
            UnitPowerFx.Ring(transform.position, 0.5f, UnitPowers.PoisonColor, 0.4f, transform, true, 0.06f);
        }
    }

    private void Recalculate()
    {
        float speedUp = 1f, speedDown = 1f, dmgUp = 1f, dmgDown = 1f;
        foreach (var kv in entries)
        {
            Entry e = kv.Value;
            if (e.kind == BuffKind.Speed)
            {
                if (e.factor > speedUp) speedUp = e.factor;
                if (e.factor < speedDown) speedDown = e.factor;
            }
            else
            {
                if (e.factor > dmgUp) dmgUp = e.factor;
                if (e.factor < dmgDown) dmgDown = e.factor;
            }
        }
        unit.SetSpeedBuff(speedUp * speedDown);
        unit.SetDamageBuff(dmgUp * dmgDown);
    }
}

/// <summary>
/// Tiny code-only visuals for unit powers: ground rings (expanding or following a unit),
/// lightning bolts and arrow streaks. Uses the same Sprites/Default material as KoSSoftFx.
/// </summary>
public static class UnitPowerFx
{
    private static Material s_mat;
    private static Material Mat
    {
        get
        {
            if (s_mat == null)
            {
                Shader sh = Shader.Find("Sprites/Default");
                if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Unlit/Color");
                s_mat = new Material(sh) { name = "KoS_UnitPowerFx" };
            }
            return s_mat;
        }
    }

    /// <summary>Master switch for the visuals (gameplay still runs when off).</summary>
    public static bool Enabled = true;

    private static readonly Dictionary<string, float> s_lastPlay = new Dictionary<string, float>();

    /// <summary>
    /// Plays the particle prefab registered for this key in UnitPowerFxLibrary (JMO / Polygon FX).
    /// Returns false if no prefab is set up, so callers can keep a simple ring as fallback.
    /// </summary>
    // Multiplayer: only the host runs powers, so only the host spawns effects locally and tells the guest to mirror them.
    private static bool LocalAllowed
    {
        get
        {
            NetworkBattleBridge nb = NetworkBattleBridge.Instance;
            return nb == null || !nb.IsMultiplayer || nb.IsHostAuthority;
        }
    }

    private static PeasantUnitController UnitOf(Transform t)
    {
        return t != null ? t.GetComponentInParent<PeasantUnitController>() : null;
    }

    public static bool Play(string key, Vector3 pos, Transform follow = null)
    {
        if (!Enabled) return false;
        if (!LocalAllowed) return true;
        bool spawned;
        bool ok = PlayCore(key, pos, follow, out spawned);
        if (spawned)
        {
            NetworkBattleBridge nb = NetworkBattleBridge.Instance;
            if (nb != null && nb.IsMultiplayer) nb.BroadcastPowerFxPlay(key, pos, UnitOf(follow));
        }
        return ok;
    }

    /// <summary>Called on the guest when the host sends an effect.</summary>
    public static void PlayRemote(string key, Vector3 pos, Transform follow)
    {
        if (!Enabled) return;
        bool spawned;
        PlayCore(key, pos, follow, out spawned);
    }

    private static bool PlayCore(string key, Vector3 pos, Transform follow, out bool spawned)
    {
        spawned = false;
        UnitPowerFxLibrary lib = UnitPowerFxLibrary.Instance;
        if (lib == null) return false;
        UnitPowerFxLibrary.Entry e = lib.Find(key);
        if (e == null) return false;

        float now = Time.time;
        float last;
        if (e.minInterval > 0f && s_lastPlay.TryGetValue(key, out last) && now - last < e.minInterval) return true;
        s_lastPlay[key] = now;
        spawned = true;

        Vector3 at = pos + Vector3.up * e.yOffset;
        GameObject go = Object.Instantiate(e.prefab, at, e.prefab.transform.rotation);
        go.transform.localScale = e.prefab.transform.localScale * e.scale;

        // No dynamic lights from the effects: they flash the ground and units and cost performance on phones.
        // cullingMask = 0 keeps the light from touching anything even if the effect animates it.
        foreach (Light l in go.GetComponentsInChildren<Light>(true))
        {
            l.cullingMask = 0;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            l.enabled = false;
        }
        if (follow != null) go.transform.SetParent(follow, true);
        go.AddComponent<UnitPowerFxLifetime>().Init(e.lifetime);
        return true;
    }

    /// <summary>
    /// The drawn ground rings (line / decal circles). Off by default: the JMO / Polygon particle
    /// effects carry the look on their own. Set true to show the radius circles again (e.g. for tuning).
    /// </summary>
    public static bool RingsEnabled = false;

    private static bool Near(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.05f;
    }

    private static string RingKey(Color c, bool expand)
    {
        if (Near(c, UnitPowers.HealColor))      return "ring_heal";
        if (Near(c, UnitPowers.BlessColor))     return "ring_bless";
        if (Near(c, UnitPowers.CryColor))       return "ring_cry";
        if (Near(c, UnitPowers.FrostColor))     return "ring_frost";
        if (Near(c, UnitPowers.ShieldColor))    return "ring_shield";
        if (Near(c, UnitPowers.ChargeColor))    return "ring_charge";
        if (Near(c, UnitPowers.LightningColor)) return "ring_lightning";
        if (Near(c, UnitPowers.CrewColor))      return "ring_crew";
        return "ring_default";
    }

    /// <summary>Spawns the library's ring prefab for this colour, scaled so its footprint matches the radius.</summary>
    private static bool PlayRing(Vector3 pos, float radius, Color color, float duration, Transform follow, bool expand, out bool spawned)
    {
        spawned = false;
        UnitPowerFxLibrary lib = UnitPowerFxLibrary.Instance;
        if (lib == null) return false;
        string key = RingKey(color, expand);
        UnitPowerFxLibrary.Entry e = lib.Find(key);
        if (e == null) return false;

        float now = Time.time;
        float last;
        if (e.minInterval > 0f && s_lastPlay.TryGetValue(key, out last) && now - last < e.minInterval) return true;
        s_lastPlay[key] = now;
        spawned = true;

        GameObject go = Object.Instantiate(e.prefab, pos + Vector3.up * e.yOffset, e.prefab.transform.rotation);
        go.transform.localScale = e.prefab.transform.localScale * (Mathf.Min(radius, 1.5f) * e.scale);
        foreach (Light l in go.GetComponentsInChildren<Light>(true))
        {
            l.cullingMask = 0;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            l.enabled = false;
        }
        if (follow != null) go.transform.SetParent(follow, true);
        go.AddComponent<UnitPowerFxLifetime>().Init(Mathf.Max(0.4f, duration));
        return true;
    }

    public static void Ring(Vector3 pos, float radius, Color color, float duration, Transform follow = null, bool expand = true, float width = 0.12f)
    {
        if (!Enabled || !LocalAllowed) return;

        // Preferred look: a Hovl magic circle / aura prefab picked by the power's colour, sized to the radius.
        bool spawned;
        bool handled = PlayRing(pos, radius, color, duration, follow, expand, out spawned);
        if (spawned)
        {
            NetworkBattleBridge nb = NetworkBattleBridge.Instance;
            if (nb != null && nb.IsMultiplayer) nb.BroadcastPowerFxRing(pos, radius, color, duration, UnitOf(follow), expand, width);
        }
        if (handled) return;
        RingFallback(pos, radius, color, duration, follow, expand, width);
    }

    public static void RingRemote(Vector3 pos, float radius, Color color, float duration, Transform follow, bool expand, float width)
    {
        if (!Enabled) return;
        bool spawned;
        if (PlayRing(pos, radius, color, duration, follow, expand, out spawned)) return;
        RingFallback(pos, radius, color, duration, follow, expand, width);
    }

    private static void RingFallback(Vector3 pos, float radius, Color color, float duration, Transform follow, bool expand, float width)
    {
        if (!RingsEnabled) return;

        UnitPowerFxLibrary lib = UnitPowerFxLibrary.Instance;
        Texture2D tex = lib != null ? (expand ? lib.pulseTexture : lib.ringTexture) : null;
        if (tex != null)
        {
            UnitPowerDecal.Spawn(pos, radius, color, duration, follow, expand, tex, lib.glowTexture, lib.ringBrightness);
            return;
        }

        GameObject go = new GameObject("PowerFx_Ring");
        go.transform.position = new Vector3(pos.x, pos.y + 0.08f, pos.z);
        LineRenderer lr = go.AddComponent<LineRenderer>();
        Setup(lr, width);
        lr.loop = true;
        lr.useWorldSpace = false;
        UnitPowerFxAnim anim = go.AddComponent<UnitPowerFxAnim>();
        anim.InitRing(lr, radius, color, duration, follow, expand);
    }

    public static void Bolt(Vector3 a, Vector3 b, Color color, float duration)
    {
        if (!Enabled || !LocalAllowed) return;
        NetworkBattleBridge nb = NetworkBattleBridge.Instance;
        if (nb != null && nb.IsMultiplayer) nb.BroadcastPowerFxBolt(a, b, color, duration, true);
        BoltLocal(a, b, color, duration);
    }

    public static void BoltRemote(Vector3 a, Vector3 b, Color color, float duration, bool jagged)
    {
        if (!Enabled) return;
        if (jagged) BoltLocal(a, b, color, duration); else StreakLocal(a, b, color, duration);
    }

    private static void BoltLocal(Vector3 a, Vector3 b, Color color, float duration)
    {
        GameObject go = new GameObject("PowerFx_Bolt");
        LineRenderer core = go.AddComponent<LineRenderer>();
        Setup(core, 0.18f);
        core.useWorldSpace = true;

        GameObject glowGo = new GameObject("Glow");
        glowGo.transform.SetParent(go.transform, false);
        LineRenderer glow = glowGo.AddComponent<LineRenderer>();
        Setup(glow, 1.0f);
        glow.useWorldSpace = true;

        UnitPowerFxAnim anim = go.AddComponent<UnitPowerFxAnim>();
        anim.InitBolt(core, a, b, color, duration, true);
        anim.SetGlow(glow);
    }

    public static void Streak(Vector3 a, Vector3 b, Color color, float duration)
    {
        if (!Enabled || !LocalAllowed) return;
        NetworkBattleBridge nb = NetworkBattleBridge.Instance;
        if (nb != null && nb.IsMultiplayer) nb.BroadcastPowerFxBolt(a, b, color, duration, false);
        StreakLocal(a, b, color, duration);
    }

    private static void StreakLocal(Vector3 a, Vector3 b, Color color, float duration)
    {
        GameObject go = new GameObject("PowerFx_Streak");
        LineRenderer lr = go.AddComponent<LineRenderer>();
        Setup(lr, 0.1f);
        lr.useWorldSpace = true;
        go.AddComponent<UnitPowerFxAnim>().InitBolt(lr, a, b, color, duration, false);
    }

    private static void Setup(LineRenderer lr, float width)
    {
        lr.sharedMaterial = Mat;
        lr.widthMultiplier = width;
        lr.numCapVertices = 2;
        lr.numCornerVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.textureMode = LineTextureMode.Stretch;
    }
}

/// <summary>Animates and cleans up one UnitPowerFx line.</summary>
public class UnitPowerFxAnim : MonoBehaviour
{
    private const int RingSegments = 40;
    private const int BoltPoints = 12;
    private LineRenderer glow;
    private float nextJitter;
    private readonly Vector3[] boltPts = new Vector3[BoltPoints];

    private LineRenderer lr;
    private Color color;
    private float duration, start, radius;
    private Transform follow;
    private bool expand, isRing, jagged;
    private Vector3 a, b;
    private readonly Vector3[] pts = new Vector3[RingSegments];

    public void InitRing(LineRenderer l, float r, Color c, float d, Transform f, bool ex)
    {
        lr = l; radius = r; color = c; duration = Mathf.Max(0.05f, d); follow = f; expand = ex; isRing = true;
        start = Time.time;
        lr.positionCount = RingSegments;
        Tick();
    }

    public void InitBolt(LineRenderer l, Vector3 from, Vector3 to, Color c, float d, bool jag)
    {
        lr = l; a = from; b = to; color = c; duration = Mathf.Max(0.05f, d); jagged = jag; isRing = false;
        start = Time.time;
        lr.positionCount = jag ? BoltPoints : 2;
        Tick();
    }

    public void SetGlow(LineRenderer g)
    {
        glow = g;
        glow.positionCount = BoltPoints;
        nextJitter = 0f;
        Tick();
    }

    private void LateUpdate() { Tick(); }

    private void Tick()
    {
        float k = (Time.time - start) / duration;
        if (k >= 1f || (isRing && follow == null && followWasSet)) { Destroy(gameObject); return; }

        if (isRing)
        {
            if (follow != null)
            {
                Vector3 p = follow.position;
                transform.position = new Vector3(p.x, p.y + 0.08f, p.z);
                followWasSet = true;
            }
            float r = expand ? Mathf.Lerp(radius * 0.35f, radius, 1f - (1f - k) * (1f - k)) : radius * (1f + 0.04f * Mathf.Sin(Time.time * 8f));
            for (int i = 0; i < RingSegments; i++)
            {
                float ang = i * Mathf.PI * 2f / RingSegments;
                pts[i] = new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
            }
            lr.SetPositions(pts);
            float alpha = expand ? (1f - k) : Mathf.Min(1f, (1f - k) * 4f) * 0.8f;
            Color c = color; c.a = alpha;
            lr.startColor = c; lr.endColor = c;
        }
        else
        {
            if (jagged)
            {
                // Re-zig-zag a few times per second so the bolt crackles instead of wobbling every frame.
                if (Time.time >= nextJitter)
                {
                    nextJitter = Time.time + 0.04f;
                    Vector3 side = Vector3.Cross((b - a).normalized, Vector3.up);
                    float amp = Mathf.Clamp((b - a).magnitude * 0.12f, 0.15f, 0.55f);
                    for (int i = 0; i < BoltPoints; i++)
                    {
                        float f = i / (float)(BoltPoints - 1);
                        Vector3 p = Vector3.Lerp(a, b, f);
                        if (i > 0 && i < BoltPoints - 1)
                        {
                            float taper = Mathf.Sin(f * Mathf.PI); // calm at both ends, wild in the middle
                            p += side * Random.Range(-amp, amp) * taper + Vector3.up * Random.Range(-amp, amp) * 0.6f * taper;
                        }
                        boltPts[i] = p;
                    }
                    lr.SetPositions(boltPts);
                    if (glow != null) glow.SetPositions(boltPts);
                }
                float fade = 1f - k * k;
                Color core = Color.Lerp(Color.white, color, 0.25f); core.a = fade;
                lr.startColor = core; lr.endColor = core;
                lr.widthMultiplier = 0.18f * (0.6f + 0.4f * Random.value);
                if (glow != null)
                {
                    Color g = color; g.a = 0.45f * fade;
                    glow.startColor = g; glow.endColor = g;
                    glow.widthMultiplier = 1.0f * (0.75f + 0.25f * Random.value);
                }
                return;
            }
            else
            {
                lr.SetPosition(0, a);
                lr.SetPosition(1, b);
            }
            Color c = color; c.a = 1f - k;
            lr.startColor = c;
            c.a *= jagged ? 1f : 0.2f;
            lr.endColor = c;
        }
    }

    private bool followWasSet;
}

/// <summary>Stops looping particles near the end of their lifetime, then removes the effect.</summary>
public class UnitPowerFxLifetime : MonoBehaviour
{
    private float stopAt, killAt;
    private bool stopped;

    public void Init(float lifetime)
    {
        // Scale particle sizes with the transform so the scale field in the library works.
        foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.stopAction = ParticleSystemStopAction.None;
        }
        stopAt = Time.time + Mathf.Max(0.1f, lifetime - 0.6f);
        killAt = Time.time + lifetime + 0.6f;
    }

    private void Update()
    {
        if (!stopped && Time.time >= stopAt)
        {
            stopped = true;
            foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
                ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
        if (Time.time >= killAt) Destroy(gameObject);
    }
}

/// <summary>
/// A flat textured ground decal used for power rings: a bright ring texture (spins slowly when it
/// follows a unit) over a soft coloured glow. Colour is baked into vertex colours so one shared
/// material per texture is enough (no per-ring material instances).
/// </summary>
public class UnitPowerDecal : MonoBehaviour
{
    private static readonly Dictionary<Texture, Material> s_mats = new Dictionary<Texture, Material>();

    private Mesh ringMesh, glowMesh;
    private Transform ringT, glowT;
    private Color color;
    private float radius, duration, start, brightness, spin;
    private Transform follow;
    private bool expand, followWasSet;
    private readonly Color[] cols = new Color[4];

    public static void Spawn(Vector3 pos, float radius, Color color, float duration, Transform follow, bool expand,
                             Texture2D ringTex, Texture2D glowTex, float brightness)
    {
        GameObject go = new GameObject(expand ? "PowerFx_Pulse" : "PowerFx_Aura");
        go.transform.position = new Vector3(pos.x, pos.y + 0.1f, pos.z);
        UnitPowerDecal d = go.AddComponent<UnitPowerDecal>();
        d.radius = radius; d.color = color; d.duration = Mathf.Max(0.05f, duration);
        d.follow = follow; d.expand = expand; d.brightness = Mathf.Max(0.1f, brightness);
        d.start = Time.time;
        d.spin = expand ? 0f : (Random.value < 0.5f ? -40f : 40f);

        if (glowTex != null) d.glowT = d.MakeQuad(go.transform, "Glow", glowTex, out d.glowMesh, -0.01f);
        d.ringT = d.MakeQuad(go.transform, "Ring", ringTex, out d.ringMesh, 0f);
        d.ringT.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        d.Tick();
    }

    private Transform MakeQuad(Transform parent, string name, Texture tex, out Mesh mesh, float y)
    {
        GameObject q = new GameObject(name);
        q.transform.SetParent(parent, false);
        q.transform.localPosition = new Vector3(0f, y, 0f);
        mesh = new Mesh { name = "PowerDecal" };
        mesh.vertices = new[] { new Vector3(-1, 0, -1), new Vector3(-1, 0, 1), new Vector3(1, 0, 1), new Vector3(1, 0, -1) };
        mesh.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        mesh.RecalculateBounds();
        q.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = q.AddComponent<MeshRenderer>();
        mr.sharedMaterial = MaterialFor(tex);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return q.transform;
    }

    private static Material MaterialFor(Texture tex)
    {
        Material m;
        if (s_mats.TryGetValue(tex, out m) && m != null) return m;
        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        m = new Material(sh) { name = "KoS_PowerDecal_" + tex.name, mainTexture = tex };
        m.renderQueue = 3010;
        s_mats[tex] = m;
        return m;
    }

    private void LateUpdate() { Tick(); }

    private void Tick()
    {
        float k = (Time.time - start) / duration;
        if (k >= 1f || (follow == null && followWasSet)) { Destroy(gameObject); return; }

        if (follow != null)
        {
            Vector3 p = follow.position;
            transform.position = new Vector3(p.x, p.y + 0.1f, p.z);
            followWasSet = true;
        }

        float r, a;
        if (expand)
        {
            float e = 1f - (1f - k) * (1f - k) * (1f - k);   // fast out, slow settle
            r = Mathf.Lerp(radius * 0.25f, radius, e);
            a = k < 0.15f ? k / 0.15f : 1f - Mathf.InverseLerp(0.35f, 1f, k);
        }
        else
        {
            float pop = Mathf.Min(1f, (Time.time - start) / 0.15f);
            r = radius * (0.85f + 0.15f * pop) * (1f + 0.04f * Mathf.Sin(Time.time * 6f));
            a = pop * Mathf.Min(1f, (1f - k) * 4f);
        }

        ringT.localScale = new Vector3(r, 1f, r);
        if (spin != 0f) ringT.Rotate(0f, spin * Time.deltaTime, 0f, Space.Self);
        SetColor(ringMesh, color * brightness, a);

        if (glowT != null)
        {
            glowT.localScale = new Vector3(r * 1.05f, 1f, r * 1.05f);
            SetColor(glowMesh, color, a * 0.35f);
        }
    }

    private void SetColor(Mesh m, Color c, float alpha)
    {
        c.r = Mathf.Clamp01(c.r); c.g = Mathf.Clamp01(c.g); c.b = Mathf.Clamp01(c.b);
        c.a = Mathf.Clamp01(alpha);
        cols[0] = cols[1] = cols[2] = cols[3] = c;
        m.colors = cols;
    }

    private void OnDestroy()
    {
        if (ringMesh != null) Destroy(ringMesh);
        if (glowMesh != null) Destroy(glowMesh);
    }
}
// bust14 fresh
