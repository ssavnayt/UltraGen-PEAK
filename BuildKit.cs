using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace UltraGen
{
    /// <summary>Per-stage lighting / atmosphere override applied every LateUpdate.</summary>
    public class StageEnv
    {
        public Color ambient = new Color(0.55f, 0.55f, 0.55f);
        public bool fog = true;
        public Color fogColor = new Color(0.7f, 0.8f, 0.9f);
        public float fogStart = 40f;
        public float fogEnd = 300f;
        public float fogDensity = 0.01f;
        public bool fogExponential = false;
        public Color sunColor = Color.white;
        public float sunIntensity = 1.2f;
        public bool sunEnabled = true;
        public bool moonEnabled = false;
        public Color skyTop = new Color(0.25f, 0.5f, 0.9f);
        public Color skyMid = new Color(0.55f, 0.75f, 0.95f);
        public Color skyBottom = new Color(0.85f, 0.9f, 0.95f);
        public float timeOfDay = 12f;
        public float reflectionIntensity = 0.6f;
        public bool solidBackground = false;
        public Color backgroundColor = Color.black;

        public static StageEnv Day(string top, string mid, string bottom, Color ambient, float sun = 1.25f)
        {
            return new StageEnv
            {
                ambient = ambient,
                sunColor = Color.white,
                sunIntensity = sun,
                skyTop = Hex(top),
                skyMid = Hex(mid),
                skyBottom = Hex(bottom),
                fog = true,
                fogColor = Hex(bottom),
                fogStart = 60f,
                fogEnd = 420f,
                timeOfDay = 12f
            };
        }

        public static Color Hex(string hex)
        {
            if (hex.StartsWith("#")) hex = hex.Substring(1);
            if (hex.Length == 6) hex += "FF";
            uint v = Convert.ToUInt32(hex, 16);
            return new Color(((v >> 24) & 255) / 255f, ((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
        }
    }

    public static class Kit
    {
        public static readonly Dictionary<string, Material> PeakMats = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Material> PeakCopies = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Material> MatCache = new Dictionary<string, Material>();
        private static readonly Dictionary<string, Texture2D> TexCache = new Dictionary<string, Texture2D>();
        private static Shader _litShader;
        private static Shader _unlitShader;
        private static Font _font;
        private static Material _textMat;
        public static int MapLayer = 0;

        public static void Init(List<Material> harvested)
        {
            MapLayer = LayerMask.NameToLayer("Map");
            if (MapLayer < 0) MapLayer = 0;
            _litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            _unlitShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default") ?? _litShader;
            PeakMats.Clear();
            PeakCopies.Clear();
            MatCache.Clear();
            TexCache.Clear();
            if (harvested != null)
            {
                foreach (var m in harvested)
                {
                    if (m == null || string.IsNullOrEmpty(m.name)) continue;
                    if (!PeakMats.ContainsKey(m.name)) PeakMats[m.name] = m;
                }
            }
            try
            {
                foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                {
                    if (m == null || string.IsNullOrEmpty(m.name)) continue;
                    if (!PeakMats.ContainsKey(m.name)) PeakMats[m.name] = m;
                }
            }
            catch { }
            Plugin.Log.LogInfo($"[Kit] Init: lit={(_litShader != null ? _litShader.name : "null")}, unlit={(_unlitShader != null ? _unlitShader.name : "null")}, mapLayer={MapLayer}, peakMats={PeakMats.Count}");
        }

        public static Material PeakCopy(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (PeakCopies.TryGetValue(name, out var c) && c != null) return c;
            Material src = null;
            if (!PeakMats.TryGetValue(name, out src) || src == null)
            {
                // case-insensitive / partial search
                foreach (var kv in PeakMats)
                {
                    if (kv.Value != null && kv.Key.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) { src = kv.Value; break; }
                }
            }
            if (src == null) return null;
            var copy = new Material(src) { name = src.name + " (UltraCopy)" };
            PeakCopies[name] = copy;
            return copy;
        }

        public static Material PeakOrLit(string name, Color fallback, Texture2D fallbackTex = null, Vector2? tiling = null)
        {
            var m = PeakCopy(name);
            if (m != null)
            {
                if (tiling.HasValue) { try { m.mainTextureScale = tiling.Value; } catch { } }
                return m;
            }
            return Lit("fallback_" + name, fallback, fallbackTex, 0.1f, 0f, null, tiling);
        }

        private static Material EnsureShader()
        {
            if (_litShader == null) Init(null);
            return null;
        }

        public static Material Lit(string key, Color color, Texture2D tex = null, float smooth = 0.15f, float metal = 0f, Color? emission = null, Vector2? tiling = null)
        {
            EnsureShader();
            if (MatCache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(_litShader) { name = key };
            if (tex != null) m.mainTexture = tex;
            if (tiling.HasValue) m.mainTextureScale = tiling.Value;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
            if (emission.HasValue)
            {
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            MatCache[key] = m;
            return m;
        }

        public static Material Solid(string name, Color c, float smooth = 0.15f, float metal = 0f)
        {
            return Lit("solid_" + name, c, null, smooth, metal);
        }

        public static Material Solid(string name, string hex, float smooth = 0.15f, float metal = 0f)
        {
            return Lit("solid_" + name, StageEnv.Hex(hex), null, smooth, metal);
        }

        public static Material Emissive(string name, Color c, float strength = 1.6f, float smooth = 0.2f)
        {
            Color e = new Color(c.r * strength, c.g * strength, c.b * strength, 1f);
            return Lit("emissive_" + name, c, null, smooth, 0f, e);
        }

        public static Material Emissive(string name, string hex, float strength = 1.6f)
        {
            return Emissive(name, StageEnv.Hex(hex), strength);
        }

        public static Material Unlit(string name, Color c, float hdr = 1.5f)
        {
            EnsureShader();
            if (MatCache.TryGetValue("unlit_" + name, out var m) && m != null) return m;
            m = new Material(_unlitShader) { name = "unlit_" + name };
            Color hc = new Color(c.r * hdr, c.g * hdr, c.b * hdr, c.a);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", hc);
            if (m.HasProperty("_Color")) m.SetColor("_Color", hc);
            MatCache["unlit_" + name] = m;
            return m;
        }

        public static Material Unlit(string name, string hex, float hdr = 1.5f) => Unlit(name, StageEnv.Hex(hex), hdr);

        // ------------------------------------------------------------------ textures

        private static Texture2D MakeTex(string key, int w, int h, Func<int, int, Color> f, bool repeat = true)
        {
            if (TexCache.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = key, wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, anisoLevel = 4 };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = f(x, y);
            t.SetPixels(px);
            t.Apply(true, false);
            TexCache[key] = t;
            return t;
        }

        private static float Hash(int x, int y, int s = 0)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + s * 982451653);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        public static Texture2D TexStuds(Color baseC, Color studC, Color rimC)
        {
            string key = $"studs_{ColorUtility.ToHtmlStringRGB(baseC)}_{ColorUtility.ToHtmlStringRGB(studC)}";
            return MakeTex(key, 64, 64, (x, y) =>
            {
                // 2x2 studs per tile
                float fx = (x % 32) - 15.5f;
                float fy = (y % 32) - 15.5f;
                float d = Mathf.Sqrt(fx * fx + fy * fy);
                if (d < 10.5f)
                {
                    Color c = studC;
                    if (d > 8.8f) c = Color.Lerp(studC, rimC, 0.75f);
                    else if (fx + fy < -7f) c = Color.Lerp(studC, Color.white, 0.28f);
                    else if (fx + fy > 8f) c = Color.Lerp(studC, Color.black, 0.15f);
                    return c;
                }
                if (d < 11.6f) return Color.Lerp(baseC, Color.black, 0.25f);
                return Color.Lerp(baseC, Color.black, Hash(x, y, 3) * 0.05f);
            });
        }

        public static Texture2D TexWallpaper()
        {
            return MakeTex("wallpaper", 128, 128, (x, y) =>
            {
                float n = Hash(x, y, 1) * 0.06f;
                float stripe = ((x % 16) < 2) ? 0.94f : 1f;
                float grime = Mathf.Clamp01((Hash(x / 9, y / 13, 5) - 0.72f) * 2.2f) * 0.12f;
                float band = ((y % 64) < 2) ? 0.93f : 1f;
                Color c = new Color(0.86f, 0.79f, 0.44f) * (n + 1f) * stripe * band;
                c = Color.Lerp(c, new Color(0.45f, 0.38f, 0.18f), grime);
                c.a = 1f;
                return c;
            });
        }

        public static Texture2D TexCarpet()
        {
            return MakeTex("carpet", 128, 128, (x, y) =>
            {
                float n = Hash(x, y, 2) * 0.16f;
                float m = Hash(x / 3, y / 3, 7) * 0.10f;
                float stain = Mathf.Clamp01((Hash(x / 21, y / 17, 9) - 0.68f) * 2.0f) * 0.25f;
                Color c = new Color(0.62f, 0.53f, 0.25f) * (0.9f + n + m);
                c = Color.Lerp(c, new Color(0.30f, 0.24f, 0.10f), stain);
                c.a = 1f;
                return c;
            });
        }

        public static Texture2D TexCeilingTile()
        {
            return MakeTex("ceil", 64, 64, (x, y) =>
            {
                bool line = x < 2 || y < 2 || x >= 62 || y >= 62;
                float n = 0.92f + Hash(x, y, 11) * 0.10f;
                Color c = line ? new Color(0.45f, 0.43f, 0.36f) : new Color(0.80f, 0.78f, 0.66f);
                return c * n;
            });
        }

        public static Texture2D TexAsphalt()
        {
            return MakeTex("asphalt", 64, 64, (x, y) =>
            {
                float n = 0.75f + Hash(x, y, 13) * 0.35f;
                float g = Hash(x / 2, y / 2, 17) * 0.2f;
                return new Color(0.16f, 0.16f, 0.17f) * (n + g) + new Color(0.02f, 0.02f, 0.02f, 0f);
            });
        }

        public static Texture2D TexChecker(Color a, Color b, int cells = 8)
        {
            string key = $"check_{ColorUtility.ToHtmlStringRGB(a)}_{ColorUtility.ToHtmlStringRGB(b)}_{cells}";
            return MakeTex(key, 128, 128, (x, y) =>
            {
                int cx = x * cells / 128, cy = y * cells / 128;
                return ((cx + cy) & 1) == 0 ? a : b;
            });
        }

        public static Texture2D TexSandProc()
        {
            return MakeTex("sandproc", 128, 128, (x, y) =>
            {
                float wy = (y / 128f) * Mathf.PI * 2f;
                float wx = (x / 128f) * Mathf.PI * 2f;
                float ripple = Mathf.Sin(wy * 4f + Mathf.Sin(wx * 2f) * 0.65f) * 0.045f;
                float ripple2 = Mathf.Sin(wy * 9f - wx) * 0.015f;
                float grain = (Hash(x, y, 41) - 0.5f) * 0.08f;
                float patch = (Hash(x / 8, y / 8, 43) - 0.5f) * 0.05f;
                float sp = Hash(x, y, 47);
                float speck = sp < 0.02f ? -0.09f : (sp > 0.985f ? 0.07f : 0f);
                float d = ripple + ripple2 + grain + patch + speck;
                return new Color(
                    Mathf.Clamp01(0.86f + d),
                    Mathf.Clamp01(0.74f + d * 0.92f),
                    Mathf.Clamp01(0.52f + d * 0.78f),
                    1f);
            });
        }

        public static Texture2D TexGrassProc()
        {
            return MakeTex("grassproc", 64, 64, (x, y) =>
            {
                float n = Hash(x, y, 21) * 0.25f;
                float b = Hash(x / 4, y / 4, 23);
                Color c = Color.Lerp(new Color(0.22f, 0.48f, 0.14f), new Color(0.40f, 0.68f, 0.20f), b) * (0.85f + n);
                c.a = 1f;
                return c;
            });
        }

        public static Texture2D TexConcrete()
        {
            return MakeTex("concrete", 128, 128, (x, y) =>
            {
                bool seam = (x % 64) < 2 || (y % 64) < 2;
                float n = 0.82f + Hash(x, y, 29) * 0.22f;
                float stain = Mathf.Clamp01((Hash(x / 19, y / 23, 31) - 0.7f) * 2f) * 0.25f;
                Color c = new Color(0.52f, 0.53f, 0.55f) * n * (seam ? 0.7f : 1f);
                c = Color.Lerp(c, new Color(0.22f, 0.22f, 0.23f), stain);
                c.a = 1f;
                return c;
            });
        }

        public static Texture2D TexTrainSide()
        {
            return MakeTex("trainside", 128, 64, (x, y) =>
            {
                bool rib = (x % 16) < 2;
                float n = 0.88f + Hash(x, y, 37) * 0.12f;
                Color baseC = new Color(0.14f, 0.29f, 0.34f) * n * (rib ? 0.72f : 1f);
                // window band
                if (y >= 24 && y < 46 && x % 32 > 6 && x % 32 < 27)
                {
                    bool frame = y < 27 || y >= 43 || x % 32 < 8 || x % 32 >= 25;
                    return frame ? new Color(0.08f, 0.1f, 0.12f) : new Color(1.0f, 0.82f, 0.42f) * 0.85f;
                }
                // yellow waist stripe
                if (y >= 14 && y < 18) return new Color(0.95f, 0.74f, 0.12f);
                if (y < 6) return new Color(0.06f, 0.06f, 0.07f);
                return baseC;
            });
        }

        public static Texture2D TexMetalPlate()
        {
            return MakeTex("metalplate", 64, 64, (x, y) =>
            {
                bool line = (x % 32) < 2 || (y % 32) < 2;
                bool rivet = (x % 32 == 5 || x % 32 == 26) && (y % 32 == 5 || y % 32 == 26);
                float n = 0.86f + Hash(x, y, 41) * 0.16f;
                Color c = new Color(0.40f, 0.42f, 0.46f) * n;
                if (line) c *= 0.65f;
                if (rivet) c *= 1.35f;
                c.a = 1f;
                return c;
            });
        }

        public static Texture2D TexSpawnDecal()
        {
            return MakeTex("spawndecal", 128, 128, (x, y) =>
            {
                float fx = x - 63.5f, fy = y - 63.5f;
                float d = Mathf.Sqrt(fx * fx + fy * fy);
                // classic Roblox SpawnLocation: white pad, blue/red ring, arrow ring
                Color c = new Color(0.90f, 0.90f, 0.92f);
                if (d > 60) c = new Color(0.20f, 0.22f, 0.26f);
                else if (d > 52) c = new Color(0.16f, 0.33f, 0.78f);
                else if (d > 46) c = new Color(0.92f, 0.92f, 0.95f);
                else if (d > 22 && d < 32)
                {
                    float ang = Mathf.Atan2(fy, fx) * Mathf.Rad2Deg;
                    c = (((int)((ang + 180f) / 45f)) % 2 == 0) ? new Color(0.86f, 0.2f, 0.2f) : new Color(0.92f, 0.92f, 0.95f);
                }
                else if (d <= 18) c = new Color(0.3f, 0.55f, 0.95f);
                return c;
            }, false);
        }

        public static Texture2D TexCrateWood()
        {
            return MakeTex("crate_wood", 128, 128, (x, y) =>
            {
                // warm pine planks: 4 horizontal boards with dark seams, grain and corner nails
                int plank = y / 32;
                float localY = y % 32;
                bool seam = localY < 3 || (x % 64) < 2 && false;
                bool border = x < 7 || x >= 121 || y < 6 || y >= 122 || (y % 32) < 3;
                // diagonal cross-brace stripe
                bool brace = Mathf.Abs((x - 64) - (y - 64)) < 7 || Mathf.Abs((x - 64) + (y - 64)) < 7;
                float grain = 0.82f + 0.20f * Hash(x / 2 + plank * 17, y / 6, 71) + 0.08f * Hash(x, y, 73);
                Color light = new Color(0.78f, 0.55f, 0.28f);
                Color dark = new Color(0.43f, 0.27f, 0.12f);
                Color c = new Color(0.66f, 0.44f, 0.21f) * grain;
                if (brace) c = Color.Lerp(c, new Color(0.74f, 0.51f, 0.25f) * grain, 0.75f);
                if (seam) c = Color.Lerp(c, dark, 0.7f);
                if (border) c = Color.Lerp(new Color(0.33f, 0.20f, 0.09f), dark, 0.4f);
                int nx = (x < 7 || x >= 121) ? Mathf.Min(x % 128, 127 - x) : 99;
                int ny = (y < 6 || y >= 122) ? Mathf.Min(y % 128, 127 - y) : 99;
                if (nx < 4 && ny < 4) c = new Color(0.12f, 0.12f, 0.14f);
                if (brace && Mathf.Abs(Mathf.Abs((x - 64) - (y - 64)) - 4f) < 2f) c *= 0.86f;
                c.a = 1f;
                return c;
            });
        }

        /// <summary>Baked gingerbread wall: staggered warm slabs with icing mortar, toasted edges and sugar grains.</summary>
        public static Texture2D TexGingerbread()
        {
            return MakeTex("gingerbread_wall", 256, 256, (x, y) =>
            {
                const int rows = 8, cols = 4;
                int bh = 256 / rows; // 32
                int bw = 256 / cols; // 64
                int row = y / bh;
                int off = (row & 1) * (bw / 2);
                int lx = (x + off) % bw;
                int ly = y % bh;
                float h = Hash(row * 31 + (x + off) / bw, y / bh, 101);
                float fine = Hash(x, y, 103);
                Color c = Color.Lerp(new Color(0.70f, 0.42f, 0.19f), new Color(0.86f, 0.58f, 0.30f), h);
                float bake = 1f - (ly / (float)bh) * 0.26f - (lx / (float)bw) * 0.10f;
                c = c * (0.86f + bake * 0.24f);
                c = c * (0.92f + fine * 0.14f);
                // crumb / sugar speckles
                if (fine > 0.945f) c = Color.Lerp(c, new Color(0.98f, 0.94f, 0.84f), 0.55f);
                else if (fine < 0.045f) c = Color.Lerp(c, new Color(0.34f, 0.17f, 0.06f), 0.5f);
                bool mortar = ly < 3 || ly >= bh - 2 || lx < 2 || lx >= bw - 2;
                if (mortar)
                {
                    Color icing = Color.Lerp(new Color(0.96f, 0.92f, 0.83f), new Color(0.80f, 0.73f, 0.60f), fine * 0.35f);
                    if (ly < 3 && (lx % 16) >= 1 && (lx % 16) < 6) icing = icing * 0.93f;
                    c = Color.Lerp(c, icing, 0.90f);
                }
                else
                {
                    if (ly < 7) c = c * (0.84f + (ly - 3) * 0.045f);
                    if (lx > bw - 7) c = c * 0.90f;
                }
                c.a = 1f;
                return c;
            });
        }

        /// <summary>Clean warm wood planks (no crate braces/nails) for floors and doors.</summary>
        public static Texture2D TexPlanks()
        {
            return MakeTex("planks", 128, 128, (x, y) =>
            {
                int plank = y / 16;
                int ly = y % 16;
                float grain = 0.86f + 0.16f * Hash(x / 2 + plank * 13, y / 5, 87) + 0.06f * Hash(x, y, 89);
                bool seam = ly < 2;
                bool end = (x + plank * 37) % 128 < 2;
                Color c = Color.Lerp(new Color(0.56f, 0.37f, 0.20f), new Color(0.74f, 0.52f, 0.29f), Hash(plank, 0, 83)) * grain;
                if (seam || end) c = Color.Lerp(c, new Color(0.22f, 0.13f, 0.06f), 0.72f);
                c.a = 1f;
                return c;
            });
        }

        public static Texture2D TexLava()
        {
            return MakeTex("lava_tex", 128, 128, (x, y) =>
            {
                float u = x / 128f * Mathf.PI * 2f;
                float v = y / 128f * Mathf.PI * 2f;
                float w = Mathf.Sin(u * 3f + Mathf.Sin(v * 4f) * 1.6f) * 0.5f + Mathf.Sin(v * 5f + Mathf.Sin(u * 2f) * 1.3f) * 0.5f;
                float crack = Mathf.Abs(Mathf.Sin(u * 7f + w * 2.2f) + Mathf.Sin(v * 6f - w * 1.7f)) * 0.5f;
                float heat = Mathf.Clamp01(1f - crack * 1.45f + (Hash(x, y, 51) - 0.5f) * 0.32f);
                Color dark = new Color(0.34f, 0.025f, 0.0f);
                Color mid = new Color(0.98f, 0.26f, 0.03f);
                Color hot = new Color(1f, 0.80f, 0.18f);
                Color c = heat < 0.52f ? Color.Lerp(dark, mid, heat / 0.52f) : Color.Lerp(mid, hot, (heat - 0.52f) / 0.48f);
                c.a = 1f;
                return c;
            });
        }

        // ------------------------------------------------------------------ primitives

        public static GameObject Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, Quaternion? rot = null, bool collider = true, bool trigger = false)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            GeoDump.Record(type.ToString(), name, pos, scale, rot ?? Quaternion.identity, mat, collider, trigger);
            GeoDump.Bind(go);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
            }
            var col = go.GetComponent<Collider>();
            if (!collider)
            {
                if (col != null) UnityEngine.Object.Destroy(col);
            }
            else
            {
                if (col != null) col.isTrigger = trigger;
                go.layer = MapLayer;
            }
            return go;
        }

        public static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material mat, Quaternion? rot = null, bool collider = true, bool trigger = false)
        {
            return Prim(PrimitiveType.Cube, parent, name, center, size, mat, rot, collider, trigger);
        }

        public static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material mat, float rotY, bool collider = true)
        {
            return Prim(PrimitiveType.Cube, parent, name, center, size, mat, Quaternion.Euler(0, rotY, 0), collider, false);
        }

        public static GameObject Cylinder(Transform parent, string name, Vector3 center, float radius, float height, Material mat, Quaternion? rot = null, bool collider = true, bool trigger = false)
        {
            return Prim(PrimitiveType.Cylinder, parent, name, center, new Vector3(radius * 2f, height * 0.5f, radius * 2f), mat, rot, collider, trigger);
        }

        public static GameObject Sphere(Transform parent, string name, Vector3 center, float diameter, Material mat, Quaternion? rot = null, bool collider = true, bool trigger = false)
        {
            float d = diameter;
            return Prim(PrimitiveType.Sphere, parent, name, center, new Vector3(d, d, d), mat, rot, collider, trigger);
        }

        public static GameObject Ellipsoid(Transform parent, string name, Vector3 center, Vector3 size, Material mat, Quaternion? rot = null, bool collider = true)
        {
            return Prim(PrimitiveType.Sphere, parent, name, center, size, mat, rot, collider, false);
        }

        public static GameObject Quad(Transform parent, string name, Vector3 center, float width, float height, Material mat, Quaternion rot)
        {
            // Plane primitive is XZ; keep it non-colliding for decals/markings
            return Prim(PrimitiveType.Plane, parent, name, center, new Vector3(width / 10f, 1f, height / 10f), mat, rot, false, false);
        }

        public static GameObject TriggerBox(Transform parent, string name, Vector3 center, Vector3 size, Quaternion? rot = null)
        {
            var go = Box(parent, name, center, size, null, rot, true, true);
            var r = go.GetComponent<MeshRenderer>();
            if (r != null) UnityEngine.Object.Destroy(r);
            return go;
        }

        public static Light PointLight(Transform parent, Vector3 pos, Color color, float intensity, float range, string name = "PointLight")
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            return l;
        }

        public static bool HideAllWorldText = true;

        public static TextMesh Text(Transform parent, string name, string text, Vector3 pos, Quaternion rot, float charSize, Color color, int fontSize = 64, TextAnchor anchor = TextAnchor.MiddleCenter, TextAlignment align = TextAlignment.Center)
        {
            if (HideAllWorldText)
            {
                var hiddenGo = new GameObject(name);
                hiddenGo.SetActive(false);
                if (parent != null) hiddenGo.transform.SetParent(parent, false);
                var hiddenTm = hiddenGo.AddComponent<TextMesh>();
                hiddenTm.text = "";
                return hiddenTm;
            }
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            var tm = go.AddComponent<TextMesh>();
            tm.font = GetFont();
            tm.fontSize = fontSize;
            tm.characterSize = charSize;
            tm.anchor = anchor;
            tm.alignment = align;
            tm.color = color;
            tm.text = text;
            var mr = go.GetComponent<MeshRenderer>();
            if (tm.font != null)
            {
                if (_textMat == null)
                {
                    try
                    {
                        // Depth-tested transparent shader so world text is properly occluded by walls.
                        // (The default TextMesh GUI/Text Shader ignores depth and draws through geometry.)
                        Shader sh = null;
                        try { sh = Shader.Find("Sprites/Default"); } catch { }
                        if (sh == null) { try { sh = Shader.Find("Unlit/Transparent"); } catch { } }
                        if (sh == null) { try { sh = Shader.Find("Universal Render Pipeline/Unlit"); } catch { } }
                        if (sh != null)
                        {
                            _textMat = new Material(sh);
                            _textMat.color = Color.white;
                            _textMat.renderQueue = 3000;
                            try { _textMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual); } catch { }
                            try { _textMat.SetInt("_ZWrite", 0); } catch { }
                        }
                    }
                    catch { }
                }
                if (_textMat != null)
                {
                    try { _textMat.mainTexture = tm.font.material.mainTexture; } catch { }
                    mr.sharedMaterial = _textMat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                else
                {
                    mr.sharedMaterial = tm.font.material;
                }
            }
            return tm;
        }

        public static Font GetFont()
        {
            if (_font != null) return _font;
            // Prefer a dynamic OS font so Cyrillic signs render on both Windows/Proton and Linux.
            try
            {
                string[] preferred = { "Arial", "Segoe UI", "Tahoma", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Verdana" };
                string[] installed = null;
                try { installed = Font.GetOSInstalledFontNames(); } catch { }
                if (installed != null)
                {
                    foreach (var pref in preferred)
                    {
                        for (int i = 0; i < installed.Length; i++)
                        {
                            if (string.Equals(installed[i], pref, StringComparison.OrdinalIgnoreCase))
                            {
                                _font = Font.CreateDynamicFontFromOSFont(installed[i], 64);
                                if (_font != null) return _font;
                            }
                        }
                    }
                }
                _font = Font.CreateDynamicFontFromOSFont(preferred, 64);
                if (_font != null) return _font;
            }
            catch { }
            try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            if (_font == null) { try { _font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { } }
            if (_font == null) { try { _font = Font.CreateDynamicFontFromOSFont("Arial", 32); } catch { } }
            return _font;
        }

        public static Quaternion FaceYaw(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from; d.y = 0f;
            if (d.sqrMagnitude < 0.001f) return Quaternion.identity;
            return Quaternion.LookRotation(d.normalized, Vector3.up);
        }

        public static bool HasPeakMat(string contains)
        {
            if (string.IsNullOrEmpty(contains)) return false;
            foreach (var kv in PeakMats)
                if (kv.Value != null && kv.Key.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>Copy of the first harvested PEAK material whose name contains the given text.</summary>
        public static Material PeakContains(string contains)
        {
            if (string.IsNullOrEmpty(contains)) return null;
            foreach (var kv in PeakMats)
            {
                if (kv.Value != null && kv.Key.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var copy = PeakCopy(kv.Key);
                    if (copy != null) return copy;
                }
            }
            return null;
        }

        public static List<string> PeakMatNames(string contains)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(contains)) return list;
            foreach (var kv in PeakMats)
                if (kv.Value != null && kv.Key.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0) list.Add(kv.Key);
            return list;
        }

        /// <summary>Sloped slab whose top surface runs from fromTop to toTop.</summary>
        public static GameObject Ramp(Transform parent, string name, Vector3 fromTop, Vector3 toTop, float width, float thickness, Material mat, bool collider = true)
        {
            Vector3 d = toTop - fromTop;
            float horiz = Mathf.Sqrt(d.x * d.x + d.z * d.z);
            if (horiz < 0.001f) horiz = 0.001f;
            float len = Mathf.Sqrt(horiz * horiz + d.y * d.y);
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Atan2(d.y, horiz) * Mathf.Rad2Deg;
            Quaternion rot = Quaternion.Euler(-pitch, yaw, 0f);
            Vector3 mid = (fromTop + toTop) * 0.5f;
            Vector3 center = mid - (rot * Vector3.up) * (thickness * 0.5f);
            return Box(parent, name, center, new Vector3(width, thickness, len), mat, rot, collider, false);
        }

        /// <summary>Double-sided sign panel: backing box + two TextMeshes (one per side), facing along local +Z / -Z.</summary>
        public static GameObject Sign(Transform parent, string name, Vector3 pos, float yaw, float width, float height, Material bg, string text, Color textColor, float charSize, float depth = 0.14f)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            if (parent != null) go.transform.SetParent(parent, false);
            return go;
        }

        /// <summary>Wallhop plastic material using the user-supplied studs texture, tinted with the given colour.</summary>
        public static Material RobloxStuds(string key, Color tint)
        {
            string k = "rbxstuds2_" + key + "_" + ColorUtility.ToHtmlStringRGB(tint);
            if (MatCache.TryGetValue(k, out var existing) && existing != null) return existing;
            var tex = AssetLib.Tex("studs");
            if (tex == null) return Lit(k, Color.white, TexStuds(tint, Color.Lerp(tint, Color.white, 0.18f), Color.Lerp(tint, Color.black, 0.4f)), 0.28f, 0f, null, new Vector2(1f, 1f));
            // studs.png is grayscale/neutral: tint through _BaseMap color
            return Lit(k, tint, tex, 0.28f, 0f, null, new Vector2(1f, 1f));
        }

        // ------------------------------------------------------------------ anti-climb & per-face helpers

        /// <summary>
        /// Marks a collider's GameObject as non-climbable: attaches vanilla ClimbModifierSurface with
        /// onlySlideDown=true (players can still latch/slide down but cannot ascend the surface).
        /// </summary>
        public static GameObject AntiClimb(GameObject go, bool onlySlideDown = true, float speedMultiplier = 1f, float staminaUsageMultiplier = 1f)
        {
            if (go == null) return go;
            var cm = go.GetComponent<ClimbModifierSurface>();
            if (cm == null) cm = go.AddComponent<ClimbModifierSurface>();
            cm.onlySlideDown = onlySlideDown;
            cm.speedMultiplier = speedMultiplier;
            cm.staminaUsageMultiplier = staminaUsageMultiplier;
            GeoDump.MarkAntiClimb(go);
            return go;
        }

        /// <summary>
        /// Solid collider that PEAK's climb raycasts cannot see at all: PEAK only samples
        /// Terrain + Map (HelperFunctions.terrainMapMask) when starting/sustaining a climb, so moving
        /// the collider to the Default layer keeps normal physics collision while making it impossible
        /// to latch onto (unlike AntiClimb/onlySlideDown, which still lets players grab and hang).
        /// </summary>
        public static GameObject NoClimb(GameObject go)
        {
            if (go == null) return go;
            AntiClimb(go, true, 1f, 1f);
            go.layer = 0; // Default layer: solid for collisions, ignored by TerrainMap climb raycasts
            return go;
        }

        /// <summary>Invisible solid box collider (no-grab) used for bounds and anti-climb extensions. Not rendered.</summary>
        public static GameObject Barrier(Transform parent, string name, Vector3 center, Vector3 size, Quaternion? rot = null, bool antiClimb = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.rotation = rot ?? Quaternion.identity;
            go.layer = MapLayer;
            var col = go.AddComponent<BoxCollider>();
            col.size = size;
            GeoDump.Record("Barrier", name, center, size, rot ?? Quaternion.identity, null, true, false);
            GeoDump.Bind(go);
            if (antiClimb) NoClimb(go);
            return go;
        }

        /// <summary>
        /// Six-material cube with hand-built mesh (one submesh per face, world-scaled UVs by default).
        /// Face order: 0=+X, 1=-X, 2=+Y(top), 3=-Y(bottom), 4=+Z, 5=-Z.
        /// </summary>
        public static GameObject CubeFaces(Transform parent, string name, Vector3 center, Vector3 size,
            Material top, Material side, Material bottom,
            Material front = null, Material back = null, Material left = null, Material right = null,
            Quaternion? rot = null, bool collider = true, bool meterUV = true, bool trigger = false)
        {
            front = front ?? side;
            back = back ?? side;
            left = left ?? side;
            right = right ?? side;
            top = top ?? side;
            bottom = bottom ?? side;
            side = side ?? top ?? bottom ?? front;

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.rotation = rot ?? Quaternion.identity;

            float hx = size.x * 0.5f, hy = size.y * 0.5f, hz = size.z * 0.5f;
            Vector3[] verts = new Vector3[24];
            Vector3[] norms = new Vector3[24];
            Vector2[] uvs = new Vector2[24];
            int[][] tris = new int[6][];
            float su = meterUV ? Mathf.Max(1f, size.x) : 1f;
            float sv = meterUV ? Mathf.Max(1f, size.y) : 1f;
            float sw = meterUV ? Mathf.Max(1f, size.z) : 1f;

            // helper local function style via explicit fill
            // +X
            SetFace(verts, norms, uvs, 0, new Vector3(hx, -hy, -hz), new Vector3(hx, hy, -hz), new Vector3(hx, hy, hz), new Vector3(hx, -hy, hz), Vector3.right, sw, sv);
            // -X
            SetFace(verts, norms, uvs, 1, new Vector3(-hx, -hy, hz), new Vector3(-hx, hy, hz), new Vector3(-hx, hy, -hz), new Vector3(-hx, -hy, -hz), Vector3.left, sw, sv);
            // +Y (top): z maps to v
            SetFace(verts, norms, uvs, 2, new Vector3(-hx, hy, hz), new Vector3(hx, hy, hz), new Vector3(hx, hy, -hz), new Vector3(-hx, hy, -hz), Vector3.up, su, sw);
            // -Y (bottom)
            SetFace(verts, norms, uvs, 3, new Vector3(-hx, -hy, -hz), new Vector3(hx, -hy, -hz), new Vector3(hx, -hy, hz), new Vector3(-hx, -hy, hz), Vector3.down, su, sw);
            // +Z
            SetFace(verts, norms, uvs, 4, new Vector3(hx, -hy, hz), new Vector3(hx, hy, hz), new Vector3(-hx, hy, hz), new Vector3(-hx, -hy, hz), Vector3.forward, su, sv);
            // -Z
            SetFace(verts, norms, uvs, 5, new Vector3(-hx, -hy, -hz), new Vector3(-hx, hy, -hz), new Vector3(hx, hy, -hz), new Vector3(hx, -hy, -hz), Vector3.back, su, sv);

            for (int f = 0; f < 6; f++)
            {
                int o = f * 4;
                // order (0,1,2),(0,2,3) gives cross(v1-v0, v2-v0) == outward normal with our corner layout
                tris[f] = new[] { o, o + 1, o + 2, o, o + 2, o + 3 };
            }

            var mesh = new Mesh { name = name + "_Mesh" };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.subMeshCount = 6;
            for (int f = 0; f < 6; f++) mesh.SetTriangles(tris[f], f);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            Material[] mats = { right, left, top, bottom, front, back };
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = ShadowCastingMode.On;

            if (collider)
            {
                var col = go.AddComponent<BoxCollider>();
                col.size = size;
                col.isTrigger = trigger;
                go.layer = MapLayer;
            }

            // Representative material for dump summary + full face material names.
            string[] fm = new string[6];
            for (int f = 0; f < 6; f++) fm[f] = mats[f] != null ? mats[f].name : "none";
            GeoDump.Record("CubeFaces", name, center, size, rot ?? Quaternion.identity, top ?? side, collider, trigger, fm, false);
            GeoDump.Bind(go);
            return go;
        }

        /// <summary>Shared procedural ancient statue: stepped stone plinth with a mossy carved idol and glowing runes.</summary>
        public static void GroundObjectBottomToY(GameObject go, float targetY)
        {
            if (go == null) return;
            var rends = go.GetComponentsInChildren<Renderer>(false);
            bool hasBounds = false;
            Bounds b = default;
            for (int i = 0; i < rends.Length; i++)
            {
                var r = rends[i];
                if (r == null || !r.enabled) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!hasBounds) { b = r.bounds; hasBounds = true; }
                else b.Encapsulate(r.bounds);
            }
            if (hasBounds)
            {
                float dy = targetY - b.min.y;
                go.transform.position += new Vector3(0f, dy, 0f);
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            foreach (var tr in go.GetComponentsInChildren<Transform>(true))
                if (tr != null) tr.gameObject.layer = layer;
        }

        public static GameObject AncientStatue(Transform parent, string name, Vector3 groundPos, float scale = 1f, float yaw = 0f)
        {
            // Clone the real vanilla campfire Ancient Idol (RespawnChest) first so both visual and
            // revival behavior match PEAK's actual campfire statue (see peak_src/RespawnChest.cs).
            try
            {
                var chests = Resources.FindObjectsOfTypeAll<RespawnChest>();
                if (chests != null)
                {
                    for (int i = 0; i < chests.Length; i++)
                    {
                        var rc = chests[i];
                        if (rc == null || rc.gameObject == null) continue;
                        if (rc.transform.root != null && rc.transform.root.name.StartsWith("UltraGen")) continue;
                        var clone = UnityEngine.Object.Instantiate(rc.gameObject, parent);
                        clone.name = name;
                        clone.transform.position = groundPos;
                        clone.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                        clone.transform.localScale = rc.transform.localScale * scale;
                        clone.SetActive(true);
                        SetLayerRecursively(clone, MapLayer);
                        GroundObjectBottomToY(clone, groundPos.y);
                        if (clone.GetComponentInChildren<Collider>(true) == null)
                        {
                            var bc = clone.AddComponent<BoxCollider>();
                            bc.center = new Vector3(0f, 1.1f, 0f);
                            bc.size = new Vector3(1.4f, 2.2f, 1.4f);
                        }
                        Plugin.Log?.LogInfo($"[AncientIdol] cloned vanilla RespawnChest intact grounded at y={groundPos.y:0.00} pos={clone.transform.position}");
                        return clone;
                    }
                }
            }
            catch { }
            // Fallback: clone vanilla Peak.ScoutStatue if RespawnChest is not loaded yet.
            try
            {
                var found = Resources.FindObjectsOfTypeAll<Peak.ScoutStatue>();
                if (found != null)
                {
                    for (int i = 0; i < found.Length; i++)
                    {
                        var st = found[i];
                        if (st == null || st.gameObject == null) continue;
                        if (st.transform.root != null && st.transform.root.name.StartsWith("UltraGen")) continue;
                        var clone = UnityEngine.Object.Instantiate(st.gameObject, parent);
                        clone.name = name;
                        clone.transform.position = groundPos;
                        clone.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                        clone.transform.localScale = st.transform.localScale * scale;
                        clone.SetActive(true);
                        foreach (var pv in clone.GetComponentsInChildren<Photon.Pun.PhotonView>(true))
                            UnityEngine.Object.DestroyImmediate(pv);
                        foreach (var ss in clone.GetComponentsInChildren<Peak.ScoutStatue>(true))
                            UnityEngine.Object.DestroyImmediate(ss);
                        SetLayerRecursively(clone, MapLayer);
                        GroundObjectBottomToY(clone, groundPos.y);
                        if (clone.GetComponent<UltraAncientIdol>() == null)
                            clone.AddComponent<UltraAncientIdol>();
                        Plugin.Log?.LogInfo($"[AncientIdol] cloned ScoutStatue grounded at y={groundPos.y:0.00} pos={clone.transform.position}");
                        return clone;
                    }
                }
            }
            catch { }
            scale = Mathf.Max(0.2f, scale);
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            Vector3 fwd = q * Vector3.forward;
            Vector3 right = q * Vector3.right;

            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = groundPos;
            root.transform.rotation = q;

            var stone = Lit("ancient_stone", StageEnv.Hex("#6b665c"), TexConcrete(), 0.18f, 0f, null, Vector2.one);
            var dark = Lit("ancient_stone_dark", StageEnv.Hex("#48443d"), TexConcrete(), 0.22f, 0f, null, Vector2.one);
            var moss = Lit("ancient_moss", StageEnv.Hex("#4f6a3a"), TexGrassProc(), 0.12f, 0f, null, Vector2.one);
            var rune = Emissive("ancient_rune", "#7ff2d0", 1.5f);

            Vector3 At(float x, float y, float z) => groundPos + Vector3.up * (y * scale) + right * (x * scale) + fwd * (z * scale);
            Vector3 Sz(float x, float y, float z) => new Vector3(x, y, z) * scale;

            // Stepped pedestal (colliders).
            Box(root.transform, name + "_Step0", At(0f, 0.12f, 0f), Sz(2.0f, 0.24f, 1.9f), dark, q, true);
            Box(root.transform, name + "_Step1", At(0f, 0.36f, 0f), Sz(1.62f, 0.24f, 1.52f), stone, q, true);
            Box(root.transform, name + "_Step2", At(0f, 0.62f, 0f), Sz(1.28f, 0.28f, 1.18f), stone, q, true);
            // Plinth.
            Box(root.transform, name + "_Plinth", At(0f, 1.02f, 0f), Sz(0.96f, 0.52f, 0.86f), stone, q, true);
            // Legs / lower body.
            Box(root.transform, name + "_Legs", At(0f, 1.56f, 0f), Sz(0.78f, 0.56f, 0.64f), dark, q, true);
            // Torso + shoulders.
            Box(root.transform, name + "_Torso", At(0f, 2.28f, 0f), Sz(1.02f, 0.96f, 0.68f), stone, q, true);
            Box(root.transform, name + "_Shoulders", At(0f, 2.76f, 0f), Sz(1.34f, 0.3f, 0.74f), stone, q, true);
            // Arms folded forward.
            Box(root.transform, name + "_ArmL", At(-0.62f, 2.28f, 0.16f), Sz(0.26f, 0.9f, 0.38f), dark, q, true);
            Box(root.transform, name + "_ArmR", At(0.62f, 2.28f, 0.16f), Sz(0.26f, 0.9f, 0.38f), dark, q, true);
            Box(root.transform, name + "_ForeL", At(-0.34f, 2.02f, 0.44f), Sz(0.42f, 0.24f, 0.26f), stone, q, true);
            Box(root.transform, name + "_ForeR", At(0.34f, 2.02f, 0.44f), Sz(0.42f, 0.24f, 0.26f), stone, q, true);
            // Head, brow, nose and crown.
            Box(root.transform, name + "_Head", At(0f, 3.18f, 0f), Sz(0.6f, 0.62f, 0.58f), stone, q, true);
            Box(root.transform, name + "_Brow", At(0f, 3.34f, 0.29f), Sz(0.56f, 0.12f, 0.1f), dark, q, false);
            Box(root.transform, name + "_Nose", At(0f, 3.17f, 0.31f), Sz(0.14f, 0.24f, 0.12f), dark, q, false);
            Box(root.transform, name + "_Crown", At(0f, 3.56f, 0f), Sz(0.72f, 0.16f, 0.64f), dark, q, true);
            Box(root.transform, name + "_Crest", At(0f, 3.72f, 0f), Sz(0.36f, 0.18f, 0.42f), stone, q, false);
            // Glowing eyes and chest runes.
            Box(root.transform, name + "_EyeL", At(-0.15f, 3.25f, 0.295f), Sz(0.11f, 0.07f, 0.03f), rune, q, false);
            Box(root.transform, name + "_EyeR", At(0.15f, 3.25f, 0.295f), Sz(0.11f, 0.07f, 0.03f), rune, q, false);
            Box(root.transform, name + "_Rune1", At(0f, 2.56f, 0.345f), Sz(0.3f, 0.06f, 0.03f), rune, q, false);
            Box(root.transform, name + "_Rune2", At(0f, 2.38f, 0.345f), Sz(0.18f, 0.06f, 0.03f), rune, q, false);
            Box(root.transform, name + "_Rune3", At(0f, 2.2f, 0.345f), Sz(0.3f, 0.06f, 0.03f), rune, q, false);
            // Moss patches.
            Box(root.transform, name + "_MossL", At(-0.86f, 0.3f, 0.5f), Sz(0.34f, 0.2f, 0.5f), moss, q, false);
            Box(root.transform, name + "_MossR", At(0.78f, 0.68f, -0.42f), Sz(0.44f, 0.16f, 0.42f), moss, q, false);
            Box(root.transform, name + "_MossTop", At(0.42f, 2.95f, 0.05f), Sz(0.42f, 0.1f, 0.42f), moss, q, false);
            // Soft glow to make it readable in dark scenes.
            PointLight(root.transform, groundPos + Vector3.up * (2.2f * scale) + fwd * (0.8f * scale), new Color(0.5f, 1f, 0.85f), 0.9f, 5.5f * scale, name + "_Glow");
            return root;
        }

        private static void SetFace(Vector3[] verts, Vector3[] norms, Vector2[] uvs, int face,
            Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 normal, float uMax, float vMax)
        {
            int o = face * 4;
            verts[o] = p0; verts[o + 1] = p1; verts[o + 2] = p2; verts[o + 3] = p3;
            norms[o] = norms[o + 1] = norms[o + 2] = norms[o + 3] = normal;
            // p0 bottom-left, p1 top-left, p3 bottom-right, p2 top-right
            uvs[o] = new Vector2(0f, 0f);
            uvs[o + 1] = new Vector2(0f, vMax);
            uvs[o + 2] = new Vector2(uMax, vMax);
            uvs[o + 3] = new Vector2(uMax, 0f);
        }
    }
}
