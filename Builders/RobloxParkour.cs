using System.Collections.Generic;
using UnityEngine;

namespace UltraGen
{
    /// <summary>
    /// Iteration 7 wallhop runtime. The two wallhop walls are anti-climb (onlySlideDown), so they cannot
    /// be scaled with stamina. Instead, pressing JUMP while airborne/sliding within reach of a wall
    /// kicks the player upward with a short super-jump burst. Consecutive kicks must alternate walls
    /// (or wait 0.85 s), share a 0.30 s cooldown and consume stamina, so the 12 m tower is climbed by
    /// chaining wallhops rather than climb-spamming.
    /// </summary>
    public class RobloxWallhopRuntime : UltraStageRuntime
    {
        public Vector3 basePos;
        public float wallHalfGap = 1.2f;   // inner wall face |x - basePos.x|
        public float wallHeight = 12f;
        public float wallHalfLen = 4f;
        public float wallhopForce = 34f;
        public float wallhopTime = 0.30f;
        public float lowGravTime = 0.26f;
        public float cooldown = 0.28f;
        public float sameWallLock = 1.15f;
        public float staminaCost = 0.07f;
        public float reach = 0.78f;

        private float _nextAt;
        private float _leftReadyAt = -99f;
        private float _rightReadyAt = -99f;
        private int _lastSide;
        private float _lastSideAt = -99f;
        private int _chain;
        private float _chainStart = -99f;
        private float _lastFx = -99f;
        private float _lastToast = -99f;
        private int _toasts;

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            _nextAt = 0f;
            _lastSide = 0;
            _lastSideAt = -99f;
            _chain = 0;
            _chainStart = -99f;
            _lastFx = -99f;
            _lastToast = -99f;
            _toasts = 0;
        }

        public override void OnControllerUpdate()
        {
            try
            {
                var c = Character.localCharacter;
                if (c == null || c.data == null || c.data.dead || c.input == null || c.refs == null || c.refs.movement == null) return;
                if (!c.input.jumpWasPressed) return;
                if (Time.time < _nextAt) return;
                Vector3 p = c.Center;
                float dx = p.x - basePos.x;
                float dz = p.z - basePos.z;
                float dy = p.y - basePos.y;
                if (dz < -wallHalfLen - 0.25f || dz > wallHalfLen + 0.25f) return;
                if (dy < 0.25f || dy > wallHeight + 0.7f) return;
                int side = dx >= 0f ? 1 : -1;
                float dist = Mathf.Abs(Mathf.Abs(dx) - wallHalfGap);
                if (dist > reach) return;
                bool climbing = c.data.isClimbing;
                bool airborne = !c.data.isGrounded && c.data.sinceGrounded > 0.06f;
                if (!climbing && !airborne) return; // normal ground jump near a wall stays vanilla
                float wallReady = side < 0 ? _leftReadyAt : _rightReadyAt;
                if (Time.time < wallReady) return;
                // stamina gate: wallhops cost a small amount, cannot be spammed on empty stamina
                float total = c.data.currentStamina + c.data.extraStamina;
                if (total < 0.01f)
                {
                    if (Time.time - _lastToast > 3f)
                    {
                        _lastToast = Time.time;
                        if (controller != null) controller.Toast("Нет стамины для wallhop!", new Color(1f, 0.6f, 0.5f));
                    }
                    return;
                }
                float take = Mathf.Min(staminaCost, total);
                float fromMain = Mathf.Min(c.data.currentStamina, take);
                c.data.currentStamina -= fromMain;
                c.data.extraStamina = Mathf.Max(0f, c.data.extraStamina - (take - fromMain));

                _nextAt = Time.time + cooldown;
                if (side < 0) _leftReadyAt = Time.time + sameWallLock;
                else _rightReadyAt = Time.time + sameWallLock;
                _lastSide = side;
                _lastSideAt = Time.time;
                if (Time.time - _chainStart > 2.5f) { _chainStart = Time.time; _chain = 0; }
                _chain++;
                c.refs.movement.DoSuperJump(wallhopForce, wallhopTime, 0, lowGravTime);
                if (Time.time - _lastFx > 0.12f)
                {
                    _lastFx = Time.time;
                    try { UltraVfx.Burst(c.Center, new Color(0.35f, 0.95f, 1f), 6, 1.1f, 0.45f); } catch { }
                    try { AssetLib.Play("action_jump_land", c.Center, 0.32f, 1.75f); } catch { }
                }
                if (_toasts < 3 && Time.time - _lastToast > 7f)
                {
                    _lastToast = Time.time;
                    _toasts++;
                    if (controller != null) controller.Toast("Wallhop! Прыжок от стены: чередуй ЛЕВУЮ и ПРАВУЮ (расход стамины)", new Color(0.5f, 0.95f, 1f));
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// Roblox-style obby with 13 chapters, ~130 jump/climb sections (checkpoints 1-13 plus the finish),
    /// a seeded maze, a non-climbable wallhop tower and four extra seeded chapters
    /// (drifting beams, crumbling tiles, laser hallway, crown gauntlet). Every jump gap is generated
    /// from the measured PEAK sprint-jump envelope, and the builder validates jump fractions and XZ overlaps.
    /// </summary>
    public static class RobloxParkourStage
    {
        private const float BodyMargin = 0.5f;
        // Iteration 5: platforms after checkpoint 3 (laser chapters) are ~16% larger,
        // and the finish platform is enlarged further for PEAK's large player hitbox.
        private const float PostCp3Scale = 1.16f;
        private static readonly Dictionary<string, Material> _tiledCache = new Dictionary<string, Material>();

        private class PlatInfo
        {
            public string name;
            public string chapter;
            public string kind;
            public GameObject go;
            public float x, top, z, sx, sz, thickness;
            public float edgeGap, frac, env, dy;
            public bool checkpoint;
            public bool skipJumpCheck;   // vertical transition (wallhop deck)
            public bool verticalOverlap; // XZ overlap with a lower platform is intentional (different Y)
        }

        private static Material Tiled(Material src, float sx, float sz)
        {
            if (src == null) return null;
            string key = src.name + "_" + sx.ToString("0.00") + "_" + sz.ToString("0.00");
            Material m;
            if (_tiledCache.TryGetValue(key, out m) && m != null) return m;
            m = new Material(src);
            m.mainTextureScale = new Vector2(Mathf.Max(0.25f, sx / 1.35f), Mathf.Max(0.25f, sz / 1.35f));
            _tiledCache[key] = m;
            return m;
        }

        private static Material Stud(string key, string baseHex, string studHex)
        {
            Color b = StageEnv.Hex(baseHex);
            Color s = Color.Lerp(b, Color.white, 0.18f);
            Color r = Color.Lerp(b, Color.black, 0.4f);
            return Kit.Lit("obby2_stud_" + key, Color.white, Kit.TexStuds(b, s, r), 0.25f, 0f, null, new Vector2(1f, 1f));
        }

        private static Material KillStud()
        {
            Color b = StageEnv.Hex("#ff2020");
            var tex = Kit.TexStuds(b, StageEnv.Hex("#ff6a5a"), StageEnv.Hex("#8a0808"));
            return Kit.Lit("obby2_kill", Color.white, tex, 0.2f, 0f, new Color(1f, 0.08f, 0.05f) * 1.3f);
        }

        /// <summary>Conservative horizontal center-travel envelope for a full-air-control sprint jump (v0~4.5 m/s).</summary>
        private static float JumpEnvelope(float dy)
        {
            if (dy <= 0f) return 4.86f;       // down-jumps clamped to same-level envelope
            if (dy >= 0.9f) return 2.83f;
            if (dy <= 0.25f) return Mathf.Lerp(4.86f, 4.46f, dy / 0.25f);
            if (dy <= 0.5f) return Mathf.Lerp(4.46f, 3.98f, (dy - 0.25f) / 0.25f);
            if (dy <= 0.75f) return Mathf.Lerp(3.98f, 3.37f, (dy - 0.5f) / 0.25f);
            return Mathf.Lerp(3.37f, 2.83f, (dy - 0.75f) / 0.15f);
        }

        private static float R(System.Random rng, float a, float b)
        {
            return a + (float)rng.NextDouble() * (b - a);
        }

        private static float SignedR(System.Random rng, float a, float b)
        {
            float v = R(rng, a, b);
            return rng.Next(2) == 0 ? v : -v;
        }

        public static StageResult Build(Transform arena, RunPlan plan, int stageIndex)
        {
            var res = new StageResult { env = RobloxEnv() };
            var root = arena;
            // Seeded per run from the synced plan so every chapter is procedurally varied each run
            // but identical on host & clients.
            int seed = plan != null ? (int)(PlanGenerator.DeriveSeed(plan.Seed, stageIndex, 11) & 0x7fffffff) : 1337 + stageIndex * 7919;
            var rng = new System.Random(seed);
            int players = plan != null ? Mathf.Clamp(plan.Players, 1, 20) : 1;

            var killMat = KillStud();
            var mYellow = Stud("yellow", "#f2cf3a", "#ffe36a");
            var mBlue = Stud("blue", "#2c86e8", "#5fb0ff");
            var mGreen = Stud("green", "#3ab54a", "#67dd77");
            var mOrange = Stud("orange", "#f08a24", "#ffb35c");
            var mPurple = Stud("purple", "#9b4fe0", "#c184ff");
            var mPink = Stud("pink", "#ec4f9a", "#ff86c0");
            Material[] mats = { mYellow, mBlue, mGreen, mOrange, mPurple, mPink };
            var pillarMat = Kit.Solid("obby2_pillar", "#e6e9ef", 0.5f, 0.3f);
            var darkBg = Kit.Solid("obby2_signbg", "#182446", 0.25f);
            var brickMat = KillStud();
            var brickGlow = Kit.Emissive("obby2_brickglow", "#ff2a1a", 2.6f);
            var mazeFloorMat = Stud("maze_floor", "#2a2550", "#4a3f88");
            var mazeWallMat = Stud("maze_wall", "#5b3fa8", "#8c6fe0");
            var wallhopFloorMat = Stud("wallhop_floor", "#1f4a66", "#4aa0d0");
            var wallhopWallMat = Stud("wallhop_wall", "#6f55f0", "#a996ff");
            var wallhopDeckMat = Stud("wallhop_deck", "#2c86e8", "#5fb0ff");
            var wallhopTrim = Kit.Emissive("obby2_wallhop_trim", "#4fe6ff", 2.2f);
            var coopMat = Stud("coop_plat", "#1b5fa8", "#3787d8");
            var laserBeamMat = Kit.Emissive("obby2_laser_beam", new Color(1f, 0.12f, 0.1f), 3.4f);
            var laserEmitterMat = Kit.Emissive("obby2_laser_emitter", new Color(1f, 0.28f, 0.22f), 2.0f);
            var laserPostMat = Kit.Lit("obby2_laser_post", new Color(0.16f, 0.17f, 0.2f), Kit.TexMetalPlate(), 0.35f, 0.5f, null, new Vector2(1f, 1f));

            var plats = new List<PlatInfo>();

            // ---------- start platform (12.4 x 12.4, top 0) ----------
            var startMat = Stud("startgrey", "#8b96a8", "#b9c3d4");
            var startGo = Kit.Box(root, "StartPlatform", new Vector3(0f, -0.5f, 0f), new Vector3(12.4f, 1f, 12.4f), Tiled(startMat, 12.4f, 12.4f), null, true);
            var start = new PlatInfo
            {
                name = "Start", chapter = "start", kind = "start", go = startGo,
                x = 0f, top = 0f, z = 0f, sx = 12.4f, sz = 12.4f, thickness = 1f
            };
            plats.Add(start);
            Kit.Box(root, "StartPad", new Vector3(0f, 0.025f, -3.5f), new Vector3(4.2f, 0.05f, 4.2f), Kit.Lit("obby2_spawnpad", Color.white, Kit.TexSpawnDecal(), 0.3f), null, false);
            Kit.Box(root, "ArchL", new Vector3(-5.0f, 3.1f, 5.4f), new Vector3(1.1f, 6.2f, 1.1f), mBlue);
            Kit.Box(root, "ArchR", new Vector3(5.0f, 3.1f, 5.4f), new Vector3(1.1f, 6.2f, 1.1f), mBlue);
            Kit.Box(root, "ArchTop", new Vector3(0f, 6.6f, 5.4f), new Vector3(11.2f, 1.3f, 1.3f), mYellow);
            Kit.Text(root, "ArchText", "РОБЛОКС-ПАРКУР", new Vector3(0f, 6.6f, 4.7f), Quaternion.identity, 0.075f, new Color(0.1f, 0.15f, 0.35f), 64);
            Kit.Text(root, "StartHint", "17 ГЛАВ · ПРОЦЕДУРНЫЙ КУРС КАЖДЫЙ ЗАБЕГ\nКиллбрик −2.5 HP · вертушка −5 HP · лазер −5 HP\nГлава 9: стены не карабкаются — в полёте жми ПРЫЖОК у стены и чередуй стороны\nЛабиринт · wallhop · дрейф · осыпающиеся плиты · лазеры · кооп · зажги костёр на финише!", new Vector3(0f, 2.55f, 4.58f), Quaternion.identity, 0.025f, Color.white, 64);
            Kit.PointLight(root, new Vector3(0f, 4.8f, 0f), new Color(1f, 0.95f, 0.85f), 1.2f, 24f, "StartLight");

            res.spawnPoint = new Vector3(0f, 0.15f, -3.5f);
            res.spawnYaw = 0f;
            res.checkpointPoint = new Vector3(0f, 0.12f, -3.0f);
            res.checkpointYaw = 0f;
            res.fallLimitY = -1.2f;

            var prev = start;

            // ---------- Chapter 1: seeded step staircase + checkpoint 1 ----------
            int ch1Start = plats.Count;
            int ch1Steps = rng.Next(11, 14);
            int[] ch1BrickSteps = { rng.Next(1, ch1Steps), rng.Next(1, ch1Steps) };
            for (int i = 0; i < ch1Steps; i++)
            {
                float top = prev.top + R(rng, 0.32f, 0.38f) - i * 0.002f;
                float sx = R(rng, 2.55f, 2.80f) - 0.055f * i;
                float sz = R(rng, 2.40f, 2.62f) - 0.050f * i;
                prev = Place(root, plats, prev, "Ch1_Step" + i, "ch1", "step", SignedR(rng, 0.0f, 2.0f), top, sx, sz, 0.45f, mats[rng.Next(mats.Length)], 0.62f + 0.008f * i);
                if (i == ch1BrickSteps[0] || i == ch1BrickSteps[1])
                {
                    float side = rng.Next(2) == 0 ? -1f : 1f;
                    KillBrick(root, "Ch1_KillBrick" + i, new Vector3(prev.x + side * (prev.sx * 0.5f - 0.48f), prev.top, prev.z), 0.62f, brickMat, brickGlow);
                }
            }
            prev = Place(root, plats, prev, "CP1", "ch1", "checkpoint", 0f, prev.top + 0.35f, 6.8f, 6.4f, 0.65f, mGreen, 0.68f);
            AddCheckpoint(root, prev, 1, mGreen, "Чекпоинт 1");

            // ---------- Chapter 2: seeded bridges with killbricks + checkpoint 2 ----------
            int ch2Start = plats.Count;
            int ch2Count = rng.Next(12, 15);
            int ch2BrickCount = 3;
            int[] ch2BrickIdx = new int[ch2BrickCount];
            for (int b = 0; b < ch2BrickCount; b++) ch2BrickIdx[b] = rng.Next(1, ch2Count - 1);
            for (int i = 0; i < ch2Count; i++)
            {
                float top = prev.top + R(rng, 0.14f, 0.19f);
                float sx = R(rng, 2.36f, 2.58f) - 0.035f * i;
                float sz = R(rng, 2.20f, 2.38f) - 0.030f * i;
                prev = Place(root, plats, prev, "Ch2_Bridge" + i, "ch2", "bridge", SignedR(rng, 0.25f, 2.2f), top, sx, sz, 0.42f, mats[rng.Next(mats.Length)], 0.64f + 0.007f * i);
                bool brick = false;
                for (int b = 0; b < ch2BrickIdx.Length; b++) if (ch2BrickIdx[b] == i) brick = true;
                if (brick)
                {
                    float side = rng.Next(2) == 0 ? -1f : 1f;
                    Vector3 bp = new Vector3(prev.x + side * (prev.sx * 0.5f - 0.46f), prev.top, prev.z);
                    KillBrick(root, "Ch2_KillBrick" + i, bp, 0.54f, brickMat, brickGlow);
                }
            }
            prev = Place(root, plats, prev, "CP2", "ch2", "checkpoint", 0f, prev.top + 0.40f, 6.8f, 6.4f, 0.65f, mBlue, 0.68f);
            AddCheckpoint(root, prev, 2, mBlue, "Чекпоинт 2");

            // ---------- Chapter 3: seeded spinner / stepping stones + checkpoint 3 ----------
            int ch3Start = plats.Count;
            int ch3Count = rng.Next(11, 14);
            int spinner3 = 0;
            for (int i = 0; i < ch3Count; i++)
            {
                bool spinner = rng.NextDouble() < 0.34;
                float top = prev.top + R(rng, 0.26f, 0.36f);
                float w = spinner ? R(rng, 5.0f, 5.35f) : R(rng, 1.78f, 2.15f) - 0.03f * i;
                float d = spinner ? R(rng, 5.05f, 5.35f) : R(rng, 1.76f, 2.08f) - 0.028f * i;
                prev = Place(root, plats, prev, "Ch3_" + (spinner ? "spinner" : "stone") + i, "ch3", spinner ? "spinner" : "stone",
                    SignedR(rng, 0.3f, 2.8f), top, Mathf.Max(1.55f, w), Mathf.Max(1.55f, d), spinner ? 0.55f : 0.40f,
                    mats[rng.Next(mats.Length)], 0.68f + 0.009f * i);
                if (spinner)
                {
                    float spd = SignedR(rng, 34f, 60f);
                    float yaw = R(rng, 0f, 360f);
                    SpinBar(root, "Ch3_SpinBar" + i, prev.x, prev.top, prev.z, R(rng, 4.3f, 4.8f), spd, yaw, killMat, mYellow);
                    prev.kind = "spinner|bar=" + R(rng, 4.4f, 4.8f).ToString("0.00") + "|spd=" + spd.ToString("0.0") + "|yaw=" + yaw.ToString("0");
                    spinner3++;
                }
            }
            prev = Place(root, plats, prev, "CP3", "ch3", "checkpoint", 0f, prev.top + 0.42f, 6.8f, 6.4f, 0.65f, mOrange, 0.68f);
            AddCheckpoint(root, prev, 3, mOrange, "Чекпоинт 3");

            // ---------- Chapter 4: seeded narrow timing beams + checkpoint 4 ----------
            int ch4Start = plats.Count;
            int ch4Count = rng.Next(11, 14);
            for (int i = 0; i < ch4Count; i++)
            {
                float top = prev.top + R(rng, 0.19f, 0.25f);
                float sx = R(rng, 1.46f, 1.54f) * PostCp3Scale;
                float sz = (R(rng, 2.50f, 2.63f) - 0.018f * i) * PostCp3Scale;
                float x = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.75f, 1.35f);
                prev = Place(root, plats, prev, "Ch4_Beam" + i, "ch4", "beam", x, top, sx, Mathf.Max(1.9f, sz), 0.40f, mats[rng.Next(mats.Length)], 0.72f + 0.008f * i);
                if (rng.NextDouble() < 0.32)
                {
                    float spd = SignedR(rng, 38f, 58f);
                    float yaw = R(rng, 0f, 180f);
                    SpinBar(root, "Ch4_SpinBar" + i, prev.x, prev.top, prev.z, 4.2f, spd, yaw, killMat, mYellow);
                }
            }
            prev = Place(root, plats, prev, "CP4", "ch4", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mPurple, 0.68f);
            AddCheckpoint(root, prev, 4, mPurple, "Чекпоинт 4");

            // ---------- Laser corridor: seeded timing-gate platforms after CP4 ----------
            int laserStart = plats.Count;
            int laserCount = rng.Next(4, 6);
            for (int i = 0; i < laserCount; i++)
            {
                float top = prev.top + R(rng, 0.21f, 0.28f);
                float sx = R(rng, 3.25f, 3.85f) * PostCp3Scale;
                float sz = R(rng, 3.0f, 3.55f) * PostCp3Scale;
                float lx = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.55f, 1.15f);
                prev = Place(root, plats, prev, "LaserPlat" + i, "laser", "laser", lx, top, sx, sz, 0.58f, mats[(i + 2) % mats.Length], 0.72f + 0.01f * i);
                float speed = R(rng, 1.15f, 1.7f);
                float phase = R(rng, 0f, 6.2f) + i * 0.9f;
                LaserKit.VerticalGate(root, "RobotLaserGate" + i, prev.x, prev.top, prev.z + 0.1f, prev.sx * 0.84f,
                    laserBeamMat, laserEmitterMat, laserPostMat, speed, phase, 0.18f, 1.9f, 0.05f);
                if (i == 0)
                    Kit.Sign(root, "LaserCorridorSign", new Vector3(prev.x, prev.top + 2.7f, prev.z - prev.sz * 0.5f - 0.35f), 180f, 8.2f, 1.0f, darkBg,
                        "ЛАЗЕРНЫЙ КОРИДОР · ПРЫГАЙ ЧЕРЕЗ ЛУЧ", new Color(1f, 0.55f, 0.45f), 0.048f, 0.2f);
            }

            // ---------- Chapter 5: seeded rotating spinner arenas + killbricks + checkpoint 5 ----------
            int ch5Start = plats.Count;
            int ch5Count = rng.Next(10, 13);
            for (int i = 0; i < ch5Count; i++)
            {
                float top = prev.top + R(rng, 0.25f, 0.33f);
                float px = (i % 2 == 0 ? -1f : 1f) * R(rng, 1.85f, 2.15f);
                float arenaSize = R(rng, 5.85f, 6.15f) * PostCp3Scale;
                prev = Place(root, plats, prev, "Ch5_SpinArena" + i, "ch5", "spinarena", px, top, arenaSize, arenaSize, 0.68f, mats[rng.Next(mats.Length)], 0.70f + 0.008f * i);
                float speedMag = Mathf.Clamp(R(rng, 30f, 62f), 30f, 62f);
                float signedSpeed = (i % 2 == 0) ? speedMag : -speedMag;
                float barLen = R(rng, 6.2f, 6.7f);
                float yaw = R(rng, 0f, 360f);
                SpinBar(root, "Ch5_SpinBar" + i, prev.x, prev.top, prev.z, barLen, signedSpeed, yaw, killMat, mYellow);
                prev.kind = "spinarena|bar=" + barLen.ToString("0.00") + "|spd=" + signedSpeed.ToString("0.0") + "|yaw=" + yaw.ToString("0");
                float sgn = (i % 2 == 0) ? 1f : -1f;
                float cx = prev.sx * 0.5f - 0.74f;
                KillBrick(root, "Ch5_KillBrickA" + i, new Vector3(prev.x + cx * sgn, prev.top, prev.z + cx * sgn), 0.80f, brickMat, brickGlow);
                KillBrick(root, "Ch5_KillBrickB" + i, new Vector3(prev.x - cx * sgn, prev.top, prev.z - cx * sgn), 0.80f, brickMat, brickGlow);
            }
            prev = Place(root, plats, prev, "CP5", "ch5", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mPink, 0.68f);
            AddCheckpoint(root, prev, 5, mPink, "Чекпоинт 5");

            // ---------- Chapter 6: seeded blinking / moving platforms + checkpoint 6 ----------
            int ch6Start = plats.Count;
            int ch6Count = rng.Next(10, 13);
            for (int i = 0; i < ch6Count; i++)
            {
                float top = prev.top + R(rng, 0.26f, 0.34f);
                float sx = (R(rng, 2.52f, 2.68f) - 0.036f * i) * PostCp3Scale;
                float sz = (R(rng, 2.36f, 2.50f) - 0.032f * i) * PostCp3Scale;
                bool blink = (i % 2 == 0);
                float cx = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.75f, 1.3f);
                prev = Place(root, plats, prev, "Ch6_" + (blink ? "Blink" : "Move") + i, "ch6", blink ? "blink" : "move",
                    cx, top, Mathf.Max(1.85f, sx), Mathf.Max(1.8f, sz), 0.45f, mats[rng.Next(mats.Length)], 0.73f + 0.008f * i);
                if (blink)
                {
                    var host = new GameObject("Ch6_BlinkHost" + i);
                    host.transform.SetParent(root, false);
                    host.transform.position = new Vector3(prev.x, prev.top, prev.z);
                    var bl = host.AddComponent<UltraBlinker>();
                    bl.targets = new[] { prev.go };
                    bl.onTime = R(rng, 1.7f, 2.2f);
                    bl.offTime = R(rng, 1.1f, 1.5f);
                    bl.startOn = rng.Next(2) == 0;
                    bl.offset = R(rng, 0f, 2.4f);
                }
                else
                {
                    var osc = prev.go.AddComponent<UltraOscillator>();
                    osc.worldSpace = true;
                    osc.center = new Vector3(prev.x, prev.top - prev.thickness * 0.5f, prev.z);
                    osc.amplitude = new Vector3(R(rng, 0.85f, 1.25f) * PostCp3Scale, 0f, 0f);
                    osc.speed = R(rng, 0.92f, 1.3f);
                    osc.phase = R(rng, 0f, 1.8f);
                }
            }
            prev = Place(root, plats, prev, "CP6", "ch6", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mYellow, 0.68f);
            AddCheckpoint(root, prev, 6, mYellow, "Чекпоинт 6");

            // ---------- Chapter 7: seeded final gauntlet (beam / blink / stone) + checkpoint 7 ----------
            int ch7Start = plats.Count;
            int ch7Count = rng.Next(9, 12);
            string[] ch7Types = new string[ch7Count];
            for (int i = 0; i < ch7Count; i++)
            {
                double roll = rng.NextDouble();
                ch7Types[i] = roll < 0.34 ? "beam" : (roll < 0.64 ? "blink" : "stone");
            }
            if (ch7Count >= 3)
            {
                int bi = rng.Next(0, ch7Count);
                int mi = rng.Next(0, ch7Count);
                int si = rng.Next(0, ch7Count);
                if (ch7Types[bi] != "beam") ch7Types[bi] = "beam";
                if (ch7Types[mi] != "blink") ch7Types[mi] = "blink";
                if (ch7Types[si] == "blink" || ch7Types[si] == "beam") ch7Types[si] = "stone";
            }
            int ch7SpinIdx = rng.NextDouble() < 0.6 ? rng.Next(1, ch7Count) : -1;
            for (int i = 0; i < ch7Count; i++)
            {
                bool blink = ch7Types[i] == "blink";
                bool beam = ch7Types[i] == "beam";
                float top = prev.top + R(rng, 0.30f, 0.38f);
                float w7 = (beam ? R(rng, 1.38f, 1.58f) : (blink ? R(rng, 2.20f, 2.55f) : R(rng, 1.85f, 2.15f))) * PostCp3Scale;
                float d7 = (beam ? R(rng, 2.35f, 2.52f) : (blink ? R(rng, 2.10f, 2.45f) : R(rng, 1.85f, 2.15f))) * PostCp3Scale;
                float x7 = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.75f, 1.35f);
                prev = Place(root, plats, prev, "Ch7_" + ch7Types[i] + i, "ch7", ch7Types[i], x7, top, w7, d7, 0.45f, mats[rng.Next(mats.Length)], 0.75f + 0.008f * i);
                if (blink)
                {
                    var host = new GameObject("Ch7_BlinkHost" + i);
                    host.transform.SetParent(root, false);
                    host.transform.position = new Vector3(prev.x, prev.top, prev.z);
                    var bl = host.AddComponent<UltraBlinker>();
                    bl.targets = new[] { prev.go };
                    bl.onTime = R(rng, 1.6f, 2.1f);
                    bl.offTime = R(rng, 1.0f, 1.4f);
                    bl.startOn = rng.Next(2) == 0;
                    bl.offset = R(rng, 0f, 2.4f);
                }
                if (i == ch7SpinIdx)
                    SpinBar(root, "Ch7_SpinBar" + i, prev.x, prev.top, prev.z, 3.6f, SignedR(rng, 38f, 54f), R(rng, 0f, 180f), killMat, mYellow);
            }
            prev = Place(root, plats, prev, "CP7", "ch7", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mGreen, 0.68f);
            AddCheckpoint(root, prev, 7, mGreen, "Чекпоинт 7");

            // ---------- Chapter 8: seeded 9x9 maze flush with its base (no outer rim to bypass) + checkpoint 8 ----------
            int ch8Start = plats.Count;
            prev = Place(root, plats, prev, "Ch8_MazeBase", "ch8", "maze", 0f, prev.top + 0.40f, 27.3f * PostCp3Scale, 27.3f * PostCp3Scale, 0.80f, mazeFloorMat, 0.68f);
            var mazeBase = prev;
            int mazeWalls = 0, mazePath = 0, mazeBricks = 0;
            BuildMaze(root, mazeBase, seed, mazeWallMat, brickMat, brickGlow, darkBg, out mazeWalls, out mazePath, out mazeBricks);
            UltraVfx.Ambient(root, "FxMazeMotes", new Vector3(0f, mazeBase.top + 3.5f, mazeBase.z), new Vector3(18f, 6f, 18f), new Color(0.65f, 0.45f, 1f), 28);
            prev = Place(root, plats, prev, "CP8", "ch8", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mBlue, 0.68f);
            AddCheckpoint(root, prev, 8, mBlue, "Чекпоинт 8");

            // ---------- Co-op pressure platform + unlock gate (between maze CP8 and chapter 9) ----------
            float coopTop = prev.top + R(rng, 0.38f, 0.48f);
            float coopW = R(rng, 9.8f, 10.6f), coopD = R(rng, 9.8f, 10.6f);
            prev = Place(root, plats, prev, "Ch8_Coop", "coop", "coop", 0f, coopTop, coopW, coopD, 0.85f, coopMat, 0.68f);
            var coopPlat = prev;
            var coopPadMat = Kit.Lit("obby2_coop_pad", Color.white, Kit.TexChecker(StageEnv.Hex("#f08a24"), StageEnv.Hex("#23163c"), 8), 0.25f, 0.15f, null, new Vector2(3f, 3f));
            var coopPadGo = Kit.Box(root, "CoopPad", new Vector3(coopPlat.x, coopPlat.top + 0.035f, coopPlat.z), new Vector3(coopPlat.sx * 0.72f, 0.07f, coopPlat.sz * 0.66f), coopPadMat, null, false);
            Kit.Box(root, "CoopPadBorder", new Vector3(coopPlat.x, coopPlat.top + 0.024f, coopPlat.z), new Vector3(coopPlat.sx * 0.80f, 0.05f, coopPlat.sz * 0.74f), Kit.Emissive("obby2_coop_border", "#ff9b3a", 1.8f), null, false);
            Kit.Sign(root, "CoopSign", new Vector3(coopPlat.x, coopPlat.top + 3.15f, coopPlat.z - coopPlat.sz * 0.5f + 0.55f), 180f, 8.4f, 1.05f, darkBg,
                "КООП-ПЛАТФОРМА · ВСТАНЬТЕ ВСЕ ВМЕСТЕ", new Color(1f, 0.75f, 0.35f), 0.05f, 0.2f);
            var coopGate = new GameObject("RobloxCoopGate");
            coopGate.transform.SetParent(root, false);
            coopGate.transform.position = new Vector3(coopPlat.x, coopPlat.top, coopPlat.z + coopPlat.sz * 0.5f - 0.30f);
            coopGate.layer = Kit.MapLayer;
            Kit.NoClimb(coopGate);
            var coopCol = coopGate.AddComponent<BoxCollider>();
            coopCol.size = new Vector3(coopPlat.sx - 0.5f, 4.4f, 0.55f);
            coopCol.center = new Vector3(0f, 2.2f, 0f);
            var coopLockedMat = Kit.Emissive("obby2_coop_gate", new Color(1f, 0.45f, 0.12f), 2.2f);
            var coopOpenMat = Kit.Emissive("obby2_coop_open", new Color(0.25f, 1f, 0.55f), 1.6f);
            for (int b = 0; b < 4; b++)
            {
                Kit.Box(coopGate.transform, "CoopGateBeamF" + b, new Vector3(coopPlat.x, coopPlat.top + 0.75f + b * 0.95f, coopGate.transform.position.z + 0.3f),
                    new Vector3(coopPlat.sx - 0.7f, 0.2f, 0.14f), coopLockedMat, null, false);
                Kit.Box(coopGate.transform, "CoopGateBeamB" + b, new Vector3(coopPlat.x, coopPlat.top + 0.75f + b * 0.95f, coopGate.transform.position.z - 0.3f),
                    new Vector3(coopPlat.sx - 0.7f, 0.2f, 0.14f), coopLockedMat, null, false);
            }
            var coopCtrlGo = new GameObject("RobloxCoopController");
            coopCtrlGo.transform.SetParent(root, false);
            coopCtrlGo.transform.position = new Vector3(coopPlat.x, coopPlat.top, coopPlat.z);
            var coop = coopCtrlGo.AddComponent<UltraCoopPlatform>();
            var coopPadRenderer = coopPadGo != null ? coopPadGo.GetComponent<Renderer>() : null;
            coop.Bind(1, new Vector3(coopPlat.x, coopPlat.top, coopPlat.z), new Vector3(coopPlat.sx * 0.82f, 2.8f, coopPlat.sz * 0.82f),
                UltraCoopPlatform.RequiredFor(players), players, new[] { coopGate },
                coopPadRenderer != null ? new[] { coopPadRenderer } : new Renderer[0], null, coopOpenMat);
            coop.label = "Кооп-платформа";
            // Side barriers: the co-op platform cannot be bypassed by jumping around the gate.
            // They run from CP8's edge past the gate into the next chapter's approach corridor.
            {
                float bx = coopPlat.sx * 0.5f + 0.45f;
                float bz0 = coopPlat.z - coopPlat.sz * 0.5f - 4.0f;
                float bz1 = coopPlat.z + coopPlat.sz * 0.5f + 26.0f;
                float bcz = (bz0 + bz1) * 0.5f;
                float blen = bz1 - bz0;
                float bcy = coopTop + 4.0f;
                float bh = 14f;
                for (int s = -1; s <= 1; s += 2)
                    Kit.Barrier(root, "CoopSideBarrier" + (s < 0 ? "L" : "R"), new Vector3(coopPlat.x + s * bx, bcy, bcz), new Vector3(0.45f, bh, blen), null, true);
                // Side wings of the gate itself close the small gaps between the gate slab and platform edges.
                for (int s = -1; s <= 1; s += 2)
                    Kit.Barrier(root, "CoopGateWing" + (s < 0 ? "L" : "R"),
                        new Vector3(coopPlat.x + s * (coopPlat.sx * 0.5f - 0.12f), coopTop + 2.2f, coopGate.transform.position.z),
                        new Vector3(0.5f, 4.4f, 0.8f), null, true);
            }

            // ---------- Chapter 9: wallhop tower + top deck + checkpoint 9 (fixed artifact slot: 3 platforms) ----------
            int ch9Start = plats.Count;
            prev = Place(root, plats, prev, "Ch9_WallhopBase", "ch9", "wallhopbase", 0f, prev.top + 0.40f, 9.0f, 9.0f, 0.80f, wallhopFloorMat, 0.68f);
            var wallhopBase = prev;
            int ledges = 0;
            var deck = BuildWallhop(root, plats, prev, wallhopWallMat, wallhopDeckMat, wallhopTrim, darkBg, mYellow, out ledges, rng);
            prev = Place(root, plats, prev, "CP9", "ch9", "checkpoint", 0f, deck.top + 0.35f, 7.8f, 7.3f, 0.70f, mOrange, 0.68f);
            AddCheckpoint(root, prev, 9, mOrange, "Чекпоинт 9");

            // ---------- Chapter 10: seeded drifting conveyor beams + spinner hazards + checkpoint 10 ----------
            int ch10Start = plats.Count;
            int ch10Count = rng.Next(9, 12);
            for (int i = 0; i < ch10Count; i++)
            {
                float top = prev.top + R(rng, 0.22f, 0.30f);
                float sx = R(rng, 2.35f, 2.70f);
                float sz = R(rng, 1.95f, 2.25f);
                float px = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.55f, 1.25f);
                prev = Place(root, plats, prev, "Ch10_Drift" + i, "ch10", "drift", px, top, sx, sz, 0.45f, mats[(i + 1) % mats.Length], 0.72f + 0.007f * i);
                var osc = prev.go.AddComponent<UltraOscillator>();
                osc.worldSpace = true;
                osc.center = new Vector3(prev.x, prev.top - prev.thickness * 0.5f, prev.z);
                osc.amplitude = new Vector3(R(rng, 0.50f, 0.80f) * (i % 2 == 0 ? 1f : -1f), 0f, 0f);
                osc.speed = R(rng, 0.95f, 1.35f);
                osc.phase = R(rng, 0f, 1.8f);
                if (rng.NextDouble() < 0.34)
                {
                    float spd = SignedR(rng, 32f, 50f);
                    float yaw = R(rng, 0f, 180f);
                    SpinBar(root, "Ch10_SpinBar" + i, prev.x, prev.top, prev.z, 3.9f, spd, yaw, killMat, mYellow, true);
                }
                if (rng.NextDouble() < 0.35)
                {
                    float side = rng.Next(2) == 0 ? -1f : 1f;
                    KillBrick(root, "Ch10_KillBrick" + i, new Vector3(prev.x + side * (prev.sx * 0.5f - 0.42f), prev.top, prev.z + (rng.Next(2) == 0 ? 0.35f : -0.35f)), 0.54f, brickMat, brickGlow);
                }
            }
            Kit.Sign(root, "Ch10Sign", new Vector3(prev.x, prev.top + 2.9f, prev.z - prev.sz * 0.5f - 0.4f), 180f, 8.6f, 1.0f, darkBg, "ГЛАВА 10 · ДРЕЙФУЮЩИЕ БАЛКИ", new Color(1f, 0.86f, 0.45f), 0.05f, 0.22f);
            prev = Place(root, plats, prev, "CP10", "ch10", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mGreen, 0.68f);
            AddCheckpoint(root, prev, 10, mGreen, "Чекпоинт 10");

            // ---------- Chapter 11: seeded crumbling tile bridge (step-triggered falling platforms) + checkpoint 11 ----------
            int ch11Start = plats.Count;
            int ch11Count = rng.Next(9, 12);
            float ch11MinTop = float.MaxValue;
            float ch11ZStart = prev.z + prev.sz * 0.5f;
            for (int i = 0; i < ch11Count; i++)
            {
                float top = prev.top + R(rng, 0.24f, 0.32f);
                float sx = R(rng, 2.55f, 3.00f);
                float sz = R(rng, 2.30f, 2.75f);
                float px = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.45f, 1.05f);
                prev = Place(root, plats, prev, "Ch11_Crumble" + i, "ch11", "falling", px, top, sx, sz, 0.42f, mats[(i + 3) % mats.Length], 0.73f + 0.007f * i);
                if (top < ch11MinTop) ch11MinTop = top;
                var fp = prev.go.AddComponent<UltraFallingPlatform>();
                fp.preFallDelay = R(rng, 0.30f, 0.42f);
                fp.respawnDelay = R(rng, 2.4f, 3.0f);
                fp.fallSpeed = 12.5f;
                fp.fallDistance = 14f;
            }
            Kit.Sign(root, "Ch11Sign", new Vector3(prev.x, prev.top + 2.9f, prev.z - prev.sz * 0.5f - 0.4f), 180f, 8.8f, 1.0f, darkBg, "ГЛАВА 11 · ОСЫПАЮЩИЕСЯ ПЛИТЫ · ПАДЕНИЕ −5 HP", new Color(1f, 0.72f, 0.45f), 0.046f, 0.22f);
            prev = Place(root, plats, prev, "CP11", "ch11", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mYellow, 0.68f);
            AddCheckpoint(root, prev, 11, mYellow, "Чекпоинт 11");
            // Penalty covers the whole crumbling bridge from CP10's edge through the gap up to CP11.
            float ch11FallZ0 = ch11ZStart;
            float ch11FallZ1 = prev.z - prev.sz * 0.5f + 0.4f;
            float ch11FallLen = Mathf.Max(4f, ch11FallZ1 - ch11FallZ0);
            var ch11FallTrig = Kit.TriggerBox(root, "Ch11FallPenalty", new Vector3(0f, ch11MinTop - 3.3f, (ch11FallZ0 + ch11FallZ1) * 0.5f), new Vector3(20f, 3.2f, ch11FallLen));
            var ch11FallPenalty = ch11FallTrig.AddComponent<UltraKillZone>();
            ch11FallPenalty.damage = 0.05f;
            ch11FallPenalty.message = "Падение с осыпающихся плит! −5 HP";

            // ---------- Chapter 12: seeded laser sweep hallway + checkpoint 12 ----------
            int ch12Start = plats.Count;
            int ch12Count = rng.Next(6, 9);
            for (int i = 0; i < ch12Count; i++)
            {
                float top = prev.top + R(rng, 0.23f, 0.30f);
                float sx = R(rng, 3.85f, 4.35f);
                float sz = R(rng, 3.15f, 3.65f);
                float px = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.45f, 0.95f);
                prev = Place(root, plats, prev, "Ch12_LaserArena" + i, "ch12", "laser2", px, top, sx, sz, 0.55f, mats[(i + 4) % mats.Length], 0.72f + 0.009f * i);
                float w = prev.sx * 0.86f;
                LaserKit.VerticalGate(root, "Ch12_LaserA" + i, prev.x, prev.top, prev.z + 0.85f, w,
                    laserBeamMat, laserEmitterMat, laserPostMat, R(rng, 1.15f, 1.65f), R(rng, 0f, 6.2f), 0.18f, 1.9f, 0.05f);
                if (i % 2 == 1)
                    LaserKit.VerticalGate(root, "Ch12_LaserB" + i, prev.x, prev.top, prev.z - 0.85f, w,
                        laserBeamMat, laserEmitterMat, laserPostMat, R(rng, 1.25f, 1.75f), R(rng, 0f, 6.2f), 0.18f, 1.9f, 0.05f);
            }
            Kit.Sign(root, "Ch12Sign", new Vector3(prev.x, prev.top + 2.9f, prev.z - prev.sz * 0.5f - 0.4f), 180f, 8.8f, 1.0f, darkBg, "ГЛАВА 12 · ЛАЗЕРНЫЙ ЛАБИРИНТ · ПЕРЕПРЫГИВАЙ ЛУЧИ", new Color(1f, 0.55f, 0.45f), 0.046f, 0.22f);
            prev = Place(root, plats, prev, "CP12", "ch12", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mBlue, 0.68f);
            AddCheckpoint(root, prev, 12, mBlue, "Чекпоинт 12");

            // ---------- Chapter 13: seeded crown gauntlet (spinner arenas / blink tiles / narrow stones) + checkpoint 13 ----------
            int ch13Start = plats.Count;
            int ch13Count = rng.Next(9, 12);
            for (int i = 0; i < ch13Count; i++)
            {
                double roll = rng.NextDouble();
                bool spinner = roll < 0.32;
                bool blink = !spinner && roll < 0.62;
                string kind = spinner ? "spinner" : (blink ? "blink" : "stone");
                float top = prev.top + R(rng, 0.30f, 0.38f);
                float sx = spinner ? R(rng, 4.6f, 5.0f) : (blink ? R(rng, 2.30f, 2.65f) : R(rng, 1.90f, 2.20f));
                float sz = spinner ? R(rng, 4.6f, 5.0f) : (blink ? R(rng, 2.20f, 2.55f) : R(rng, 1.90f, 2.20f));
                float px = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.50f, 1.15f);
                prev = Place(root, plats, prev, "Ch13_" + kind + i, "ch13", kind, px, top, sx, sz, spinner ? 0.55f : 0.42f, mats[(i + 5) % mats.Length], 0.76f + 0.006f * i);
                if (spinner)
                {
                    float spd = SignedR(rng, 36f, 56f);
                    float yaw = R(rng, 0f, 360f);
                    SpinBar(root, "Ch13_SpinBar" + i, prev.x, prev.top, prev.z, R(rng, 4.2f, 4.7f), spd, yaw, killMat, mYellow, true);
                }
                else if (blink)
                {
                    var host = new GameObject("Ch13_BlinkHost" + i);
                    host.transform.SetParent(root, false);
                    host.transform.position = new Vector3(prev.x, prev.top, prev.z);
                    var bl = host.AddComponent<UltraBlinker>();
                    bl.targets = new[] { prev.go };
                    bl.onTime = R(rng, 1.6f, 2.1f);
                    bl.offTime = R(rng, 1.0f, 1.4f);
                    bl.startOn = rng.Next(2) == 0;
                    bl.offset = R(rng, 0f, 2.4f);
                }
            }
            Kit.Sign(root, "Ch13Sign", new Vector3(prev.x, prev.top + 2.9f, prev.z - prev.sz * 0.5f - 0.4f), 180f, 8.8f, 1.0f, darkBg, "ГЛАВА 13 · КОРОННЫЙ ГАУНТЛЕТ · ФИНИШ СОВСЕМ РЯДОМ", new Color(1f, 0.9f, 0.55f), 0.046f, 0.22f);
            prev = Place(root, plats, prev, "CP13", "ch13", "checkpoint", 0f, prev.top + 0.45f, 8.0f, 7.5f, 0.70f, mPink, 0.68f);
            AddCheckpoint(root, prev, 13, mPink, "Чекпоинт 13");

            // ---------- Chapter 14: seeded spinner-arena / narrow-beam mix + checkpoint 14 ----------
            int ch14Start = plats.Count;
            int ch14Count = rng.Next(8, 11);
            for (int i = 0; i < ch14Count; i++)
            {
                bool spinner14 = i % 3 == 1;
                float top = prev.top + R(rng, 0.26f, 0.34f);
                float sx14 = spinner14 ? R(rng, 4.5f, 4.9f) : R(rng, 1.72f, 2.02f);
                float sz14 = spinner14 ? R(rng, 4.5f, 4.9f) : R(rng, 2.35f, 2.65f);
                float px14 = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.55f, 1.15f);
                string kind14 = spinner14 ? "spinner" : "beam";
                prev = Place(root, plats, prev, "Ch14_" + kind14 + i, "ch14", kind14, px14, top, sx14, sz14,
                    spinner14 ? 0.55f : 0.42f, mats[(i + 1) % mats.Length], 0.74f + 0.006f * i);
                if (spinner14)
                    SpinBar(root, "Ch14_SpinBar" + i, prev.x, prev.top, prev.z, R(rng, 4.1f, 4.6f), SignedR(rng, 36f, 56f), R(rng, 0f, 360f), killMat, mYellow, true);
            }
            Kit.Sign(root, "Ch14Sign", new Vector3(prev.x, prev.top + 2.9f, prev.z - prev.sz * 0.5f - 0.4f), 180f, 8.8f, 1.0f, darkBg, "ГЛАВА 14 · ВЕРТУШКИ И УЗКИЕ БАЛКИ", new Color(1f, 0.86f, 0.45f), 0.05f, 0.22f);
            prev = Place(root, plats, prev, "CP14", "ch14", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mYellow, 0.68f);
            AddCheckpoint(root, prev, 14, mYellow, "Чекпоинт 14");

            // ---------- Chapter 15: drifting laser-sweep platforms + checkpoint 15 ----------
            int ch15Start = plats.Count;
            int ch15Count = rng.Next(7, 10);
            for (int i = 0; i < ch15Count; i++)
            {
                float top = prev.top + R(rng, 0.22f, 0.29f);
                float sx15 = R(rng, 3.55f, 4.05f);
                float sz15 = R(rng, 2.18f, 2.48f);
                float px15 = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.55f, 1.15f);
                prev = Place(root, plats, prev, "Ch15_Drift" + i, "ch15", "drift", px15, top, sx15, sz15, 0.48f, mats[(i + 3) % mats.Length], 0.72f + 0.007f * i);
                var osc = prev.go.AddComponent<UltraOscillator>();
                osc.worldSpace = true;
                osc.center = new Vector3(prev.x, prev.top - prev.thickness * 0.5f, prev.z);
                osc.amplitude = new Vector3(R(rng, 0.55f, 0.85f) * (i % 2 == 0 ? 1f : -1f), 0f, 0f);
                osc.speed = R(rng, 0.95f, 1.30f);
                osc.phase = R(rng, 0f, 1.8f);
                LaserKit.VerticalGate(root, "Ch15_Laser" + i, prev.x, prev.top, prev.z + 0.85f, prev.sx * 0.86f,
                    laserBeamMat, laserEmitterMat, laserPostMat, R(rng, 1.15f, 1.65f), R(rng, 0f, 6.2f), 0.18f, 1.9f, 0.05f);
            }
            Kit.Sign(root, "Ch15Sign", new Vector3(prev.x, prev.top + 2.9f, prev.z - prev.sz * 0.5f - 0.4f), 180f, 8.8f, 1.0f, darkBg, "ГЛАВА 15 · ДРЕЙФ И ЛАЗЕРЫ", new Color(1f, 0.55f, 0.45f), 0.05f, 0.22f);
            prev = Place(root, plats, prev, "CP15", "ch15", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mBlue, 0.68f);
            AddCheckpoint(root, prev, 15, mBlue, "Чекпоинт 15");

            // ---------- Chapter 16: blinking / crumbling tile mix + checkpoint 16 ----------
            int ch16Start = plats.Count;
            int ch16Count = rng.Next(9, 12);
            for (int i = 0; i < ch16Count; i++)
            {
                float top = prev.top + R(rng, 0.25f, 0.33f);
                bool blink = i % 3 == 0;
                bool fall = !blink && i % 3 == 1;
                string kind16 = blink ? "blink" : (fall ? "falling" : "stone");
                float sx16 = R(rng, 2.35f, 2.68f);
                float sz16 = R(rng, 2.30f, 2.62f);
                float px16 = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.50f, 1.15f);
                prev = Place(root, plats, prev, "Ch16_" + kind16 + i, "ch16", kind16, px16, top, sx16, sz16, fall ? 0.42f : 0.45f, mats[(i + 2) % mats.Length], 0.75f + 0.007f * i);
                if (blink)
                {
                    var host = new GameObject("Ch16_BlinkHost" + i);
                    host.transform.SetParent(root, false);
                    host.transform.position = new Vector3(prev.x, prev.top, prev.z);
                    var bl = host.AddComponent<UltraBlinker>();
                    bl.targets = new[] { prev.go };
                    bl.onTime = R(rng, 1.65f, 2.10f);
                    bl.offTime = R(rng, 1.0f, 1.35f);
                    bl.startOn = rng.Next(2) == 0;
                    bl.offset = R(rng, 0f, 2.4f);
                }
                else if (fall)
                {
                    var fp = prev.go.AddComponent<UltraFallingPlatform>();
                    fp.preFallDelay = R(rng, 0.36f, 0.46f);
                    fp.respawnDelay = R(rng, 2.4f, 3.0f);
                    fp.fallSpeed = 12.5f;
                    fp.fallDistance = 14f;
                }
            }
            Kit.Sign(root, "Ch16Sign", new Vector3(prev.x, prev.top + 2.9f, prev.z - prev.sz * 0.5f - 0.4f), 180f, 8.8f, 1.0f, darkBg, "ГЛАВА 16 · МИГАЮЩИЕ И ОСЫПАЮЩИЕСЯ ПЛИТЫ", new Color(1f, 0.72f, 0.45f), 0.046f, 0.22f);
            prev = Place(root, plats, prev, "CP16", "ch16", "checkpoint", 0f, prev.top + 0.45f, 7.8f, 7.3f, 0.70f, mGreen, 0.68f);
            AddCheckpoint(root, prev, 16, mGreen, "Чекпоинт 16");

            // ---------- Chapter 17: seeded crown gauntlet II (spinner / blink / beam / stone) + checkpoint 17 ----------
            int ch17Start = plats.Count;
            int ch17Count = rng.Next(10, 13);
            for (int i = 0; i < ch17Count; i++)
            {
                double roll = rng.NextDouble();
                string kind17 = roll < 0.25 ? "spinner" : (roll < 0.55 ? "blink" : (roll < 0.78 ? "beam" : "stone"));
                bool spin17 = kind17 == "spinner";
                bool blink17 = kind17 == "blink";
                float top = prev.top + R(rng, 0.28f, 0.36f);
                float sx17 = spin17 ? R(rng, 4.55f, 4.95f) : (blink17 ? R(rng, 2.25f, 2.60f) : (kind17 == "beam" ? R(rng, 1.72f, 2.02f) : R(rng, 1.85f, 2.18f)));
                float sz17 = spin17 ? R(rng, 4.55f, 4.95f) : (blink17 ? R(rng, 2.18f, 2.52f) : (kind17 == "beam" ? R(rng, 2.32f, 2.62f) : R(rng, 1.85f, 2.18f)));
                float px17 = (i % 2 == 0 ? -1f : 1f) * R(rng, 0.50f, 1.15f);
                prev = Place(root, plats, prev, "Ch17_" + kind17 + i, "ch17", kind17, px17, top, sx17, sz17, spin17 ? 0.55f : 0.45f, mats[(i + 4) % mats.Length], 0.76f + 0.006f * i);
                if (spin17)
                    SpinBar(root, "Ch17_SpinBar" + i, prev.x, prev.top, prev.z, R(rng, 4.2f, 4.7f), SignedR(rng, 38f, 58f), R(rng, 0f, 360f), killMat, mYellow, true);
                else if (blink17)
                {
                    var host = new GameObject("Ch17_BlinkHost" + i);
                    host.transform.SetParent(root, false);
                    host.transform.position = new Vector3(prev.x, prev.top, prev.z);
                    var bl = host.AddComponent<UltraBlinker>();
                    bl.targets = new[] { prev.go };
                    bl.onTime = R(rng, 1.6f, 2.05f);
                    bl.offTime = R(rng, 1.0f, 1.35f);
                    bl.startOn = rng.Next(2) == 0;
                    bl.offset = R(rng, 0f, 2.4f);
                }
            }
            Kit.Sign(root, "Ch17Sign", new Vector3(prev.x, prev.top + 2.9f, prev.z - prev.sz * 0.5f - 0.4f), 180f, 8.8f, 1.0f, darkBg, "ГЛАВА 17 · ФИНАЛЬНЫЙ РЫВОК", new Color(1f, 0.9f, 0.55f), 0.05f, 0.22f);
            prev = Place(root, plats, prev, "CP17", "ch17", "checkpoint", 0f, prev.top + 0.45f, 8.0f, 7.5f, 0.70f, mPink, 0.68f);
            AddCheckpoint(root, prev, 17, mPink, "Чекпоинт 17");

            // ---------- final finish platform (large 15.5 x 14.5 for the big player hitbox) ----------
            var finMat = Stud("finish", "#2c86e8", "#5fb0ff");
            prev = Place(root, plats, prev, "FinishPlatform", "finish", "finish", 0f, prev.top + 0.60f, 15.5f, 14.5f, 0.80f, finMat, 0.68f);
            var finish = prev;

            // ---------- finish decoration + campfire ----------
            Vector3 fire = new Vector3(finish.x, finish.top + 0.06f, finish.z + 1.5f);
            for (int i = -3; i <= 3; i++)
            {
                Kit.Box(root, "FinTileFront", new Vector3(finish.x + i * 1.95f, finish.top + 0.035f, finish.z - 6.25f), new Vector3(1.82f, 0.07f, 1.7f), ((i & 1) == 0) ? mYellow : mPink, null, false);
                Kit.Box(root, "FinTileBack", new Vector3(finish.x + i * 1.95f, finish.top + 0.035f, finish.z + 6.25f), new Vector3(1.82f, 0.07f, 1.7f), ((i & 1) == 0) ? mGreen : mYellow, null, false);
            }
            Kit.Box(root, "SpawnLocationPad", new Vector3(fire.x, finish.top + 0.025f, fire.z), new Vector3(5.0f, 0.05f, 5.0f), Kit.Lit("obby2_spawnpad2", Color.white, Kit.TexSpawnDecal(), 0.3f), null, false);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                Vector3 p = new Vector3(fire.x + Mathf.Cos(a) * 2.9f, finish.top + 0.35f, fire.z + Mathf.Sin(a) * 2.9f);
                Kit.Box(root, "SpawnCorner", p, new Vector3(0.5f, 0.5f, 0.5f), Kit.Emissive("obby2_spawn_neon", "#4fa8ff", 1.6f), null, false);
            }
            Vector3 poleBase = new Vector3(finish.x + 5.4f, finish.top, finish.z + 4.9f);
            Kit.Cylinder(root, "CheckpointPole", poleBase + new Vector3(0f, 3.0f, 0f), 0.11f, 6.0f, pillarMat, null, false);
            Kit.Box(root, "CheckpointFlag", poleBase + new Vector3(0.95f, 5.2f, 0f), new Vector3(1.9f, 1.15f, 0.09f), Kit.Emissive("obby2_flag", "#2fa4ff", 1.1f), null, false);
            Kit.Box(root, "CheckpointFlag2", poleBase + new Vector3(0.95f, 4.25f, 0f), new Vector3(1.9f, 0.5f, 0.09f), Kit.Emissive("obby2_flag2", "#ffd84a", 0.9f), null, false);
            Kit.Text(root, "CheckpointText", "CHECKPOINT", poleBase + new Vector3(0.95f, 5.2f, -0.1f), Quaternion.identity, 0.045f, new Color(0.07f, 0.1f, 0.25f), 64);
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(root, "FinArchPost", new Vector3(finish.x + s * 6.8f, finish.top + 2.3f, finish.z + 6.0f), new Vector3(0.45f, 4.6f, 0.45f), pillarMat);
            Kit.Sign(root, "FinishSign", new Vector3(finish.x, finish.top + 4.65f, finish.z + 6.0f), 180f, 13.2f, 0.95f, darkBg, "ФИНИШ · ЗАЖГИ КОСТЁР", new Color(1f, 0.9f, 0.45f), 0.07f, 0.32f);
            Kit.PointLight(root, new Vector3(finish.x, finish.top + 3.2f, finish.z + 1.5f), new Color(1f, 0.82f, 0.55f), 1.7f, 20f, "FinishLight");
            UltraVfx.Ambient(root, "FxFinishMotes", new Vector3(finish.x, finish.top + 2.0f, finish.z), new Vector3(10f, 4f, 10f), new Color(1f, 0.78f, 0.35f), 24);

            // ---------- global kill plane below the course ----------
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < plats.Count; i++)
            {
                float z0 = plats[i].z - plats[i].sz * 0.5f;
                float z1 = plats[i].z + plats[i].sz * 0.5f;
                if (z0 < minZ) minZ = z0;
                if (z1 > maxZ) maxZ = z1;
            }
            float kz0 = minZ - 20f, kz1 = maxZ + 25f;
            float kcz = (kz0 + kz1) * 0.5f, klen = kz1 - kz0;
            Kit.Box(root, "KillFloorBase", new Vector3(0f, -4.1f, kcz), new Vector3(60f, 1f, klen), Kit.Emissive("obby2_killfloor", "#7a0d12", 0.5f), null, false);
            var kfTrig = Kit.TriggerBox(root, "KillFloorTrigger", new Vector3(0f, -2.6f, kcz), new Vector3(60f, 3.4f, klen));
            kfTrig.AddComponent<UltraKillZone>().message = "Падение! Возврат к чекпоинту";

            // ---------- far decorative sky blocks (procedural, outside the course bounds) ----------
            for (int i = 0; i < 10; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                float x = side * R(rng, 23f, 32f);
                float z = 30f + (float)rng.NextDouble() * Mathf.Max(40f, finish.z - 50f);
                float y = R(rng, 32f, 48f);
                Kit.Box(root, "SkyBlock", new Vector3(x, y, z), Vector3.one * R(rng, 1.6f, 3.2f), mats[i % mats.Length], Quaternion.Euler(R(rng, 0f, 30f), R(rng, 0f, 360f), R(rng, 0f, 30f)), false);
            }

            // ---------- wallhop runtime ----------
            var rtGo = new GameObject("RobloxWallhopRuntime");
            rtGo.transform.SetParent(root, false);
            var rt = rtGo.AddComponent<RobloxWallhopRuntime>();
            rt.basePos = new Vector3(wallhopBase.x, wallhopBase.top, wallhopBase.z);
            rt.wallHalfGap = 1.2f;   // wallX 1.5 - wallT 0.3
            rt.wallHeight = 12f;
            rt.wallHalfLen = 4f;
            res.runtime = rt;
            res.maxLegalY = finish.top + 55f;

            // ---------- validation: jump fractions, z spacing, XZ overlaps, section counts ----------
            Validate(plats, ch1Start, ch2Start, ch3Start, ch4Start, laserStart, ch5Start, ch6Start, ch7Start, ch8Start, ch9Start, ch10Start, ch11Start, ch12Start, ch13Start, ch14Start, ch15Start, ch16Start, ch17Start, finish, mazeWalls, mazePath, mazeBricks, ledges);

            res.campfirePoint = fire;
            Plugin.Log.LogInfo($"[RobloxParkour] BUILT seed={seed} players={players} chapterStarts=[ch1={ch1Start},ch2={ch2Start},ch3={ch3Start},ch4={ch4Start},laser={laserStart},ch5={ch5Start},ch6={ch6Start},ch7={ch7Start},ch8={ch8Start},coop=({coopPlat.z:F1}),ch9={ch9Start},ch10={ch10Start},ch11={ch11Start},ch12={ch12Start},ch13={ch13Start},ch14={ch14Start},ch15={ch15Start},ch16={ch16Start},ch17={ch17Start}] plats={plats.Count} ch1Steps={ch1Steps} ch2Count={ch2Count} ch3Count={ch3Count}(spinners={spinner3}) ch4Count={ch4Count} laserPlats={laserCount} ch5Count={ch5Count} ch6Count={ch6Count} ch7Count={ch7Count} ch10Count={ch10Count} ch11Count={ch11Count} ch12Count={ch12Count} ch13Count={ch13Count} ch14Count={ch14Count} ch15Count={ch15Count} ch16Count={ch16Count} ch17Count={ch17Count} coopReq={coop.required} mazeWalls={mazeWalls} mazePath={mazePath} mazeBricks={mazeBricks} mazeGrid=9x9 mazeBase=27.3 rimWalkable=0 ch11FallPenalty=5HP wallhopDeckTop={deck.top:F2} wallhopLedges={ledges} finishZ={finish.z:F2} finishTop={finish.top:F2} fire={fire}");
            return res;
        }

        private static PlatInfo Place(Transform root, List<PlatInfo> plats, PlatInfo prev, string name, string chapter, string kind,
            float xTarget, float top, float sx, float sz, float thickness, Material mat, float frac)
        {
            float x = Mathf.Clamp(xTarget, -4.5f, 4.5f);
            float dx = x - prev.x;
            float dy = top - prev.top;
            float env = JumpEnvelope(dy);
            float g = Mathf.Max(0.35f, frac * env - BodyMargin);
            float dz = g + (prev.sz + sz) * 0.5f;
            for (int it = 0; it < 30; it++)
            {
                float D = Mathf.Sqrt(dx * dx + dz * dz);
                float ux = Mathf.Abs(dx) / Mathf.Max(0.0001f, D);
                float uz = dz / Mathf.Max(0.0001f, D);
                float tA = Mathf.Min(ux > 0.0001f ? (prev.sx * 0.5f) / ux : 1e6f, (prev.sz * 0.5f) / uz);
                float tB = Mathf.Min(ux > 0.0001f ? (sx * 0.5f) / ux : 1e6f, (sz * 0.5f) / uz);
                float Dnew = g + tA + tB;
                float dzNew = Mathf.Sqrt(Mathf.Max(0.0001f, Dnew * Dnew - dx * dx));
                float minDz = (prev.sz + sz) * 0.5f + 0.15f;
                if (dzNew < minDz) dzNew = minDz;
                if (Mathf.Abs(dzNew - dz) < 0.001f) { dz = dzNew; break; }
                dz = dzNew;
            }
            float z = prev.z + dz;
            GameObject go = null;
            try
            {
                go = Kit.Box(root, name, new Vector3(x, top - thickness * 0.5f, z), new Vector3(sx, thickness, sz), Tiled(mat, sx, sz), null, true);
            }
            catch { }
            var p = new PlatInfo
            {
                name = name, chapter = chapter, kind = kind, go = go,
                x = x, top = top, z = z, sx = sx, sz = sz, thickness = thickness
            };
            ComputeGap(prev, p, out p.edgeGap, out p.frac, out p.env, out p.dy);
            plats.Add(p);
            return p;
        }

        private static void ComputeGap(PlatInfo a, PlatInfo b, out float edgeGap, out float frac, out float env, out float dy)
        {
            float dx = b.x - a.x;
            float dz = b.z - a.z;
            float D = Mathf.Sqrt(dx * dx + dz * dz);
            float ux = Mathf.Abs(dx) / Mathf.Max(0.0001f, D);
            float uz = Mathf.Abs(dz) / Mathf.Max(0.0001f, D);
            float tA = Mathf.Min(ux > 0.0001f ? a.sx * 0.5f / ux : 1e6f, a.sz * 0.5f / uz);
            float tB = Mathf.Min(ux > 0.0001f ? b.sx * 0.5f / ux : 1e6f, b.sz * 0.5f / uz);
            edgeGap = D - tA - tB;
            dy = b.top - a.top;
            env = JumpEnvelope(dy);
            frac = (edgeGap + BodyMargin) / env;
        }

        private static void KillBrick(Transform root, string name, Vector3 topCenter, float size, Material mat, Material glow)
        {
            // visible red block: non-colliding visual + trigger (2.5 HP damage and checkpoint warp)
            Kit.Box(root, name, topCenter + Vector3.up * (size * 0.5f), new Vector3(size, size, size), mat, null, false);
            Kit.Box(root, name + "Glow", topCenter + Vector3.up * (size * 0.5f), new Vector3(size * 1.05f, size * 0.14f, size * 1.05f), glow, null, false);
            var trig = Kit.TriggerBox(root, name + "Trigger", topCenter + Vector3.up * (size * 0.65f), new Vector3(size + 0.3f, size + 0.6f, size + 0.3f));
            var kz = trig.AddComponent<UltraKillZone>();
            kz.damage = 0.025f;
            kz.message = "Киллбрик! −2.5 HP · возврат к чекпоинту";
        }

        private static void AddCheckpoint(Transform root, PlatInfo p, int number, Material accent, string label)
        {
            p.checkpoint = true;
            // pad decoration strictly inside the checkpoint platform
            Kit.Box(root, "CheckpointPadTrim", new Vector3(p.x, p.top + 0.015f, p.z), new Vector3(4.9f, 0.03f, 4.9f), Kit.Emissive("obby2_padtrim", "#ffffff", 0.8f), null, false);
            Kit.Box(root, "CheckpointPad", new Vector3(p.x, p.top + 0.055f, p.z), new Vector3(4.4f, 0.05f, 4.4f), Kit.Lit("obby2_cppad", Color.white, Kit.TexSpawnDecal(), 0.3f), null, false);
            // trigger volume strictly inside the platform bounds
            var trig = Kit.TriggerBox(root, "CheckpointTrigger" + number, new Vector3(p.x, p.top + 1.10f, p.z), new Vector3(p.sx - 0.5f, 2.0f, p.sz - 0.5f));
            var cp = trig.AddComponent<UltraCheckpoint>();
            cp.respawnPoint = new Vector3(p.x, p.top + 0.15f, p.z);
            cp.yaw = 0f;
            cp.label = label;
            // corner flag
            Vector3 flagBase = new Vector3(p.x + p.sx * 0.5f - 0.85f, p.top, p.z + p.sz * 0.5f - 0.85f);
            Kit.Cylinder(root, "CpFlagPole", flagBase + new Vector3(0f, 1.7f, 0f), 0.07f, 3.4f, Kit.Solid("obby2_flagpole", "#eef1f6", 0.5f, 0.5f), null, false);
            Kit.Box(root, "CpFlag", flagBase + new Vector3(0.55f, 2.9f, 0f), new Vector3(1.15f, 0.75f, 0.06f), Kit.Emissive("obby2_flag_" + number, accentHex(number), 1.1f), null, false);
            Kit.Text(root, "CpFlagNum", number.ToString(), flagBase + new Vector3(0.55f, 2.9f, -0.05f), Quaternion.identity, 0.04f, new Color(0.08f, 0.1f, 0.2f), 64);
            Kit.PointLight(root, new Vector3(p.x, p.top + 3.0f, p.z), new Color(1f, 0.9f, 0.72f), 1.1f, 16f, "CheckpointLight" + number);
        }

        private static Color accentHex(int n)
        {
            switch (n)
            {
                case 1: return new Color(0.25f, 0.85f, 0.42f);
                case 2: return new Color(0.22f, 0.6f, 1f);
                case 3: return new Color(1f, 0.6f, 0.18f);
                case 4: return new Color(0.68f, 0.42f, 1f);
                case 5: return new Color(1f, 0.36f, 0.68f);
                case 6: return new Color(1f, 0.86f, 0.24f);
                case 7: return new Color(0.3f, 0.9f, 0.5f);
                case 8: return new Color(0.45f, 0.65f, 1f);
                case 9: return new Color(1f, 0.55f, 0.2f);
                case 10: return new Color(0.3f, 0.9f, 0.5f);
                case 11: return new Color(1f, 0.86f, 0.24f);
                case 12: return new Color(0.45f, 0.65f, 1f);
                case 13: return new Color(1f, 0.36f, 0.68f);
                case 14: return new Color(1f, 0.86f, 0.24f);
                case 15: return new Color(0.45f, 0.65f, 1f);
                case 16: return new Color(0.3f, 0.9f, 0.5f);
                case 17: return new Color(1f, 0.36f, 0.68f);
                default: return new Color(1f, 0.86f, 0.24f);
            }
        }

        private static void SpinBar(Transform root, string name, float x, float topY, float z, float barLen, float speedDeg, float initialYaw, Material killMat, Material capMat, bool unjumpable = false)
        {
            var pivot = new GameObject(name);
            pivot.transform.SetParent(root, false);
            float hubOffsetY = unjumpable ? 0.70f : 0.32f;
            float hubH = unjumpable ? 0.32f : 0.38f;
            float barH = unjumpable ? 0.34f : 0.20f;
            float capH = unjumpable ? 0.42f : 0.28f;
            float trigH = unjumpable ? 0.70f : 0.28f;
            Vector3 hubPos = new Vector3(x, topY + hubOffsetY, z);
            pivot.transform.position = hubPos;
            var sp = pivot.AddComponent<UltraSpinner>();
            sp.axis = Vector3.up;
            sp.degreesPerSecond = speedDeg;
            Kit.Cylinder(pivot.transform, "Hub", hubPos, 0.34f, hubH, Kit.Emissive("obby2_hub", "#ffffff", 1.1f), null, false);
            Kit.Box(pivot.transform, "Bar", hubPos, new Vector3(barLen, barH, 0.34f), killMat, null, false);
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(pivot.transform, "BarCap", hubPos + new Vector3(s * (barLen * 0.5f - 0.18f), 0f, 0f), new Vector3(0.42f, capH, 0.42f), capMat, null, false);
            var trig = Kit.TriggerBox(pivot.transform, "BarTrigger", hubPos, new Vector3(barLen, trigH, 0.56f));
            var kz = trig.AddComponent<UltraKillZone>();
            kz.damage = 0.05f;
            kz.message = "Вертушка! −5 HP · возврат к чекпоинту";
            // apply initial yaw after children were parented at identity so the bar really starts rotated
            pivot.transform.rotation = Quaternion.Euler(0f, initialYaw, 0f);
        }

        private static void MazeWall(Transform root, string name, Vector3 bottomCenter, Vector3 size, Material mat, float extH)
        {
            var wallGo = Kit.Box(root, name, bottomCenter + Vector3.up * (size.y * 0.5f), size, Tiled(mat, Mathf.Max(size.x, size.z), size.y), null, true);
            // Maze walls are not climbable: onlySlideDown still lets players slide down but blocks ascending.
            Kit.NoClimb(wallGo);
            if (extH > 0.01f)
            {
                // invisible upper extension (total wall height 7.2 m) so the maze cannot be trivially jumped over
                Kit.Barrier(root, name + "_Ext", bottomCenter + Vector3.up * (size.y + extH * 0.5f), new Vector3(size.x, extH, size.z));
            }
        }

        /// <summary>Builds a seeded 9x9 perfect maze on top of the maze base; outer walls sit flush with the base edge so there is no rim bypass.</summary>
        private static void BuildMaze(Transform root, PlatInfo basePlat, int seed, Material wallMat, Material brickMat, Material brickGlow, Material darkBg,
            out int wallCount, out int pathLen, out int brickCount)
        {
            const int N = 9;
            float cell = 3.0f * PostCp3Scale;   // 9*3=27 m maze on a 27.3 m base; outer walls flush with the base edge (no walkable rim)
            const float wallH = 4.8f;
            const float wallT = 0.35f;
            const float extH = 2.4f;
            var rng = new System.Random(seed + 8081);
            int[,] openR = new int[N, N];
            int[,] openU = new int[N, N];
            bool[,] vis = new bool[N, N];
            // Direction-persistent recursive backtracker: once the maze enters a corridor it tends to keep
            // going straight, which produces the long, satisfying dead ends the old uniform maze lacked
            // (typically 4-8 cell spurs off the main route).
            const double straightBias = 0.86;
            var stackDir = new Stack<Vector2Int>();
            var stackLast = new Stack<int>();
            int sx = N / 2, sy = 0;
            vis[sx, sy] = true;
            stackDir.Push(new Vector2Int(sx, sy));
            stackLast.Push(-1);
            int[] dx = { 1, -1, 0, 0 };
            int[] dy = { 0, 0, 1, -1 };
            while (stackDir.Count > 0)
            {
                var cur = stackDir.Peek();
                int curLast = stackLast.Peek();
                int count = 0;
                int[] nx = new int[4]; int[] ny = new int[4]; int[] nd = new int[4];
                for (int d = 0; d < 4; d++)
                {
                    int tx = cur.x + dx[d], ty = cur.y + dy[d];
                    if (tx >= 0 && tx < N && ty >= 0 && ty < N && !vis[tx, ty]) { nx[count] = tx; ny[count] = ty; nd[count] = d; count++; }
                }
                if (count == 0) { stackDir.Pop(); stackLast.Pop(); continue; }
                int pick = -1;
                if (curLast >= 0 && rng.NextDouble() < straightBias)
                {
                    for (int i = 0; i < count; i++)
                        if (nd[i] == curLast) { pick = i; break; }
                }
                if (pick < 0) pick = rng.Next(count);
                int ax = nx[pick], ay = ny[pick], dir = nd[pick];
                vis[ax, ay] = true;
                if (dir == 0) openR[cur.x, cur.y] = 1;
                else if (dir == 1) openR[ax, ay] = 1;
                else if (dir == 2) openU[cur.x, cur.y] = 1;
                else openU[ax, ay] = 1;
                stackLast.Pop();
                stackLast.Push(dir);
                stackDir.Push(new Vector2Int(ax, ay));
                stackLast.Push(-1);
            }
            // BFS solution path from entrance (N/2, 0) to exit (N/2, N-1)
            int[,] parX = new int[N, N]; int[,] parY = new int[N, N];
            bool[,] seen = new bool[N, N]; bool[,] onPath = new bool[N, N];
            for (int i = 0; i < N; i++) for (int j = 0; j < N; j++) { parX[i, j] = -1; parY[i, j] = -1; }
            int ex = N / 2, ey = N - 1;
            var q = new Queue<Vector2Int>();
            q.Enqueue(new Vector2Int(sx, sy)); seen[sx, sy] = true;
            bool found = false;
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                if (c.x == ex && c.y == ey) { found = true; break; }
                if (c.x < N - 1 && openR[c.x, c.y] == 1 && !seen[c.x + 1, c.y]) { seen[c.x + 1, c.y] = true; parX[c.x + 1, c.y] = c.x; parY[c.x + 1, c.y] = c.y; q.Enqueue(new Vector2Int(c.x + 1, c.y)); }
                if (c.x > 0 && openR[c.x - 1, c.y] == 1 && !seen[c.x - 1, c.y]) { seen[c.x - 1, c.y] = true; parX[c.x - 1, c.y] = c.x; parY[c.x - 1, c.y] = c.y; q.Enqueue(new Vector2Int(c.x - 1, c.y)); }
                if (c.y < N - 1 && openU[c.x, c.y] == 1 && !seen[c.x, c.y + 1]) { seen[c.x, c.y + 1] = true; parX[c.x, c.y + 1] = c.x; parY[c.x, c.y + 1] = c.y; q.Enqueue(new Vector2Int(c.x, c.y + 1)); }
                if (c.y > 0 && openU[c.x, c.y - 1] == 1 && !seen[c.x, c.y - 1]) { seen[c.x, c.y - 1] = true; parX[c.x, c.y - 1] = c.x; parY[c.x, c.y - 1] = c.y; q.Enqueue(new Vector2Int(c.x, c.y - 1)); }
            }
            pathLen = 0;
            if (found)
            {
                int px = ex, py = ey;
                while (px >= 0 && py >= 0)
                {
                    onPath[px, py] = true;
                    pathLen++;
                    int tx = parX[px, py], ty = parY[px, py];
                    if (tx < 0) break;
                    px = tx; py = ty;
                }
                pathLen = Mathf.Max(0, pathLen - 1); // moves = cells - 1
            }
            wallCount = 0;
            float halfSpan = N * cell * 0.5f;
            float baseTop = basePlat.top;
            float bx = basePlat.x, bz = basePlat.z;
            for (int i = 0; i < N - 1; i++)
                for (int j = 0; j < N; j++)
                    if (openR[i, j] == 0)
                    {
                        float x = bx + (i + 0.5f - (N - 1) * 0.5f) * cell;
                        float z = bz + (j - (N - 1) * 0.5f) * cell;
                        MazeWall(root, "MazeWallV", new Vector3(x, baseTop, z), new Vector3(wallT, wallH, cell), wallMat, extH);
                        wallCount++;
                    }
            for (int i = 0; i < N; i++)
                for (int j = 0; j < N - 1; j++)
                    if (openU[i, j] == 0)
                    {
                        float x = bx + (i - (N - 1) * 0.5f) * cell;
                        float z = bz + (j + 0.5f - (N - 1) * 0.5f) * cell;
                        MazeWall(root, "MazeWallH", new Vector3(x, baseTop, z), new Vector3(cell, wallH, wallT), wallMat, extH);
                        wallCount++;
                    }
            for (int j = 0; j < N; j++)
            {
                float z = bz + (j - (N - 1) * 0.5f) * cell;
                MazeWall(root, "MazeWallOuterL", new Vector3(bx - halfSpan, baseTop, z), new Vector3(wallT, wallH, cell), wallMat, extH); wallCount++;
                MazeWall(root, "MazeWallOuterR", new Vector3(bx + halfSpan, baseTop, z), new Vector3(wallT, wallH, cell), wallMat, extH); wallCount++;
            }
            for (int i = 0; i < N; i++)
            {
                if (i == N / 2) continue; // entrance (front) and exit (back) openings at x = 0
                float x = bx + (i - (N - 1) * 0.5f) * cell;
                MazeWall(root, "MazeWallOuterF", new Vector3(x, baseTop, bz - halfSpan), new Vector3(cell, wallH, wallT), wallMat, extH); wallCount++;
                MazeWall(root, "MazeWallOuterB", new Vector3(x, baseTop, bz + halfSpan), new Vector3(cell, wallH, wallT), wallMat, extH); wallCount++;
            }
            // Killbricks at the tips of the three longest dead-end spurs (not on the solution path),
            // so exploring the long dead ends is risky and memorable.
            brickCount = 0;
            var deadTips = new List<KeyValuePair<int, int>>();
            for (int i = 0; i < N; i++)
                for (int j = 0; j < N; j++)
                {
                    if (onPath[i, j]) continue;
                    if ((i == sx && j == sy) || (i == ex && j == ey)) continue;
                    int deg = 0;
                    if (i < N - 1 && openR[i, j] == 1) deg++;
                    if (i > 0 && openR[i - 1, j] == 1) deg++;
                    if (j < N - 1 && openU[i, j] == 1) deg++;
                    if (j > 0 && openU[i, j - 1] == 1) deg++;
                    if (deg != 1) continue;
                    // Walk from the tip back to the junction/path to measure the spur length.
                    int px = -1, py = -1, cx = i, cy = j, len = 1;
                    while (len < N * N)
                    {
                        int nxn = -1, nyn = -1, cnt = 0;
                        if (cx < N - 1 && openR[cx, cy] == 1) { int ax = cx + 1, ay = cy; if (ax != px || ay != py) { nxn = ax; nyn = ay; cnt++; } }
                        if (cx > 0 && openR[cx - 1, cy] == 1) { int ax = cx - 1, ay = cy; if (ax != px || ay != py) { nxn = ax; nyn = ay; cnt++; } }
                        if (cy < N - 1 && openU[cx, cy] == 1) { int ax = cx, ay = cy + 1; if (ax != px || ay != py) { nxn = ax; nyn = ay; cnt++; } }
                        if (cy > 0 && openU[cx, cy - 1] == 1) { int ax = cx, ay = cy - 1; if (ax != px || ay != py) { nxn = ax; nyn = ay; cnt++; } }
                        if (cnt != 1) break;
                        px = cx; py = cy; cx = nxn; cy = nyn;
                        if (onPath[cx, cy]) break;
                        int d2 = 0;
                        if (cx < N - 1 && openR[cx, cy] == 1) d2++;
                        if (cx > 0 && openR[cx - 1, cy] == 1) d2++;
                        if (cy < N - 1 && openU[cx, cy] == 1) d2++;
                        if (cy > 0 && openU[cx, cy - 1] == 1) d2++;
                        if (d2 != 2) break;
                        len++;
                    }
                    deadTips.Add(new KeyValuePair<int, int>(len, i * N + j));
                }
            deadTips.Sort((a, b) => b.Key.CompareTo(a.Key));
            for (int k = 0; k < deadTips.Count && brickCount < 3; k++)
            {
                int cellId = deadTips[k].Value;
                int i = cellId / N, j = cellId % N;
                float x = bx + (i - (N - 1) * 0.5f) * cell;
                float z = bz + (j - (N - 1) * 0.5f) * cell;
                KillBrick(root, "MazeKillBrick" + i + "_" + j, new Vector3(x, baseTop, z), 0.82f, brickMat, brickGlow);
                brickCount++;
            }
            Kit.Sign(root, "MazeSign", new Vector3(bx, baseTop + 3.9f, bz - halfSpan - 0.45f), 180f, 9.6f, 1.0f, darkBg, "ЛАБИРИНТ · найди выход", new Color(1f, 0.92f, 0.55f), 0.06f, 0.25f);
            Kit.Sign(root, "MazeExitSign", new Vector3(bx, baseTop + 3.9f, bz + halfSpan + 0.45f), 180f, 8.0f, 1.0f, darkBg, "ВЫХОД · ЧЕКПОИНТ 8 →", new Color(0.6f, 1f, 0.7f), 0.055f, 0.25f);
            Kit.PointLight(root, new Vector3(bx, baseTop + 4.0f, bz - halfSpan - 1.2f), new Color(0.7f, 0.5f, 1f), 1.6f, 20f, "MazeEntranceLight");
            Kit.PointLight(root, new Vector3(bx, baseTop + 4.0f, bz + halfSpan + 1.2f), new Color(0.6f, 1f, 0.7f), 1.6f, 20f, "MazeExitLight");
            if (!found) Plugin.Log.LogError("[RobloxParkour] MAZE NOT SOLVABLE! seed=" + seed);
        }

        /// <summary>Wallhop tower: two parallel climbable walls (12 m), rest ledges, flush top deck; adds the deck to plats.</summary>
        private static PlatInfo BuildWallhop(Transform root, List<PlatInfo> plats, PlatInfo basePlat, Material wallMat, Material deckMat, Material trim, Material darkBg, Material capMat, out int ledgeCount, System.Random rng)
        {
            float bx = basePlat.x, by = basePlat.top, bz = basePlat.z;
            const float wallH = 12.0f;
            const float wallT = 0.6f;
            const float wallX = 1.5f;
            const float wallLen = 8.0f;
            for (int s = -1; s <= 1; s += 2)
            {
                string tag = s < 0 ? "L" : "R";
                var whWall = Kit.Box(root, "WallhopWall" + tag, new Vector3(bx + s * wallX, by + wallH * 0.5f, bz), new Vector3(wallT, wallH, wallLen), Tiled(wallMat, wallLen, wallH), null, true);
                // wallhop walls cannot be climbed; wall-jumps are handled by RobloxWallhopRuntime
                Kit.NoClimb(whWall);
                Kit.Box(root, "WallhopCap" + tag, new Vector3(bx + s * wallX, by + wallH + 0.04f, bz), new Vector3(wallT + 0.1f, 0.08f, wallLen + 0.1f), trim, null, false);
                for (int e = -1; e <= 1; e += 2)
                    Kit.Box(root, "WallhopStrip" + tag, new Vector3(bx + s * (wallX + wallT * 0.5f + 0.015f), by + wallH * 0.5f, bz + e * (wallLen * 0.5f - 0.22f)), new Vector3(0.04f, wallH - 0.5f, 0.16f), trim, null, false);
            }
            // top deck at the back between the walls, flush with the wall tops (front 5.6 m stays open above the corridor)
            float deckTop = by + wallH;
            float deckZ = bz + 2.8f;
            float deckLen = 2.4f;
            var deckGo = Kit.Box(root, "Ch9_WallhopDeck", new Vector3(bx, deckTop - 0.2f, deckZ), new Vector3(2.4f, 0.4f, deckLen), Tiled(deckMat, 2.4f, deckLen), null, true);
            Kit.Box(root, "WallhopDeckTrim", new Vector3(bx, deckTop + 0.02f, deckZ - deckLen * 0.5f + 0.15f), new Vector3(2.2f, 0.05f, 0.16f), trim, null, false);
            var deck = new PlatInfo
            {
                name = "Ch9_WallhopDeck", chapter = "ch9", kind = "climbdeck", go = deckGo,
                x = bx, top = deckTop, z = deckZ, sx = 2.4f, sz = deckLen, thickness = 0.4f,
                skipJumpCheck = true, verticalOverlap = true
            };
            plats.Add(deck);
            ledgeCount = 0;
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < 5; i++)
                {
                    float ly = by + 2.2f + i * 2.0f + R(rng, -0.08f, 0.08f);
                    // all ledges stay in the uncovered front part of the corridor (z < deck front edge at bz+1.6)
                    float lz = bz - 2.95f + i * 0.85f + s * 0.28f + R(rng, -0.18f, 0.2f);
                    float lx = bx + s * (1.2f - 0.25f) + R(rng, -0.05f, 0.05f);
                    Kit.Box(root, "WallhopLedge", new Vector3(lx, ly - 0.12f, lz), new Vector3(0.5f, 0.24f, 1.35f), capMat, null, false);
                    Kit.Box(root, "WallhopLedgeTrim", new Vector3(bx + s * (1.2f - 0.5f), ly + 0.02f, lz), new Vector3(0.08f, 0.05f, 1.25f), trim, null, false);
                    ledgeCount++;
                }
            }
            Kit.Sign(root, "WallhopSign", new Vector3(bx, by + 2.75f, bz - wallLen * 0.5f - 0.35f), 180f, 9.6f, 1.05f, darkBg, "СТЕНЫ НЕ КАРАБКАЮТСЯ · В ПОЛЁТЕ ЖМИ ПРЫЖОК У СТЕНЫ И ЧЕРЕДУЙ СТОРОНЫ", new Color(0.55f, 0.95f, 1f), 0.031f, 0.25f);
            Kit.Sign(root, "WallhopTopSign", new Vector3(bx, deckTop + 2.6f, bz + wallLen * 0.5f + 0.4f), 180f, 7.0f, 1.0f, darkBg, "НАВЕРХ ↑ · ЧЕКПОИНТ 9 →", new Color(1f, 0.9f, 0.5f), 0.055f, 0.25f);
            Kit.PointLight(root, new Vector3(bx, by + 3.2f, bz - 2.8f), new Color(0.45f, 0.9f, 1f), 1.8f, 18f, "WallhopLightBase");
            Kit.PointLight(root, new Vector3(bx, deckTop + 2.4f, deckZ + 1.0f), new Color(1f, 0.85f, 0.5f), 1.8f, 20f, "WallhopLightTop");
            UltraVfx.Ambient(root, "FxWallhopBase", new Vector3(bx, by + 3.0f, bz - 1.0f), new Vector3(9f, 6f, 10f), new Color(0.4f, 0.9f, 1f), 22);
            UltraVfx.Ambient(root, "FxWallhopTop", new Vector3(bx, deckTop + 1.5f, deckZ + 0.5f), new Vector3(8f, 4f, 8f), new Color(0.6f, 0.85f, 1f), 18);
            return deck;
        }

        private static void Validate(List<PlatInfo> plats, int ch1Start, int ch2Start, int ch3Start, int ch4Start, int laserStart, int ch5Start, int ch6Start, int ch7Start, int ch8Start, int ch9Start,
            int ch10Start, int ch11Start, int ch12Start, int ch13Start, int ch14Start, int ch15Start, int ch16Start, int ch17Start,
            PlatInfo finish, int mazeWalls, int mazePath, int mazeBricks, int ledges)
        {
            int errors = 0;
            for (int i = 1; i < plats.Count; i++)
            {
                var a = plats[i - 1];
                var b = plats[i];
                if (b.skipJumpCheck)
                {
                    Plugin.Log.LogInfo($"[RobloxParkour] #{i:D2} {b.chapter}/{b.kind} {b.name} VERTICAL-SECTION x={b.x:F2} z={b.z:F2} top={b.top:F2} size={b.sx:F2}x{b.sz:F2} (jump check skipped)");
                    continue;
                }
                float dx = b.x - a.x;
                float dz = b.z - a.z;
                float dy = b.top - a.top;
                float rectGapZ = (b.z - b.sz * 0.5f) - (a.z + a.sz * 0.5f);
                bool bad = b.frac < 0.55f || b.frac > 0.88f || dy > 0.801f || dy < -0.8f || rectGapZ <= 0.05f;
                if (bad)
                {
                    errors++;
                    Plugin.Log.LogError($"[RobloxParkour] JUMP VALIDATION ERROR #{i} {b.name}: dx={dx:F2} dz={dz:F2} dy={dy:F2} gap={b.edgeGap:F2} frac={b.frac:F2} env={b.env:F2} zRectGap={rectGapZ:F2}");
                }
                Plugin.Log.LogInfo($"[RobloxParkour] #{i:D2} {b.chapter}/{b.kind} {b.name} x={b.x:F2} z={b.z:F2} top={b.top:F2} size={b.sx:F2}x{b.sz:F2} dx={dx:F2} dz={dz:F2} dy={dy:F2} gap={b.edgeGap:F2} frac={b.frac:F2}");
            }
            // pairwise XZ overlap check (maze walls are tracked separately; intentional vertical overlaps are skipped)
            int overlapSkipped = 0;
            for (int i = 0; i < plats.Count; i++)
            {
                var a = plats[i];
                for (int j = i + 1; j < plats.Count; j++)
                {
                    var b = plats[j];
                    if (a.verticalOverlap || b.verticalOverlap) { overlapSkipped++; continue; }
                    float ox = Mathf.Min(a.x + a.sx * 0.5f, b.x + b.sx * 0.5f) - Mathf.Max(a.x - a.sx * 0.5f, b.x - b.sx * 0.5f);
                    float oz = Mathf.Min(a.z + a.sz * 0.5f, b.z + b.sz * 0.5f) - Mathf.Max(a.z - a.sz * 0.5f, b.z - b.sz * 0.5f);
                    if (ox > 0.005f && oz > 0.005f)
                    {
                        errors++;
                        Plugin.Log.LogError($"[RobloxParkour] XZ OVERLAP {a.name} & {b.name}: ox={ox:F2} oz={oz:F2}");
                    }
                }
            }
            PaperCheckpoints(plats);
            int ch1 = ch2Start - ch1Start;
            int ch2 = ch3Start - ch2Start;
            int ch3 = ch4Start - ch3Start;
            int ch4 = laserStart - ch4Start;
            int laser = ch5Start - laserStart;
            int ch5 = ch6Start - ch5Start;
            int ch6 = ch7Start - ch6Start;
            int ch7 = ch8Start - ch7Start;
            int ch8 = ch9Start - ch8Start;
            int ch9 = ch10Start - ch9Start;
            int ch10 = ch11Start - ch10Start;
            int ch11 = ch12Start - ch11Start;
            int ch12 = ch13Start - ch12Start;
            int ch13 = ch14Start - ch13Start;
            int ch14 = ch15Start - ch14Start;
            int ch15 = ch16Start - ch15Start;
            int ch16 = ch17Start - ch16Start;
            int ch17 = plats.Count - ch17Start;
            int totalTargets = plats.Count - 1;
            int checkpoints = 0;
            for (int i = 0; i < plats.Count; i++) if (plats[i].checkpoint) checkpoints++;
            int jumpSections = totalTargets - checkpoints - 1; // exclude checkpoints and the finish platform
            Plugin.Log.LogInfo($"[RobloxParkour] VALIDATION DONE errors={errors} targets={totalTargets} jumpClimbSections={jumpSections} checkpoints={checkpoints} chapters=[ch1={ch1},ch2={ch2},ch3={ch3},ch4={ch4},laser={laser},ch5={ch5},ch6={ch6},ch7={ch7},ch8={ch8},ch9={ch9},ch10={ch10},ch11={ch11},ch12={ch12},ch13={ch13},ch14={ch14},ch15={ch15},ch16={ch16},ch17={ch17}] mazeWalls={mazeWalls}(trackedSeparately) mazePathMoves={mazePath} mazeKillbricks={mazeBricks} wallhopLedges={ledges} verticalOverlapsSkipped={overlapSkipped} finishZ={finish.z:F2} finishTop={finish.top:F2} fullPlats={plats.Count}");
        }

        private static void PaperCheckpoints(List<PlatInfo> plats)
        {
            // checkpoint triggers are built inside platform bounds; verify respawn/pad footprint fits
            for (int i = 0; i < plats.Count; i++)
            {
                var p = plats[i];
                if (!p.checkpoint) continue;
                if (p.sx < 5.2f || p.sz < 5.2f)
                    Plugin.Log.LogError($"[RobloxParkour] checkpoint platform too small for pad: {p.name} {p.sx:F2}x{p.sz:F2}");
            }
        }

        private static StageEnv RobloxEnv()
        {
            var env = StageEnv.Day("#2f7fe6", "#7ec2ff", "#d9efff", new Color(0.60f, 0.63f, 0.70f), 1.4f);
            env.fogStart = 90f;
            env.fogEnd = 620f;
            env.timeOfDay = 12f;
            return env;
        }
    }
}
