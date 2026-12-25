using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;

namespace UltraGen
{
    /// <summary>Tower of Hell: 32-floor neon tower with spiral, small and far platforms, scaling traps, falling platforms and checkpoints.</summary>
    public static class TowerOfHellStage
    {
        // Iteration 7: 32 floors (256 m), with small platforms, distant outer platforms,
        // height/distance-scaled difficulty and contact-triggered falling platforms.
        private const int Floors = 32;
        private const int StepsPerFloor = 16;
        private const float StepRise = 0.5f;
        private const float StepAngle = 21f;
        private const float StartAngle = -90f;
        private const float StepRadius = 9.0f;
        private const float LandingRadius = 8.4f;
        private const float StepSize = 2.4f;
        private const float LandingSize = 4.6f;
        private const float SpinnerSize = 4.8f;

        private static Vector3 Polar(float angleDeg, float radius, float y)
        {
            float a = angleDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius);
        }

        private static GameObject SolidDisc(Transform parent, string name, Vector3 center, float radius, float height, Material mat)
        {
            var go = Kit.Cylinder(parent, name, center, radius, height, mat, null, false);
            var mf = go.GetComponent<MeshFilter>();
            var mc = go.AddComponent<MeshCollider>();
            if (mf != null) mc.sharedMesh = mf.sharedMesh;
            mc.convex = false;
            go.layer = Kit.MapLayer; // TerrainMap layer so movement/ground checks see the deck
            return go;
        }

        private static void KillBrick(Transform root, string name, Vector3 topCenter, float size, Material mat, Material glow)
        {
            // visible red block is non-colliding; a trigger applies 2.5 HP damage + checkpoint warp
            Kit.Box(root, name, topCenter + Vector3.up * (size * 0.5f), new Vector3(size, size, size), mat, null, false);
            Kit.Box(root, name + "Glow", topCenter + Vector3.up * (size * 0.80f), new Vector3(size * 1.06f, size * 0.16f, size * 1.06f), glow, null, false);
            var trig = Kit.TriggerBox(root, name + "Trigger", topCenter + Vector3.up * (size * 0.65f), new Vector3(size + 0.3f, size + 0.6f, size + 0.3f));
            var kz = trig.AddComponent<UltraKillZone>();
            kz.damage = 0.025f;
            kz.message = "Киллбрик! −2.5 HP · возврат к чекпоинту";
        }

        public static StageResult Build(Transform root, RunPlan plan, int stageIndex, int seed)
        {
            var env = new StageEnv
            {
                ambient = new Color(0.42f, 0.34f, 0.62f),
                fog = true,
                fogExponential = false,
                fogColor = new Color(0.13f, 0.07f, 0.26f),
                fogStart = 45f,
                fogEnd = 340f,
                sunColor = new Color(0.7f, 0.55f, 0.95f),
                sunIntensity = 0.35f,
                sunEnabled = false,
                moonEnabled = false,
                skyTop = new Color(0.06f, 0.02f, 0.16f),
                skyMid = new Color(0.18f, 0.06f, 0.36f),
                skyBottom = new Color(0.36f, 0.12f, 0.48f),
                timeOfDay = 22f,
                solidBackground = true,
                backgroundColor = new Color(0.045f, 0.02f, 0.11f)
            };
            var res = new StageResult { env = env };

            var coreMat = Kit.Lit("toh_core", new Color(0.10f, 0.09f, 0.14f), Kit.TexMetalPlate(), 0.35f, 0.5f, null, new Vector2(4f, 16f));
            // Classic Tower of Hell look: bright studded/plastic coloured platforms on a dark neon shaft
            Color[] stepPalette =
            {
                new Color(0.93f, 0.24f, 0.62f), new Color(0.20f, 0.82f, 0.92f), new Color(0.97f, 0.84f, 0.22f),
                new Color(0.32f, 0.86f, 0.42f), new Color(0.98f, 0.54f, 0.18f), new Color(0.58f, 0.40f, 0.94f)
            };
            var stepMats = new Material[stepPalette.Length];
            for (int i = 0; i < stepPalette.Length; i++)
            {
                Color b = stepPalette[i];
                stepMats[i] = Kit.Lit("toh_step_c" + i, Color.white, Kit.TexStuds(b, Color.Lerp(b, Color.white, 0.32f), Color.Lerp(b, Color.black, 0.42f)), 0.28f, 0f, null, new Vector2(2f, 2f));
            }
            var landingMat = Kit.Lit("toh_landing", new Color(0.22f, 0.20f, 0.32f), Kit.TexMetalPlate(), 0.4f, 0.4f, null, new Vector2(3f, 3f));
            var blobMat = Kit.Emissive("toh_blink_step", new Color(1f, 0.35f, 0.75f), 1.4f);
            var farMat = Kit.Lit("toh_far_step", Color.white, Kit.TexChecker(new Color(0.98f, 0.78f, 0.18f), new Color(0.32f, 0.22f, 0.05f), 4), 0.3f, 0f, null, new Vector2(1.5f, 1.5f));
            var fallMat = Kit.Lit("toh_fall_step", Color.white, Kit.TexStuds(new Color(0.86f, 0.42f, 0.12f), new Color(1f, 0.68f, 0.3f), new Color(0.35f, 0.12f, 0.03f)), 0.25f, 0f, new Color(0.75f, 0.3f, 0.05f) * 0.8f);
            Material[] trims =
            {
                Kit.Emissive("toh_trim_cyan", new Color(0.2f, 0.9f, 1f), 2.2f),
                Kit.Emissive("toh_trim_magenta", new Color(1f, 0.25f, 0.85f), 2.2f),
                Kit.Emissive("toh_trim_yellow", new Color(1f, 0.85f, 0.2f), 2.0f),
                Kit.Emissive("toh_trim_green", new Color(0.25f, 1f, 0.55f), 2.0f)
            };
            var killMat = Kit.Emissive("toh_killbar", new Color(1f, 0.15f, 0.2f), 2.4f);
            var brickMat = Kit.Lit("toh_killbrick", new Color(0.72f, 0.05f, 0.06f), Kit.TexStuds(new Color(0.72f, 0.05f, 0.06f), new Color(1f, 0.28f, 0.22f), new Color(0.3f, 0.01f, 0.02f)), 0.2f, 0f, new Color(0.9f, 0.05f, 0.03f) * 1.5f);
            var brickGlow = Kit.Emissive("toh_killbrick_glow", new Color(1f, 0.15f, 0.1f), 2.6f);
            var signBg = Kit.Solid("toh_signbg", "#151029", 0.25f);

            // ---------- kill floor far below (solid catch top -5.0; kill zone top -2.0, well below start platform bottom -0.5) ----------
            Kit.Box(root, "AbyssFloor", new Vector3(0f, -5.5f, 0f), new Vector3(160f, 1f, 160f), Kit.Unlit("toh_abyss", new Color(0.02f, 0.01f, 0.05f), 0.5f), null, true);
            var killTrig = Kit.TriggerBox(root, "KillZone", new Vector3(0f, -3.0f, 0f), new Vector3(160f, 2.0f, 160f));
            var abyssKz = killTrig.AddComponent<UltraKillZone>();
            abyssKz.damage = 0.05f;
            abyssKz.message = "Падение в бездну! −5 HP · возврат к чекпоинту";

            // ---------- central core column (purely decorative, cannot be climbed or stood on) ----------
            const float towerH = Floors * StepsPerFloor * StepRise; // 128
            const float coreBottom = -1.8f;
            const float coreTop = towerH + 40.0f; // rises far above the top landing so nobody can reach its top
            float coreH = coreTop - coreBottom;
            float coreCenterY = (coreTop + coreBottom) * 0.5f;
            var coreGo = Kit.Box(root, "Core", new Vector3(0f, coreCenterY, 0f), new Vector3(5f, coreH, 5f), coreMat);
            // ungrabbable central column: layer 0 makes PEAK's climb raycasts ignore it entirely
            Kit.NoClimb(coreGo);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    var strip = Kit.Box(root, "CoreNeon", new Vector3(sx * 2.42f, coreCenterY, sz * 2.42f), new Vector3(0.26f, coreH, 0.26f), ((sx + sz) % 4 == 0) ? trims[0] : trims[1], null, false);
                    strip.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            // horizontal neon bands on the core (one per floor, colour shows progress)
            for (int k = 1; k <= Floors; k++)
            {
                float y = k * StepsPerFloor * StepRise - 3.2f;
                for (int s = 0; s < 4; s++)
                {
                    bool alongX = s < 2;
                    float sign = (s % 2 == 0) ? -1f : 1f;
                    Vector3 c = alongX ? new Vector3(0f, y, sign * 2.53f) : new Vector3(sign * 2.53f, y, 0f);
                    Vector3 sz = alongX ? new Vector3(5.1f, 0.16f, 0.12f) : new Vector3(0.12f, 0.16f, 5.1f);
                    Kit.Box(root, "CoreBand", c, sz, trims[k % trims.Length], null, false);
                }
            }
            // top of the column is capped with a non-colliding glowing beacon high above everything
            Kit.Cylinder(root, "CoreTopBeacon", new Vector3(0f, coreTop - 0.8f, 0f), 0.24f, 1.6f, trims[2], null, false);
            Kit.Sphere(root, "CoreTopOrb", new Vector3(0f, coreTop + 0.9f, 0f), 1.2f, Kit.Emissive("toh_top_orb", new Color(1f, 0.85f, 0.35f), 3.2f), null, false);

            // ---------- start platform ----------
            Vector3 startPos = Polar(StartAngle, LandingRadius, 0f);
            Kit.Box(root, "StartPlatform", new Vector3(startPos.x, -0.25f, startPos.z), new Vector3(5.6f, 0.5f, 5.6f), landingMat);
            Kit.Box(root, "StartTrim", new Vector3(startPos.x, 0.03f, startPos.z - 2.4f), new Vector3(4.8f, 0.07f, 0.22f), trims[3], null, false);
            Kit.Box(root, "StartPad", new Vector3(startPos.x, 0.02f, startPos.z), new Vector3(3.0f, 0.05f, 3.0f), Kit.Lit("toh_pad", Color.white, Kit.TexChecker(StageEnv.Hex("#2a2340"), StageEnv.Hex("#4b3f78"), 6), 0.2f, 0f, null, new Vector2(1.5f, 1.5f)), null, false);
            Kit.Cylinder(root, "StartPole", new Vector3(startPos.x - 2.5f, 2.2f, startPos.z), 0.08f, 4.4f, Kit.Solid("toh_pole", "#d9dbe6", 0.4f, 0.5f), null, false);
            Kit.Box(root, "StartFlag", new Vector3(startPos.x - 1.9f, 4.0f, startPos.z), new Vector3(1.2f, 0.75f, 0.06f), trims[2], null, false);
            Kit.Sign(root, "StartSign", new Vector3(startPos.x, 7.25f, startPos.z - 1.0f), 0f, 6.2f, 1.0f, signBg, "TOWER OF HELL", new Color(1f, 0.45f, 0.9f), 0.085f, 0.22f);
            Kit.Sign(root, "StartHint", new Vector3(startPos.x, 5.15f, startPos.z - 1.0f), 0f, 9.2f, 3.05f, signBg,
                "Поднимайся по неоновым платформам к костру на вершине!\nКиллбрик −2.5 HP · вертушка −10 HP · бездна −5 HP и чекпоинт\n32 этажа · дальние и маленькие платформы · обвалы под ногами\nНа середине (16-я площадка) — по 1 жареному яблоку на игрока\nЧем выше — тем сложнее: платформы уже, ловушек и обвалов больше",
                Color.white, 0.024f, 0.2f);
            Kit.PointLight(root, startPos + new Vector3(0f, 4f, 0f), new Color(0.45f, 0.85f, 1f), 1.8f, 22f, "StartLight");
            UltraVfx.Ambient(root, "FxTowerBase", startPos + Vector3.up * 3f, new Vector3(9f, 6f, 9f), new Color(0.55f, 0.35f, 1f), 18);

            // ---------- seeded procedural hazard layout (same seed on host & clients) ----------
            var rng = new System.Random(unchecked(seed ^ 0x544F48));
            float FloorProg(int k) => Floors > 1 ? k / (float)(Floors - 1) : 0f;
            float FloorBaseSize(int k) => Mathf.Lerp(StepSize, 1.85f, Mathf.Pow(FloorProg(k), 1.1f));
            float FloorSmallSize(int k) => Mathf.Lerp(1.95f, 1.60f, FloorProg(k));
            float FloorFarRadius(int k) => Mathf.Lerp(10.9f, 11.75f, FloorProg(k));
            float FloorFarSize(int k) => Mathf.Lerp(2.05f, 1.65f, FloorProg(k));
            const float FarAngleStep = 10.5f;

            bool[,] blink = new bool[Floors, StepsPerFloor + 1];
            bool[,] move = new bool[Floors, StepsPerFloor + 1];
            bool[,] moveSide = new bool[Floors, StepsPerFloor + 1];
            bool[,] far = new bool[Floors, StepsPerFloor + 1];
            bool[,] farComp = new bool[Floors, StepsPerFloor + 1];
            bool[,] small = new bool[Floors, StepsPerFloor + 1];
            bool[,] fall = new bool[Floors, StepsPerFloor + 1];
            float[,] stepAng = new float[Floors, StepsPerFloor + 1];
            float[,] stepRad = new float[Floors, StepsPerFloor + 1];
            int[] trapJ = new int[Floors];
            bool[] trapSpin = new bool[Floors];
            float[] trapSpinSpeed = new float[Floors];
            int totalBlinkCount = 0;
            const int MaxBlinkPlatforms = 4;
            for (int k = 0; k < Floors; k++)
            {
                float prog = FloorProg(k);
                trapJ[k] = 4 + rng.Next(0, 7); // 4..10, never the first/last steps
                trapSpin[k] = rng.Next(2) == 0;
                trapSpinSpeed[k] = (rng.Next(2) == 0 ? 1f : -1f) * (52f + rng.Next(0, 16)) * Mathf.Lerp(0.85f, 1.15f, prog);
                // Blinking zones: 1 block low, up to 3 blocks and shorter cycles higher up.
                int blinkBlocks = 1 + (prog > 0.5f ? 1 : 0) + (prog > 0.82f && rng.Next(2) == 0 ? 1 : 0);
                for (int b = 0; b < blinkBlocks; b++)
                {
                    if (rng.NextDouble() > 0.58 + 0.32 * prog) continue;
                    int start = 3 + rng.Next(0, Mathf.Max(1, StepsPerFloor - 8));
                    int len = 3 + rng.Next(0, 3);
                    for (int j = start; j < start + len && j < StepsPerFloor - 1; j++)
                    {
                        if (j < 3 || j == trapJ[k] || Mathf.Abs(j - trapJ[k]) <= 1) continue;
                        if (totalBlinkCount >= MaxBlinkPlatforms) break;
                        if (!blink[k, j]) { blink[k, j] = true; totalBlinkCount++; }
                    }
                }
                int moveCount = 1 + rng.Next(0, 3 + (prog > 0.5f ? 1 : 0) + (prog > 0.8f ? 1 : 0));
                int placedMove = 0, tries = 0;
                while (placedMove < moveCount && tries < 32)
                {
                    tries++;
                    int j = 2 + rng.Next(0, StepsPerFloor - 3); // 2..StepsPerFloor-2
                    if (blink[k, j] || j == trapJ[k] || j == trapJ[k] + 1 || move[k, j]) continue;
                    move[k, j] = true;
                    moveSide[k, j] = rng.NextDouble() < 0.34;
                    placedMove++;
                }
                for (int j = 1; j <= StepsPerFloor; j++) stepRad[k, j] = StepRadius;

                // Distant outer platforms (floor 4+): a far step + its re-aligned companion squeeze two
                // 10.5-deg transitions into one nominal step, keeping every jump inside the reach envelope.
                if (k >= 4)
                {
                    float farChance = 0.05f + 0.10f * prog;
                    int farSkip = -1;
                    for (int j = 3; j <= StepsPerFloor - 3; j++)
                    {
                        if (j <= farSkip) continue;
                        if (j == trapJ[k] || j + 1 == trapJ[k]) continue;
                        if (blink[k, j] || blink[k, j + 1] || move[k, j] || move[k, j + 1]) continue;
                        if (rng.NextDouble() > farChance) continue;
                        far[k, j] = true;
                        farComp[k, j + 1] = true;
                        stepRad[k, j] = FloorFarRadius(k);
                        farSkip = j + 1;
                    }
                }
                // Small platforms: more frequent and smaller as the tower rises.
                if (k >= 2)
                {
                    float smallChance = 0.08f + 0.30f * prog;
                    for (int j = 1; j < StepsPerFloor; j++)
                    {
                        if (j == trapJ[k] || far[k, j]) continue;
                        if (rng.NextDouble() < smallChance) small[k, j] = true;
                    }
                }
                // Contact/step-triggered falling platforms: none on floor 0, up to 5 per floor near the top.
                int fallTarget = k == 0 ? 0 : (k < 4 ? (rng.NextDouble() < 0.35 ? 1 : 0) : Mathf.Min(5, 1 + (k * 4) / Floors + rng.Next(0, 2)));
                var fallCand = new List<int>();
                for (int j = 3; j <= StepsPerFloor - 2; j++)
                {
                    if (blink[k, j] || move[k, j] || small[k, j] || far[k, j] || farComp[k, j]) continue;
                    if (Mathf.Abs(j - trapJ[k]) <= 1) continue;
                    fallCand.Add(j);
                }
                for (int f = 0; f < fallTarget && fallCand.Count > 0; f++)
                {
                    int pick = rng.Next(fallCand.Count);
                    int j = fallCand[pick];
                    fallCand.RemoveAt(pick);
                    fall[k, j] = true;
                }
            }
            // Consecutive runs of falling / blinking platforms (5+ in a row get fairer timings).
            int[,] fallRunLen = new int[Floors, StepsPerFloor + 1];
            int[,] blinkRunLen = new int[Floors, StepsPerFloor + 1];
            int fallChains5 = 0, blinkChains5 = 0, maxFallRun = 0, maxBlinkRun = 0;
            for (int k = 0; k < Floors; k++)
            {
                for (int j = 1; j < StepsPerFloor;)
                {
                    if (!fall[k, j]) { j++; continue; }
                    int s0 = j;
                    while (j < StepsPerFloor && fall[k, j]) j++;
                    int len = j - s0;
                    if (len > maxFallRun) maxFallRun = len;
                    if (len >= 5)
                    {
                        fallChains5++;
                        for (int m = s0; m < j; m++) fallRunLen[k, m] = len;
                    }
                }
                for (int j = 1; j < StepsPerFloor;)
                {
                    if (!blink[k, j]) { j++; continue; }
                    int s0 = j;
                    while (j < StepsPerFloor && blink[k, j]) j++;
                    int len = j - s0;
                    if (len > maxBlinkRun) maxBlinkRun = len;
                    if (len >= 5)
                    {
                        blinkChains5++;
                        for (int m = s0; m < j; m++) blinkRunLen[k, m] = len;
                    }
                }
            }
            int halfwayFloor = (Floors / 2) - 1; // k=15 -> landing 16 at y=128 (half of 256)
            int appleCount = Mathf.Clamp(plan != null ? plan.Players : 1, 1, 20);
            Vector3[] appleSpots = null;

            // Sequential spiral angles (a far excursion adds 10.5 + 10.5 deg instead of 21 + 21).
            for (int k = 0; k < Floors; k++)
            {
                for (int j = 1; j <= StepsPerFloor; j++)
                {
                    float prevAng;
                    if (j > 1) prevAng = stepAng[k, j - 1];
                    else if (k > 0) prevAng = stepAng[k - 1, StepsPerFloor];
                    else prevAng = StartAngle - StepAngle;
                    float delta = StepAngle;
                    if (j < StepsPerFloor && (far[k, j] || farComp[k, j])) delta = FarAngleStep;
                    stepAng[k, j] = prevAng + delta;
                }
            }
            int farCount = 0, smallCount = 0, fallCount = 0;
            for (int k = 0; k < Floors; k++)
                for (int j = 1; j <= StepsPerFloor; j++)
                {
                    if (far[k, j]) farCount++;
                    if (small[k, j]) smallCount++;
                    if (fall[k, j]) fallCount++;
                }
            // Extra static killbricks: count grows with height; never on special/far/small/falling/trap steps.
            var extraBrickIdx = new List<int>();
            int brickTries = 0;
            int extraBrickTarget = 5 + 11 + rng.Next(0, 4);
            while (extraBrickIdx.Count < extraBrickTarget && brickTries < 500)
            {
                brickTries++;
                int k = rng.Next(0, Floors);
                int j = 2 + rng.Next(0, StepsPerFloor - 3);
                if (j >= StepsPerFloor - 1 || blink[k, j] || move[k, j] || small[k, j] || far[k, j] || farComp[k, j] || fall[k, j] || Mathf.Abs(j - trapJ[k]) <= 1) continue;
                int idx = k * StepsPerFloor + j;
                if (extraBrickIdx.Contains(idx)) continue;
                extraBrickIdx.Add(idx);
            }
            // Seeded landing-corner killbricks: more on the upper checkpoints.
            var landingBricks = new List<int>();
            int landingBrickTarget = 3 + 5 + rng.Next(0, 3);
            int lbTries = 0;
            while (landingBricks.Count < landingBrickTarget && lbTries < 120)
            {
                lbTries++;
                int k = 1 + rng.Next(0, Mathf.Max(1, Floors - 2));
                if (landingBricks.Contains(k)) continue;
                landingBricks.Add(k);
            }

            // ---------- main spiral ----------
            Vector3 campfire = Vector3.zero;
            Vector3 topLanding = Vector3.zero;
            for (int k = 0; k < Floors; k++)
            {
                float baseY = k * StepsPerFloor * StepRise;
                for (int j = 1; j <= StepsPerFloor; j++)
                {
                    int idx = k * StepsPerFloor + j;
                    float ang = stepAng[k, j];
                    float yTop = baseY + j * StepRise;
                    // landing at the end of each floor
                    if (j == StepsPerFloor)
                    {
                        Vector3 lp = Polar(ang, LandingRadius, 0f);
                        float ly = (k + 1) * StepsPerFloor * StepRise;
                        Kit.Box(root, "Landing" + (k + 1), new Vector3(lp.x, ly - 0.25f, lp.z), new Vector3(LandingSize, 0.5f, LandingSize), landingMat);
                        Vector3 outDir = new Vector3(lp.x, 0f, lp.z).normalized;
                        Quaternion lr = Quaternion.LookRotation(outDir, Vector3.up);
                        if (k == halfwayFloor)
                        {
                            // Halfway food: one cooked red apple per player, spawned by the runtime on stage start.
                            appleSpots = new Vector3[appleCount];
                            for (int a = 0; a < appleCount; a++)
                            {
                                float ring = a == 0 ? 0f : 0.62f + 0.24f * ((a - 1) / 6);
                                float foodAng = a == 0 ? 0f : (((a - 1) % 6) * 60f + ((a - 1) / 6) * 30f) * Mathf.Deg2Rad;
                                appleSpots[a] = new Vector3(lp.x + Mathf.Cos(foodAng) * ring, ly + 0.34f, lp.z + Mathf.Sin(foodAng) * ring);
                            }
                            Kit.Cylinder(root, "HalfwayTray", new Vector3(lp.x, ly + 0.04f, lp.z), 1.55f, 0.05f, Kit.Lit("toh_tray", Color.white, Kit.TexChecker(StageEnv.Hex("#f3e8c8"), StageEnv.Hex("#c9a96a"), 10), 0.2f), null, false);
                            Kit.Sign(root, "HalfwayFoodSign", new Vector3(lp.x, ly + 3.05f, lp.z) - outDir * 2.0f, Mathf.Atan2(-outDir.x, -outDir.z) * Mathf.Rad2Deg, 4.6f, 0.85f,
                                Kit.Solid("toh_foodsign_bg", "#2a1608", 0.2f), "СЕРЕДИНА · ЕДА: 1 ЖАР. ЯБЛОКО НА ИГРОКА", new Color(1f, 0.82f, 0.42f), 0.042f, 0.14f);
                        }
                        Kit.Box(root, "LandingTrim" + (k + 1), new Vector3(lp.x, ly + 0.03f, lp.z) + outDir * 1.8f, new Vector3(3.4f, 0.08f, 0.22f), trims[(k + 1) % trims.Length], lr, false);
                        // thin coloured progress strip across the landing
                        Kit.Box(root, "LandingGlow" + (k + 1), new Vector3(lp.x, ly + 0.04f, lp.z), new Vector3(3.0f, 0.05f, 0.16f), trims[(k + 2) % trims.Length], lr, false);
                        if (k < Floors - 1)
                        {
                            // checkpoint on landings 1..Floors-1
                            var trig = Kit.TriggerBox(root, "Checkpoint" + (k + 1), new Vector3(lp.x, ly + 1.35f, lp.z), new Vector3(4.2f, 2.7f, 4.2f));
                            var cp = trig.AddComponent<UltraCheckpoint>();
                            cp.respawnPoint = new Vector3(lp.x, ly + 0.18f, lp.z);
                            float nextAng = stepAng[k + 1, 1];
                            Vector3 nextDir = Polar(nextAng, StepRadius, 0f) - new Vector3(lp.x, 0f, lp.z);
                            cp.yaw = Mathf.Atan2(nextDir.x, nextDir.z) * Mathf.Rad2Deg;
                            cp.label = "Чекпоинт " + (k + 1) + "/" + (Floors - 1);
                            var padMat = Kit.Emissive("toh_cppad", new Color(0.2f, 1f, 0.55f), 0.8f);
                            Kit.Cylinder(root, "CpPad", new Vector3(lp.x, ly + 0.03f, lp.z), 1.1f, 0.05f, padMat, null, false);
                            Kit.Cylinder(root, "CpPole", new Vector3(lp.x, ly + 1.8f, lp.z) + Vector3.Cross(Vector3.up, outDir) * 1.85f, 0.07f, 3.6f, Kit.Solid("toh_pole2", "#e6e9ef", 0.4f, 0.5f), null, false);
                            Kit.Box(root, "CpFlag", new Vector3(lp.x, ly + 3.2f, lp.z) + Vector3.Cross(Vector3.up, outDir) * 1.85f + outDir * 0.5f, new Vector3(0.06f, 0.65f, 0.95f), trims[3], lr, false);
                            Kit.PointLight(root, new Vector3(lp.x, ly + 3.2f, lp.z), (k % 2 == 0) ? new Color(0.4f, 0.9f, 1f) : new Color(1f, 0.4f, 0.9f), 1.6f, 18f, "LandingLight");
                            // support truss from the central shaft to the landing
                            Vector3 trussMid = new Vector3(lp.x * 0.62f, ly - 0.45f, lp.z * 0.62f);
                            Kit.Box(root, "LandingTruss", trussMid, new Vector3(1.1f, 0.22f, Mathf.Max(4.2f, new Vector2(lp.x, lp.z).magnitude - 2.5f)), coreMat, lr, false);
                        }
                        else
                        {
                            // top landing with campfire + top checkpoint so column falls are not a full reset
                            Kit.Cylinder(root, "TopPad", new Vector3(lp.x, ly + 0.03f, lp.z), 1.4f, 0.05f, Kit.Lit("toh_top_pad", Color.white, Kit.TexSpawnDecal(), 0.3f), null, false);
                            Kit.PointLight(root, new Vector3(lp.x, ly + 3.4f, lp.z), new Color(1f, 0.85f, 0.55f), 1.9f, 22f, "TopLight");
                            campfire = new Vector3(lp.x, ly + 0.03f, lp.z);
                            topLanding = new Vector3(lp.x, ly, lp.z);
                            var topTrig = Kit.TriggerBox(root, "CheckpointTop", new Vector3(lp.x, ly + 1.35f, lp.z), new Vector3(4.2f, 2.7f, 4.2f));
                            var topCp = topTrig.AddComponent<UltraCheckpoint>();
                            topCp.respawnPoint = new Vector3(lp.x, ly + 0.18f, lp.z);
                            topCp.yaw = Mathf.Atan2(-lp.x, -lp.z) * Mathf.Rad2Deg;
                            topCp.label = "Вершина башни";
                            UltraVfx.Ambient(root, "FxTopLanding", new Vector3(lp.x, ly + 2.0f, lp.z), new Vector3(7f, 4f, 7f), new Color(1f, 0.65f, 0.25f), 18);
                        }
                        continue;
                    }

                    // seeded per-floor trap: spinning trap landing or bobbing trap step
                    bool spinnerTrap = (j == trapJ[k]) && trapSpin[k];
                    bool blinkerZone = (j == trapJ[k]) && !trapSpin[k];
                    bool isFar = far[k, j];
                    bool isSmall = small[k, j];
                    bool isFall = fall[k, j];
                    Vector3 sp = Polar(ang, spinnerTrap ? LandingRadius : stepRad[k, j], 0f);
                    Vector3 outDir2 = new Vector3(sp.x, 0f, sp.z).normalized;
                    Quaternion rot = Quaternion.LookRotation(outDir2, Vector3.up);
                    float size = spinnerTrap ? SpinnerSize : (isFar ? FloorFarSize(k) : (isSmall ? FloorSmallSize(k) : FloorBaseSize(k)));
                    bool blinking = blink[k, j];
                    bool moving = !blinking && move[k, j];
                    Material mat = blinking ? blobMat : (isFall ? fallMat : (isFar ? farMat : stepMats[rng.Next(stepMats.Length)]));
                    var stepGo = Kit.Box(root, "Step" + idx, new Vector3(sp.x, yTop - 0.18f, sp.z), new Vector3(size, 0.36f, size), mat, rot, true);
                    if (isFall)
                    {
                        // step/contact-triggered crumbling platform: shakes, drops away and respawns
                        var fp = stepGo.AddComponent<UltraFallingPlatform>();
                        // Larger platforms get a longer grace period before crumbling (long steps stay traversable).
                        // Chains of 5+ falling platforms in a row get a large extra grace period.
                        int frun = fallRunLen[k, j];
                        float chainBonus = frun >= 5 ? 0.55f + 0.14f * Mathf.Min(6, frun - 5) : 0f;
                        fp.preFallDelay = 0.34f + 0.18f * Mathf.Max(0f, size - 1.8f) + chainBonus;
                        fp.respawnDelay = 2.6f;
                        fp.fallDistance = 14f;
                    }
                    if (!spinnerTrap)
                    {
                        // parented to step (so it blinks/moves with it); compensate for the step's scale (size, 0.36, size)
                        var trim = Kit.Box(stepGo.transform, "Trim", new Vector3(sp.x, yTop + 0.03f, sp.z) + outDir2 * (size * 0.5f - 0.14f), new Vector3(1f, 0.07f / 0.36f, 0.22f / size), trims[idx % trims.Length], rot, false);
                        trim.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }
                    if (spinnerTrap)
                    {
                        // Floors 1..16 (k=0..15): jumpable low spinner.
                        // Floors 17..32 (k=16..31): tall unjumpable spinner (must wait/dodge).
                        bool tallSpinner = (k + 1) >= 17;
                        float hubOffsetY = tallSpinner ? 0.70f : 0.28f;
                        float hubH = 0.34f;
                        float barH = tallSpinner ? 0.34f : 0.16f;
                        float tipH = tallSpinner ? 0.42f : 0.24f;
                        float trigH = tallSpinner ? 0.70f : 0.22f;
                        var hub = new GameObject("SpinnerPivot_" + idx);
                        hub.transform.SetParent(root, false);
                        hub.transform.position = new Vector3(sp.x, yTop + hubOffsetY, sp.z);
                        var spin = hub.AddComponent<UltraSpinner>();
                        spin.axis = Vector3.up;
                        spin.degreesPerSecond = trapSpinSpeed[k];
                        Kit.Cylinder(hub.transform, "Hub", hub.transform.position, 0.30f, hubH, Kit.Solid("toh_hub", "#e8e8f0", 0.4f, 0.5f), null, false);
                        Kit.Box(hub.transform, "Bar", hub.transform.position, new Vector3(4.6f, barH, 0.24f), killMat, null, false);
                        Kit.Box(hub.transform, "BarTipA", hub.transform.position + new Vector3(2.25f, 0f, 0f), new Vector3(0.34f, tipH, 0.34f), trims[2], null, false);
                        Kit.Box(hub.transform, "BarTipB", hub.transform.position - new Vector3(2.25f, 0f, 0f), new Vector3(0.34f, tipH, 0.34f), trims[2], null, false);
                        var st = Kit.TriggerBox(hub.transform, "BarTrigger", hub.transform.position, new Vector3(4.4f, trigH, 0.32f));
                        var sz = st.AddComponent<UltraKillZone>();
                        sz.damage = tallSpinner ? 0.10f : 0.05f;
                        sz.message = tallSpinner ? "Вертушка! −10 HP · возврат к чекпоинту" : "Вертушка! −5 HP · возврат к чекпоинту";
                        // decorative corner lights on trap platform (platform-local corners at radius 3.1)
                        for (int c = 0; c < 4; c++)
                        {
                            float ca = (45f + c * 90f) * Mathf.Deg2Rad;
                            Vector3 corner = new Vector3(sp.x, yTop + 0.04f, sp.z) + rot * new Vector3(Mathf.Cos(ca) * 3.1f, 0f, Mathf.Sin(ca) * 3.1f);
                            Kit.Box(root, "TrapCorner", corner, new Vector3(0.24f, 0.14f, 0.24f), trims[(k + c) % trims.Length], null, false);
                        }
                        Kit.PointLight(root, new Vector3(sp.x, yTop + 2.8f, sp.z), new Color(1f, 0.3f, 0.35f), 1.3f, 13f, "TrapLight");
                        // killbricks in two opposite platform-local corners (outside the bar sweep, inside the platform bounds)
                        float diag = rng.Next(2) == 0 ? 1f : -1f;
                        Vector3 brickA = new Vector3(sp.x, yTop, sp.z) + rot * new Vector3(1.55f * diag, 0f, 1.55f * diag);
                        Vector3 brickB = new Vector3(sp.x, yTop, sp.z) + rot * new Vector3(-1.55f * diag, 0f, -1.55f * diag);
                        KillBrick(root, "SpinnerBrickA" + idx, brickA, 0.72f, brickMat, brickGlow);
                        KillBrick(root, "SpinnerBrickB" + idx, brickB, 0.72f, brickMat, brickGlow);
                    }
                    if (blinking)
                    {
                        // host the blinker on a separate object so deactivating the platform
                        // does not stop the timer that turns it back on
                        var blinkHost = new GameObject("Blinker_" + idx);
                        blinkHost.transform.SetParent(root, false);
                        blinkHost.transform.position = stepGo.transform.position;
                        var bl = blinkHost.AddComponent<UltraBlinker>();
                        bl.targets = new[] { stepGo };
                        int brun = blinkRunLen[k, j];
                        // Chains of 5+ blinking platforms stay visible longer and dark for less time.
                        bl.onTime = 2.2f + (brun >= 5 ? 0.6f + 0.12f * Mathf.Min(6, brun - 5) : 0f);
                        bl.offTime = brun >= 5 ? Mathf.Max(1.0f, 1.9f - 0.15f * Mathf.Min(4, brun - 5)) : 1.9f;
                        bl.startOn = true;
                        bl.offset = idx * 0.37f;
                    }
                    if (blinkerZone)
                    {
                        // vertical bobbing step on odd floors (moderate amplitude for fairness)
                        var osc0 = stepGo.AddComponent<UltraOscillator>();
                        osc0.amplitude = new Vector3(0f, 0.55f, 0f);
                        osc0.speed = 1.15f;
                        osc0.worldSpace = true;
                        osc0.center = new Vector3(sp.x, yTop - 0.18f, sp.z);
                    }
                    if (moving)
                    {
                        // seeded variety: tangential slide or vertical elevator, amount scales with floor
                        var osc = stepGo.AddComponent<UltraOscillator>();
                        if (moveSide[k, j])
                        {
                            osc.amplitude = (rot * Vector3.right) * (0.55f + 0.11f * (k % 3));
                            osc.speed = 1.02f + 0.07f * (k % 3);
                        }
                        else
                        {
                            osc.amplitude = new Vector3(0f, 0.44f + 0.05f * (k % 3), 0f);
                            osc.speed = 0.95f + 0.08f * (k % 4);
                        }
                        osc.phase = idx * 0.7f;
                        osc.worldSpace = true;
                        osc.center = new Vector3(sp.x, yTop - 0.18f, sp.z);
                    }
                }
            }

            // ---------- seeded extra killbricks on static steps and landing corners ----------
            for (int bi = 0; bi < extraBrickIdx.Count; bi++)
            {
                int idx = extraBrickIdx[bi];
                int k = idx / StepsPerFloor, j = idx % StepsPerFloor;
                float ang = stepAng[k, j];
                float yTop = k * StepsPerFloor * StepRise + j * StepRise;
                Vector3 sp = Polar(ang, StepRadius, 0f);
                Vector3 outDir = new Vector3(sp.x, 0f, sp.z).normalized;
                float baseSz = FloorBaseSize(k);
                Vector3 p = sp + outDir * (baseSz * 0.5f - 0.56f);
                KillBrick(root, "StepBrick" + idx, new Vector3(p.x, yTop, p.z), 0.56f, brickMat, brickGlow);
            }
            for (int bi = 0; bi < landingBricks.Count; bi++)
            {
                int k = landingBricks[bi];
                float ly = (k + 1) * StepsPerFloor * StepRise;
                float ang = stepAng[k, StepsPerFloor];
                Vector3 lp = Polar(ang, LandingRadius, 0f);
                float ox = (rng.Next(2) == 0 ? 1f : -1f) * 1.4f;
                float oz = (rng.Next(2) == 0 ? 1f : -1f) * 1.4f;
                KillBrick(root, "LandingBrick" + k, new Vector3(lp.x + ox, ly, lp.z + oz), 0.6f, brickMat, brickGlow);
            }

            // vertical light columns around the tower for atmosphere
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = Polar(i * 90f + 45f, 15.5f, 0f);
                Kit.Cylinder(root, "PillarGlow", new Vector3(p.x, towerH * 0.5f + 3f, p.z), 0.22f, towerH + 14f, (i % 2 == 0) ? trims[0] : trims[1], null, false).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            UltraVfx.Ambient(root, "FxTowerMid", new Vector3(0f, towerH * 0.5f, 0f), new Vector3(24f, towerH * 0.7f, 24f), new Color(0.45f, 0.65f, 1f), 30);

            res.spawnPoint = new Vector3(startPos.x, 0.15f, startPos.z);
            res.spawnYaw = 0f;
            res.checkpointPoint = res.spawnPoint;
            res.checkpointYaw = 0f;
            res.campfirePoint = campfire;
            res.fallLimitY = -2.2f;
            res.fallDamage = 0.05f;
            res.maxLegalY = towerH + 28f; // 284: above the 32-floor top landing, below outer airspace (anti-cheat ceiling)
            var rtGo = new GameObject("TowerOfHellRuntime");
            rtGo.transform.SetParent(root, false);
            var rt = rtGo.AddComponent<TowerOfHellRuntime>();
            rt.appleSpots = appleSpots ?? new Vector3[0];
            rt.appleCount = appleCount;
            rt.halfwayFloor = halfwayFloor;
            res.runtime = rt;
            Plugin.Log.LogInfo($"[TowerOfHell] floors={Floors} stepsPerFloor={StepsPerFloor} rise={StepRise} towerH={towerH} stepSize={StepSize}->{FloorBaseSize(Floors - 1):0.00} small={FloorSmallSize(0):0.00}->{FloorSmallSize(Floors - 1):0.00} farRadius={FloorFarRadius(0):0.0}->{FloorFarRadius(Floors - 1):0.00} farSize={FloorFarSize(0):0.00}->{FloorFarSize(Floors - 1):0.00} landing={LandingSize} spinner={SpinnerSize} coreTop={coreTop} topLanding={topLanding} campfire={campfire} killZoneTop=-2 abyssTop=-5 fallLimit=-2.2 fallDamage=0.05(5HP) checkpointRespawnY=+0.18 blinkers=on2.2/off1.9 spinnerDmg=0.10 killbrickDmg=0.05 fallingPlatforms={fallCount}(preFall=0.34..0.88+chainBonus,respawn=2.6) farPlatforms={farCount} smallPlatforms={smallCount} column=slide-only extraBricks={extraBrickIdx.Count} landingBricks={landingBricks.Count} chains(fall>=5:{fallChains5},max={maxFallRun};blink>=5:{blinkChains5},max={maxBlinkRun}) halfway(food:landing{halfwayFloor + 1},y={(halfwayFloor + 1) * StepsPerFloor * StepRise},applesPerPlayer=1,players={appleCount}) seed={seed}");
            return res;
        }
    }
}

namespace UltraGen
{
    /// <summary>Tower of Hell runtime: host spawns one cooked red apple per player at the halfway landing.</summary>
    public class TowerOfHellRuntime : UltraStageRuntime
    {
        public Vector3[] appleSpots = new Vector3[0];
        public int appleCount;
        public int halfwayFloor;
        private bool _spawned;
        private float _lastFallResetAt = -10f;
        private const float FallBelowCheckpoint = 4.5f;
        private const float FallDamageAmount = 0.05f;
        private const float FallCooldown = 0.75f;

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            _lastFallResetAt = -10f;
            SpawnApples();
        }

        public override void OnControllerUpdate()
        {
            if (!IsCurrent || controller == null) return;
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead) return;
            if (Time.time - _lastFallResetAt < FallCooldown) return;
            float cpY = controller.CheckpointPos.y;
            float y = c.Center.y;
            if (y < cpY - FallBelowCheckpoint)
            {
                _lastFallResetAt = Time.time;
                int actor = 0;
                try { actor = PhotonNetwork.LocalPlayer != null ? PhotonNetwork.LocalPlayer.ActorNumber : 0; } catch { }
                if (actor > 0) controller.GraceActor(actor, 3.0f);
                controller.DamageLocalCharacter(c, FallDamageAmount, "Падение! −5 HP");
                controller.WarpLocalToCheckpoint(null);
                Plugin.Log?.LogInfo($"[TowerOfHell] fall reset: y={y:0.00} cpY={cpY:0.00} delta={(y - cpY):0.00}");
            }
        }

        private void SpawnApples()
        {
            if (_spawned) return;
            _spawned = true;
            if (appleSpots == null || appleCount <= 0) return;
            try
            {
                bool inRealRoom = false;
                try { inRealRoom = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode; } catch { inRealRoom = false; }
                if (inRealRoom && !PhotonNetwork.IsMasterClient) return;
                int n = Mathf.Min(appleCount, appleSpots.Length);
                for (int i = 0; i < n; i++)
                    LootSpawner.SpawnCookedApple(appleSpots[i], Quaternion.Euler(0f, i * 37f, 0f));
            }
            catch (System.Exception e) { Plugin.Log?.LogWarning("[TowerOfHell] apples: " + e.Message); }
        }
    }
}
