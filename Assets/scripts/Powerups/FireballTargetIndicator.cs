using UnityEngine;

/// <summary>
/// Big Fireball target marker: a "lock-on" reticle, different from the arrow circle.
/// Four arc segments slowly spin and tighten onto the blast radius, four ticks point inward
/// from the gaps, a hot centre dot swells, and a faint flickering fill warms the zone.
/// On impact the arcs burst outward and everything fades. Team colour: blue = yours,
/// red = the opponent's. A few LineRenderers and two tiny meshes; destroyed when done.
/// Call FireballTargetIndicator.Show(...) and it cleans itself up.
/// </summary>
public class FireballTargetIndicator : MonoBehaviour
{
    const int ArcCount = 4;
    const int ArcPoints = 12;
    const float ArcSpan = 60f * Mathf.Deg2Rad;     // each arc covers 60°, leaving 30° gaps
    const int DiscSegments = 40;
    const float ImpactFade = 0.45f;
    const float GroundOffset = 0.06f;

    static readonly Color FriendlyColor = new Color(0.40f, 0.70f, 1f);
    static readonly Color FriendlyHot = new Color(0.82f, 0.93f, 1f);
    static readonly Color EnemyColor = new Color(1f, 0.38f, 0.36f);
    static readonly Color EnemyHot = new Color(1f, 0.78f, 0.74f);

    float radius;
    float flightTime;
    float elapsed;
    Color baseColor;
    Color hotColor;

    LineRenderer[] arcs;
    LineRenderer[] ticks;
    Transform fillT;
    Transform dotT;
    Mesh discMesh;
    Material arcMat;
    Material tickMat;
    Material fillMat;
    Material dotMat;

    /// <summary>center = impact point, radius = blast radius, flightTime = seconds until impact.</summary>
    /// <summary>Turned off for now (user request 2026-11-27). Set true to show the marker again.</summary>
    public static bool Enabled = false;

    public static void Show(Vector3 center, float radius, float flightTime, int casterTeam)
    {
        if (!Enabled) return;
        if (radius <= 0.01f) return;
        GameObject go = new GameObject("[FireballTargetIndicator]");
        FireballTargetIndicator ind = go.AddComponent<FireballTargetIndicator>();
        bool friendly = casterTeam == GameModeManager.LocalTeamId;
        ind.Setup(center, radius, Mathf.Clamp(flightTime, 0.4f, 3f), friendly);
    }

    void Setup(Vector3 center, float r, float flight, bool friendly)
    {
        radius = r;
        flightTime = flight;
        baseColor = friendly ? FriendlyColor : EnemyColor;
        hotColor = friendly ? FriendlyHot : EnemyHot;

        float groundY = center.y;
        if (Physics.Raycast(center + Vector3.up * 15f, Vector3.down, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore))
            groundY = hit.point.y;
        transform.position = new Vector3(center.x, groundY + GroundOffset, center.z);

        arcMat = MakeMaterial("Fireball_Arc");
        tickMat = MakeMaterial("Fireball_Tick");
        fillMat = MakeMaterial("Fireball_Fill");
        dotMat = MakeMaterial("Fireball_Dot");

        discMesh = BuildDisc(DiscSegments);
        fillT = MakeDisc("Fill", fillMat, 0f);
        dotT = MakeDisc("Dot", dotMat, 0.02f);

        float lineW = Mathf.Max(0.16f, radius * 0.035f);
        arcs = new LineRenderer[ArcCount];
        ticks = new LineRenderer[ArcCount];
        for (int i = 0; i < ArcCount; i++)
        {
            arcs[i] = MakeLine("Arc" + i, arcMat, ArcPoints, lineW);
            ticks[i] = MakeLine("Tick" + i, tickMat, 2, lineW * 0.9f);
        }

        Update();
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / flightTime);
        float fadeT = Mathf.Clamp01((elapsed - flightTime) / ImpactFade);
        if (fadeT >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        float alive = 1f - fadeT * fadeT * (3f - 2f * fadeT);
        float appear = Mathf.Clamp01(elapsed / 0.15f);
        float e = 1f - Mathf.Pow(1f - t, 3f);
        float flicker = 0.88f + 0.12f * Mathf.Sin(elapsed * 21f) * Mathf.Sin(elapsed * 7.7f);
        float lockOn = Mathf.Clamp01((t - 0.8f) / 0.2f);   // last 20%: snap bright
        Color lineColor = Color.Lerp(baseColor, hotColor, 0.2f + 0.6f * lockOn);

        // Arcs tighten onto the radius while spinning; slow the spin as they lock on, burst out on impact
        float arcR = Mathf.Lerp(radius * 1.4f, radius, e) * (1f + 0.3f * fadeT);
        float spin = elapsed * Mathf.Lerp(2.2f, 0.4f, e);
        arcMat.color = WithAlpha(lineColor, 0.9f * appear * alive);
        for (int i = 0; i < ArcCount; i++)
        {
            float start = spin + i * Mathf.PI * 0.5f - ArcSpan * 0.5f;
            for (int j = 0; j < ArcPoints; j++)
            {
                float a = start + ArcSpan * j / (ArcPoints - 1);
                arcs[i].SetPosition(j, new Vector3(Mathf.Cos(a) * arcR, 0f, Mathf.Sin(a) * arcR));
            }

            // Inward tick in the gap after this arc
            float ta = spin + i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
            Vector3 td = new Vector3(Mathf.Cos(ta), 0f, Mathf.Sin(ta));
            ticks[i].SetPosition(0, td * (arcR * 1.12f));
            ticks[i].SetPosition(1, td * (arcR * 0.86f));
        }
        tickMat.color = WithAlpha(lineColor, 0.75f * appear * alive);

        // Flickering warm fill
        fillMat.color = WithAlpha(baseColor, Mathf.Lerp(0.05f, 0.14f, e) * flicker * appear * alive);
        fillT.localScale = new Vector3(arcR, 1f, arcR);

        // Hot centre dot swells as the fireball arrives
        float dotR = radius * Mathf.Lerp(0.04f, 0.14f, e) * (1f + 0.15f * Mathf.Sin(elapsed * 12f));
        dotMat.color = WithAlpha(hotColor, 0.85f * flicker * appear * alive);
        dotT.localScale = new Vector3(dotR, 1f, dotR);
    }

    void OnDestroy()
    {
        if (discMesh != null) Destroy(discMesh);
        if (arcMat != null) Destroy(arcMat);
        if (tickMat != null) Destroy(tickMat);
        if (fillMat != null) Destroy(fillMat);
        if (dotMat != null) Destroy(dotMat);
    }

    LineRenderer MakeLine(string name, Material mat, int count, float w)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        LineRenderer lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = false;
        lr.positionCount = count;
        lr.numCornerVertices = 2;
        lr.numCapVertices = 3;
        lr.widthMultiplier = w;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sharedMaterial = mat;
        return lr;
    }

    Transform MakeDisc(string name, Material mat, float y)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, y, 0f);
        go.AddComponent<MeshFilter>().sharedMesh = discMesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.sharedMaterial = mat;
        return go.transform;
    }

    static Mesh BuildDisc(int segments)
    {
        Vector3[] v = new Vector3[segments + 1];
        int[] tris = new int[segments * 3];
        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            v[i + 1] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            tris[i * 3] = 0;
            tris[i * 3 + 1] = i + 1;
            tris[i * 3 + 2] = (i + 1) % segments + 1;
        }
        Mesh m = new Mesh { name = "FireballTarget_Disc" };
        m.vertices = v;
        m.triangles = tris;
        m.RecalculateBounds();
        return m;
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
        Material m = new Material(shader) { name = name };
        m.color = Color.white;
        return m;
    }
}
