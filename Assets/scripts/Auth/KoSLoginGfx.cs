using System;
using System.Collections.Generic;
using UnityEngine;

namespace Siege.Auth
{
    /// <summary>
    /// Procedural, anti-aliased sprites for the login screen (rounded panels, pills, shield crest,
    /// spinner, icons). Generated once and cached, so the screen needs no imported art.
    /// </summary>
    internal static class KoSLoginGfx
    {
        private static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

        public static readonly Color GoldTop = new Color(1f, 0.9f, 0.45f);
        public static readonly Color GoldBottom = new Color(0.88f, 0.52f, 0.07f);
        public static readonly Color GoldEdge = new Color(0.42f, 0.22f, 0.02f);
        public static readonly Color Navy = new Color(0.07f, 0.11f, 0.28f);
        public static readonly Color NavyDeep = new Color(0.025f, 0.04f, 0.12f);

        // ───────────────────────────── shapes ─────────────────────────────

        /// <summary>Rounded rectangle with vertical gradient, border, gloss and bevel; 9-sliced by its radius.</summary>
        public static Sprite Rounded(float radius, Color top, Color bottom, Color border, float borderPx, float gloss)
        {
            int size = Mathf.CeilToInt(radius * 2f + 8f);
            string key = "R" + radius + top + bottom + border + borderPx + gloss;
            return Get(key, () =>
            {
                float hx = size / 2f, r = radius;
                var px = new Color[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float d = BoxSdf(x + 0.5f - hx, y + 0.5f - hx, hx - 1f, hx - 1f, r);
                        float t = (y + 0.5f) / size;
                        Color c = Color.Lerp(bottom, top, t);
                        float inside = -d;
                        if (gloss > 0f)
                        {
                            float g = Mathf.Clamp01((t - 0.5f) / 0.35f) * Mathf.Clamp01((inside - borderPx) / 4f);
                            c = Color.Lerp(c, new Color(1f, 1f, 1f, c.a), gloss * 0.45f * g);
                        }
                        float bevel = Mathf.Clamp01(1f - (inside - borderPx) / 5f) * (1f - t);
                        c = Color.Lerp(c, new Color(c.r * 0.65f, c.g * 0.65f, c.b * 0.65f, c.a), bevel * 0.6f);
                        if (borderPx > 0f)
                        {
                            float b = Mathf.Clamp01(borderPx + 0.5f - inside);
                            c = Color.Lerp(c, border, b);
                        }
                        c.a *= Mathf.Clamp01(0.5f - d);
                        px[y * size + x] = c;
                    }
                float bd = Mathf.Ceil(radius + 2f);
                return Build(size, size, px, new Vector4(bd, bd, bd, bd));
            });
        }

        /// <summary>Pill (fully rounded ends) at the given radius.</summary>
        public static Sprite Pill(float radius, Color top, Color bottom, Color border, float borderPx, float gloss)
            => Rounded(radius, top, bottom, border, borderPx, gloss);

        /// <summary>Soft blurred rounded rect used as a drop shadow (white, tint it).</summary>
        public static Sprite Shadow(float radius, float blur)
        {
            int size = Mathf.CeilToInt((radius + blur) * 2f + 8f);
            return Get("S" + radius + "_" + blur, () =>
            {
                float h = size / 2f;
                var px = new Color[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float d = BoxSdf(x + 0.5f - h, y + 0.5f - h, h - blur - 1f, h - blur - 1f, radius);
                        float a = Mathf.Clamp01(1f - (d + blur * 0.15f) / blur);
                        a = a * a * (3f - 2f * a);
                        px[y * size + x] = new Color(1f, 1f, 1f, a);
                    }
                float bd = Mathf.Ceil(radius + blur + 2f);
                return Build(size, size, px, new Vector4(bd, bd, bd, bd));
            });
        }

        /// <summary>Radial glow, white centre to clear edge.</summary>
        public static Sprite Glow()
        {
            return Get("Glow", () =>
            {
                const int S = 128;
                var px = new Color[S * S];
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        float dx = (x + 0.5f) / S * 2f - 1f, dy = (y + 0.5f) / S * 2f - 1f;
                        float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                        px[y * S + x] = new Color(1f, 1f, 1f, a * a);
                    }
                return Build(S, S, px, Vector4.zero);
            });
        }

        /// <summary>Full-screen vertical gradient (top to bottom colours).</summary>
        public static Sprite Gradient(Color top, Color bottom)
        {
            return Get("G" + top + bottom, () =>
            {
                const int H = 256;
                var px = new Color[4 * H];
                for (int y = 0; y < H; y++)
                {
                    Color c = Color.Lerp(bottom, top, y / (H - 1f));
                    for (int x = 0; x < 4; x++) px[y * 4 + x] = c;
                }
                return Build(4, H, px, Vector4.zero);
            });
        }

        /// <summary>Heraldic shield: gold rim, navy field with a gold chevron and gloss.</summary>
        public static Sprite Shield()
        {
            return Get("Shield", () =>
            {
                const int W = 220, H = 256;
                var px = new Color[W * H];
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        float u = (x + 0.5f) / W * 2f - 1f;           // -1..1
                        float v = (y + 0.5f) / H;                     // 0 bottom .. 1 top
                        float d = ShieldSdf(u, v) * W * 0.5f;         // pixels, <0 inside
                        float inside = -d;
                        Color c;
                        float rim = 13f;
                        if (inside < rim)
                        {
                            float t = Mathf.Clamp01(v * 0.8f + 0.1f + u * 0.12f);
                            c = Color.Lerp(GoldBottom, GoldTop, t);
                            float edge = Mathf.Min(inside, rim - inside);
                            if (edge < 2.2f) c = Color.Lerp(GoldEdge, c, edge / 2.2f);
                        }
                        else
                        {
                            c = Color.Lerp(new Color(0.05f, 0.09f, 0.3f), new Color(0.16f, 0.27f, 0.68f), v);
                            // gold chevron
                            float chev = Mathf.Abs(v - (0.42f + Mathf.Abs(u) * 0.38f));
                            if (chev < 0.055f)
                            {
                                Color g = Color.Lerp(GoldBottom, GoldTop, v);
                                c = Color.Lerp(c, g, Mathf.Clamp01((0.055f - chev) * H * 0.5f));
                            }
                            // gloss on the upper left
                            float gl = Mathf.Clamp01((v - 0.55f) / 0.45f) * Mathf.Clamp01(1f - (u + 0.2f));
                            c = Color.Lerp(c, Color.white, gl * 0.18f);
                        }
                        c.a = Mathf.Clamp01(0.5f - d);
                        px[y * W + x] = c;
                    }
                return Build(W, H, px, Vector4.zero);
            });
        }

        /// <summary>Spinner arc (3/4 ring) with a fading tail.</summary>
        public static Sprite Spinner()
        {
            return Get("Spin", () =>
            {
                const int S = 128;
                var px = new Color[S * S];
                float r = S / 2f - 2f, th = 12f;
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        float dx = x + 0.5f - S / 2f, dy = y + 0.5f - S / 2f;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float ring = Mathf.Clamp01(th / 2f + 0.5f - Mathf.Abs(d - (r - th / 2f)));
                        float ang = (Mathf.Atan2(dy, dx) / (Mathf.PI * 2f) + 1f) % 1f;
                        float a = ang < 0.75f ? Mathf.Pow(ang / 0.75f, 1.4f) : 0f;
                        px[y * S + x] = new Color(1f, 1f, 1f, ring * a);
                    }
                return Build(S, S, px, Vector4.zero);
            });
        }

        // ───────────────────────────── icons (white, tint them) ─────────────────────────────

        public static Sprite IconMail()
        {
            return Icon("Mail", (x, y) =>
            {
                float body = -BoxSdf(x, y, 26f, 19f, 5f);
                float outline = Mathf.Clamp01(Mathf.Min(body, 6f - body) + 0.5f);
                // V flap
                float flap = Mathf.Abs(y - (14f - Mathf.Abs(x) * 0.72f));
                float v = Mathf.Clamp01(3.2f - flap) * (body > 0f ? 1f : 0f) * (y > -6f ? 1f : 0f);
                return Mathf.Max(outline, v);
            });
        }

        public static Sprite IconLock()
        {
            return Icon("Lock", (x, y) =>
            {
                float body = Mathf.Clamp01(0.5f - BoxSdf(x, y + 9f, 20f, 15f, 5f));
                float dr = Mathf.Sqrt(x * x + (y - 8f) * (y - 8f));
                float shackle = Mathf.Clamp01(3.6f - Mathf.Abs(dr - 12.5f)) * (y > 5f ? 1f : 0f);
                float legs = (Mathf.Abs(Mathf.Abs(x) - 12.5f) < 3.6f && y > 2f && y <= 8f) ? 1f : 0f;
                float hole = Mathf.Clamp01(4.5f - Mathf.Sqrt(x * x + (y + 7f) * (y + 7f)));
                return Mathf.Max(Mathf.Max(body, shackle), legs) * (1f - hole);
            });
        }

        public static Sprite IconPerson()
        {
            return Icon("Person", (x, y) =>
            {
                float head = Mathf.Clamp01(10.5f - Mathf.Sqrt(x * x + (y - 11f) * (y - 11f)));
                float dr = Mathf.Sqrt(x * x / 1.15f + (y + 24f) * (y + 24f));
                float body = Mathf.Clamp01(23f - dr) * (y > -24f + 4f ? 1f : 0f) * (y < -3f ? 1f : 0f);
                return Mathf.Max(head, body);
            });
        }

        public static Sprite IconClose()
        {
            return Icon("Close", (x, y) =>
            {
                float a = Mathf.Abs(x - y) / 1.4142f, b = Mathf.Abs(x + y) / 1.4142f;
                float lim = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) < 17f ? 1f : 0f;
                return Mathf.Clamp01(4.2f - Mathf.Min(a, b)) * lim;
            });
        }

        public static Sprite IconCloud()
        {
            return Icon("Cloud", (x, y) =>
            {
                float c1 = 12f - Mathf.Sqrt((x + 11f) * (x + 11f) + (y + 2f) * (y + 2f));
                float c2 = 16f - Mathf.Sqrt((x - 2f) * (x - 2f) + (y - 6f) * (y - 6f));
                float c3 = 11f - Mathf.Sqrt((x - 15f) * (x - 15f) + (y + 3f) * (y + 3f));
                float bar = -BoxSdf(x + 1f, y + 8f, 22f, 6f, 6f);
                return Mathf.Clamp01(Mathf.Max(Mathf.Max(c1, c2), Mathf.Max(c3, bar)) + 0.5f);
            });
        }

        // ───────────────────────────── internals ─────────────────────────────

        private static Sprite Icon(string key, Func<float, float, float> alpha)
        {
            return Get("I" + key, () =>
            {
                const int S = 64;
                var px = new Color[S * S];
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        float a = Mathf.Clamp01(alpha(x + 0.5f - S / 2f, y + 0.5f - S / 2f));
                        px[y * S + x] = new Color(1f, 1f, 1f, a);
                    }
                return Build(S, S, px, Vector4.zero);
            });
        }

        /// <summary>Signed distance to a rounded box centred at 0 with half sizes hx, hy.</summary>
        private static float BoxSdf(float x, float y, float hx, float hy, float r)
        {
            r = Mathf.Min(r, Mathf.Min(hx, hy));
            float qx = Mathf.Abs(x) - (hx - r), qy = Mathf.Abs(y) - (hy - r);
            float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        /// <summary>Approximate SDF (in half-width units) of a shield: flat top with soft corners, pointed bottom.</summary>
        private static float ShieldSdf(float u, float v)
        {
            float au = Mathf.Abs(u);
            // half width at height v: full width above 0.55, curving to a point at v = 0.02
            float w = v >= 0.55f ? 0.96f : 0.96f * Mathf.Pow(Mathf.Clamp01((v - 0.02f) / 0.53f), 0.62f);
            float side = au - w;
            float top = v - 0.97f;
            float bottom = 0.02f - v;
            // soften the two top corners
            float corner = 0f;
            if (v > 0.85f && au > 0.82f)
            {
                float cx = au - 0.82f, cy = (v - 0.85f) * 2f;
                corner = Mathf.Sqrt(cx * cx + cy * cy) - 0.14f;
                return Mathf.Max(corner, Mathf.Max(side, top));
            }
            return Mathf.Max(Mathf.Max(side, top), bottom);
        }

        private static Sprite Get(string key, Func<Sprite> make)
        {
            if (cache.TryGetValue(key, out var s) && s != null) return s;
            s = make();
            cache[key] = s;
            return s;
        }

        private static Sprite Build(int w, int h, Color[] px, Vector4 border)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "KoSLogin_Gfx",
                hideFlags = HideFlags.DontSave,
            };
            tex.SetPixels(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        }
    }
}

// bust
