using UnityEngine;

/// <summary>
/// Rolling Wood path marker: soft chevrons (›››) only, no lane fill and no borders.
/// The chevrons slide down the lane ahead of the log in its roll direction, fading in as they
/// leave the log and fading out toward the far end. Once the log has covered 30% of its path,
/// the whole marker fades away. Team colour: blue for yours, red for the opponent's.
/// Call RollingWoodIndicator.Show(...) and it cleans itself up.
/// </summary>
public class RollingWoodIndicator : MonoBehaviour
{
    const float GroundOffset = 0.07f;
    const float MinDuration = 0.6f;
    const int ChevronCount = 4;
    const float ChevronCycle = 0.9f;      // seconds for a chevron to travel the remaining lane
    const float HideAtProgress = 0.3f;    // hide once the log has covered this much of its path
    const float HideFadeTime = 0.3f;

    static readonly Color FriendlyColor = new Color(0.40f, 0.70f, 1f);
    static readonly Color FriendlyHot = new Color(0.82f, 0.93f, 1f);
    static readonly Color EnemyColor = new Color(1f, 0.38f, 0.36f);
    static readonly Color EnemyHot = new Color(1f, 0.78f, 0.74f);

    Vector3 origin;
    Vector3 dir;
    Vector3 right;
    float length;
    float width;
    float duration;
    float elapsed;
    float hideStart = -1f;

    Material chevronMat;
    LineRenderer[] chevrons;

    /// <summary>
    /// Spawns the marker. start is the log's ground spawn point, dir is its roll direction,
    /// length is the roll distance, width is the log's width, duration is the roll time,
    /// and casterTeam is the team that cast it (colour is chosen from the local player's view).
    /// </summary>
    public static void Show(Vector3 start, Vector3 dir, float length, float width, float duration, int casterTeam)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.001f || length <= 0.1f) return;

        GameObject go = new GameObject("[RollingWoodIndicator]");
        RollingWoodIndicator indicator = go.AddComponent<RollingWoodIndicator>();
        bool friendly = casterTeam == GameModeManager.LocalTeamId;
        indicator.Setup(start, dir.normalized, length, Mathf.Max(0.8f, width), Mathf.Max(MinDuration, duration), friendly);
    }

    void Setup(Vector3 start, Vector3 direction, float len, float w, float dur, bool friendly)
    {
        origin = start;
        origin.y += GroundOffset;
        dir = direction;
        right = Vector3.Cross(Vector3.up, dir).normalized;
        length = len;
        width = w;
        duration = dur;
        transform.position = Vector3.zero;

        Color baseColor = friendly ? FriendlyColor : EnemyColor;
        Color hotColor = friendly ? FriendlyHot : EnemyHot;

        chevronMat = MakeMaterial("RollWood_Chevron");
        chevronMat.color = Color.Lerp(baseColor, hotColor, 0.15f);

        chevrons = new LineRenderer[ChevronCount];
        for (int i = 0; i < ChevronCount; i++)
        {
            GameObject go = new GameObject("Chevron" + i);
            go.transform.SetParent(transform, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = false;
            lr.positionCount = 3;
            lr.numCornerVertices = 3;
            lr.numCapVertices = 3;
            lr.widthMultiplier = Mathf.Max(0.25f, width * 0.13f);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = chevronMat;
            chevrons[i] = lr;
        }

        Update();
    }

    void Update()
    {
        elapsed += Time.deltaTime;

        // Log progress along its path (eased to match momentum)
        float t = Mathf.Clamp01(elapsed / duration);
        float progress = t * t * (3f - 2f * t);
        float edge = length * progress;

        // Hide once the log has covered 30% of the path
        if (hideStart < 0f && progress >= HideAtProgress) hideStart = elapsed;
        float alive = 1f;
        if (hideStart >= 0f)
        {
            float h = Mathf.Clamp01((elapsed - hideStart) / HideFadeTime);
            if (h >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            alive = 1f - h * h * (3f - 2f * h);
        }

        float appear = Mathf.Clamp01(elapsed / 0.2f);
        UpdateChevrons(edge, alive * appear);
    }

    // Chevrons loop from just ahead of the log to the far end, fading in, then out toward the end.
    void UpdateChevrons(float edge, float alive)
    {
        float ahead = edge + Mathf.Max(0.6f, width * 0.4f);
        float remaining = length - ahead;
        float arm = width * 0.38f;
        float tipOffset = arm * 0.7f;

        for (int i = 0; i < ChevronCount; i++)
        {
            LineRenderer lr = chevrons[i];
            if (remaining < 0.5f)
            {
                lr.enabled = false;
                continue;
            }
            lr.enabled = true;

            float phase = Mathf.Repeat(elapsed / ChevronCycle + i / (float)ChevronCount, 1f);
            float d = ahead + phase * remaining;
            Vector3 c = origin + dir * d;

            lr.SetPosition(0, c - right * arm - dir * tipOffset);
            lr.SetPosition(1, c);
            lr.SetPosition(2, c + right * arm - dir * tipOffset);

            float fadeIn = Mathf.Clamp01(phase / 0.2f);
            float a = Mathf.Min(1f, 1.4f * LaneFade(d)) * fadeIn * alive;
            Color col = new Color(1f, 1f, 1f, a);
            lr.startColor = col;
            lr.endColor = col;
        }
    }

    // 1 at the start of the lane, easing to 0 at the far end
    float LaneFade(float d)
    {
        float f = 1f - Mathf.Clamp01(d / Mathf.Max(0.01f, length));
        return f * f * (3f - 2f * f);
    }

    void OnDestroy()
    {
        if (chevronMat != null) Destroy(chevronMat);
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
}
