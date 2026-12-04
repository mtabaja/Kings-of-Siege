using UnityEngine;

/// <summary>
/// Shared helpers for the soft ground markers (arrow target, rolling wood lane).
/// Everything fades through vertex-colour alpha gradients instead of hard flat shapes,
/// and particles use a generated round glow texture instead of square quads.
/// One alpha-blended Sprites/Default material per element; meshes are tiny.
/// </summary>
public static class KoSSoftFx
{
    static Texture2D glowTex;

    /// <summary>Round, soft-edged white glow (generated once, 64x64).</summary>
    public static Texture2D GlowTexture
    {
        get
        {
            if (glowTex == null) glowTex = BuildGlow(64);
            return glowTex;
        }
    }

    static Texture2D BuildGlow(int size)
    {
        Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
        t.name = "KoS_SoftGlow";
        t.wrapMode = TextureWrapMode.Clamp;
        t.filterMode = FilterMode.Bilinear;

        Color32[] px = new Color32[size * size];
        float h = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - h) / h;
                float dy = (y - h) / h;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);           // smoothstep falloff
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }

    /// <summary>Alpha-blended unlit material. textured = use the round glow (for particles).</summary>
    public static Material MakeMaterial(string name, bool textured)
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");

        Material m = new Material(shader);
        m.name = name;
        m.mainTexture = textured ? (Texture)GlowTexture : Texture2D.whiteTexture;
        m.color = Color.white;
        return m;
    }

    public static Color WithAlpha(Color c, float a)
    {
        c.a = Mathf.Clamp01(a);
        return c;
    }

    public static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    // ---------- radial band meshes (discs and feathered rings) ----------

    /// <summary>
    /// Concentric bands in the XZ plane. radii[i] and alphas[i] describe each ring of vertices;
    /// alpha blends smoothly between rings. Colour comes from the material, alpha shape from here.
    /// </summary>
    public static Mesh RadialBands(int segments, float[] radii, float[] alphas, string name)
    {
        int rings = radii.Length;
        Vector3[] verts = new Vector3[segments * rings];
        Color[] cols = new Color[verts.Length];
        int[] tris = new int[segments * (rings - 1) * 6];

        for (int r = 0; r < rings; r++)
        {
            for (int i = 0; i < segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                int v = r * segments + i;
                verts[v] = new Vector3(Mathf.Cos(a) * radii[r], 0f, Mathf.Sin(a) * radii[r]);
                cols[v] = new Color(1f, 1f, 1f, alphas[r]);
            }
        }

        int k = 0;
        for (int r = 0; r < rings - 1; r++)
        {
            for (int i = 0; i < segments; i++)
            {
                int i2 = (i + 1) % segments;
                int a0 = r * segments + i;
                int a1 = r * segments + i2;
                int b0 = (r + 1) * segments + i;
                int b1 = (r + 1) * segments + i2;
                tris[k++] = a0; tris[k++] = b0; tris[k++] = b1;
                tris[k++] = a0; tris[k++] = b1; tris[k++] = a1;
            }
        }

        Mesh m = new Mesh();
        m.name = name;
        m.vertices = verts;
        m.colors = cols;
        m.triangles = tris;
        m.RecalculateBounds();
        return m;
    }

    /// <summary>Moves the rings of a RadialBands mesh to new radii (same ring count).</summary>
    public static void SetRadii(Mesh m, Vector3[] buffer, int segments, float[] radii)
    {
        for (int r = 0; r < radii.Length; r++)
        {
            for (int i = 0; i < segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                buffer[r * segments + i] = new Vector3(Mathf.Cos(a) * radii[r], 0f, Mathf.Sin(a) * radii[r]);
            }
        }
        m.vertices = buffer;
        m.RecalculateBounds();
    }

    /// <summary>
    /// Unit open cylinder (radius 1, height 1). Bottom edge alpha 1, fading to 0 at the top.
    /// Scale it (radius, height, radius) to make a soft glowing wall.
    /// </summary>
    public static Mesh FadeWall(int segments, string name)
    {
        Vector3[] verts = new Vector3[segments * 2];
        Color[] cols = new Color[verts.Length];
        int[] tris = new int[segments * 6];

        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            Vector3 p = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            verts[i] = p;
            verts[segments + i] = p + Vector3.up;
            cols[i] = new Color(1f, 1f, 1f, 1f);
            cols[segments + i] = new Color(1f, 1f, 1f, 0f);
        }

        int k = 0;
        for (int i = 0; i < segments; i++)
        {
            int i2 = (i + 1) % segments;
            tris[k++] = i; tris[k++] = segments + i; tris[k++] = segments + i2;
            tris[k++] = i; tris[k++] = segments + i2; tris[k++] = i2;
        }

        Mesh m = new Mesh();
        m.name = name;
        m.vertices = verts;
        m.colors = cols;
        m.triangles = tris;
        m.RecalculateBounds();
        return m;
    }

    // ---------- shared object builders ----------

    public static MeshRenderer MeshObject(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        MeshFilter mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.sharedMaterial = mat;
        return mr;
    }

    /// <summary>Soft round particles (glow texture), local simulation, not playing yet.</summary>
    public static ParticleSystem SoftParticles(Transform parent, string name, Material mat, Vector3 localPos)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 48;

        var emission = ps.emission;
        emission.rateOverTime = 0f;

        // Fade each particle in and out instead of popping
        var col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(g);

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.2f));

        ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>();
        pr.renderMode = ParticleSystemRenderMode.Billboard;
        pr.sharedMaterial = mat;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pr.receiveShadows = false;

        return ps;
    }
}
