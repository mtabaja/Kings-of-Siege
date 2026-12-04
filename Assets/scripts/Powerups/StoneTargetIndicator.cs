using UnityEngine;

/// <summary>
/// Stone Shower target marker: a falling-boulder shadow, different from the arrow circle.
/// A soft dark shadow grows and darkens on the ground as the boulders drop toward it, and a
/// dashed ring in team colour marks the impact radius, slowly turning and pulling inward.
/// On impact the dashes punch outward like a dust ring and fade. Team colour: blue = yours,
/// red = the opponent's. One soft disc mesh and 12 short LineRenderers; destroyed when done.
/// Call StoneTargetIndicator.Show(...) and it cleans itself up.
/// </summary>
public class StoneTargetIndicator : MonoBehaviour
{
    const int DashCount = 12;
    const int DashPoints = 5;
    const float DashFill = 0.55f;          // fraction of each slot covered by a dash
    const int DiscSegments = 40;
    const float ImpactFade = 0.5f;
    const float GroundOffset = 0.06f;

    static readonly Color FriendlyColor = new Color(0.40f, 0.70f, 1f);
    static readonly Color EnemyColor = new Color(1f, 0.38f, 0.36f);
    static readonly Color ShadowColor = new Color(0.05f, 0.04f, 0.06f);

    float radius;
    float fallTime;
    float elapsed;
    Color teamColor;

    LineRenderer[] dashes;
    Transform shadowT;
    Mesh shadowMesh;
    Material dashMat;
    Material shadowMat;

    /// <summary>center = impact point, radius = impact radius, fallTime = seconds until impact.</summary>
    /// <summary>Turned off for now (user request 2026-11-27). Set true to show the marker again.</summary>
    public static bool Enabled = false;

    public static void Show(Vector3 center, float radius, float fallTime, int casterTeam)
    {
        if (!Enabled) return;
        if (radius <= 0.01f) return;
        GameObject go = new GameObject("[StoneTargetIndicator]");
        StoneTargetIndicator ind = go.AddComponent<StoneTargetIndicator>();
        bool friendly = casterTeam == GameModeManager.LocalTeamId;
        ind.Setup(center, radius, Mathf.Clamp(fallTime, 0.4f, 3f), friendly);
    }

    void Setup(Vector3 center, float r, float fall, bool friendly)
    {
        radius = r;
        fallTime = fall;
        teamColor = friendly ? FriendlyColor : EnemyColor;

        float groundY = center.y;
        if (Physics.Raycast(center + Vector3.up * 15f, Vector3.down, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore))
            groundY = hit.point.y;
        transform.position = new Vector3(center.x, groundY + GroundOffset, center.z);

        dashMat = MakeMaterial("Stone_Dash");
        shadowMat = MakeMaterial("Stone_Shadow");

        // Soft shadow: dark centre fading to transparent at the edge
        shadowMesh = BuildSoftDisc(DiscSegments);
        GameObject sh = new GameObject("Shadow");
        sh.transform.SetParent(transform, false);
        sh.AddComponent<MeshFilter>().sharedMesh = shadowMesh;
        MeshRenderer mr = sh.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.sharedMaterial = shadowMat;
        shadowT = sh.transform;

        float lineW = Mathf.Max(0.16f, radius * 0.04f);
        dashes = new LineRenderer[DashCount];
        for (int i = 0; i < DashCount; i++)
        {
            GameObject go = new GameObject("Dash" + i);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = false;
            lr.positionCount = DashPoints;
            lr.numCapVertices = 3;
            lr.widthMultiplier = lineW;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = dashMat;
            dashes[i] = lr;
        }

        Update();
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / fallTime);
        float fadeT = Mathf.Clamp01((elapsed - fallTime) / ImpactFade);
        if (fadeT >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        float alive = 1f - fadeT * fadeT * (3f - 2f * fadeT);
        float appear = Mathf.Clamp01(elapsed / 0.15f);
        float fall = t * t;                                  // accelerates like a falling rock

        // Shadow grows and darkens as the boulders come down
        float shadowR = radius * Mathf.Lerp(0.35f, 0.95f, fall) * (1f + 0.1f * fadeT);
        shadowT.localScale = new Vector3(shadowR, 1f, shadowR);
        shadowMat.color = WithAlpha(ShadowColor, Mathf.Lerp(0.15f, 0.5f, fall) * appear * alive);

        // Dashed ring turns slowly and pulls in a little; punches outward on impact
        float ringR = radius * Mathf.Lerp(1.12f, 1f, fall) * (1f + 0.35f * fadeT);
        float turn = -elapsed * 0.6f;
        float slot = Mathf.PI * 2f / DashCount;
        float half = slot * DashFill * 0.5f;
        dashMat.color = WithAlpha(teamColor, Mathf.Lerp(0.55f, 0.85f, fall) * appear * alive);
        for (int i = 0; i < DashCount; i++)
        {
            float mid = turn + i * slot;
            for (int j = 0; j < DashPoints; j++)
            {
                float a = mid - half + (2f * half) * j / (DashPoints - 1);
                dashes[i].SetPosition(j, new Vector3(Mathf.Cos(a) * ringR, 0f, Mathf.Sin(a) * ringR));
            }
        }
    }

    void OnDestroy()
    {
        if (shadowMesh != null) Destroy(shadowMesh);
        if (dashMat != null) Destroy(dashMat);
        if (shadowMat != null) Destroy(shadowMat);
    }

    // Disc with a dark centre that fades out toward the rim (vertex alpha).
    static Mesh BuildSoftDisc(int segments)
    {
        float[] radii = { 0f, 0.6f, 1f };
        float[] alphas = { 1f, 0.75f, 0f };
        int rings = radii.Length;
        Vector3[] v = new Vector3[segments * rings];
        Color[] c = new Color[v.Length];
        for (int r = 0; r < rings; r++)
        {
            for (int i = 0; i < segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                v[r * segments + i] = new Vector3(Mathf.Cos(a) * radii[r], 0f, Mathf.Sin(a) * radii[r]);
                c[r * segments + i] = new Color(1f, 1f, 1f, alphas[r]);
            }
        }
        int[] tris = new int[segments * (rings - 1) * 6];
        int k = 0;
        for (int r = 0; r < rings - 1; r++)
        {
            for (int i = 0; i < segments; i++)
            {
                int i2 = (i + 1) % segments;
                int a0 = r * segments + i, a1 = r * segments + i2;
                int b0 = (r + 1) * segments + i, b1 = (r + 1) * segments + i2;
                tris[k++] = a0; tris[k++] = b0; tris[k++] = b1;
                tris[k++] = a0; tris[k++] = b1; tris[k++] = a1;
            }
        }
        Mesh m = new Mesh { name = "StoneTarget_Shadow" };
        m.vertices = v;
        m.colors = c;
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
