using UnityEngine;

/// <summary>
/// Ground target marker for the Arrow Shower and Fire Arrows power-ups.
/// Short-lived (about 1.6s total): a soft wash and glowing core fill the impact zone, a ring
/// closes in as the volley falls (the countdown), four spinning arc brackets orbit the ring,
/// and the marker flashes hot right before impact. On landing it fires a spark burst and a
/// shockwave ring. Fire Arrows add rising embers and a hotter, flickering palette.
/// Flat and cheap: a few small meshes, LineRenderers and one particle system, all destroyed at the end.
/// Call ArrowTargetIndicator.Show(...) and it cleans itself up.
/// </summary>
public class ArrowTargetIndicator : MonoBehaviour
{
    const int Segments = 48;
    const int ArcPoints = 8;
    const int ArcCount = 4;
    const float CloseMax = 1.0f;        // closing time is capped so the marker stays short
    const float ImpactHold = 0.12f;     // brief hold on the hot flash before the burst
    const float FadeOutTime = 0.6f;
    const float GroundOffset = 0.06f;
    const float RingOffset = 0.09f;

    // Team colours: blue = your arrows, red = the opponent's.
    static readonly Color FriendlyColor = new Color(0.40f, 0.70f, 1f);
    static readonly Color FriendlyHot = new Color(0.82f, 0.93f, 1f);
    static readonly Color EnemyColor = new Color(1f, 0.38f, 0.36f);
    static readonly Color EnemyHot = new Color(1f, 0.78f, 0.74f);

    float radius;
    float closeTime;
    float elapsed;
    bool fire;
    bool impactFired;
    Color baseColor;
    Color hotColor;
    float baseRingWidth;

    Transform fillTransform;
    Transform coreTransform;
    Mesh fillMesh;
    Mesh coreMesh;
    Material fillMat;
    Material coreMat;
    Material ringMat;
    Material arcMat;
    Material shockMat;
    Material particleMat;

    LineRenderer ring;
    LineRenderer shock;
    LineRenderer[] arcs;
    ParticleSystem sparks;
    ParticleSystem embers;

    /// <summary>
    /// Spawns the marker at the impact centre. radius and duration should match the volley.
    /// </summary>
    public static void Show(Vector3 center, float radius, float duration, bool fire, int casterTeam)
    {
        if (radius <= 0.01f) return;

        GameObject go = new GameObject("[ArrowTargetIndicator]");
        ArrowTargetIndicator indicator = go.AddComponent<ArrowTargetIndicator>();
        bool friendly = casterTeam == GameModeManager.LocalTeamId;
        indicator.Setup(center, radius, Mathf.Min(CloseMax, Mathf.Max(0.4f, duration)), fire, friendly);
    }

    void Setup(Vector3 center, float r, float close, bool isFire, bool friendly)
    {
        radius = r;
        closeTime = close;
        fire = isFire;
        baseColor = friendly ? FriendlyColor : EnemyColor;
        hotColor = friendly ? FriendlyHot : EnemyHot;

        // Sit on the ground under the impact point, not at the caster's height.
        float groundY = center.y;
        if (Physics.Raycast(center + Vector3.up * 15f, Vector3.down, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore))
        {
            groundY = hit.point.y;
        }
        transform.position = new Vector3(center.x, groundY, center.z);

        fillMat = MakeMaterial("ArrowTarget_Wash");
        coreMat = MakeMaterial("ArrowTarget_Core");
        ringMat = MakeMaterial("ArrowTarget_Ring");
        arcMat = MakeMaterial("ArrowTarget_Arc");
        shockMat = MakeMaterial("ArrowTarget_Shock");
        particleMat = MakeMaterial("ArrowTarget_Spark");

        // Soft outer wash
        fillTransform = MakeDisc("Wash", GroundOffset, fillMat, out fillMesh);
        // Brighter inner core
        coreTransform = MakeDisc("Core", GroundOffset + 0.01f, coreMat, out coreMesh);

        // Closing ring (countdown)
        ring = MakeLine("Ring", RingOffset, ringMat, Segments, true);
        baseRingWidth = Mathf.Max(0.1f, radius * 0.016f);
        ring.widthMultiplier = baseRingWidth;

        // Shockwave, used after landing
        shock = MakeLine("Shock", RingOffset, shockMat, Segments, true);
        shock.widthMultiplier = baseRingWidth * 0.7f;

        // Spinning arc brackets
        arcs = new LineRenderer[ArcCount];
        for (int i = 0; i < ArcCount; i++)
        {
            arcs[i] = MakeLine("Arc" + i, RingOffset + 0.01f, arcMat, ArcPoints, false);
            arcs[i].widthMultiplier = baseRingWidth * 1.2f;
        }

        // Impact sparks (burst fired once on landing)
        sparks = MakeParticles("Sparks", false);

        // Rising embers for fire arrows only
        if (fire)
        {
            embers = MakeParticles("Embers", true);
            embers.Play();
        }
    }

    void Update()
    {
        elapsed += Time.deltaTime;

        float closeT = Mathf.Clamp01(elapsed / closeTime);       // 0 = volley launched, 1 = arrows about to land
        float landT = elapsed - closeTime;                       // time since landing
        float fadeT = Mathf.Clamp01((landT - ImpactHold) / FadeOutTime);

        if (landT >= ImpactHold && !impactFired)
        {
            impactFired = true;
            OnImpact();
        }

        if (fadeT >= 1f)
        {
            Destroy(gameObject);
            return;
        }
        float alive = 1f - fadeT;

        // Ease-out closing ring: starts wide, tightens onto the impact radius
        float e = 1f - Mathf.Pow(1f - closeT, 3f);
        float ringR = Mathf.Lerp(radius * 1.4f, radius, e);

        float pulse = 0.5f + 0.5f * Mathf.Sin(elapsed * (fire ? 18f : 10f));
        float flicker = fire
            ? 0.85f + 0.15f * Mathf.Sin(elapsed * 23f) * Mathf.Sin(elapsed * 7.3f)
            : 1f;

        // Flash hot just before landing
        float hot = Mathf.Clamp01((closeT - 0.8f) / 0.2f);
        Color mainColor = Color.Lerp(baseColor, hotColor, hot);

        // Wash and core
        fillMat.color = WithAlpha(mainColor, Mathf.Lerp(0.04f, 0.09f, e) * (0.9f + 0.1f * pulse) * flicker * alive);
        fillTransform.localScale = new Vector3(radius, 1f, radius);
        coreMat.color = WithAlpha(hotColor, Mathf.Lerp(0f, 0.2f, e * e) * (0.8f + 0.2f * pulse) * flicker * alive);
        coreTransform.localScale = new Vector3(radius * 0.5f, 1f, radius * 0.5f);

        // Closing ring
        ringMat.color = WithAlpha(mainColor, Mathf.Lerp(0.25f, 0.5f, e) * alive);
        ring.widthMultiplier = baseRingWidth * (fire ? 1f + 0.15f * pulse : 1f);
        SetCircle(ring, ringR, Segments);

        // Spinning brackets ride just outside the ring
        float spin = elapsed * (fire ? 5f : 3f);
        arcMat.color = WithAlpha(hotColor, 0.9f * alive);
        for (int k = 0; k < ArcCount; k++)
        {
            float a0 = spin + k * Mathf.PI * 0.5f;
            float arcR = ringR * 1.1f;
            for (int j = 0; j < ArcPoints; j++)
            {
                float a = a0 - 0.32f + j / (float)(ArcPoints - 1) * 0.64f;
                arcs[k].SetPosition(j, new Vector3(Mathf.Cos(a) * arcR, RingOffset + 0.01f, Mathf.Sin(a) * arcR));
            }
        }

        // Shockwave: expands and fades after landing
        float shockA = fadeT > 0f ? 0.5f * alive : 0f;
        shockMat.color = WithAlpha(hotColor, shockA);
        float shockR = Mathf.Lerp(radius, radius * 1.3f, fadeT);
        SetCircle(shock, shockR, Segments);
    }

    void OnImpact()
    {
        if (sparks != null) sparks.Emit(12);
        if (embers != null)
        {
            var em = embers.emission;
            em.rateOverTime = 0f;
        }
    }

    void OnDestroy()
    {
        DestroyIfSet(fillMesh);
        DestroyIfSet(coreMesh);
        DestroyIfSet(fillMat);
        DestroyIfSet(coreMat);
        DestroyIfSet(ringMat);
        DestroyIfSet(arcMat);
        DestroyIfSet(shockMat);
        DestroyIfSet(particleMat);
    }

    // ---------- builders ----------

    Transform MakeDisc(string name, float y, Material mat, out Mesh mesh)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, y, 0f);

        mesh = BuildDisc(Segments);
        mesh.name = name + "_Disc";
        MeshFilter mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.sharedMaterial = mat;
        return go.transform;
    }

    LineRenderer MakeLine(string name, float y, Material mat, int count, bool loop)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, y, 0f);

        LineRenderer lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = loop;
        lr.positionCount = count;
        lr.numCornerVertices = 2;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sharedMaterial = mat;
        return lr;
    }

    ParticleSystem MakeParticles(string name, bool isEmbers)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, GroundOffset + 0.05f, 0f);

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = isEmbers ? 40 : 40;

        if (isEmbers)
        {
            main.duration = 2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.07f, 0.14f);
            main.startColor = new Color(baseColor.r, baseColor.g, baseColor.b, 0.7f);
            main.gravityModifier = -0.35f;           // rise
            var emission = ps.emission;
            emission.rateOverTime = 14f;
        }
        else
        {
            main.duration = 0.5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
            main.startColor = hotColor;
            main.gravityModifier = 0.5f;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
        }

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = Mathf.Max(0.1f, radius * 0.8f);

        ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>();
        pr.renderMode = ParticleSystemRenderMode.Billboard;
        pr.sharedMaterial = particleMat;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pr.receiveShadows = false;

        return ps;
    }

    // ---------- helpers ----------

    void SetCircle(LineRenderer lr, float r, int n)
    {
        float tau = Mathf.PI * 2f;
        for (int i = 0; i < n; i++)
        {
            float a = i / (float)n * tau;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
        }
    }

    static Color WithAlpha(Color c, float a)
    {
        c.a = Mathf.Clamp01(a);
        return c;
    }

    static Material MakeMaterial(string name)
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");

        Material m = new Material(shader);
        m.name = name;
        m.color = Color.white;
        return m;
    }

    static void DestroyIfSet(Object o)
    {
        if (o != null) Destroy(o);
    }

    static Mesh BuildDisc(int segments)
    {
        Vector3[] verts = new Vector3[segments + 1];
        int[] tris = new int[segments * 3];

        verts[0] = Vector3.zero;
        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            verts[i + 1] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            tris[i * 3] = 0;
            tris[i * 3 + 1] = i + 1;
            tris[i * 3 + 2] = (i + 1) % segments + 1;
        }

        Mesh mesh = new Mesh();
        mesh.vertices = verts;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
