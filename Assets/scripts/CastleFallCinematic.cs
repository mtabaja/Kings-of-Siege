using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// End-of-match "castle falls" cinematic (about 6.4 s, real time).
///
///  0.00  Final hit: white flash, freeze-frame, lens punch, gong + boom, frozen sparks.
///  0.32  Slow motion (~0.2x, music pitched down). The camera zooms into the castle (same top-down angle).
///        Castle shakes, flashes red, then slowly sinks into the ground with a tilt, hidden by
///        dust, falling rubble, embers and a ground shockwave. Second boom at 0.95 s.
///  4.30  Speed ramps back up; camera zooms back out while the territory border sweeps over the
///        loser's side in the winner's colour.
///  6.10  Letterbox out, hand-off to the Victory/Defeat screen.
///
/// Started by GameManager when a castle is destroyed. Everything is built from code (no prefabs)
/// with pooled quads/cubes, so it is cheap on mid-range Android. Camera framing is computed from
/// the castle and the arena centre only, so it looks the same for the host and the second player.
/// </summary>
public class CastleFallCinematic : MonoBehaviour
{
    /// <summary>Master switch (e.g. for a settings toggle).</summary>
    public static bool Enabled = false;
    public static bool IsPlaying { get; private set; }

    // ---------------- Timeline (real-time seconds) ----------------
    private const float HitStopEnd = 0.32f;   // longer freeze-frame on the final hit
    private const float Boom2Time = 0.95f;
    private const float RedFlashEnd = 1.3f;
    private const float SinkStart = 0.8f;
    private const float SinkEnd = 4.5f;
    private const float RiseStart = 4.3f;
    private const float RiseEnd = 5.9f;
    private const float BorderStart = 4.2f;
    private const float TotalTime = 6.4f;

    private const float Snap2Time = 2.4f;   // third beat: a short real-speed snap

    /// <summary>Time.timeScale over real time, piecewise linear (time, scale) pairs.
    /// Freeze on the hit, slow motion, quick real-speed "snaps" on later impacts, ramp back at the end.</summary>
    public static float[] TimeScaleKeys =
    {
        0f,                 0.02f,
        HitStopEnd,         0.02f,
        HitStopEnd + 0.06f, 0.2f,
        Boom2Time - 0.02f,  0.2f,
        Boom2Time,          1f,     // snap
        Boom2Time + 0.09f,  1f,
        Boom2Time + 0.14f,  0.15f,  // slam back into slow motion
        Snap2Time - 0.02f,  0.2f,
        Snap2Time,          0.9f,   // snap
        Snap2Time + 0.08f,  0.9f,
        Snap2Time + 0.13f,  0.18f,
        4.0f,               0.28f,
        4.9f,               0.55f,
        5.5f,               1f,
        TotalTime,          1f,
    };

    private static float EvalTimeScale(float t)
    {
        var k = TimeScaleKeys;
        if (t <= k[0]) return k[1];
        for (int i = 2; i < k.Length; i += 2)
            if (t <= k[i]) return Mathf.Lerp(k[i - 1], k[i + 1], Mathf.InverseLerp(k[i - 2], k[i], t));
        return k[k.Length - 1];
    }

    // ---------------- Runtime ----------------
    private PeasantObjectiveTarget castle;
    private bool localWon;
    private Camera cam;
    private Transform camT;
    private float fov0, ortho0;
    private Vector3 camPos0;
    private Quaternion camRot0;

    private Vector3 basePos;      // castle footprint centre on the ground
    private float height, radius, orbitDist;
    private Vector3 toField;      // horizontal unit vector from castle toward the arena centre
    private Color winColor;
    private float quality = 1f;

    private Transform castleT;
    private Vector3 castlePos0;
    private Quaternion castleRot0;
    private Vector3 tiltAxis;
    private bool staticBatched;
    private readonly List<Renderer> castleRenderers = new List<Renderer>();
    private readonly List<Color> castleColors = new List<Color>();
    private Material stoneMat;

    private BattleSceneSetup arena;
    private Transform borderWall;
    private Renderer borderWallR;

    private Light flashLight;
    private Canvas overlay;
    private Image flashImg, vignetteImg, barTop, barBottom, impactBg, impactLines;
    private const float ImpactA = 0.05f, ImpactB = 0.11f;

    private CameraSwipeController swipe;
    private CinematicCameraController powerCine;

    private static Material dustMat, emberMat, ringMat, wallMat;
    private static Texture2D dustTex, emberTex, ringTex, wallTex, vignetteTex, impactTex;
    private static MaterialPropertyBlock mpb;
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private enum Kind { Dust, Ember, Ring, Rubble, Smoke, Fireball }

    private class P
    {
        public Kind kind;
        public Transform t;
        public Renderer r;
        public Vector3 vel, axis;
        public float age, life, size0, size1, spin, rot, alpha, seed;
        public Color color;
        public bool resting;
        public bool unscaled;
        public bool trails;      // flying debris leaves a dust trail
        public float trailDist;  // distance travelled since the last trail puff
    }
    private readonly List<P> live = new List<P>();
    private float smokeTimer;
    private float lastReal, baseFixedDt, focusDepth = 20f;
    private float driftSign = 1f;
    private bool smokeOn;
    private Vector3 smokeOrigin;

    // ===================================================================
    public static Coroutine Play(PeasantObjectiveTarget fallenCastle, bool localPlayerWon)
    {
        if (!Enabled || fallenCastle == null || Camera.main == null) return null;
        var go = new GameObject("[CastleFallCinematic]");
        var c = go.AddComponent<CastleFallCinematic>();
        c.castle = fallenCastle;
        c.localWon = localPlayerWon;
        return c.StartCoroutine(c.Run());
    }

    private void OnDestroy()
    {
        if (IsPlaying) { Time.timeScale = 1f; if (baseFixedDt > 0f) Time.fixedDeltaTime = baseFixedDt; KoSAudio.SetMusicIntensity(1f); IsPlaying = false; CleanupFocusPull(); HideHud(false); }
    }

    // ===================================================================
    private IEnumerator Run()
    {
        IsPlaying = true;
        quality = Application.isMobilePlatform ? 0.7f : 1f;
        Setup();
        BuildOverlay();

        KoSAudio.Play2D("final_gong", 1f);
        KoSAudio.Play2D("tower_destroyed", 1f);
        KoSAudio.DuckMusic(0.25f, TotalTime + 0.5f);

        SpawnSparkBurst();
        flashLight.intensity = 9f;

        bool boom2 = false, rubble1 = false, rubble2 = false, dust1 = false, dust2 = false, dust3 = false,
             dust4 = false, ring = false, mound = false, border = false, hidden = false, collapse = false;
        float emberAcc = 0f, rubbleAcc = 0f;

        float t = 0f;
        baseFixedDt = Time.fixedDeltaTime;
        lastReal = Time.realtimeSinceStartup;
        while (t < TotalTime)
        {
            // Real wall-clock time: unscaledDeltaTime can run fast/slow when frame pacing is overridden.
            float now = Time.realtimeSinceStartup;
            float dt = Mathf.Min(now - lastReal, 0.1f);
            lastReal = now;
            t += dt;
            float ts = Mathf.Max(0.01f, EvalTimeScale(t));
            Time.timeScale = ts;
            Time.fixedDeltaTime = baseFixedDt * ts; // keep physics smooth in slow motion
            // Slow-mo audio: music drops in pitch with game speed.
            KoSAudio.SetMusicIntensity(Mathf.Lerp(0.55f, 1f, Mathf.InverseLerp(0.2f, 1f, ts)));

            // ---- one-shot beats ----
            if (!ring && t >= HitStopEnd)
            {
                ring = true; SpawnRing(); SpawnDustRing(10, 0.15f);
                SpawnFireball(); SpawnRubbleBurst(24);
                PlaySlowBoom(0.45f, 1f);   // deep, stretched boom = "time slowed down"
            }
            if (!collapse && t >= SinkStart) { collapse = true; PlayCollapse(); }
            if (!dust1 && t >= 0.85f) { dust1 = true; SpawnDustColumn(7); }
            if (!boom2 && t >= Boom2Time) { boom2 = true; PlaySlowBoom(0.6f, 0.8f); flashLight.intensity = 5f; }
            if (!rubble1 && t >= 1.05f) { rubble1 = true; KoSAudio.Play("rubble", basePos, 1f); }
            if (!dust2 && t >= 1.75f) { dust2 = true; SpawnDustColumn(6); SpawnDustRing(5, 0.35f); }
            if (!rubble2 && t >= Snap2Time) { rubble2 = true; KoSAudio.Play("rubble", basePos, 1f); SpawnRubbleBurst(8); }
            if (!dust3 && t >= 2.65f) { dust3 = true; SpawnDustColumn(6); }
            if (!hidden && t >= 3.0f) { hidden = true; if (staticBatched) SetCastleVisible(false); }
            if (!mound && t >= 3.4f) { mound = true; SpawnRubbleMound(); }
            if (!dust4 && t >= 3.6f) { dust4 = true; SpawnDustRing(8, 0.5f); smokeOn = true; }
            if (!border && t >= BorderStart) { border = true; StartBorderSweep(); }

            // ---- continuous spawners ----
            if (t > HitStopEnd && t < TotalTime - 0.4f)
            {
                emberAcc += dt * 18f * quality;
                while (emberAcc >= 1f) { emberAcc -= 1f; SpawnEmber(false); }
            }
            if (t > 0.7f && t < 3.5f)
            {
                rubbleAcc += dt * 6f * quality;
                while (rubbleAcc >= 1f) { rubbleAcc -= 1f; SpawnFallingRubble(); }
            }

            UpdateCastle(t);
            UpdateCamera(t);
            UpdateOverlay(t);
            UpdateBorderWall(t);
            UpdateFocusPull(t);
            if (flashLight != null) flashLight.intensity = Mathf.MoveTowards(flashLight.intensity, 0f, dt * 12f);

            yield return null;
        }

        Time.timeScale = 1f;
        Time.fixedDeltaTime = baseFixedDt;
        KoSAudio.SetMusicIntensity(1f);
        CleanupFocusPull();
        HideHud(false);
        if (overlay != null) Destroy(overlay.gameObject);
        if (flashLight != null) Destroy(flashLight.gameObject);
        if (borderWall != null) Destroy(borderWall.gameObject);
        if (powerCine != null) powerCine.enabled = true;
        IsPlaying = false;
    }

    // ===================================================================
    private void Setup()
    {
        cam = Camera.main;
        camT = cam.transform;
        fov0 = cam.fieldOfView;
        ortho0 = cam.orthographicSize;
        camPos0 = camT.position;
        camRot0 = camT.rotation;

        swipe = CameraSwipeController.Instance;
        if (swipe != null) swipe.IsCinematicOverride = true;
        CameraSwipeController.SuppressSwipe = true;
        powerCine = CinematicCameraController.Instance;
        if (powerCine != null && powerCine.enabled) powerCine.enabled = false; else powerCine = null;

        castleT = castle.transform;
        castlePos0 = castleT.position;
        castleRot0 = castleT.rotation;

        // Visible castle meshes only (skip health bars, UI, particles, explosion fx).
        Bounds b = new Bounds(castlePos0, Vector3.zero);
        bool any = false;
        Transform fx = castle.effectExplosion != null ? castle.effectExplosion.transform : null;
        foreach (var r in castle.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (r.GetComponentInParent<Canvas>() != null) continue;
            if (r.GetComponentInParent<JuicyUnitHealthBar>() != null) continue;
            if (fx != null && r.transform.IsChildOf(fx)) continue;
            if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
            castleRenderers.Add(r);
            castleColors.Add(BaseColorOf(r.sharedMaterial));
        }
        // Drop small helper meshes (health-bar cubes etc.): keep renderers at least 25% of the biggest.
        float biggest = 0f;
        foreach (var r in castleRenderers) biggest = Mathf.Max(biggest, r.bounds.size.magnitude);
        for (int i = castleRenderers.Count - 1; i >= 0; i--)
            if (castleRenderers[i].bounds.size.magnitude < biggest * 0.25f) { castleRenderers.RemoveAt(i); castleColors.RemoveAt(i); }
        any = false; staticBatched = false;
        foreach (var r in castleRenderers)
        {
            if (r.isPartOfStaticBatch) staticBatched = true;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (!any) b = new Bounds(castlePos0 + Vector3.up * 3f, new Vector3(6f, 6f, 6f));

        radiusGuess = Mathf.Max(b.extents.x, b.extents.z) * 1.15f;
        // The visible ground can sit well above the mesh's lowest point (castles are often sunk into terrain).
        float groundY = GroundHeightAt(b.center, b.min.y, b.max.y);
        height = Mathf.Max(2f, b.max.y - groundY);
        radius = Mathf.Max(1.5f, Mathf.Max(b.extents.x, b.extents.z));
        basePos = new Vector3(b.center.x, groundY, b.center.z);
        orbitDist = Mathf.Max(radius * 3.2f, height * 2.3f, 7f);

        arena = BattleSceneSetup.Instance != null ? BattleSceneSetup.Instance : FindFirstObjectByType<BattleSceneSetup>();
        Vector3 centre = arena != null ? arena.transform.position : Vector3.zero;
        // Prefer the direction to the winner's castle: the arena origin is not always between the castles.
        foreach (var o in FindObjectsByType<PeasantObjectiveTarget>(FindObjectsSortMode.None))
            if (o != castle && o.ObjectiveName == "Castle" && o.TeamId != castle.TeamId) { centre = o.transform.position; break; }
        toField = centre - basePos; toField.y = 0f;
        if (toField.sqrMagnitude < 0.01f) { toField = camPos0 - basePos; toField.y = 0f; }
        if (toField.sqrMagnitude < 0.01f) toField = Vector3.forward;
        toField.Normalize();

        tiltAxis = Vector3.Cross(Vector3.up, toField) * (Random.value < 0.5f ? 1f : -1f);
        driftSign = Random.value < 0.5f ? 1f : -1f;
        winColor = localWon ? new Color(0.3f, 0.65f, 1f, 1f) : new Color(1f, 0.28f, 0.22f, 1f);

        var lg = new GameObject("CastleFallFlash");
        lg.transform.SetParent(transform, false);
        lg.transform.position = basePos + Vector3.up * height * 0.6f + toField * radius;
        flashLight = lg.AddComponent<Light>();
        flashLight.type = LightType.Point;
        flashLight.color = new Color(1f, 0.72f, 0.4f);
        flashLight.range = orbitDist * 1.6f;
        flashLight.intensity = 0f;
        flashLight.shadows = LightShadows.None;

        if (mpb == null) mpb = new MaterialPropertyBlock();
        EnsureAssets();
        stoneMat = StoneMaterial();
        HideHud(true);
        SetupFocusPull();
    }

    // ---------------- Focus pull (URP depth of field, Gaussian = cheapest mode) ----------------
    /// <summary>Off by default: in this project switching URP post-processing on at runtime renders the
    /// battle camera grey/black (Render Graph compatibility mode). Turn on only after enabling post-processing
    /// on the battle camera in the scene and checking it renders.</summary>
    public static bool FocusPull = false;
    private Volume dofVolume;
    private DepthOfField dof;
    private UniversalAdditionalCameraData camData;
    private bool restorePostFx;

    private void SetupFocusPull()
    {
        if (!FocusPull || cam == null) return;
        camData = cam.GetUniversalAdditionalCameraData();
        if (camData == null) return;
        if (!camData.renderPostProcessing)
        {
            // Only switch post-processing on if no other volume would suddenly change the scene's look.
            foreach (var v in FindObjectsByType<Volume>(FindObjectsSortMode.None))
                if (v.isActiveAndEnabled) return;
            camData.renderPostProcessing = true;
            restorePostFx = true;
        }
        var go = new GameObject("CastleFallFocus");
        go.transform.SetParent(transform, false);
        dofVolume = go.AddComponent<Volume>();
        dofVolume.isGlobal = true;
        dofVolume.priority = 500f;
        dofVolume.weight = 0f;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        dof = profile.Add<DepthOfField>(true);
        dof.mode.Override(DepthOfFieldMode.Gaussian);
        dof.gaussianMaxRadius.Override(1.6f);
        dof.highQualitySampling.Override(false);
        dofVolume.sharedProfile = profile;
    }

    private void UpdateFocusPull(float t)
    {
        if (dofVolume == null) return;
        // Everything beyond the castle melts away; the castle stays sharp.
        dof.gaussianStart.Override(focusDepth + height * 0.5f);
        dof.gaussianEnd.Override(focusDepth + height * 3f);
        float w = Mathf.SmoothStep(0f, 1f, (t - 0.3f) / 0.5f) * (1f - Mathf.SmoothStep(0f, 1f, (t - RiseStart) / 0.7f));
        dofVolume.weight = w;
    }

    private void CleanupFocusPull()
    {
        if (dofVolume != null) Destroy(dofVolume.gameObject);
        dofVolume = null;
        if (restorePostFx && camData != null) camData.renderPostProcessing = false;
        restorePostFx = false;
    }

    private static Material stoneShared;
    // Collapse.mp3 (Assets/Resources/Audio/Result): plays at normal speed as the castle starts to sink.
    private static AudioClip collapseClip;
    private void PlayCollapse()
    {
        if (collapseClip == null) collapseClip = Resources.Load<AudioClip>("Audio/Result/Collapse");
        if (collapseClip == null) return;
        var src = gameObject.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.spatialBlend = 0f;
        src.pitch = 1f;
        KoSAudio.PlayOneShot(src, collapseClip, 1f, null);
    }

    public static Material StoneMaterial()
    {
        if (stoneShared != null) return stoneShared;
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        stoneShared = new Material(sh) { name = "KoS_Rubble" };
        if (stoneShared.HasProperty("_Smoothness")) stoneShared.SetFloat("_Smoothness", 0.05f);
        if (stoneShared.HasProperty("_Glossiness")) stoneShared.SetFloat("_Glossiness", 0.05f);
        return stoneShared;
    }

    // Hide the battle HUD and floating health bars so the shot is clean; restored before the result screen.
    private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
    private void HideHud(bool hide)
    {
        if (hide)
        {
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (c == null || !c.isRootCanvas || !c.enabled || c == overlay) continue;
                if (c.renderMode == RenderMode.ScreenSpaceOverlay && c.sortingOrder >= 450) continue; // result / tutorial layers
                c.enabled = false;
                hiddenCanvases.Add(c);
            }
        }
        else
        {
            foreach (var c in hiddenCanvases) if (c != null) c.enabled = true;
            hiddenCanvases.Clear();
        }
    }

    private float GroundHeightAt(Vector3 p, float minY, float maxY)
    {
        float y = minY;
        var terrain = Terrain.activeTerrain;
        if (terrain != null)
        {
            Vector3 tp = terrain.transform.position, ts = terrain.terrainData.size;
            if (p.x >= tp.x && p.x <= tp.x + ts.x && p.z >= tp.z && p.z <= tp.z + ts.z)
                y = Mathf.Max(y, terrain.SampleHeight(p) + tp.y);
        }
        // Ray down beside the castle footprint (castle colliders are already off) to find the floor.
        Vector3 side = p + toFieldGuess(p) * Mathf.Max(2f, radiusGuess);
        foreach (var hit in Physics.RaycastAll(new Vector3(side.x, maxY + 5f, side.z), Vector3.down, maxY - minY + 20f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<PeasantUnitController>() != null) continue;
            if (hit.point.y < maxY - 1f) y = Mathf.Max(y, hit.point.y);
        }
        return Mathf.Min(y, maxY - 2f);
    }

    private float radiusGuess;
    private Vector3 toFieldGuess(Vector3 p)
    {
        var a = BattleSceneSetup.Instance != null ? BattleSceneSetup.Instance : FindFirstObjectByType<BattleSceneSetup>();
        Vector3 d = (a != null ? a.transform.position : Vector3.zero) - p; d.y = 0f;
        return d.sqrMagnitude > 0.01f ? d.normalized : Vector3.forward;
    }

    private static Color BaseColorOf(Material m)
    {
        if (m == null) return Color.white;
        if (m.HasProperty(BaseColorId)) return m.GetColor(BaseColorId);
        if (m.HasProperty(ColorId)) return m.GetColor(ColorId);
        return Color.white;
    }

    // ===================================================================
    // Castle: shake + red flash, then sink & tilt.
    private void UpdateCastle(float t)
    {
        if (castleT == null) return;

        // Red flash pulses (two beats), fading out.
        float red = 0f;
        if (t < RedFlashEnd)
        {
            float u = t / RedFlashEnd;
            red = Mathf.Clamp01(Mathf.Abs(Mathf.Sin(u * Mathf.PI * 2.2f))) * (1f - u * 0.6f);
        }
        for (int i = 0; i < castleRenderers.Count; i++)
        {
            var r = castleRenderers[i];
            if (r == null) continue;
            if (red > 0.01f)
            {
                Color c = Color.Lerp(castleColors[i], new Color(1f, 0.12f, 0.08f, castleColors[i].a), red * 0.85f);
                mpb.Clear();
                mpb.SetColor(BaseColorId, c);
                mpb.SetColor(ColorId, c);
                r.SetPropertyBlock(mpb);
            }
            else r.SetPropertyBlock(null);
        }

        if (staticBatched) return; // batched meshes can't move; they get hidden in the dust instead

        float s = Mathf.Clamp01((t - SinkStart) / (SinkEnd - SinkStart));
        float e = s * s * (3f - 2f * s) * (0.35f + 0.65f * s); // slow start, heavy finish
        float shake = (t < SinkEnd ? 1f : 0f) * Mathf.Lerp(0.05f, 0.02f, s) * height * (t < HitStopEnd ? 0.3f : 1f);
        Vector3 jitter = new Vector3(Mathf.PerlinNoise(t * 31f, 0.3f) - 0.5f, 0f, Mathf.PerlinNoise(0.7f, t * 29f) - 0.5f) * shake;

        castleT.position = castlePos0 - Vector3.up * (height * 0.82f * e) + jitter;
        castleT.rotation = Quaternion.AngleAxis(11f * e, tiltAxis) * castleRot0;
    }

    private void SetCastleVisible(bool v)
    {
        foreach (var r in castleRenderers) if (r != null) r.enabled = v;
    }

    // ===================================================================
    // Camera: keeps the gameplay angle; punchy zoom into the castle, then zoom back out over the field.
    private static float EaseOutCubic(float x) { x = Mathf.Clamp01(x); return 1f - (1f - x) * (1f - x) * (1f - x); }
    private static float EaseInOutCubic(float x) { x = Mathf.Clamp01(x); return x < 0.5f ? 4f * x * x * x : 1f - Mathf.Pow(-2f * x + 2f, 3f) * 0.5f; }
    private static float EaseOutBack(float x)
    {
        x = Mathf.Clamp01(x);
        const float c1 = 2.0f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }
    private static float EaseInOutSine(float x) { x = Mathf.Clamp01(x); return -(Mathf.Cos(Mathf.PI * x) - 1f) * 0.5f; }

    private void UpdateCamera(float t)
    {
        if (camT == null) return;

        // Keep the gameplay camera's angle (the art is built for it). Only pan + zoom.
        Vector3 fwd = camRot0 * Vector3.forward;
        Vector3 focus = basePos + Vector3.up * height * 0.35f;
        float depth = Mathf.Max(5f, Vector3.Dot(focus - camPos0, fwd));
        Vector3 castlePos = focus - fwd * depth; // same depth as gameplay, castle centred

        // Zoom in: fast snap on the hit, slow creep in while it collapses, then ease back out.
        float zin = EaseOutCubic((t - 0.02f) / 0.6f);
        float zinBack = EaseOutBack((t - 0.02f) / 0.55f);   // zoom overshoots past the target and springs back
        float zout = EaseInOutCubic((t - RiseStart) / (RiseEnd - RiseStart));
        float creep = Mathf.Clamp01((t - SinkStart) / (RiseStart - SinkStart));
        float zoomIn = Mathf.Lerp(0.42f, 0.34f, creep);          // fraction of the gameplay view size
        float zoom = Mathf.LerpUnclamped(1f, zoomIn, zinBack);
        zoom = Mathf.Lerp(zoom, 0.8f, zout);

        // Pan: to the castle, then back toward the gameplay framing (shifted a little so the border sweep is in view).
        Vector3 pos = Vector3.Lerp(camPos0, castlePos, zin);
        Vector3 endPos = Vector3.Lerp(camPos0, castlePos, 0.6f);
        pos = Vector3.Lerp(pos, endPos, zout);
        focusDepth = depth;

        float baseView = cam.orthographic ? ortho0 : depth * Mathf.Tan(fov0 * 0.5f * Mathf.Deg2Rad);

        // Drift: slow sideways slide while it collapses, released on the zoom out.
        float driftW = Mathf.SmoothStep(0f, 1f, (t - 0.4f) / (RiseStart - 0.4f)) * (1f - zout);
        pos += camRot0 * Vector3.right * (baseView * 0.06f * driftW * driftSign);

        // Winner push-out: as the camera pulls back it travels toward the field (the winner's side).
        float push = EaseInOutCubic((t - RiseStart) / (TotalTime - RiseStart));
        pos += toField * (baseView * 0.35f * push);

        // Lens punch: snap in on the hit, springy recovery.
        float punch;
        if (t < HitStopEnd) punch = -0.12f * EaseOutCubic(t / 0.06f);
        else
        {
            float k = t - HitStopEnd;
            punch = -0.12f * Mathf.Exp(-k * 7f) * Mathf.Cos(k * 13f);
        }
        // Second, smaller thump on the second boom.
        if (t > Boom2Time) punch -= 0.07f * Mathf.Exp(-(t - Boom2Time) * 9f) * Mathf.Cos((t - Boom2Time) * 15f);
        if (t > Snap2Time) punch -= 0.06f * Mathf.Exp(-(t - Snap2Time) * 9f) * Mathf.Cos((t - Snap2Time) * 15f);

        // Shake: big hit spike + rumble while the castle sinks (screen space, scaled to the zoomed view).
        float viewSize = cam.orthographic ? ortho0 * zoom : depth * Mathf.Tan(fov0 * 0.5f * Mathf.Deg2Rad) * zoom;
        float amp = viewSize * 0.035f * Mathf.Exp(-Mathf.Max(0f, t - HitStopEnd) * 5f) * (t < HitStopEnd ? 0.35f : 1f);
        if (t > SinkStart && t < SinkEnd) amp += viewSize * 0.008f;
        Vector3 shake = new Vector3(Mathf.PerlinNoise(t * 22f, 1.7f) - 0.5f, Mathf.PerlinNoise(4.1f, t * 24f) - 0.5f, 0f) * (2f * amp);
        float roll = (Mathf.PerlinNoise(t * 9f, 7.3f) - 0.5f) * 6f * amp / Mathf.Max(0.01f, viewSize * 0.035f) * (1f - zout);

        // Dutch tilt: slow roll to ~7 degrees during the collapse, levels out on the zoom back.
        float tiltW = Mathf.SmoothStep(0f, 1f, (t - 0.4f) / 1.6f) * (1f - zout);
        roll += 7f * driftSign * tiltW;

        camT.SetPositionAndRotation(pos + camRot0 * shake, camRot0 * Quaternion.Euler(0f, 0f, roll));

        if (cam.orthographic) cam.orthographicSize = Mathf.Max(0.5f, ortho0 * zoom * (1f + punch));
        else cam.fieldOfView = Mathf.Clamp(Mathf.Atan(Mathf.Tan(fov0 * 0.5f * Mathf.Deg2Rad) * zoom * (1f + punch)) * 2f * Mathf.Rad2Deg, 8f, 120f);
    }

    // ===================================================================
    // Overlay: white flash, letterbox, coloured vignette.
    private void BuildOverlay()
    {
        var go = new GameObject("CastleFallOverlay");
        go.transform.SetParent(transform, false);
        overlay = go.AddComponent<Canvas>();
        overlay.renderMode = RenderMode.ScreenSpaceOverlay;
        overlay.sortingOrder = 450;

        Sprite white = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
        Sprite vig = Sprite.Create(vignetteTex, new Rect(0, 0, vignetteTex.width, vignetteTex.height), new Vector2(0.5f, 0.5f));

        vignetteImg = MakeImage(go.transform, "Vignette", vig, Vector2.zero, Vector2.one);
        vignetteImg.color = new Color(0f, 0f, 0f, 0f);
        flashImg = MakeImage(go.transform, "Flash", white, Vector2.zero, Vector2.one);
        flashImg.color = new Color(1f, 1f, 1f, 0f);

        // Anime "impact frames": 2 inverted high-contrast frames with radial speed lines on the castle.
        impactBg = MakeImage(go.transform, "ImpactBg", white, Vector2.zero, Vector2.one);
        Sprite lines = Sprite.Create(impactTex, new Rect(0, 0, impactTex.width, impactTex.height), new Vector2(0.5f, 0.5f));
        impactLines = MakeImage(go.transform, "ImpactLines", lines, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
        float big = Mathf.Max(Screen.width, Screen.height) * 1.35f;
        impactLines.rectTransform.sizeDelta = new Vector2(big, big);
        // Centre on the castle if it is on screen, otherwise on the screen centre (the camera is about to whip there).
        Vector3 sp = cam.WorldToScreenPoint(basePos + Vector3.up * height * 0.4f);
        Vector2 off = new Vector2(sp.x - Screen.width * 0.5f, sp.y - Screen.height * 0.5f);
        off.x = Mathf.Clamp(off.x, -Screen.width * 0.3f, Screen.width * 0.3f);
        off.y = Mathf.Clamp(off.y, -Screen.height * 0.3f, Screen.height * 0.3f);
        if (sp.z <= 0f) off = Vector2.zero;
        impactLines.rectTransform.anchoredPosition = off;
        barTop = MakeImage(go.transform, "BarTop", white, new Vector2(0f, 1f), Vector2.one);
        barBottom = MakeImage(go.transform, "BarBottom", white, Vector2.zero, new Vector2(1f, 0f));
        barTop.color = barBottom.color = Color.black;
    }

    private static Image MakeImage(Transform parent, string name, Sprite s, Vector2 aMin, Vector2 aMax)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = aMin; rt.anchorMax = aMax;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var img = go.AddComponent<Image>();
        img.sprite = s;
        img.raycastTarget = false;
        return img;
    }

    private void UpdateOverlay(float t)
    {
        if (overlay == null) return;

        // Impact frames: frame A = white lines over the scene (no black), frame B = white + black lines, then the white flash.
        bool frameA = t < ImpactA, frameB = !frameA && t < ImpactB;
        impactLines.enabled = frameA || frameB;
        impactBg.enabled = frameB;
        if (frameA) { impactLines.color = Color.white; }
        else if (frameB) { impactBg.color = Color.white; impactLines.color = Color.black; }

        // Flash: hold briefly after the impact frames, then fall off to a clear freeze-frame.
        float f = t < ImpactB ? 0f : (t < ImpactB + 0.05f ? 0.95f : 0.95f * Mathf.Exp(-(t - ImpactB - 0.05f) * 9f));
        if (t > Boom2Time) f = Mathf.Max(f, 0.3f * Mathf.Exp(-(t - Boom2Time) * 8f));
        if (t > Snap2Time) f = Mathf.Max(f, 0.18f * Mathf.Exp(-(t - Snap2Time) * 8f));
        flashImg.color = new Color(1f, 0.97f, 0.9f, f);

        // Letterbox bars (11% each) slide in fast, out at the end.
        float bin = EaseOutCubic(t / 0.35f);
        float bout = 1f - EaseInOutCubic((t - (TotalTime - 0.35f)) / 0.3f);
        float h = Screen.height * 0.11f * Mathf.Min(bin, bout);
        barTop.rectTransform.offsetMin = new Vector2(0f, -h);
        barBottom.rectTransform.offsetMax = new Vector2(0f, h);

        // Vignette: dark & red-hot during the collapse, winner colour during the rise.
        float rise = Mathf.Clamp01((t - RiseStart) / 0.6f);
        Color hot = new Color(0.3f, 0.04f, 0.02f, 0.5f);
        Color win = new Color(winColor.r * 0.5f, winColor.g * 0.5f, winColor.b * 0.5f, 0.55f);
        Color v = Color.Lerp(hot, win, rise);
        v.a *= Mathf.Min(EaseOutCubic(t / 0.3f), bout);
        vignetteImg.color = v;
    }

    // ===================================================================
    // Border sweep: the arena border slides over the loser's side + a light wall rides on it.
    private void StartBorderSweep()
    {
        if (arena == null) return;
        bool team0Lost = castle != null && castle.TeamId == 0;
        arena.dynamicTerritoryAtRuntime = false;
        arena.playerTerritoryRatio = team0Lost ? 0.03f : 0.97f;
        arena.smoothDampSpeed = Mathf.Max(arena.smoothDampSpeed, 3.5f);
        arena.SetVisualsVisible(true);

        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "CastleFallBorderWall";
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        borderWall = go.transform;
        borderWallR = go.GetComponent<Renderer>();
        borderWallR.sharedMaterial = wallMat;
        borderWallR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        borderWallR.receiveShadows = false;
    }

    private void UpdateBorderWall(float t)
    {
        if (borderWall == null || arena == null) return;
        float z = -arena.arenaLength * 0.5f + arena.arenaLength * arena.DisplayedRatio;
        float wallH = Mathf.Max(height * 0.9f, arena.arenaWidth * 0.18f);
        borderWall.position = arena.transform.TransformPoint(new Vector3(0f, arena.groundYOffset + wallH * 0.5f, z));
        borderWall.rotation = arena.transform.rotation; // quad faces along the arena length
        borderWall.localScale = new Vector3(arena.arenaWidth, wallH, 1f);

        float a = Mathf.Clamp01((t - BorderStart) / 0.25f) * (1f - Mathf.Clamp01((t - (TotalTime - 0.45f)) / 0.4f));
        a *= 0.85f + 0.15f * Mathf.Sin(t * 30f);
        mpb.Clear();
        Color c = winColor; c.a = a;
        mpb.SetColor(BaseColorId, c);
        mpb.SetColor(ColorId, c);
        borderWallR.SetPropertyBlock(mpb);
    }

    // ===================================================================
    // Particles (pooled-by-scene quads/cubes, simulated here).
    private P NewQuad(Kind k, Material m)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        var p = new P { kind = k, t = go.transform, r = r, seed = Random.value * 100f, rot = Random.value * 360f };
        live.Add(p);
        return p;
    }

    private void SpawnDust(Vector3 pos, Vector3 vel, float size, float life, float alpha, bool smoke = false)
    {
        var p = NewQuad(smoke ? Kind.Smoke : Kind.Dust, dustMat);
        p.t.position = pos;
        p.vel = vel;
        p.size0 = size; p.size1 = size * (smoke ? 2.2f : 1.6f);
        p.life = life; p.alpha = alpha;
        p.spin = Random.Range(-25f, 25f);
        float g = Random.Range(0.42f, 0.6f);
        p.color = smoke ? new Color(g * 0.55f, g * 0.53f, g * 0.5f, 1f) : new Color(g * 1.05f, g * 0.95f, g * 0.82f, 1f);
        p.unscaled = smoke;
        p.t.localScale = Vector3.one * size;
    }

    private void SpawnDustRing(int n, float sizeMul)
    {
        n = Mathf.Max(3, Mathf.RoundToInt(n * quality));
        for (int i = 0; i < n; i++)
        {
            float a = (i + Random.value * 0.6f) / n * Mathf.PI * 2f;
            Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            SpawnDust(basePos + d * radius * 0.9f + Vector3.up * height * 0.12f,
                      d * Random.Range(4f, 7f) * (0.6f + sizeMul) + Vector3.up * Random.Range(0.3f, 1.2f),
                      radius * Random.Range(0.5f, 0.8f) * (0.8f + sizeMul), Random.Range(1.4f, 2.1f), 0.45f);
        }
    }

    private void SpawnDustColumn(int n)
    {
        n = Mathf.Max(3, Mathf.RoundToInt(n * quality));
        for (int i = 0; i < n; i++)
        {
            Vector2 c = Random.insideUnitCircle * radius * 0.9f;
            float y = Random.Range(0.1f, 0.75f) * height;
            Vector3 pos = basePos + new Vector3(c.x, y, c.y) + toField * radius * 0.4f;
            Vector3 vel = new Vector3(c.x, 0f, c.y) * 1.2f + Vector3.up * Random.Range(1.5f, 3.5f);
            SpawnDust(pos, vel, radius * Random.Range(0.55f, 0.95f), Random.Range(1.2f, 1.9f), 0.45f);
        }
    }

    private void SpawnEmber(bool burst)
    {
        var p = NewQuad(Kind.Ember, emberMat);
        Vector2 c = Random.insideUnitCircle * radius;
        p.t.position = basePos + new Vector3(c.x, Random.Range(0.1f, 0.8f) * height, c.y);
        if (burst)
            p.vel = (Random.onUnitSphere + Vector3.up * 0.6f).normalized * Random.Range(8f, 16f);
        else
            p.vel = new Vector3(Random.Range(-1f, 1f), Random.Range(2.5f, 5.5f), Random.Range(-1f, 1f));
        float s = height * Random.Range(0.018f, 0.04f) * (burst ? 1.3f : 1f);
        p.size0 = s; p.size1 = s * 0.2f;
        p.life = Random.Range(0.8f, 1.6f);
        p.alpha = 1f;
        p.color = Color.Lerp(new Color(1f, 0.85f, 0.4f), new Color(1f, 0.38f, 0.08f), Random.value);
        p.t.localScale = Vector3.one * s;
    }

    private static AudioClip boomClip;
    private void PlaySlowBoom(float pitch, float vol)
    {
        if (boomClip == null) boomClip = Resources.Load<AudioClip>("Audio/KoS/big_explosion/explosion");
        if (boomClip != null && camT != null) KoSAudio.PlayClipAtPoint(boomClip, camT.position, vol, null, pitch);
        else KoSAudio.Play2D("tower_destroyed", vol);
    }

    private void SpawnFireball()
    {
        for (int i = 0; i < 3; i++)
        {
            var p = NewQuad(Kind.Fireball, emberMat);
            p.t.position = basePos + Vector3.up * height * (0.35f + 0.15f * i) + Random.insideUnitSphere * radius * 0.2f;
            p.size0 = radius * (0.4f + 0.15f * i); p.size1 = radius * (1.3f + 0.3f * i);
            p.life = 0.6f + 0.12f * i; p.alpha = 0.75f;
            p.spin = Random.Range(-40f, 40f);
            p.color = i == 0 ? new Color(1f, 0.95f, 0.7f) : new Color(1f, 0.55f, 0.15f);
            p.t.localScale = Vector3.one * p.size0;
        }
    }

    private void SpawnSparkBurst()
    {
        int n = Mathf.RoundToInt(28 * quality);
        for (int i = 0; i < n; i++) SpawnEmber(true);
    }

    private void SpawnRing()
    {
        var p = NewQuad(Kind.Ring, ringMat);
        p.t.position = basePos + Vector3.up * 0.15f;
        p.t.rotation = Quaternion.Euler(90f, 0f, 0f);
        p.size0 = radius * 0.8f; p.size1 = radius * 7f;
        p.life = 0.55f; p.alpha = 0.9f;
        p.color = new Color(1f, 0.85f, 0.6f);
        p.t.localScale = Vector3.one * p.size0;
    }

    // Debris: faceted broken-stone meshes (several shapes), flat roof-tile shards and splintered wooden beams.
    private P NewChunk(Vector3 pos, Vector3 vel, float size)
    {
        float pick = Random.value;
        float tone = Random.Range(0.72f, 1.12f);
        GameObject go;
        Color sc;
        Vector3 scale;
        if (pick < 0.14f)
        {
            // Wooden beam / plank.
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());
            sc = new Color(0.42f * tone, 0.27f * tone, 0.14f * tone, 1f);
            float th = size * Random.Range(0.22f, 0.32f);
            scale = new Vector3(th, th * Random.Range(0.6f, 1f), size * Random.Range(1.8f, 2.8f));
        }
        else
        {
            go = new GameObject("Debris");
            go.AddComponent<MeshFilter>().sharedMesh = RockMesh(Random.Range(0, RockVariants));
            go.AddComponent<MeshRenderer>();
            float s = size * Random.Range(0.85f, 1.3f);
            if (pick < 0.32f)
            {
                // Roof-tile shard: flat, terracotta.
                sc = new Color(0.66f * tone, 0.24f * tone, 0.16f * tone, 1f);
                scale = new Vector3(s * 1.2f, s * 0.3f, s * 1.1f);
            }
            else
            {
                // Masonry: warm/cool grey variation, a few scorched pieces.
                float warm = Random.Range(-0.04f, 0.05f);
                sc = new Color((0.56f + warm) * tone, 0.52f * tone, (0.47f - warm) * tone, 1f);
                if (Random.value < 0.15f) sc *= 0.45f; // scorched
                sc.a = 1f;
                scale = new Vector3(s, s * Random.Range(0.75f, 1.05f), s);
            }
        }
        go.transform.SetParent(transform, false);
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = stoneMat;
        mpb.Clear(); mpb.SetColor(BaseColorId, sc); mpb.SetColor(ColorId, sc); r.SetPropertyBlock(mpb);
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.transform.position = pos;
        go.transform.rotation = Random.rotation;
        go.transform.localScale = scale;
        var p = new P { kind = Kind.Rubble, t = go.transform, r = r, vel = vel, axis = Random.onUnitSphere, spin = Random.Range(180f, 720f), life = 999f, seed = Random.value };
        live.Add(p);
        return p;
    }

    public const int RockVariants = 8;
    private static Mesh[] rockMeshes;
    public static Mesh RockMesh(int i)
    {
        if (rockMeshes == null || rockMeshes[0] == null)
        {
            rockMeshes = new Mesh[RockVariants];
            var rng = new System.Random(7351);
            for (int k = 0; k < RockVariants; k++) rockMeshes[k] = BuildRock(rng);
        }
        return rockMeshes[i % RockVariants];
    }

    // Low-poly broken stone: a jittered, stretched icosahedron with one or two flat fracture faces,
    // unshared vertices so it renders faceted (flat-shaded). About 1 unit across.
    private static Mesh BuildRock(System.Random rng)
    {
        System.Func<float, float, float> R = (a, b) => a + (float)rng.NextDouble() * (b - a);
        float g = (1f + Mathf.Sqrt(5f)) * 0.5f;
        Vector3[] v =
        {
            new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0),
            new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g),
            new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1)
        };
        int[] f =
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        };
        Vector3 stretch = new Vector3(R(0.8f, 1.35f), R(0.65f, 1f), R(0.8f, 1.35f));
        Vector3 cutN1 = new Vector3(R(-0.3f, 0.3f), -1f, R(-0.3f, 0.3f)).normalized;
        Vector3 cutN2 = new Vector3(R(-1f, 1f), R(-0.2f, 0.4f), R(-1f, 1f)).normalized;
        float cut1 = R(0.18f, 0.32f), cut2 = R(0.28f, 0.42f);
        bool twoCuts = rng.NextDouble() < 0.6;
        for (int i = 0; i < v.Length; i++)
        {
            Vector3 p = Vector3.Scale(v[i].normalized * R(0.72f, 1.05f), stretch) * 0.5f;
            // Flatten onto fracture planes (project anything past the plane back onto it).
            float d1 = Vector3.Dot(p, cutN1) - cut1; if (d1 > 0f) p -= cutN1 * d1;
            if (twoCuts) { float d2 = Vector3.Dot(p, cutN2) - cut2; if (d2 > 0f) p -= cutN2 * d2; }
            v[i] = p;
        }
        var verts = new Vector3[f.Length];
        var tris = new int[f.Length];
        for (int i = 0; i < f.Length; i += 3)
        {
            Vector3 a = v[f[i]], b = v[f[i + 1]], c = v[f[i + 2]];
            // Make every face point outward regardless of the source winding.
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) < 0f) { var tmp = b; b = c; c = tmp; }
            verts[i] = a; verts[i + 1] = b; verts[i + 2] = c;
            tris[i] = i; tris[i + 1] = i + 1; tris[i + 2] = i + 2;
        }
        var m = new Mesh { name = "KoS_Rock" };
        m.vertices = verts;
        m.triangles = tris;
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private void SpawnRubbleBurst(int n)
    {
        n = Mathf.RoundToInt(n * quality);
        for (int i = 0; i < n; i++)
        {
            Vector3 dir = (new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized + toField * 0.6f).normalized;
            Vector3 pos = basePos + Vector3.up * height * Random.Range(0.35f, 0.8f) + dir * radius * 0.6f;
            var c = NewChunk(pos, dir * Random.Range(14f, 26f) + Vector3.up * Random.Range(8f, 16f), height * Random.Range(0.045f, 0.1f));
            c.spin = Random.Range(90f, 300f); // lazy tumbling reads as slow motion
            c.trails = Random.value < 0.55f;
        }
    }

    private void SpawnFallingRubble()
    {
        Vector2 c = Random.insideUnitCircle * radius * 0.8f;
        Vector3 pos = basePos + new Vector3(c.x, height * Random.Range(0.45f, 0.85f), c.y);
        NewChunk(pos, new Vector3(c.x, 0f, c.y) * 0.8f + Vector3.up * Random.Range(-3f, 0.5f), height * Random.Range(0.03f, 0.07f));
    }

    private void SpawnRubbleMound()
    {
        int n = Mathf.RoundToInt(20 * quality);
        for (int i = 0; i < n; i++)
        {
            Vector2 c = Random.insideUnitCircle * radius * 0.75f;
            float s = height * Random.Range(0.06f, 0.12f) * (1f - c.magnitude / (radius * 1.2f));
            var p = NewChunk(basePos + new Vector3(c.x, s * 0.3f, c.y), Vector3.zero, Mathf.Max(0.2f, s));
            p.resting = true;
        }
        smokeOrigin = basePos + Vector3.up * height * 0.15f;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        float udt = Time.unscaledDeltaTime;

        // Lingering smoke from the rubble pile.
        if (smokeOn)
        {
            smokeTimer -= udt;
            int smokeCount = 0;
            foreach (var q in live) if (q.kind == Kind.Smoke) smokeCount++;
            if (smokeTimer <= 0f && smokeCount < 12)
            {
                smokeTimer = 0.35f;
                Vector2 c = Random.insideUnitCircle * radius * 0.5f;
                SpawnDust(smokeOrigin + new Vector3(c.x, 0f, c.y), new Vector3(0.3f, Random.Range(0.8f, 1.5f), 0.2f),
                          radius * 0.55f, Random.Range(3f, 4.5f), 0.55f, smoke: true);
            }
        }

        Transform camTr = Camera.main != null ? Camera.main.transform : null;
        float ground = basePos.y;

        for (int i = live.Count - 1; i >= 0; i--)
        {
            var p = live[i];
            if (p.t == null) { live.RemoveAt(i); continue; }
            float d = p.unscaled ? udt : dt;
            p.age += d;

            switch (p.kind)
            {
                case Kind.Rubble:
                    if (p.resting) break;
                    p.vel += Vector3.up * (-24f * d);
                    p.t.position += p.vel * d;
                    p.t.Rotate(p.axis, p.spin * d, Space.World);
                    if (p.trails)
                    {
                        // Dust trail spaced by distance, so it stays even in slow motion.
                        p.trailDist += p.vel.magnitude * d;
                        float step = radius * 0.3f;
                        if (p.trailDist >= step && p.vel.sqrMagnitude > 16f)
                        {
                            p.trailDist = 0f;
                            SpawnDust(p.t.position, p.vel * 0.05f, p.t.localScale.x * 1.6f, 0.9f, 0.3f);
                        }
                    }
                    float half = p.t.localScale.y * 0.4f;
                    if (p.t.position.y < ground + half)
                    {
                        var pos = p.t.position; pos.y = ground + half; p.t.position = pos;
                        if (p.vel.y < -3f) { p.vel = new Vector3(p.vel.x * 0.4f, -p.vel.y * 0.25f, p.vel.z * 0.4f); p.spin *= 0.4f; }
                        else p.resting = true;
                    }
                    break;

                default:
                {
                    float u = Mathf.Clamp01(p.age / p.life);
                    if (u >= 1f) { Destroy(p.t.gameObject); live.RemoveAt(i); continue; }

                    if (p.kind == Kind.Ember)
                    {
                        p.vel += new Vector3(Mathf.Sin(p.seed + p.age * 6f) * 3f, 1.5f, Mathf.Cos(p.seed + p.age * 5f) * 3f) * d;
                        p.vel *= 1f - Mathf.Min(1f, d * 1.2f);
                    }
                    else if (p.kind == Kind.Ring) { }
                    else p.vel *= 1f - Mathf.Min(1f, d * 1.6f); // dust drag

                    p.t.position += p.vel * d;
                    float eo = 1f - (1f - u) * (1f - u);
                    float size = Mathf.Lerp(p.size0, p.size1, p.kind == Kind.Ember ? u : eo);
                    p.t.localScale = Vector3.one * size;

                    float a;
                    if (p.kind == Kind.Ember) a = (1f - u) * (0.7f + 0.3f * Mathf.Sin(p.seed + p.age * 40f));
                    else if (p.kind == Kind.Ring) a = 1f - eo;
                    else if (p.kind == Kind.Fireball) a = Mathf.Pow(1f - u, 1.5f);
                    else a = Mathf.Clamp01(u / 0.08f) * (1f - u * u);
                    Color c = p.color; c.a = a * p.alpha;
                    mpb.Clear();
                    mpb.SetColor(BaseColorId, c);
                    mpb.SetColor(ColorId, c);
                    p.r.SetPropertyBlock(mpb);

                    if (p.kind != Kind.Ring && camTr != null)
                    {
                        p.rot += p.spin * d;
                        p.t.rotation = Quaternion.LookRotation(p.t.position - camTr.position, camTr.up) * Quaternion.Euler(0f, 0f, p.rot);
                    }
                    break;
                }
            }
        }
    }

    // ===================================================================
    // Generated textures & materials (same shader setup the border indicator uses on device).
    private static void EnsureAssets()
    {
        if (dustMat != null) return;

        dustTex = NewTex(64);
        var px = new Color[64 * 64];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float dx = (x + 0.5f) / 32f - 1f, dy = (y + 0.5f) / 32f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float n = Mathf.PerlinNoise(x * 0.11f, y * 0.11f) * 0.6f + Mathf.PerlinNoise(x * 0.27f + 9f, y * 0.27f) * 0.4f;
                float a = Mathf.Clamp01(1f - r) ; a = a * a * (3f - 2f * a);
                a *= Mathf.Lerp(0.55f, 1.15f, n);
                px[y * 64 + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
            }
        dustTex.SetPixels(px); dustTex.Apply(false, true);

        emberTex = NewTex(32);
        px = new Color[32 * 32];
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                float dx = (x + 0.5f) / 16f - 1f, dy = (y + 0.5f) / 16f - 1f;
                float r = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                px[y * 32 + x] = new Color(1f, 1f, 1f, Mathf.Pow(1f - r, 2.2f));
            }
        emberTex.SetPixels(px); emberTex.Apply(false, true);

        ringTex = NewTex(128);
        px = new Color[128 * 128];
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
            {
                float dx = (x + 0.5f) / 64f - 1f, dy = (y + 0.5f) / 64f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Exp(-Mathf.Pow((r - 0.82f) / 0.09f, 2f)) + 0.15f * Mathf.Clamp01(0.8f - r);
                px[y * 128 + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
            }
        ringTex.SetPixels(px); ringTex.Apply(false, true);

        wallTex = NewTex(16, 64);
        px = new Color[16 * 64];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 16; x++)
            {
                float v = y / 63f;
                float a = Mathf.Pow(1f - v, 2.2f) * 0.9f + (y < 3 ? 0.6f : 0f);
                px[y * 16 + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
            }
        wallTex.SetPixels(px); wallTex.Apply(false, true);

        vignetteTex = NewTex(64);
        px = new Color[64 * 64];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float dx = (x + 0.5f) / 32f - 1f, dy = (y + 0.5f) / 32f - 1f;
                float r = Mathf.Sqrt(dx * dx * 0.8f + dy * dy * 1.1f);
                float a = Mathf.Clamp01((r - 0.55f) / 0.75f); a = a * a;
                px[y * 64 + x] = new Color(1f, 1f, 1f, a);
            }
        vignetteTex.SetPixels(px); vignetteTex.Apply(false, true);

        const int IT = 512;
        impactTex = NewTex(IT);
        px = new Color[IT * IT];
        var rnd = new System.Random(7);
        const int N = 72;
        float[] widths = new float[N], inner = new float[N];
        for (int i = 0; i < N; i++) { widths[i] = (float)rnd.NextDouble() * 0.45f + 0.05f; inner[i] = (float)rnd.NextDouble() * 0.25f + 0.12f; }
        for (int y = 0; y < IT; y++)
            for (int x = 0; x < IT; x++)
            {
                float dx = (x + 0.5f) / (IT * 0.5f) - 1f, dy = (y + 0.5f) / (IT * 0.5f) - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = (Mathf.Atan2(dy, dx) / (Mathf.PI * 2f) + 1f) % 1f * N;
                int bi = Mathf.Min(N - 1, (int)ang);
                float off = Mathf.Abs(ang - bi - 0.5f) * 2f;               // 0 at line centre, 1 at bucket edge
                float wdt = widths[bi] * (0.3f + Mathf.Clamp01(r - inner[bi]) * 1.8f); // lines thicken outward
                float edge = Mathf.Max(0.02f, 1.5f / (r * IT * Mathf.PI * 2f / N)); // ~1.5px soft edge
                float a = r > inner[bi] ? Mathf.Clamp01((wdt - off) / edge) * Mathf.Clamp01((r - inner[bi]) * 20f) : 0f;
                px[y * IT + x] = new Color(1f, 1f, 1f, a);
            }
        impactTex.SetPixels(px); impactTex.Apply(false, true);

        dustMat = MakeMat(dustTex, "KoS_CastleDust", 3010, false);
        emberMat = MakeMat(emberTex, "KoS_CastleEmber", 3020, true);
        ringMat = MakeMat(ringTex, "KoS_CastleRing", 3005, true);
        wallMat = MakeMat(wallTex, "KoS_BorderWall", 3015, true);
    }

    private static Texture2D NewTex(int w, int h = -1) =>
        new Texture2D(w, h < 0 ? w : h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

    private static Material MakeMat(Texture tex, string matName, int queue, bool additive)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Legacy Shaders/Transparent/Diffuse");

        var mat = new Material(shader) { name = matName };
        if (shader.name.StartsWith("Universal Render Pipeline"))
        {
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        }
        else if (shader.name == "Standard")
        {
            mat.SetFloat("_Mode", 3f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_ALPHABLEND_ON");
        }
        mat.mainTexture = tex;
        mat.renderQueue = queue;
        return mat;
    }
}












// bust19

// bust20
// bust21
// bust22
// bust23
// bust24
// bust25
