using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace UltraGen
{
    /// <summary>Small HUD helper for Minecraft Parkour: a welcome toast and timed tips.</summary>
    public class MinecraftParkourRuntime : UltraStageRuntime
    {
        private float _nextHint;
        private int _hints;

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            _nextHint = Time.time + 22f;
            _hints = 0;
            try { ctl.Toast("Minecraft Parkour: прыгай по блокам! Мигающие блоки исчезают.", new Color(0.45f, 0.95f, 0.4f)); } catch { }
        }

        public override void OnControllerUpdate()
        {
            if (!IsCurrent || controller == null) return;
            if (_hints >= 3 || Time.time < _nextHint) return;
            _nextHint = Time.time + 34f;
            _hints++;
            try
            {
                string msg = _hints == 1 ? "Совет: на мигающий блок прыгай, когда он появился!"
                    : (_hints == 2 ? "В лазерном коридоре прыгай через луч, когда он опускается!"
                    : "Кооп-платформа открывает ворота, когда на ней стоят все нужные игроки. Дальше золотая жила и финиш!");
                controller.Toast(msg, new Color(0.65f, 0.9f, 1f));
            }
            catch { }
        }
    }

    /// <summary>
    /// Minecraft-style block parkour replacing the old Train Tunnels stage.
    /// Fully procedural pixelated block textures and a fully seeded sequential course:
    /// every platform position, size, gap, hazard flag, laser gate speed and decoration is
    /// generated from the synced stage seed, so host and clients build identical courses.
    /// Every block is a six-face cube with proper per-face materials (grass top/side/dirt,
    /// log bark/rings, planks, cobble, stone...) and seam-free world-scaled pixel UVs.
    /// 35 stages / 34 checkpoints: grass stairs/islands/plank bridges, forest leaf islands and
    /// log bridges, blinking & moving blocks over one continuous lake, cobble climb + stone
    /// bridges, laser corridor, co-op pressure platform with unlock gate, gold ravine, twelve
    /// 12 themed expansion stages (emerald, ice, nether, crimson, mushroom, desert, prismarine,
    /// obsidian, slime, honey, sky, void), 15 "Neo jump" precision stages, final gauntlet,
    /// finish staircase, campfire and anti-climb bounds. Standable ore islands float on the lake
    /// under the course and drop supplies when mined.
    /// </summary>
    public static class MinecraftParkourStage
    {
        private const float FallLimitY = -6f;

        private class Mats
        {
            public Material grassTop, grassSide, dirt, stone, cobble, planks, log, logTop, leaves, water, gold, emerald;
            public Material cloud, torch, signBg, dark, invisible, pad, finishPad, sand;
            public Material emeraldGlow, goldGlow;
            public Material oreCoal, oreIron, oreGold, oreEmerald, oreDiamond, oreRedstone, oreMined;
            public Material laserBeam, laserEmitter, laserPost, coopLocked, coopOpen, gateMetal;
        }

        private class PlatRec
        {
            public string name, section, kind;
            public float x, top, z, sx, sz;
            public bool checkpoint;
        }

        private static readonly Dictionary<string, Texture2D> TexCache = new Dictionary<string, Texture2D>();

        // ------------------------------------------------------------------ pixel textures

        private static float H(int x, int y, int s)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + s * 982451653);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        private static Texture2D MakePixelTex(string name, int size, Func<int, int, Color> f)
        {
            Texture2D cached;
            if (TexCache.TryGetValue(name, out cached) && cached != null) return cached;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            t.name = name;
            t.wrapMode = TextureWrapMode.Repeat;
            t.filterMode = FilterMode.Point;
            t.anisoLevel = 0;
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = f(x, y);
            t.SetPixels(px);
            t.Apply(false, false);
            TexCache[name] = t;
            return t;
        }

        private static Texture2D GrassTopTex()
        {
            return MakePixelTex("mcpk_tex_grass_top", 16, (x, y) =>
            {
                float n = H(x, y, 11);
                Color c = Color.Lerp(new Color(0.23f, 0.48f, 0.13f), new Color(0.42f, 0.72f, 0.22f), n);
                if (H(x, y, 12) > 0.93f) c = Color.Lerp(c, new Color(0.16f, 0.34f, 0.09f), 0.7f);
                if (H(x, y, 13) > 0.96f) c = Color.Lerp(c, new Color(0.55f, 0.82f, 0.30f), 0.65f);
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D GrassSideTex()
        {
            return MakePixelTex("mcpk_tex_grass_side", 16, (x, y) =>
            {
                float n = H(x, y, 21);
                Color dirt = Color.Lerp(new Color(0.40f, 0.26f, 0.13f), new Color(0.62f, 0.42f, 0.22f), n);
                if (H(x, y, 22) > 0.90f) dirt = Color.Lerp(dirt, new Color(0.28f, 0.18f, 0.09f), 0.65f);
                int fringe = 3 + (int)(H(x, 0, 23) * 3f);
                if (y >= 16 - fringe)
                {
                    float g = H(x, y, 24);
                    Color grass = Color.Lerp(new Color(0.23f, 0.48f, 0.13f), new Color(0.42f, 0.72f, 0.22f), g);
                    grass.a = 1f;
                    return grass;
                }
                dirt.a = 1f;
                return dirt;
            });
        }

        private static Texture2D DirtTex()
        {
            return MakePixelTex("mcpk_tex_dirt", 16, (x, y) =>
            {
                float n = H(x, y, 31);
                Color c = Color.Lerp(new Color(0.38f, 0.25f, 0.12f), new Color(0.60f, 0.40f, 0.21f), n);
                if (H(x, y, 32) > 0.88f) c = Color.Lerp(c, new Color(0.26f, 0.17f, 0.08f), 0.7f);
                if (H(x, y, 33) > 0.95f) c = Color.Lerp(c, new Color(0.70f, 0.50f, 0.30f), 0.6f);
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D StoneTex()
        {
            return MakePixelTex("mcpk_tex_stone", 16, (x, y) =>
            {
                float n = H(x, y, 41);
                Color c = Color.Lerp(new Color(0.42f, 0.42f, 0.44f), new Color(0.62f, 0.62f, 0.64f), n);
                if (H(x, y, 42) > 0.90f) c = Color.Lerp(c, new Color(0.30f, 0.30f, 0.32f), 0.7f);
                if (H(x / 3, y / 3, 43) > 0.82f && H(x, y, 44) > 0.6f) c = Color.Lerp(c, new Color(0.28f, 0.28f, 0.30f), 0.5f);
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D CobbleTex()
        {
            return MakePixelTex("mcpk_tex_cobble", 16, (x, y) =>
            {
                int cx = x / 4, cy = y / 4;
                float n = H(cx, cy, 51);
                Color c = Color.Lerp(new Color(0.36f, 0.36f, 0.38f), new Color(0.62f, 0.62f, 0.65f), n);
                bool seam = (x % 4 == 0) || (y % 4 == 0);
                if (seam) c = Color.Lerp(c, new Color(0.20f, 0.20f, 0.22f), 0.8f);
                else if (H(x, y, 52) > 0.90f) c = Color.Lerp(c, Color.white, 0.22f);
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D PlanksTex()
        {
            return MakePixelTex("mcpk_tex_planks", 16, (x, y) =>
            {
                int board = y / 4;
                float grain = 0.82f + 0.32f * H(x / 2 + board * 3, y, 61);
                Color c = new Color(0.58f, 0.40f, 0.20f) * grain;
                if (y % 4 == 0) c *= 0.55f;
                if (H(x, y, 62) > 0.95f) c *= 0.78f;
                if ((x + board * 5) % 11 == 0) c *= 0.82f;
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D LogTex()
        {
            return MakePixelTex("mcpk_tex_log", 16, (x, y) =>
            {
                float stripe = ((x / 2) % 2 == 0) ? 1.0f : 0.78f;
                float n = 0.82f + 0.30f * H(x, y, 71);
                Color c = new Color(0.38f, 0.26f, 0.13f) * (stripe * n);
                if ((y % 7) == 0) c *= 0.78f;
                if (H(x, y, 72) > 0.95f) c *= 0.72f;
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D LogTopTex()
        {
            return MakePixelTex("mcpk_tex_log_top", 16, (x, y) =>
            {
                float dx = x - 7.5f, dy = y - 7.5f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ring = Mathf.Sin(r * 2.1f + H(x / 2, y / 2, 73) * 1.4f) * 0.5f + 0.5f;
                Color c = Color.Lerp(new Color(0.58f, 0.44f, 0.26f), new Color(0.80f, 0.64f, 0.38f), ring);
                if (r > 6.5f)
                    c = Color.Lerp(new Color(0.30f, 0.20f, 0.10f), new Color(0.42f, 0.29f, 0.14f), H(x, y, 74));
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D LeavesTex()
        {
            return MakePixelTex("mcpk_tex_leaves", 16, (x, y) =>
            {
                float n = H(x, y, 81);
                Color c = Color.Lerp(new Color(0.12f, 0.34f, 0.10f), new Color(0.30f, 0.62f, 0.18f), n);
                if (H(x, y, 82) > 0.86f) c = Color.Lerp(c, new Color(0.05f, 0.16f, 0.04f), 0.8f);
                if (H(x, y, 83) > 0.94f) c = Color.Lerp(c, new Color(0.50f, 0.78f, 0.30f), 0.6f);
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D WaterTex()
        {
            return MakePixelTex("mcpk_tex_water", 16, (x, y) =>
            {
                float w = Mathf.Sin((x + y * 0.6f) * 0.75f) * 0.5f + 0.5f;
                Color c = Color.Lerp(new Color(0.10f, 0.30f, 0.72f), new Color(0.30f, 0.58f, 0.95f), w * 0.75f + H(x, y, 91) * 0.25f);
                if (H(x, y, 92) > 0.94f) c = Color.Lerp(c, Color.white, 0.3f);
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D GoldTex()
        {
            return MakePixelTex("mcpk_tex_gold", 16, (x, y) =>
            {
                float n = H(x, y, 101);
                Color c = Color.Lerp(new Color(0.78f, 0.58f, 0.10f), new Color(1f, 0.86f, 0.25f), n);
                if (H(x, y, 102) > 0.92f) c = Color.Lerp(c, Color.white, 0.55f);
                if (H(x, y, 103) > 0.94f) c = Color.Lerp(c, new Color(0.55f, 0.38f, 0.05f), 0.6f);
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D EmeraldTex()
        {
            return MakePixelTex("mcpk_tex_emerald", 16, (x, y) =>
            {
                float n = H(x, y, 111);
                Color c = Color.Lerp(new Color(0.05f, 0.50f, 0.22f), new Color(0.25f, 0.88f, 0.42f), n);
                if (H(x, y, 112) > 0.92f) c = Color.Lerp(c, Color.white, 0.5f);
                if (H(x, y, 113) > 0.93f) c = Color.Lerp(c, new Color(0.02f, 0.28f, 0.12f), 0.7f);
                c.a = 1f;
                return c;
            });
        }

        private static Texture2D OreTex(string key, Color gem, Color gemDark)
        {
            return MakePixelTex(key, 16, (x, y) =>
            {
                float n = H(x, y, 41);
                Color c = Color.Lerp(new Color(0.42f, 0.42f, 0.44f), new Color(0.62f, 0.62f, 0.64f), n);
                if (H(x, y, 42) > 0.90f) c = Color.Lerp(c, new Color(0.30f, 0.30f, 0.32f), 0.7f);
                float cell = H(x / 2, y / 2, 201);
                float fleck = H(x, y, 202);
                if (cell > 0.66f && fleck > 0.28f)
                {
                    c = Color.Lerp(gem, gemDark, cell > 0.86f ? 0.55f : 0.18f);
                    if (fleck > 0.86f) c = Color.Lerp(c, Color.white, 0.35f);
                }
                c.a = 1f;
                return c;
            });
        }

        private static readonly string[] OreNames = { "Уголь", "Железо", "Золото", "Изумруд", "Алмаз", "Редстоун" };

        private static Color OreAccent(int kind)
        {
            switch (kind)
            {
                case 1: return new Color(0.86f, 0.82f, 0.76f);
                case 2: return new Color(1f, 0.84f, 0.25f);
                case 3: return new Color(0.25f, 0.95f, 0.48f);
                case 4: return new Color(0.45f, 0.9f, 1f);
                case 5: return new Color(1f, 0.28f, 0.22f);
                default: return new Color(0.22f, 0.22f, 0.25f);
            }
        }

        private static Material OreMat(Mats m, int kind)
        {
            switch (kind)
            {
                case 1: return m.oreIron;
                case 2: return m.oreGold;
                case 3: return m.oreEmerald;
                case 4: return m.oreDiamond;
                case 5: return m.oreRedstone;
                default: return m.oreCoal;
            }
        }

        private static LootKind OreDropKind(int kind)
        {
            switch (kind)
            {
                case 1: return LootKind.Bandage;
                case 2: return LootKind.Isotonic;
                case 3: return LootKind.Apple;
                case 4: return LootKind.Auxiliary;
                case 5: return LootKind.RandomFood;
                default: return LootKind.Food;
            }
        }

        private static int OreDropMin(int kind) => kind == 0 ? 1 : 1;
        private static int OreDropMax(int kind) => (kind == 0 || kind == 2 || kind == 5) ? 2 : 1;

        private static void AddOreBlock(Transform root, Mats m, int oreKind, int id, Vector3 center, float size)
        {
            var go = Block(root, "Ore_" + OreNamesIndex(oreKind) + "_" + id, center, new Vector3(size, size, size), OreMat(m, oreKind), true);
            var spark = Block(root, "OreGlint_" + id, center + Vector3.up * (size * 0.5f + 0.17f), new Vector3(0.14f, 0.14f, 0.14f),
                Kit.Emissive("mcpk_ore_glint" + oreKind, OreAccent(oreKind), 1.9f), false);
            var orb = go.AddComponent<McOreBlock>();
            // Mining times: emerald (3) & diamond (4) = 15s; coal (0) & redstone (5) = 10s; others = 7.5s.
            orb.timeToMine = (oreKind == 3 || oreKind == 4) ? 15f : ((oreKind == 0 || oreKind == 5) ? 10f : 7.5f);
            orb.Bind(id, oreKind, OreNames[oreKind], OreDropKind(oreKind), OreDropMin(oreKind), OreDropMax(oreKind), m.oreMined, spark);
        }

        private static int OreNamesIndex(int kind) => kind < 0 || kind >= OreNames.Length ? 0 : kind;

        private static void AddWaterIsland(Transform root, Mats m, int id, float x, float z, float radius, Random rng, ref int oreId, ref int oreCount)
        {
            const float islandTop = -2.50f;
            float half = radius * 0.925f;
            // standable grass/dirt island core rising just above the water surface
            BlockGrass(root, "WaterIsland" + id + "_Core", new Vector3(x, islandTop - 1.30f, z), new Vector3(half * 2f, 2.6f, half * 2f), m, true);
            // sand rim patches flush with the top (blocky Minecraft shoreline)
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? 1f : -1f;
                bool alongX = rng.Next(2) == 0;
                float off = radius * 0.80f;
                Vector3 sz = alongX ? new Vector3(radius * 1.25f, 0.5f, radius * 0.62f) : new Vector3(radius * 0.62f, 0.5f, radius * 1.25f);
                Vector3 pc = new Vector3(x, islandTop - 0.27f, z) + (alongX ? new Vector3(0f, 0f, side * off) : new Vector3(side * off, 0f, 0f));
                Block(root, "WaterIsland" + id + "_Sand" + s, pc, sz, m.sand, true);
            }
            // torches / grass tufts
            AddTorch(root, m, new Vector3(x - half * 0.7f, islandTop, z + half * 0.62f));
            // ore blocks embedded on top
            int n = 3 + rng.Next(0, 3);
            float[][] spots =
            {
                new[] { -0.92f, -0.62f }, new[] { 0.94f, -0.68f }, new[] { -0.04f, 0.92f },
                new[] { -0.84f, 0.82f }, new[] { 0.98f, 0.78f }, new[] { 0.02f, -0.04f }
            };
            var order = new List<int> { 0, 1, 2, 3, 4, 5 };
            for (int i = order.Count - 1; i > 0; i--)
            {
                int k = rng.Next(i + 1);
                int tmp = order[i]; order[i] = order[k]; order[k] = tmp;
            }
            for (int i = 0; i < n && i < order.Count; i++)
            {
                var sp = spots[order[i]];
                float size = R(rng, 0.72f, 0.92f);
                int oreKind;
                int roll = rng.Next(100);
                if (roll < 24) oreKind = 0;
                else if (roll < 48) oreKind = 1;
                else if (roll < 66) oreKind = 2;
                else if (roll < 80) oreKind = 3;
                else if (roll < 90) oreKind = 5;
                else oreKind = 4;
                Vector3 oc = new Vector3(x + sp[0] * radius * 0.72f, islandTop + size * 0.5f - 0.01f, z + sp[1] * radius * 0.72f);
                AddOreBlock(root, m, oreKind, oreId++, oc, size);
                oreCount++;
            }
        }

        // ------------------------------------------------------------------ block helpers

        private static float J(Random rng, float amp)
        {
            return ((float)rng.NextDouble() * 2f - 1f) * amp;
        }

        private static float R(Random rng, float a, float b)
        {
            return a + (float)rng.NextDouble() * (b - a);
        }

        // All blocks are hand-built six-face cubes: UVs are world-scaled (1 texture tile per metre)
        // so pixel textures are never stretched per block, and each face gets its proper material.
        private static GameObject Block(Transform parent, string name, Vector3 center, Vector3 size, Material mat, bool collider = true)
        {
            return Kit.CubeFaces(parent, name, center, size, mat, mat, mat, null, null, null, null, null, collider, true, false);
        }

        private static GameObject BlockFaces(Transform parent, string name, Vector3 center, Vector3 size,
            Material top, Material side, Material bottom, bool collider = true, Quaternion? rot = null)
        {
            return Kit.CubeFaces(parent, name, center, size, top, side, bottom, null, null, null, null, rot, collider, true, false);
        }

        private static GameObject BlockGrass(Transform parent, string name, Vector3 center, Vector3 size, Mats m, bool collider = true)
        {
            return BlockFaces(parent, name, center, size, m.grassTop, m.grassSide, m.dirt, collider);
        }

        private static GameObject BlockLog(Transform parent, string name, Vector3 center, Vector3 size, Mats m, bool collider = true)
        {
            return BlockFaces(parent, name, center, size, m.logTop, m.log, m.logTop, collider);
        }

        private static GameObject Plat(Transform parent, string name, float x, float top, float z, float sx, float sz, float thick, Material mat)
        {
            return Block(parent, name, new Vector3(x, top - thick * 0.5f, z), new Vector3(sx, thick, sz), mat, true);
        }

        private static GameObject PlatGrass(Transform parent, string name, float x, float top, float z, float sx, float sz, float thick, Mats m)
        {
            return BlockGrass(parent, name, new Vector3(x, top - thick * 0.5f, z), new Vector3(sx, thick, sz), m, true);
        }

        private static void AddBridge(Transform root, Mats m, string name, float x, float top, float z, float sx, float len,
            float supportBottomY, Material deckMat, Material supportMat)
        {
            const float thick = 0.35f;
            // deck: planks/cobble top with matching sides and bottom, no stretched textures
            Kit.CubeFaces(root, name, new Vector3(x, top - thick * 0.5f, z), new Vector3(sx, thick, len),
                deckMat, deckMat, deckMat, null, null, null, null, null, true, true, false);
            for (int s = -1; s <= 1; s += 2)
            {
                float rx = x + s * (sx * 0.5f - 0.05f);
                Block(root, name + "_Rail", new Vector3(rx, top + 0.19f, z), new Vector3(0.1f, 0.32f, len * 0.96f), m.dark, false);
                Block(root, name + "_PostA", new Vector3(rx, top + 0.2f, z - len * 0.5f + 0.15f), new Vector3(0.16f, 0.42f, 0.16f), supportMat, false);
                Block(root, name + "_PostB", new Vector3(rx, top + 0.2f, z + len * 0.5f - 0.15f), new Vector3(0.16f, 0.42f, 0.16f), supportMat, false);
            }
            float bottom = top - thick;
            float sh = Mathf.Max(0.4f, bottom - supportBottomY);
            for (int s = -1; s <= 1; s += 2)
                Block(root, name + "_Support", new Vector3(x + s * (sx * 0.22f), bottom - sh * 0.5f, z), new Vector3(0.24f, sh, 0.24f), supportMat, false);
        }

        private static void AddLogBridge(Transform root, Mats m, string name, float x, float top, float z, float sx, float len, float supportBottomY)
        {
            const float thick = 0.4f;
            // plank walking surface with log-bark sides/bottom
            Kit.CubeFaces(root, name, new Vector3(x, top - thick * 0.5f, z), new Vector3(sx, thick, len),
                m.planks, m.log, m.log, null, null, null, null, null, true, true, false);
            float bottom = top - thick;
            for (int s = -1; s <= 1; s += 2)
            {
                // low decorative log edging (non-colliding so players can still step off sideways)
                float rx = x + s * (sx * 0.5f + 0.18f);
                BlockLog(root, name + "_Edge", new Vector3(rx, top - 0.2f, z), new Vector3(0.36f, 0.4f, len * 0.98f), m, false);
                float sh = Mathf.Max(0.4f, bottom - supportBottomY);
                BlockLog(root, name + "_Support", new Vector3(x + s * (sx * 0.25f), bottom - sh * 0.5f, z), new Vector3(0.34f, sh, 0.34f), m, false);
            }
        }

        private static void AddTorch(Transform root, Mats m, Vector3 basePos)
        {
            BlockLog(root, "TorchStick", basePos + new Vector3(0f, 0.55f, 0f), new Vector3(0.14f, 1.1f, 0.14f), m, false);
            Block(root, "TorchFlame", basePos + new Vector3(0f, 1.18f, 0f), new Vector3(0.28f, 0.3f, 0.28f), m.torch, false);
            Block(root, "TorchCap", basePos + new Vector3(0f, 1.35f, 0f), new Vector3(0.12f, 0.12f, 0.12f), m.torch, false);
        }

        private static void AddFlower(Transform root, Mats m, Vector3 basePos, Color color)
        {
            Block(root, "FlowerSoil", basePos + new Vector3(0f, 0.11f, 0f), new Vector3(0.6f, 0.22f, 0.6f), m.dirt, false);
            Block(root, "FlowerStem", basePos + new Vector3(0f, 0.32f, 0f), new Vector3(0.06f, 0.4f, 0.06f), m.leaves, false);
            Material petal = Kit.Emissive("mcpk_flower_" + ColorUtility.ToHtmlStringRGB(color), color, 0.8f);
            Block(root, "FlowerHead", basePos + new Vector3(0f, 0.58f, 0f), new Vector3(0.22f, 0.2f, 0.22f), petal, false);
        }

        private static void AddCheckpoint(Transform root, Mats m, int number, float x, float top, float z, float sx, float sz, string label)
        {
            Color[] accents =
            {
                new Color(0.4f, 1f, 0.55f), new Color(0.45f, 0.75f, 1f), new Color(1f, 0.82f, 0.35f),
                new Color(1f, 0.55f, 0.35f), new Color(0.78f, 0.62f, 1f)
            };
            Color accent = number >= 1 && number <= accents.Length
                ? accents[number - 1]
                : Color.HSVToRGB(Mathf.Repeat((number - 6) * 0.137f + 0.04f, 1f), 0.55f, 1f);
            Block(root, "CP" + number + "_PadGlow", new Vector3(x, top + 0.025f, z), new Vector3(sx * 0.86f, 0.05f, sz * 0.86f), Kit.Emissive("mcpk_cpglow" + number, accent, 0.8f), false);
            Block(root, "CP" + number + "_Pad", new Vector3(x, top + 0.06f, z), new Vector3(sx * 0.70f, 0.05f, sz * 0.70f), m.pad, false);
            var trig = Kit.TriggerBox(root, "CP" + number + "_Trigger", new Vector3(x, top + 1.25f, z), new Vector3(sx * 0.72f, 2.5f, sz * 0.72f));
            var cp = trig.AddComponent<UltraCheckpoint>();
            cp.respawnPoint = new Vector3(x, top + 0.15f, z);
            cp.yaw = 0f;
            cp.label = label;
            AddTorch(root, m, new Vector3(x - sx * 0.36f, top, z + sz * 0.36f));
            AddTorch(root, m, new Vector3(x + sx * 0.36f, top, z - sz * 0.36f));
            float fx = x + sx * 0.36f;
            float fz = z + sz * 0.36f;
            BlockLog(root, "CP" + number + "_FlagPole", new Vector3(fx, top + 1.6f, fz), new Vector3(0.12f, 3.2f, 0.12f), m, false);
            Block(root, "CP" + number + "_Flag", new Vector3(fx + 0.55f, top + 2.85f, fz), new Vector3(1.1f, 0.7f, 0.06f), Kit.Emissive("mcpk_cpflag" + number, accent, 1.2f), false);
            Kit.Text(root, "CP" + number + "_Num", number.ToString(), new Vector3(fx + 0.55f, top + 2.85f, fz - 0.05f), Quaternion.identity, 0.04f, new Color(0.08f, 0.1f, 0.2f), 64);
            Kit.Sign(root, "CP" + number + "_Sign", new Vector3(x, top + 2.7f, z - sz * 0.5f - 0.42f), 180f, 5.2f, 0.9f, m.signBg, label, accent, 0.032f, 0.14f);
            Kit.PointLight(root, new Vector3(x, top + 2.9f, z), new Color(0.85f, 1f, 0.85f), 1.15f, 17f, "CPLight" + number);
        }

        private static void AddBlinkPlatform(Transform root, Mats m, string name, float x, float top, float z, float sx, float sz,
            float thick, float onTime, float offTime, float offset, bool startOn, Material deckMat = null)
        {
            var host = new GameObject(name + "_Host");
            host.transform.SetParent(root, false);
            host.transform.position = new Vector3(x, top - thick * 0.5f, z);
            var go = Plat(host.transform, name, x, top, z, sx, sz, thick, deckMat ?? m.emerald);
            var bl = host.AddComponent<UltraBlinker>();
            bl.targets = new[] { go };
            bl.onTime = onTime;
            bl.offTime = offTime;
            bl.offset = offset;
            bl.startOn = startOn;
            Block(host.transform, name + "_Frame", new Vector3(x, top - thick - 0.04f, z), new Vector3(sx * 1.04f, 0.08f, sz * 1.04f), m.emeraldGlow, false);
            Block(host.transform, name + "_Mark", new Vector3(x, top + 0.014f, z), new Vector3(sx * 0.55f, 0.028f, sz * 0.55f), m.emeraldGlow, false);
            Block(host.transform, name + "_Marker", new Vector3(x, top + 2.6f, z), new Vector3(0.35f, 0.35f, 0.35f), m.gold, false);
        }

        private static void AddMovePlatform(Transform root, Mats m, string name, float x, float top, float z, float sx, float sz,
            float thick, Vector3 amplitude, float speed, float phase, Material deckMat)
        {
            var host = new GameObject(name + "_Host");
            host.transform.SetParent(root, false);
            host.transform.position = new Vector3(x, top - thick * 0.5f, z);
            Plat(host.transform, name, x, top, z, sx, sz, thick, deckMat);
            Block(host.transform, name + "_GlowX", new Vector3(x, top + 0.015f, z), new Vector3(sx * 0.9f, 0.03f, 0.16f), m.goldGlow, false);
            Block(host.transform, name + "_GlowZ", new Vector3(x, top + 0.015f, z), new Vector3(0.16f, 0.03f, sz * 0.9f), m.goldGlow, false);
            Block(host.transform, name + "_Under", new Vector3(x, top - thick - 0.04f, z), new Vector3(sx * 1.02f, 0.08f, sz * 1.02f), m.goldGlow, false);
            var osc = host.AddComponent<UltraOscillator>();
            osc.worldSpace = true;
            osc.center = new Vector3(x, top - thick * 0.5f, z);
            osc.amplitude = amplitude;
            osc.speed = speed;
            osc.phase = phase;
        }

        private static void AddTree(Transform root, Mats m, float x, float baseY, float z, float scale)
        {
            // grass-topped dirt mound (proper top/side/bottom faces)
            BlockGrass(root, "TreeMound", new Vector3(x, baseY - 0.6f * scale, z), new Vector3(4.2f, 1.2f, 4.2f) * scale, m, false);
            for (int i = 0; i < 3; i++)
                BlockLog(root, "TreeTrunk", new Vector3(x, baseY + (0.6f + i * 1.2f) * scale, z), new Vector3(0.75f, 1.2f, 0.75f) * scale, m, false);
            float cy = baseY + 4.2f * scale;
            Block(root, "TreeLeaves", new Vector3(x, cy, z), new Vector3(3.2f, 1.4f, 3.2f) * scale, m.leaves, false);
            Block(root, "TreeLeaves", new Vector3(x, cy + 1.2f * scale, z), new Vector3(2.2f, 1.2f, 2.2f) * scale, m.leaves, false);
            Block(root, "TreeLeaves", new Vector3(x + 0.9f * scale, cy - 0.5f * scale, z + 0.3f * scale), new Vector3(1.8f, 1.0f, 1.8f) * scale, m.leaves, false);
            Block(root, "TreeLeaves", new Vector3(x - 0.8f * scale, cy - 0.3f * scale, z - 0.4f * scale), new Vector3(1.6f, 1.0f, 1.6f) * scale, m.leaves, false);
        }

        private static void AddCloud(Transform root, Mats m, Vector3 center, Random rng)
        {
            int n = 2 + rng.Next(3);
            for (int i = 0; i < n; i++)
            {
                float dx = (i - (n - 1) * 0.5f) * 2.1f;
                float dz = R(rng, -1f, 1f);
                float dy = R(rng, 0f, 0.5f);
                Block(root, "Cloud", center + new Vector3(dx, dy, dz), new Vector3(3.6f, 0.9f, 2.4f), m.cloud, false);
            }
        }

        /// <summary>One seamless water body spanning the whole course, with lily pads floating on it.</summary>
        private static void AddContinuousWater(Transform root, Mats m, float courseLen, Random rng)
        {
            const float waterTop = -2.65f;
            const float thick = 0.6f;
            float zCenter = courseLen * 0.5f;
            float len = courseLen + 220f;
            // single large cube: no gaps, no seams; non-colliding decorative surface like vanilla-looking water
            Kit.CubeFaces(root, "LakeWater_Continuous", new Vector3(0f, waterTop - thick * 0.5f, zCenter), new Vector3(360f, thick, len),
                m.water, m.water, m.water, null, null, null, null, null, false, true, false);
            for (int i = 0; i < 34; i++)
            {
                float lx = R(rng, -26f, 26f);
                float lz = R(rng, -10f, courseLen + 36f);
                float s = R(rng, 0.8f, 1.5f);
                Block(root, "LilyPad", new Vector3(lx, waterTop + 0.03f, lz), new Vector3(s, 0.06f, s), m.leaves, false);
            }
        }

        // ------------------------------------------------------------------ seeded sequential generator

        private static PlatRec AddPlat(Transform root, List<PlatRec> plats, PlatRec prev, string name, string section, string kind,
            float x, float top, float sx, float sz, float thick, float edgeGap, Material mat, bool grassTop = false, Mats m = null)
        {
            x = Mathf.Clamp(x, -3.2f, 3.2f);
            float z = prev != null ? prev.z + prev.sz * 0.5f + Mathf.Max(0.45f, edgeGap) + sz * 0.5f : 0f;
            if (grassTop && m != null) PlatGrass(root, name, x, top, z, sx, sz, thick, m);
            else Plat(root, name, x, top, z, sx, sz, thick, mat);
            var p = new PlatRec { name = name, section = section, kind = kind, x = x, top = top, z = z, sx = sx, sz = sz };
            plats.Add(p);
            return p;
        }

        public static StageResult Build(Transform root, RunPlan plan, int stageIndex, int seed)
        {
            var env = StageEnv.Day("#2f7fd8", "#86c3ff", "#e4f3ff", new Color(0.62f, 0.66f, 0.72f), 1.35f);
            env.skyTop = StageEnv.Hex("#1e6ee0");
            env.skyMid = StageEnv.Hex("#69b4ff");
            env.skyBottom = StageEnv.Hex("#d7ecff");
            env.fogColor = StageEnv.Hex("#cfe6ff");
            env.fogStart = 95f;
            env.fogEnd = 420f;
            env.timeOfDay = 10.5f;
            var res = new StageResult { env = env };
            var m = new Mats
            {
                grassTop = Kit.Lit("mcpk_grass_top", Color.white, GrassTopTex(), 0.02f, 0f, null, Vector2.one),
                grassSide = Kit.Lit("mcpk_grass_side", Color.white, GrassSideTex(), 0.02f, 0f, null, Vector2.one),
                dirt = Kit.Lit("mcpk_dirt", Color.white, DirtTex(), 0.02f, 0f, null, Vector2.one),
                stone = Kit.Lit("mcpk_stone", Color.white, StoneTex(), 0.02f, 0f, null, Vector2.one),
                cobble = Kit.Lit("mcpk_cobble", Color.white, CobbleTex(), 0.05f, 0f, null, Vector2.one),
                planks = Kit.Lit("mcpk_planks", Color.white, PlanksTex(), 0.05f, 0f, null, Vector2.one),
                log = Kit.Lit("mcpk_log", Color.white, LogTex(), 0.05f, 0f, null, Vector2.one),
                logTop = Kit.Lit("mcpk_log_top", Color.white, LogTopTex(), 0.05f, 0f, null, Vector2.one),
                leaves = Kit.Lit("mcpk_leaves", Color.white, LeavesTex(), 0.05f, 0f, null, Vector2.one),
                water = Kit.Lit("mcpk_water", Color.white, WaterTex(), 0.85f, 0.1f, new Color(0.03f, 0.12f, 0.28f), Vector2.one),
                gold = Kit.Lit("mcpk_gold", Color.white, GoldTex(), 0.55f, 0.65f, new Color(0.18f, 0.12f, 0.02f), Vector2.one),
                emerald = Kit.Lit("mcpk_emerald", Color.white, EmeraldTex(), 0.4f, 0.2f, new Color(0.02f, 0.18f, 0.06f), Vector2.one),
                cloud = Kit.Lit("mcpk_cloud", new Color(0.96f, 0.97f, 1f), null, 0f, 0f, new Color(0.18f, 0.19f, 0.22f)),
                torch = Kit.Emissive("mcpk_torch", new Color(1f, 0.72f, 0.18f), 2.6f),
                signBg = Kit.Solid("mcpk_signbg", "#2b1d0e", 0.15f),
                dark = Kit.Solid("mcpk_dark", "#1b1b1b", 0.1f),
                invisible = Kit.Unlit("mcpk_invisible", new Color(0f, 0f, 0f, 0f), 0f),
                pad = Kit.Lit("mcpk_pad", Color.white, Kit.TexChecker(StageEnv.Hex("#3fbf6f"), StageEnv.Hex("#e6f5ea"), 8), 0.15f, 0f, null, new Vector2(2f, 2f)),
                finishPad = Kit.Lit("mcpk_finishpad", Color.white, Kit.TexChecker(StageEnv.Hex("#f2c534"), StageEnv.Hex("#3a2a10"), 8), 0.2f, 0f, null, new Vector2(2f, 2f)),
                emeraldGlow = Kit.Emissive("mcpk_emerald_glow", new Color(0.25f, 1f, 0.45f), 1.4f),
                goldGlow = Kit.Emissive("mcpk_gold_glow", new Color(1f, 0.8f, 0.2f), 1.4f),
                laserBeam = Kit.Emissive("mcpk_laser_beam", new Color(1f, 0.12f, 0.1f), 3.4f),
                laserEmitter = Kit.Emissive("mcpk_laser_emitter", new Color(1f, 0.28f, 0.22f), 2.0f),
                laserPost = Kit.Lit("mcpk_laser_post", new Color(0.16f, 0.17f, 0.2f), Kit.TexMetalPlate(), 0.35f, 0.5f, null, new Vector2(1f, 1f)),
                coopLocked = Kit.Emissive("mcpk_coop_locked", new Color(1f, 0.45f, 0.12f), 2.2f),
                coopOpen = Kit.Emissive("mcpk_coop_open", new Color(0.25f, 1f, 0.55f), 1.6f),
                gateMetal = Kit.Lit("mcpk_gate_metal", new Color(0.2f, 0.22f, 0.26f), Kit.TexMetalPlate(), 0.3f, 0.55f, null, new Vector2(1f, 1f)),
                sand = Kit.Lit("mcpk_sand", new Color(0.92f, 0.82f, 0.55f), StoneTex(), 0.05f, 0f, null, Vector2.one),
                oreCoal = Kit.Lit("mcpk_ore_coal", Color.white, OreTex("mcpk_tex_ore_coal", new Color(0.10f, 0.10f, 0.12f), new Color(0.24f, 0.24f, 0.27f)), 0.15f, 0f, null, Vector2.one),
                oreIron = Kit.Lit("mcpk_ore_iron", Color.white, OreTex("mcpk_tex_ore_iron", new Color(0.86f, 0.76f, 0.64f), new Color(0.60f, 0.44f, 0.32f)), 0.15f, 0f, null, Vector2.one),
                oreGold = Kit.Lit("mcpk_ore_gold", Color.white, OreTex("mcpk_tex_ore_gold", new Color(1f, 0.82f, 0.20f), new Color(0.72f, 0.50f, 0.06f)), 0.25f, 0.2f, new Color(0.10f, 0.07f, 0.01f), Vector2.one),
                oreEmerald = Kit.Lit("mcpk_ore_emerald", Color.white, OreTex("mcpk_tex_ore_emerald", new Color(0.22f, 0.92f, 0.42f), new Color(0.03f, 0.46f, 0.20f)), 0.2f, 0f, new Color(0.01f, 0.08f, 0.03f), Vector2.one),
                oreDiamond = Kit.Lit("mcpk_ore_diamond", Color.white, OreTex("mcpk_tex_ore_diamond", new Color(0.45f, 0.92f, 1f), new Color(0.10f, 0.55f, 0.78f)), 0.35f, 0.1f, new Color(0.02f, 0.09f, 0.13f), Vector2.one),
                oreRedstone = Kit.Lit("mcpk_ore_redstone", Color.white, OreTex("mcpk_tex_ore_redstone", new Color(1f, 0.18f, 0.12f), new Color(0.55f, 0.02f, 0.02f)), 0.15f, 0f, new Color(0.11f, 0.01f, 0.01f), Vector2.one),
                oreMined = Kit.Lit("mcpk_ore_mined", new Color(0.60f, 0.60f, 0.64f), CobbleTex(), 0.08f, 0f, null, Vector2.one)
            };
            McOreBlock.ClearRegistry();
            var rng = new Random(unchecked(seed ^ 0x4D43504B));
            int players = plan != null ? Mathf.Clamp(plan.Players, 1, 20) : 1;
            var plats = new List<PlatRec>();

            // ---------- start pad + arch (fixed spawn anchor; decoration seeded) ----------
            // proper grass block faces: grass on top, grass-side fringe on the sides, dirt underneath
            PlatGrass(root, "StartPlatform", 0f, 0f, 0f, 12f, 12f, 1.2f, m);
            Block(root, "StartPad", new Vector3(0f, 0.03f, -2.5f), new Vector3(4.2f, 0.06f, 4.2f), m.pad, false);
            Vector3 spawn = new Vector3(0f, 0.15f, -2.5f);
            for (int s = -1; s <= 1; s += 2)
                Kit.NoClimb(BlockLog(root, "StartArchPost", new Vector3(s * 4.7f, 2.6f, 5.2f), new Vector3(0.8f, 5.2f, 0.8f), m, true));
            Kit.NoClimb(Block(root, "StartArchBeam", new Vector3(0f, 5.2f, 5.2f), new Vector3(10.2f, 0.9f, 0.9f), m.planks, true));
            Kit.Sign(root, "StartSign", new Vector3(0f, 5.2f, 4.78f), 180f, 8.8f, 1.0f, m.signBg, "MINECRAFT ПАРКУР", new Color(1f, 0.9f, 0.45f), 0.072f, 0.16f);
            Kit.Sign(root, "StartHint", new Vector3(0f, 4.0f, 4.78f), 180f, 9.4f, 1.75f, m.signBg,
                "Прыгай по блокам · 35 стадий · 34 чекпоинта\nЛес · озеро · лазеры · кооп · золото · 12 тем · 15 Neo-прыжков\nВнизу на островах — руда (уголь/железо/золото/изумруд/алмаз/редстоун): зажми E и добывай дроп!\nТрава/брёвна/вода — настоящие текстуры. Зажги костёр!", Color.white, 0.021f, 0.11f);
            Kit.PointLight(root, new Vector3(0f, 4.2f, 0f), new Color(1f, 0.94f, 0.82f), 1.1f, 22f, "StartLight");
            AddFlower(root, m, new Vector3(-5.2f, 0f, 4.9f), new Color(1f, 0.32f, 0.32f));
            AddFlower(root, m, new Vector3(5.2f, 0f, 4.9f), new Color(1f, 0.86f, 0.2f));

            var start = new PlatRec { name = "StartPlatform", section = "start", kind = "start", x = 0f, top = 0f, z = 0f, sx = 12f, sz = 12f };
            plats.Add(start);
            var prev = start;
            var sections = new List<string>();

            // ================= SECTION A: seeded grass stairs + islands + plank bridges → CP1 =================
            sections.Add("grass");
            int stairCount = rng.Next(4, 7);
            float top = 0f;
            for (int i = 0; i < stairCount; i++)
            {
                top += R(rng, 0.34f, 0.42f);
                float sx = R(rng, 3.3f, 3.9f) - i * 0.05f;
                prev = AddPlat(root, plats, prev, "GrassStair" + i, "grass", "stair", prev.x * 0.5f + J(rng, 1.2f), top, sx, R(rng, 2.5f, 2.9f),
                    0.9f, R(rng, 0.85f, 1.25f), m.grassSide, true, m);
            }
            int islandCount = rng.Next(3, 5);
            for (int i = 0; i < islandCount; i++)
            {
                top += R(rng, 0.20f, 0.34f);
                float sx = R(rng, 2.9f, 3.6f);
                float sz = R(rng, 2.9f, 3.6f);
                prev = AddPlat(root, plats, prev, "GrassIsland" + i, "grass", "island", J(rng, 2.3f), top, sx, sz,
                    0.9f, R(rng, 1.55f, 2.35f), m.grassSide, true, m);
                if (rng.NextDouble() < 0.65)
                    AddFlower(root, m, new Vector3(prev.x + J(rng, 0.9f), prev.top, prev.z + J(rng, 0.8f)), rng.Next(2) == 0 ? new Color(1f, 0.32f, 0.32f) : new Color(1f, 0.86f, 0.2f));
            }
            int plankCount = rng.Next(2, 4);
            for (int i = 0; i < plankCount; i++)
            {
                top += R(rng, 0.14f, 0.22f);
                float len = R(rng, 3.0f, 4.0f);
                float gap = R(rng, 1.45f, 2.05f);
                float x = Mathf.Clamp(prev.x + J(rng, 1.6f), -2.6f, 2.6f);
                float z = prev.z + prev.sz * 0.5f + gap + len * 0.5f;
                AddBridge(root, m, "WoodBridge" + i, x, top, z, 1.35f, len, -2.8f, m.planks, m.log);
                prev = new PlatRec { name = "WoodBridge" + i, section = "grass", kind = "bridge", x = x, top = top, z = z, sx = 1.35f, sz = len };
                plats.Add(prev);
            }
            // checkpoint 1
            top += R(rng, 0.32f, 0.42f);
            prev = AddPlat(root, plats, prev, "CP1_Base", "cp1", "checkpoint", 0f, top, 6.8f, 6.8f, 1.0f, R(rng, 1.5f, 1.9f), m.grassSide, true, m);
            prev.checkpoint = true;
            AddCheckpoint(root, m, 1, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт 1 · Грибной двор");

            // ================= SECTION B: forest leaf platforms + log bridges → CP2 =================
            sections.Add("forest");
            int leafCount = rng.Next(4, 6);
            for (int i = 0; i < leafCount; i++)
            {
                top += R(rng, 0.20f, 0.30f);
                float sx = R(rng, 2.8f, 3.3f);
                float sz = R(rng, 2.8f, 3.3f);
                float x = Mathf.Clamp(prev.x + J(rng, 2.0f), -2.8f, 2.8f);
                prev = AddPlat(root, plats, prev, "LeafIsland" + i, "forest", "leaves", x, top, sx, sz, 0.8f, R(rng, 1.35f, 1.85f), m.leaves);
                if (rng.NextDouble() < 0.4)
                    AddTorch(root, m, new Vector3(prev.x - prev.sx * 0.34f, prev.top, prev.z + prev.sz * 0.3f));
            }
            int logBridgeCount = rng.Next(2, 4);
            for (int i = 0; i < logBridgeCount; i++)
            {
                top += R(rng, 0.14f, 0.22f);
                float len = R(rng, 3.0f, 4.1f);
                float gap = R(rng, 1.4f, 1.95f);
                float x = Mathf.Clamp(prev.x + J(rng, 1.6f), -2.6f, 2.6f);
                float z = prev.z + prev.sz * 0.5f + gap + len * 0.5f;
                AddLogBridge(root, m, "LogBridge" + i, x, top, z, 1.5f, len, -2.7f);
                prev = new PlatRec { name = "LogBridge" + i, section = "forest", kind = "logbridge", x = x, top = top, z = z, sx = 1.5f, sz = len };
                plats.Add(prev);
            }
            top += R(rng, 0.32f, 0.42f);
            prev = AddPlat(root, plats, prev, "CP2_Base", "cp2", "checkpoint", 0f, top, 7.0f, 7.0f, 1.0f, R(rng, 1.45f, 1.85f), m.grassSide, true, m);
            prev.checkpoint = true;
            AddCheckpoint(root, m, 2, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт 2 · Лесная тропа");

            // ================= SECTION C: seeded blinking / moving blocks over the lake → CP3 =================
            sections.Add("lake");
            int lakeCount = rng.Next(4, 6);
            for (int i = 0; i < lakeCount; i++)
            {
                top += R(rng, 0.22f, 0.34f);
                float sx = R(rng, 3.0f, 3.6f);
                float sz = R(rng, 3.0f, 3.6f);
                float x = Mathf.Clamp(prev.x + J(rng, 2.2f), -2.7f, 2.7f);
                float gap = R(rng, 1.55f, 2.15f);
                int kindRoll = i == 0 ? 0 : rng.Next(3);
                if (kindRoll == 0)
                {
                    prev = AddPlat(root, plats, prev, "JumpBlock" + i, "lake", "gold", x, top, sx, sz, 0.55f, gap, m.gold);
                    Block(root, "JumpBlock" + i + "_Top", new Vector3(prev.x, prev.top + 0.014f, prev.z), new Vector3(sx - 0.15f, 0.028f, sz - 0.15f), m.gold, false);
                }
                else
                {
                    float cx = Mathf.Clamp(x, -3.2f, 3.2f);
                    float z = prev.z + prev.sz * 0.5f + Mathf.Max(0.45f, gap) + sz * 0.5f;
                    if (kindRoll == 1)
                    {
                        AddBlinkPlatform(root, m, "LakeBlink" + i, cx, top, z, sx, sz, 0.55f,
                            R(rng, 1.75f, 2.35f), R(rng, 0.9f, 1.35f), R(rng, 0.1f, 1.3f), (i & 1) == 0);
                    }
                    else
                    {
                        AddMovePlatform(root, m, "LakeMove" + i, cx, top, z, sx, sz, 0.55f,
                            new Vector3(R(rng, 0.75f, 1.25f), 0f, 0f), R(rng, 0.85f, 1.25f), R(rng, 0f, 1.2f), m.cobble);
                    }
                    prev = new PlatRec { name = (kindRoll == 1 ? "LakeBlink" : "LakeMove") + i, section = "lake", kind = kindRoll == 1 ? "blink" : "move", x = cx, top = top, z = z, sx = sx, sz = sz };
                    plats.Add(prev);
                }
            }
            top += R(rng, 0.32f, 0.42f);
            prev = AddPlat(root, plats, prev, "CP3_Base", "cp3", "checkpoint", 0f, top, 7.2f, 7.2f, 1.1f, R(rng, 1.35f, 1.8f), m.grassSide, true, m);
            prev.checkpoint = true;
            AddCheckpoint(root, m, 3, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт 3 · Водопад");

            // ================= SECTION D: cobble climb + stone bridges → laser corridor → co-op platform → CP4 =================
            sections.Add("cobble");
            int cobbleCount = rng.Next(4, 6);
            for (int i = 0; i < cobbleCount; i++)
            {
                top += R(rng, 0.30f, 0.40f);
                float sx = R(rng, 3.0f, 3.5f);
                float sz = R(rng, 2.9f, 3.4f);
                prev = AddPlat(root, plats, prev, "CobbleClimb" + i, "cobble", "climb", J(rng, 2.4f), top, sx, sz, 1.0f, R(rng, 1.35f, 1.95f), rng.Next(3) == 0 ? m.stone : m.cobble);
                Kit.Box(root, "CobbleClimbTrim" + i, new Vector3(prev.x, prev.top + 0.014f, prev.z - prev.sz * 0.5f + 0.25f), new Vector3(prev.sx * 0.84f, 0.03f, 0.16f), m.goldGlow, null, false);
                if (rng.NextDouble() < 0.5) AddTorch(root, m, new Vector3(prev.x + J(rng, prev.sx * 0.4f), prev.top, prev.z + J(rng, prev.sz * 0.35f)));
            }
            int stoneBridgeCount = rng.Next(2, 4);
            for (int i = 0; i < stoneBridgeCount; i++)
            {
                top += R(rng, 0.12f, 0.22f);
                float len = R(rng, 2.9f, 3.7f);
                float gap = R(rng, 1.45f, 2.05f);
                float x = Mathf.Clamp(prev.x + J(rng, 1.7f), -2.6f, 2.6f);
                float z = prev.z + prev.sz * 0.5f + gap + len * 0.5f;
                AddBridge(root, m, "StoneBridge" + i, x, top, z, 1.35f, len, -2.8f, rng.Next(2) == 0 ? m.stone : m.cobble, m.cobble);
                prev = new PlatRec { name = "StoneBridge" + i, section = "cobble", kind = "bridge", x = x, top = top, z = z, sx = 1.35f, sz = len };
                plats.Add(prev);
            }

            // checkpoint 4 (end of the cobble climb, before the laser corridor)
            top += R(rng, 0.32f, 0.42f);
            prev = AddPlat(root, plats, prev, "CP4_Base", "cp4", "checkpoint", 0f, top, 7.0f, 7.0f, 1.0f, R(rng, 1.4f, 1.85f), m.cobble, true, m);
            prev.checkpoint = true;
            AddCheckpoint(root, m, 4, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт 4 · Каменный подъём");

            // ---------- laser corridor: seeded narrow platforms with vertical-sweep laser gates ----------
            sections.Add("laser");
            int laserCount = rng.Next(4, 6);
            float laserStartZ = prev.z;
            float laserTopFirst = top;
            for (int i = 0; i < laserCount; i++)
            {
                top += R(rng, 0.24f, 0.32f);
                float sx = R(rng, 3.3f, 3.9f);
                float sz = R(rng, 3.3f, 3.9f);
                float x = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.5f, 1.2f) + J(rng, 0.3f);
                prev = AddPlat(root, plats, prev, "LaserPlat" + i, "laser", "laser", x, top, sx, sz, 0.6f, R(rng, 1.55f, 2.1f), (i & 1) == 0 ? m.cobble : m.stone);
                float gateWidth = prev.sx * 0.84f;
                float speed = R(rng, 1.15f, 1.7f);
                float phase = R(rng, 0f, 6.2f) + i * 0.9f;
                LaserKit.VerticalGate(root, "LaserGate" + i, prev.x, prev.top, prev.z + 0.1f, gateWidth,
                    m.laserBeam, m.laserEmitter, m.laserPost, speed, phase, 0.18f, 1.9f, 0.05f);
                Kit.Box(root, "LaserPlatTrim" + i, new Vector3(prev.x, prev.top + 0.02f, prev.z - prev.sz * 0.5f + 0.18f), new Vector3(prev.sx * 0.8f, 0.035f, 0.14f), m.laserEmitter, null, false);
                if (i == 0)
                    Kit.Sign(root, "LaserSign", new Vector3(prev.x, prev.top + 2.6f, prev.z - prev.sz * 0.5f - 0.35f), 0f, 5.6f, 0.9f, m.signBg,
                        "ЛАЗЕРНЫЙ КОРИДОР · ПРЫГАЙ ЧЕРЕЗ ЛУЧ", new Color(1f, 0.55f, 0.45f), 0.037f, 0.16f);
            }
            float laserEndZ = prev.z + prev.sz * 0.5f;

            // checkpoint 5 (end of the laser corridor)
            top += R(rng, 0.32f, 0.42f);
            prev = AddPlat(root, plats, prev, "CP5_Base", "cp5", "checkpoint", 0f, top, 7.2f, 7.2f, 1.1f, R(rng, 1.4f, 1.8f), m.stone, true, m);
            prev.checkpoint = true;
            AddCheckpoint(root, m, 5, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт 5 · Лазерный коридор");

            // ---------- co-op pressure platform + unlock gate ----------
            sections.Add("coop");
            top += R(rng, 0.28f, 0.36f);
            prev = AddPlat(root, plats, prev, "CoopPlatform", "coop", "coop", 0f, top, 10.0f, 10.0f, 0.9f, R(rng, 1.5f, 1.9f), m.stone);
            var coopPlat = prev;
            Material coopPadMat = Kit.Lit("mcpk_coop_pad", Color.white, Kit.TexChecker(StageEnv.Hex("#f08a24"), StageEnv.Hex("#2b1d0e"), 8), 0.25f, 0.15f, null, new Vector2(3f, 3f));
            var padGo = Block(root, "CoopPad", new Vector3(coopPlat.x, coopPlat.top + 0.03f, coopPlat.z), new Vector3(7.6f, 0.06f, 7.2f), coopPadMat, false);
            Block(root, "CoopPadBorder", new Vector3(coopPlat.x, coopPlat.top + 0.022f, coopPlat.z), new Vector3(8.4f, 0.045f, 8.0f), m.coopLocked, false);
            for (int s = -1; s <= 1; s += 2)
                Kit.NoClimb(BlockLog(root, "CoopPillar", new Vector3(coopPlat.x + s * 4.55f, coopPlat.top + 1.5f, coopPlat.z - 4.55f), new Vector3(0.45f, 3.0f, 0.45f), m, true));
            Kit.Sign(root, "CoopSign", new Vector3(coopPlat.x, coopPlat.top + 3.15f, coopPlat.z - 4.1f), 180f, 7.2f, 1.05f, m.signBg,
                "КООП-ПЛАТФОРМА · ВСТАНЬТЕ ВСЕ ВМЕСТЕ", new Color(1f, 0.75f, 0.35f), 0.044f, 0.16f);

            // gate: solid collider wall just past the far edge of the co-op platform
            var gate = new GameObject("CoopGate");
            gate.transform.SetParent(root, false);
            gate.transform.position = new Vector3(coopPlat.x, coopPlat.top, coopPlat.z + coopPlat.sz * 0.5f - 0.28f);
            gate.layer = Kit.MapLayer;
            Kit.NoClimb(gate);
            var gateCol = gate.AddComponent<BoxCollider>();
            gateCol.size = new Vector3(coopPlat.sx - 0.5f, 4.4f, 0.55f);
            gateCol.center = new Vector3(0f, 2.2f, 0f);
            for (int b = 0; b < 4; b++)
            {
                Block(gate.transform, "CoopGateBeam" + b, new Vector3(coopPlat.x, coopPlat.top + 0.75f + b * 0.95f, gate.transform.position.z + 0.3f),
                    new Vector3(coopPlat.sx - 0.7f, 0.2f, 0.14f), m.coopLocked, false);
                Block(gate.transform, "CoopGateBeamBack" + b, new Vector3(coopPlat.x, coopPlat.top + 0.75f + b * 0.95f, gate.transform.position.z - 0.3f),
                    new Vector3(coopPlat.sx - 0.7f, 0.2f, 0.14f), m.coopLocked, false);
            }
            for (int s = -1; s <= 1; s += 2)
                Block(gate.transform, "CoopGatePost" + s, new Vector3(coopPlat.x + s * (coopPlat.sx * 0.5f - 0.45f), coopPlat.top + 2.2f, gate.transform.position.z),
                    new Vector3(0.42f, 4.4f, 0.7f), m.gateMetal, false);
            var coopGo = new GameObject("CoopPlatformController");
            coopGo.transform.SetParent(root, false);
            coopGo.transform.position = new Vector3(coopPlat.x, coopPlat.top, coopPlat.z);
            var coop = coopGo.AddComponent<UltraCoopPlatform>();
            var padRenderer = padGo != null ? padGo.GetComponent<Renderer>() : null;
            coop.Bind(1, new Vector3(coopPlat.x, coopPlat.top, coopPlat.z), new Vector3(coopPlat.sx * 0.82f, 2.8f, coopPlat.sz * 0.82f),
                UltraCoopPlatform.RequiredFor(players), players, new[] { gate },
                padRenderer != null ? new[] { padRenderer } : new Renderer[0], null, m.coopOpen);
            coop.label = "Кооп-платформа";

            // checkpoint 6 (end of the co-op gate)
            top += R(rng, 0.34f, 0.44f);
            prev = AddPlat(root, plats, prev, "CP6_Base", "cp6", "checkpoint", 0f, top, 7.4f, 7.4f, 1.1f, R(rng, 1.45f, 1.85f), m.cobble, true, m);
            prev.checkpoint = true;
            AddCheckpoint(root, m, 6, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт 6 · Кооп-платформа");

            // ================= SECTION E: gold ravine (gold blocks + sliding gold platforms) → CP5 =================
            sections.Add("gold");
            int goldCount = rng.Next(4, 6);
            for (int i = 0; i < goldCount; i++)
            {
                top += R(rng, 0.22f, 0.34f);
                float sx = R(rng, 3.0f, 3.6f);
                float sz = R(rng, 2.8f, 3.4f);
                float x = Mathf.Clamp(prev.x + J(rng, 2.2f), -2.7f, 2.7f);
                float gap = R(rng, 1.5f, 2.05f);
                if (i % 2 == 0)
                {
                    prev = AddPlat(root, plats, prev, "GoldBlock" + i, "gold", "gold", x, top, sx, sz, 0.55f, gap, m.gold);
                }
                else
                {
                    float cx = Mathf.Clamp(x, -3.2f, 3.2f);
                    float z = prev.z + prev.sz * 0.5f + Mathf.Max(0.45f, gap) + sz * 0.5f;
                    bool alongX = rng.Next(2) == 0;
                    AddMovePlatform(root, m, "GoldMoveHost" + i, cx, top, z, sx, sz, 0.55f,
                        alongX ? new Vector3(R(rng, 0.65f, 1.0f), 0f, 0f) : new Vector3(0f, 0f, R(rng, 0.5f, 0.75f)),
                        R(rng, 0.95f, 1.3f), R(rng, 0f, 1.2f), m.gold);
                    prev = new PlatRec { name = "GoldMove" + i, section = "gold", kind = "move", x = cx, top = top, z = z, sx = sx, sz = sz };
                    plats.Add(prev);
                }
            }
            top += R(rng, 0.32f, 0.42f);
            prev = AddPlat(root, plats, prev, "CP7_Base", "cp7", "checkpoint", 0f, top, 7.2f, 7.2f, 1.1f, R(rng, 1.4f, 1.8f), m.gold);
            prev.checkpoint = true;
            AddCheckpoint(root, m, 7, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт 7 · Золотая жила");

            // ================= STAGES 8-19: themed expansion sections (each ends with its own checkpoint) =================
            var themes = new[]
            {
                new { key = "emerald",    title = "Изумрудные острова", deck = m.emerald, accent = new Color(0.35f, 1f, 0.55f), style = 1 },
                new { key = "ice",        title = "Ледяные плиты",      deck = Kit.Lit("mcpk_ice", new Color(0.62f, 0.84f, 1f), StoneTex(), 0.65f, 0.05f, null, Vector2.one), accent = new Color(0.6f, 0.9f, 1f), style = 2 },
                new { key = "nether",     title = "Адская крепость",    deck = Kit.Lit("mcpk_nether", new Color(0.52f, 0.17f, 0.14f), CobbleTex(), 0.12f, 0f, null, Vector2.one), accent = new Color(1f, 0.42f, 0.25f), style = 3 },
                new { key = "crimson",    title = "Багровые доски",     deck = Kit.Lit("mcpk_crimson", new Color(0.72f, 0.2f, 0.26f), PlanksTex(), 0.1f, 0f, null, Vector2.one), accent = new Color(1f, 0.45f, 0.55f), style = 4 },
                new { key = "mushroom",   title = "Грибные шляпки",     deck = Kit.Lit("mcpk_mushroom", Color.white, Kit.TexChecker(StageEnv.Hex("#b5332f"), StageEnv.Hex("#f2e8d8"), 8), 0.08f, 0f, null, Vector2.one), accent = new Color(1f, 0.78f, 0.72f), style = 1 },
                new { key = "desert",     title = "Песчаные дюны",      deck = m.sand, accent = new Color(1f, 0.9f, 0.58f), style = 0 },
                new { key = "prismarine", title = "Призмариновый риф",  deck = Kit.Lit("mcpk_prismarine", new Color(0.26f, 0.66f, 0.64f), CobbleTex(), 0.12f, 0f, null, Vector2.one), accent = new Color(0.35f, 0.95f, 0.9f), style = 2 },
                new { key = "obsidian",   title = "Обсидиановый зал",   deck = Kit.Lit("mcpk_obsidian", new Color(0.16f, 0.12f, 0.25f), StoneTex(), 0.5f, 0.2f, null, Vector2.one), accent = new Color(0.72f, 0.5f, 1f), style = 3 },
                new { key = "slime",      title = "Слизневые прыжки",   deck = Kit.Lit("mcpk_slime", new Color(0.45f, 0.86f, 0.3f), LeavesTex(), 0.55f, 0f, null, Vector2.one), accent = new Color(0.62f, 1f, 0.4f), style = 1 },
                new { key = "honey",      title = "Медовые соты",       deck = Kit.Lit("mcpk_honey", new Color(0.96f, 0.68f, 0.18f), PlanksTex(), 0.45f, 0.05f, null, Vector2.one), accent = new Color(1f, 0.82f, 0.3f), style = 4 },
                new { key = "sky",        title = "Небесные облака",    deck = Kit.Lit("mcpk_sky", new Color(0.92f, 0.96f, 1f), StoneTex(), 0.3f, 0f, null, Vector2.one), accent = new Color(0.8f, 0.92f, 1f), style = 2 },
                new { key = "void",       title = "Пустота",            deck = Kit.Lit("mcpk_void", new Color(0.14f, 0.13f, 0.2f), CobbleTex(), 0.25f, 0.1f, null, Vector2.one), accent = new Color(0.65f, 0.55f, 1f), style = 3 }
            };
            for (int t = 0; t < themes.Length; t++)
            {
                int stageNo = 8 + t;
                var th = themes[t];
                string sk = th.key;
                sections.Add(sk);
                Material glow = Kit.Emissive("mcpk_stageglow_" + sk, th.accent, 1.0f);
                int cnt = rng.Next(3, 5);
                for (int i = 0; i < cnt; i++)
                {
                    top += R(rng, 0.22f, 0.32f);
                    float sx = R(rng, 2.9f, 3.6f);
                    float sz = R(rng, 2.8f, 3.5f);
                    float x = Mathf.Clamp(prev.x + J(rng, 2.2f), -2.7f, 2.7f);
                    float gap = R(rng, 1.45f, 2.05f);
                    int style = th.style;
                    bool blink = (style == 1 && i % 2 == 0) || (style == 3 && i % 2 == 1);
                    bool moving = (style == 2 && i % 2 == 1) || (style == 4 && i % 2 == 0);
                    if (style == 4 && i % 2 == 0) moving = true;
                    if (!blink && !moving)
                    {
                        prev = AddPlat(root, plats, prev, "S" + stageNo + "_Plat" + i, sk, "static", x, top, sx, sz, 0.58f, gap, th.deck);
                        Block(root, "S" + stageNo + "_Trim" + i, new Vector3(prev.x, prev.top + 0.014f, prev.z - prev.sz * 0.5f + 0.2f), new Vector3(prev.sx * 0.76f, 0.028f, 0.14f), glow, false);
                    }
                    else if (blink)
                    {
                        float cx = Mathf.Clamp(x, -3.2f, 3.2f);
                        float z = prev.z + prev.sz * 0.5f + Mathf.Max(0.45f, gap) + sz * 0.5f;
                        AddBlinkPlatform(root, m, "S" + stageNo + "_Blink" + i, cx, top, z, sx, sz, 0.55f,
                            R(rng, 1.7f, 2.3f), R(rng, 0.9f, 1.3f), R(rng, 0.1f, 1.3f), (i & 1) == 0, th.deck);
                        prev = new PlatRec { name = "S" + stageNo + "_Blink" + i, section = sk, kind = "blink", x = cx, top = top, z = z, sx = sx, sz = sz };
                        plats.Add(prev);
                    }
                    else
                    {
                        float cx = Mathf.Clamp(x, -3.2f, 3.2f);
                        float z = prev.z + prev.sz * 0.5f + Mathf.Max(0.45f, gap) + sz * 0.5f;
                        bool alongX = rng.Next(2) == 0;
                        AddMovePlatform(root, m, "S" + stageNo + "_MoveHost" + i, cx, top, z, sx, sz, 0.55f,
                            alongX ? new Vector3(R(rng, 0.65f, 1.0f), 0f, 0f) : new Vector3(0f, 0f, R(rng, 0.45f, 0.7f)),
                            R(rng, 0.95f, 1.3f), R(rng, 0f, 1.2f), th.deck);
                        prev = new PlatRec { name = "S" + stageNo + "_Move" + i, section = sk, kind = "move", x = cx, top = top, z = z, sx = sx, sz = sz };
                        plats.Add(prev);
                    }
                    if (i == 0)
                        Kit.Sign(root, "StageSign" + stageNo, new Vector3(prev.x, prev.top + 2.6f, prev.z - prev.sz * 0.5f - 0.4f), 0f, 7.4f, 0.95f, m.signBg,
                            "СТАДИЯ " + stageNo + "/35 · " + th.title, th.accent, 0.036f, 0.16f);
                }
                top += R(rng, 0.32f, 0.42f);
                prev = AddPlat(root, plats, prev, "CP" + stageNo + "_Base", "cp" + stageNo, "checkpoint", 0f, top, 6.8f, 6.8f, 1.0f, R(rng, 1.4f, 1.85f), th.deck);
                prev.checkpoint = true;
                AddCheckpoint(root, m, stageNo, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт " + stageNo + " · " + th.title);
            }

            // ================= STAGES 20-34: 15 "Neo jump" precision stages =================
            var neoTitles = new[]
            {
                "Нео-прыжки · Разминка", "Нео-прыжки · Точность", "Нео-прыжки · Ритм", "Нео-прыжки · Зигзаг", "Нео-прыжки · Серия",
                "Нео-прыжки · Мигание", "Нео-прыжки · Движение", "Нео-прыжки · Ступени", "Нео-прыжки · Узкий шаг", "Нео-прыжки · Высота",
                "Нео-прыжки · Спираль", "Нео-прыжки · Скорость", "Нео-прыжки · Точный край", "Нео-прыжки · Испытание", "Нео-прыжки · Мастерство"
            };
            Color[] neoPalette =
            {
                new Color(1f, 0.38f, 0.78f), new Color(0.28f, 0.86f, 0.95f), new Color(0.98f, 0.82f, 0.28f),
                new Color(0.45f, 0.95f, 0.45f), new Color(0.68f, 0.48f, 1f), new Color(1f, 0.55f, 0.22f)
            };
            for (int t = 0; t < neoTitles.Length; t++)
            {
                int stageNo = 20 + t;
                string sk = "neo" + stageNo;
                sections.Add(sk);
                Color nc = neoPalette[t % neoPalette.Length];
                Material neoDeck = Kit.Lit("mcpk_neo_deck_" + (t % neoPalette.Length), nc, StoneTex(), 0.45f, 0.12f, null, Vector2.one);
                Material neoGlow = Kit.Emissive("mcpk_neo_glow_" + (t % neoPalette.Length), nc, 1.35f);
                int cnt = 4 + (t % 3); // 4-6 narrow precision jumps in a row
                for (int i = 0; i < cnt; i++)
                {
                    top += R(rng, 0.26f, 0.40f);
                    float sx = R(rng, 1.05f, 1.38f);
                    float sz = R(rng, 1.05f, 1.38f);
                    float stepX = (i % 2 == 0 ? 1f : -1f) * R(rng, 1.25f, 2.55f);
                    float x = Mathf.Clamp(prev.x + stepX, -3.4f, 3.4f);
                    float gap = R(rng, 1.90f, 2.45f);
                    int gimmick = (t + i) % 5; // 1=blink, 2=move, else static precision
                    bool blink = gimmick == 1 && i > 0;
                    bool moving = gimmick == 2 && i > 0;
                    if (blink)
                    {
                        float cx = Mathf.Clamp(x, -3.2f, 3.2f);
                        float z = prev.z + prev.sz * 0.5f + Mathf.Max(0.45f, gap) + sz * 0.5f;
                        AddBlinkPlatform(root, m, "S" + stageNo + "_NeoBlink" + i, cx, top, z, sx, sz, 0.5f,
                            R(rng, 1.85f, 2.35f), R(rng, 0.75f, 1.10f), R(rng, 0.1f, 1.2f), (i & 1) == 0, neoDeck);
                        prev = new PlatRec { name = "S" + stageNo + "_NeoBlink" + i, section = sk, kind = "neo-blink", x = cx, top = top, z = z, sx = sx, sz = sz };
                        plats.Add(prev);
                    }
                    else if (moving)
                    {
                        float cx = Mathf.Clamp(x, -3.2f, 3.2f);
                        float z = prev.z + prev.sz * 0.5f + Mathf.Max(0.45f, gap) + sz * 0.5f;
                        bool alongX = rng.Next(2) == 0;
                        AddMovePlatform(root, m, "S" + stageNo + "_NeoMoveHost" + i, cx, top, z, sx, sz, 0.5f,
                            alongX ? new Vector3(R(rng, 0.50f, 0.82f), 0f, 0f) : new Vector3(0f, 0f, R(rng, 0.35f, 0.55f)),
                            R(rng, 1.0f, 1.35f), R(rng, 0f, 1.2f), neoDeck);
                        prev = new PlatRec { name = "S" + stageNo + "_NeoMove" + i, section = sk, kind = "neo-move", x = cx, top = top, z = z, sx = sx, sz = sz };
                        plats.Add(prev);
                    }
                    else
                    {
                        prev = AddPlat(root, plats, prev, "S" + stageNo + "_Neo" + i, sk, "neo", x, top, sx, sz, 0.5f, gap, neoDeck);
                        Block(root, "S" + stageNo + "_NeoTrim" + i, new Vector3(prev.x, prev.top + 0.014f, prev.z - prev.sz * 0.5f + 0.16f),
                            new Vector3(prev.sx * 0.78f, 0.028f, 0.12f), neoGlow, false);
                    }
                    if (i == 0)
                        Kit.Sign(root, "StageSign" + stageNo, new Vector3(prev.x, prev.top + 2.6f, prev.z - prev.sz * 0.5f - 0.4f), 0f, 8.2f, 0.95f, m.signBg,
                            "СТАДИЯ " + stageNo + "/35 · " + neoTitles[t], nc, 0.036f, 0.16f);
                }
                top += R(rng, 0.32f, 0.42f);
                prev = AddPlat(root, plats, prev, "CP" + stageNo + "_Base", "cp" + stageNo, "checkpoint", 0f, top, 6.8f, 6.8f, 1.0f, R(rng, 1.4f, 1.85f), neoDeck);
                prev.checkpoint = true;
                AddCheckpoint(root, m, stageNo, prev.x, prev.top, prev.z, prev.sx, prev.sz, "Чекпоинт " + stageNo + " · " + neoTitles[t]);
            }

            // ================= STAGE 35: seeded final gauntlet + finish staircase + finish pad =================
            sections.Add("final");
            int finalCount = rng.Next(4, 6);
            for (int i = 0; i < finalCount; i++)
            {
                top += R(rng, 0.18f, 0.28f);
                float sx = R(rng, 3.1f, 3.7f);
                float sz = R(rng, 3.1f, 3.7f);
                float x = Mathf.Clamp(prev.x + J(rng, 2.2f), -2.7f, 2.7f);
                float gap = R(rng, 1.5f, 2.1f);
                int kind = i % 3 == 0 ? 0 : (i % 3 == 1 ? 1 : 2);
                if (kind == 0)
                {
                    prev = AddPlat(root, plats, prev, "FinalPlat" + i, "final", "stone", x, top, sx, sz, 0.6f, gap, m.stone);
                }
                else
                {
                    float cx = Mathf.Clamp(x, -3.2f, 3.2f);
                    float z = prev.z + prev.sz * 0.5f + Mathf.Max(0.45f, gap) + sz * 0.5f;
                    if (kind == 1)
                    {
                        AddBlinkPlatform(root, m, "FinalBlinkHost" + i, cx, top, z, sx, sz, 0.55f,
                            R(rng, 1.65f, 2.15f), R(rng, 0.85f, 1.25f), R(rng, 0.1f, 1.3f), (i & 1) == 0);
                    }
                    else
                    {
                        bool alongX = rng.Next(2) == 0;
                        AddMovePlatform(root, m, "FinalMoveHost" + i, cx, top, z, sx, sz, 0.55f,
                            alongX ? new Vector3(R(rng, 0.7f, 1.1f), 0f, 0f) : new Vector3(0f, 0f, R(rng, 0.45f, 0.7f)),
                            R(rng, 0.95f, 1.35f), R(rng, 0f, 1.2f), m.gold);
                    }
                    prev = new PlatRec { name = (kind == 1 ? "FinalBlink" : "FinalMove") + i, section = "final", kind = kind == 1 ? "blink" : "move", x = cx, top = top, z = z, sx = sx, sz = sz };
                    plats.Add(prev);
                }
            }
            int finishSteps = rng.Next(2, 4);
            for (int i = 0; i < finishSteps; i++)
            {
                top += R(rng, 0.24f, 0.32f);
                prev = AddPlat(root, plats, prev, "FinishStep" + i, "final", "step", 0f, top, 4.2f, 2.4f, 0.9f, R(rng, 0.85f, 1.25f), m.grassSide, true, m);
            }
            float finishTop = top + R(rng, 0.26f, 0.34f);
            prev = AddPlat(root, plats, prev, "FinishPlatform", "final", "finish", 0f, finishTop, 10.5f, 10.5f, 1.2f, R(rng, 1.45f, 1.85f), m.grassSide, true, m);
            var finish = prev;

            // ---------- finish decoration + campfire (derived from finish platform) ----------
            float fx = finish.x, fz = finish.z;
            for (int i = -2; i <= 2; i++)
            {
                Block(root, "FinishTileF", new Vector3(fx + i * 1.7f, finishTop + 0.02f, fz - finish.sz * 0.5f + 1.15f), new Vector3(1.2f, 0.04f, 1.2f), (i % 2 == 0) ? m.gold : m.emerald, false);
                Block(root, "FinishTileB", new Vector3(fx + i * 1.7f, finishTop + 0.02f, fz + finish.sz * 0.5f - 1.2f), new Vector3(1.2f, 0.04f, 1.2f), (i % 2 == 0) ? m.emerald : m.gold, false);
            }
            Vector3 fire = new Vector3(fx, finishTop + 0.03f, fz + 1.2f);
            Block(root, "FinishPad", new Vector3(fx, finishTop + 0.025f, fire.z), new Vector3(4.4f, 0.05f, 4.4f), m.finishPad, false);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                Vector3 p = new Vector3(fx + Mathf.Cos(a) * 3.1f, finishTop + 0.35f, fire.z + Mathf.Sin(a) * 3.1f);
                Block(root, "FinishGoldPost", p, new Vector3(0.6f, 0.7f, 0.6f), m.gold, false);
            }
            float archZ = fz + finish.sz * 0.5f - 0.5f;
            for (int s = -1; s <= 1; s += 2)
                Kit.NoClimb(BlockLog(root, "FinishArchPost", new Vector3(fx + s * 4.4f, finishTop + 2.25f, archZ), new Vector3(0.8f, 4.5f, 0.8f), m, true));
            Kit.NoClimb(Block(root, "FinishArchBeam", new Vector3(fx, finishTop + 4.5f, archZ), new Vector3(9.6f, 0.9f, 0.9f), m.gold, true));
            Kit.Sign(root, "FinishSign", new Vector3(fx, finishTop + 4.5f, archZ - 0.48f), 180f, 8.6f, 1.0f, m.signBg, "ФИНИШ · ЗАЖГИ КОСТЁР", new Color(1f, 0.9f, 0.45f), 0.062f, 0.16f);
            Kit.PointLight(root, new Vector3(fx, finishTop + 2.5f, fire.z), new Color(1f, 0.82f, 0.55f), 1.6f, 22f, "FinishLight");

            // ================= seeded decor: trees, water, floating islands, clouds =================
            float courseLen = finish.z;
            for (int i = 0; i < 6; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                float tx = side * R(rng, 9.5f, 13.0f);
                float tz = R(rng, 0.18f, 0.96f) * courseLen;
                AddTree(root, m, tx, -2.55f, tz, R(rng, 0.85f, 1.2f));
            }
            // one continuous body of water under the whole course (no gaps/seams), with lily pads
            AddContinuousWater(root, m, courseLen, rng);
            // standable islands rising just above the water under the course, each with Minecraft-style ore blocks
            int waterIslands = 0, oreCount = 0, oreId = 1;
            int islandTarget = 16;
            for (int i = 0; i < islandTarget; i++)
            {
                float iz = Mathf.Lerp(12f, courseLen + 8f, (i + 0.5f) / islandTarget) + J(rng, 4.0f);
                float side = (i % 2 == 0) ? -1f : 1f;
                float ix = side * R(rng, 4.6f, 10.2f) + J(rng, 0.7f);
                float radius = R(rng, 2.2f, 3.0f);
                AddWaterIsland(root, m, waterIslands, ix, iz, radius, rng, ref oreId, ref oreCount);
                waterIslands++;
            }
            for (int i = 0; i < 8; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                float x = side * R(rng, 19f, 29f);
                float z = R(rng, 2f, courseLen + 12f);
                float y = R(rng, 13f, 29f);
                float s = R(rng, 2.0f, 4.0f);
                if (i % 3 == 2)
                {
                    BlockGrass(root, "FloatingIsland", new Vector3(x, y, z), new Vector3(s, s * 0.7f, s), m, false);
                }
                else
                {
                    Material islMat = i % 3 == 0 ? m.gold : m.cobble;
                    Block(root, "FloatingIsland", new Vector3(x, y, z), new Vector3(s, s * 0.7f, s), islMat, false);
                }
            }
            for (int i = 0; i < 8; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                Vector3 c = new Vector3(side * R(rng, 18f, 42f), R(rng, 28f, 40f), R(rng, -8f, courseLen + 20f));
                AddCloud(root, m, c, rng);
            }
            UltraVfx.Ambient(root, "MCPK_Motes", new Vector3(0f, 6f, courseLen * 0.5f), new Vector3(28f, 12f, courseLen + 20f), new Color(0.65f, 1f, 0.55f), 28);

            // ---------- invisible anti-climb bounds derived from the procedural course extent ----------
            float bz0 = -13f, bz1 = finish.z + 20f;
            float wallBottom = -8f, wallTop = finishTop + 30f;
            float bcy = (wallBottom + wallTop) * 0.5f, bhy = wallTop - wallBottom;
            for (int s = -1; s <= 1; s += 2)
                Kit.Barrier(root, "InvisibleBoundSide", new Vector3(s * 15.5f, bcy, (bz0 + bz1) * 0.5f), new Vector3(1f, bhy, bz1 - bz0), null, true);
            for (int e = -1; e <= 1; e += 2)
            {
                float ez = e < 0 ? bz0 : bz1;
                Kit.Barrier(root, "InvisibleBoundEnd", new Vector3(0f, bcy, ez), new Vector3(32f, bhy, 1f), null, true);
            }

            // ---------- validation: sequential z monotonicity, positive gaps, jump height/distance sanity ----------
            int errors = 0;
            if (sections.Count != 35)
            {
                errors++;
                Plugin.Log.LogError($"[MinecraftParkour] VALIDATION ERROR stage count={sections.Count}, expected 35");
            }
            int checkpointCount = 0;
            for (int i = 0; i < plats.Count; i++) if (plats[i].checkpoint) checkpointCount++;
            if (checkpointCount != 34)
            {
                errors++;
                Plugin.Log.LogError($"[MinecraftParkour] VALIDATION ERROR checkpoint count={checkpointCount}, expected 34");
            }
            float maxGap = 0f, maxDy = 0f;
            for (int i = 1; i < plats.Count; i++)
            {
                var a = plats[i - 1];
                var b = plats[i];
                float gap = (b.z - b.sz * 0.5f) - (a.z + a.sz * 0.5f);
                float dy = b.top - a.top;
                if (gap > maxGap) maxGap = gap;
                if (dy > maxDy) maxDy = dy;
                // edges of the stair/bridge helper are built from explicit z and may have 0 gap only if malformed
                if (gap < 0.05f || dy > 0.55f || dy < -0.35f)
                {
                    errors++;
                    Plugin.Log.LogError($"[MinecraftParkour] VALIDATION ERROR #{i} {b.name}: gap={gap:F2} dy={dy:F2} zA={a.z:F2} zB={b.z:F2}");
                }
            }

            // ---------- runtime + result ----------
            var rtGo = new GameObject("MinecraftParkourRuntime");
            rtGo.transform.SetParent(root, false);
            res.runtime = rtGo.AddComponent<MinecraftParkourRuntime>();

            res.spawnPoint = spawn;
            res.spawnYaw = 0f;
            res.checkpointPoint = spawn;
            res.checkpointYaw = 0f;
            res.campfirePoint = fire;
            res.fallLimitY = FallLimitY;
            res.fallDamage = 0.075f;
            res.maxLegalY = finishTop + 45f;

            int objects = root.GetComponentsInChildren<Transform>(true).Length;
            Plugin.Log.LogInfo($"[MinecraftParkour] BUILT seed={seed} planSeed={(plan != null ? plan.Seed : 0)} stageIndex={stageIndex} players={players} stages={sections.Count} sections={string.Join("/", sections.ToArray())} stairCount={stairCount} islandCount={islandCount} plankCount={plankCount} leafIslands={leafCount} logBridges={logBridgeCount} lakeCount={lakeCount} cobbleCount={cobbleCount} stoneBridges={stoneBridgeCount} laserPlats={laserCount} laserZ={laserStartZ:F1}-{laserEndZ:F1} laserTop={laserTopFirst:F2} laserSweep=0.18-1.9 coopPlat=({coopPlat.x:F1},{coopPlat.z:F1}) coopReq={coop.required} goldCount={goldCount} themedStages=12 neoStages={neoTitles.Length} finalCount={finalCount} finishSteps={finishSteps} plats={plats.Count} checkpoints={checkpointCount} waterIslands={waterIslands} oreBlocks={oreCount} oreDrops=(coal:food,iron:bandage,gold:isotonic,emerald:apple,redstone:randomfood,diamond:aux) textures=perFaceCubeFaces(top/side/bottom) water=continuous(360x{courseLen + 220f:F0}) antiClimb=boundSides+ends+arches+coopGate+pillars objects={objects} errors={errors} maxGap={maxGap:F2} maxDy={maxDy:F2} finishZ={finish.z:F2} finishTop={finishTop:F2} fire={fire} fallLimitY={FallLimitY}");
            return res;
        }
    }
}
