using System.Collections.Generic;
using UnityEngine;

namespace UltraGen
{
    public static class LongRoadStage
    {
        // Per-kind multipliers on the lane's base speed damage and knockback.
        // Indexed by (int)VehicleKind: Car, SportsCar, Van, Bus, Truck, Motorcycle.
        private static readonly float[] KindDamageMult = { 1.00f, 1.18f, 1.15f, 1.35f, 1.28f, 0.78f };
        private static readonly float[] KindKnockbackMult = { 1.00f, 1.08f, 1.15f, 1.45f, 1.30f, 0.78f };
        private static readonly string[] KindHitLabels =
        {
            "Машина сбила! −", "Спорткар сбил! −", "Фургон сбил! −",
            "Автобус сбил! −", "Грузовик сбил! −", "Мотоцикл сбил! −"
        };

        private static float R(System.Random rng, float a, float b)
        {
            return a + (float)rng.NextDouble() * (b - a);
        }

        private static VehicleKind PickVehicleKind(System.Random rng)
        {
            // 30% car, 18% sports car, 16% van, 10% bus, 16% truck, 10% motorcycle
            int roll = rng.Next(100);
            if (roll < 30) return VehicleKind.Car;
            if (roll < 48) return VehicleKind.SportsCar;
            if (roll < 64) return VehicleKind.Van;
            if (roll < 74) return VehicleKind.Bus;
            if (roll < 90) return VehicleKind.Truck;
            return VehicleKind.Motorcycle;
        }

        private static Material Grass(float baseLen)
        {
            // Keep roughly square grass tiles regardless of the 3x road length.
            float tileY = Mathf.Max(8f, baseLen / 4f);
            return Kit.Lit("road_grass", Color.white, Kit.TexGrassProc(), 0.05f, 0f, null, new Vector2(10f, tileY));
        }

        private static Material Asphalt()
        {
            return Kit.Lit("road_asphalt", Color.white, Kit.TexAsphalt(), 0.12f, 0.05f, null, new Vector2(12f, 2f));
        }

        private static void AddInvisibleWall(Transform root, string name, Vector3 center, Vector3 size, Material invisible)
        {
            var go = Kit.Box(root, name, center, size, invisible, null, true);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.enabled = false;
            // Same anti-climb surface as the Tower of Hell core: only slides down, cannot be scaled.
            Kit.NoClimb(go);
        }

        public static StageResult Build(Transform root, RunPlan plan, int stageIndex)
        {
            int seed = (int)(PlanGenerator.DeriveSeed(plan.Seed, stageIndex) & 0x7fffffff);
            var rng = new System.Random(seed + 17);
            var res = new StageResult();
            var env = StageEnv.Day("#2f7fd8", "#86c3ff", "#e4f3ff", new Color(0.62f, 0.65f, 0.70f), 1.35f);
            env.fogStart = 115f;
            env.fogEnd = 720f;
            res.env = env;

            const int lanes = 72;
            const float laneZ0 = 9f;
            const float laneDepth = 4.3f;
            const float gapNormal = 1.2f;
            const float gapWide = 4.4f;
            const float roadW = 58f;
            const float carRange = 26.8f; // traffic reaches the outer shoulders; longest bus front stays inside the hedge line
            const float carScale = 0.68f;
            const float roadTopY = 0.05f;
            const float wallX = roadW * 0.5f - 0.6f; // 28.4, just beyond the vehicle sweep so no safe side strip remains
            const float wallH = 40f;
            const float wallCenterY = 19f; // -1 .. 39, no reachable top

            // Sequential lane layout: normal 1.2 m gaps, wider 4.4 m grass medians every 4 lanes.
            float[] laneZ = new float[lanes];
            float[] laneDy = new float[lanes];
            float zcursor = laneZ0;
            for (int i = 0; i < lanes; i++)
            {
                laneZ[i] = zcursor;
                // We are crossing the lanes in direction +Z: first vehicle in lane i drives along X.
                bool wideAfter = (i % 4 == 3) && i < lanes - 1;
                laneDy[i] = wideAfter ? gapWide : gapNormal;
                zcursor += laneDepth + laneDy[i];
            }
            float zEnd = laneZ[lanes - 1] + laneDepth * 0.5f + 8f;
            float finZ = zEnd + 1.8f;
            float groundMaxZ = finZ + 7.5f;
            float groundMinZ = -18f;
            float baseLen = groundMaxZ - groundMinZ;
            float baseCz = (groundMinZ + groundMaxZ) * 0.5f;
            // Mid checkpoints sit on wide medians after lanes 23 and 47 (24 lanes per segment).
            float cp1Z = (laneZ[23] + laneZ[24]) * 0.5f;
            float cp2Z = (laneZ[47] + laneZ[48]) * 0.5f;

            // ---------- shared cached materials ----------
            var grass = Grass(baseLen);
            var asphalt = Asphalt();
            var curbMat = Kit.Solid("road_curb", "#b9b4a6", 0.1f);
            var dashMat = Kit.Solid("road_dash", "#f4f1e2", 0.05f);
            var trunk = Kit.Solid("road_trunk", "#6b4a2c", 0.05f);
            var leaf1 = Kit.Solid("road_leaf1", "#2f6d2b", 0.05f);
            var leaf2 = Kit.Solid("road_leaf2", "#3f8a37", 0.05f);
            var hedgeMat = Kit.Solid("road_hedge", "#2c5c27", 0.05f);
            var postMat = Kit.Solid("road_post", "#6b5437", 0.1f);
            var startBgMat = Kit.Solid("road_sign_bg", "#1b2b4a", 0.2f);
            var padMat = Kit.Lit("road_pad", Color.white, Kit.TexChecker(StageEnv.Hex("#e9e2cf"), StageEnv.Hex("#c9bfa4"), 8), 0.1f, 0f, null, new Vector2(2f, 2f));
            var poleMat = Kit.Solid("road_pole", "#e6e9ef", 0.4f, 0.4f);
            var cpFlagMat = Kit.Emissive("road_cpflag", "#3ad17a", 1.2f);
            var cpSignBgMat = Kit.Solid("road_cpsign_bg", "#102a1c", 0.2f);
            var finPostMat = Kit.Solid("road_post2", "#e6e9ef", 0.3f, 0.3f);
            var finBannerMat = Kit.Emissive("road_finbanner", "#ffd447", 0.9f);
            var finishPadMat = Kit.Lit("road_finishpad", Color.white, Kit.TexChecker(StageEnv.Hex("#2c6fd6"), StageEnv.Hex("#e8eefc"), 8), 0.2f, 0f, null, new Vector2(3f, 3f));
            var invisibleMat = Kit.Unlit("invisible", new Color(0f, 0f, 0f, 0f), 0f);
            var speedLineMat = Kit.Unlit("road_speedline", new Color(0.75f, 0.92f, 1f), 1.4f);
            var speedLineWarm = Kit.Unlit("road_speedline_warm", new Color(1f, 0.84f, 0.42f), 1.4f);

            var carColors = new[]
            {
                new Color(0.86f, 0.16f, 0.16f), new Color(0.16f, 0.4f, 0.85f), new Color(0.95f, 0.78f, 0.15f),
                new Color(0.92f, 0.92f, 0.94f), new Color(0.15f, 0.62f, 0.35f), new Color(0.2f, 0.22f, 0.25f),
                new Color(0.9f, 0.45f, 0.1f), new Color(0.55f, 0.3f, 0.75f), new Color(0.12f, 0.62f, 0.62f),
                new Color(0.68f, 0.72f, 0.76f), new Color(0.68f, 0.10f, 0.22f), new Color(0.88f, 0.84f, 0.68f)
            };

            // ---------- ground (grass top y = 0, asphalt slabs sit on top at y = 0.05) ----------
            // Wide enough to carry the side hedges and the tree line beyond them.
            Kit.Box(root, "Ground", new Vector3(0f, -0.5f, baseCz), new Vector3(roadW + 12f, 1f, baseLen), grass);

            // ---------- start area (decorative pieces are non-colliding) ----------
            Kit.Box(root, "StartTextBacking", new Vector3(0f, 5.3f, 1.4f), new Vector3(16.5f, 3.2f, 0.5f), startBgMat, null, false);
            Kit.Text(root, "StartTitle", "ДЛИННАЯ ДОРОГА", new Vector3(0f, 6.15f, 1.1f), Quaternion.identity, 0.11f, Color.white, 64);
            string startHint =
                "3× длина (72 ряда, 4 машины в ряду: авто, спорткары, фургоны, автобусы, грузовики, мотоциклы).\n" +
                "2 чекпоинта (на каждом бинт), финиш у костра. Барьеры по краям не перепрыгнуть, транспорт несётся до самых краёв. Скорость 5–17 м/с, урон 17–90 HP.\n" +
                "Машины появляются в случайное время и едут с разной скоростью; у грузовиков 33% шанс выбить 1–2 бинта. Иногда случаются аварии!";
            Kit.Text(root, "StartHint", startHint, new Vector3(0f, 4.82f, 1.1f), Quaternion.identity, 0.034f, new Color(1f, 0.93f, 0.6f), 64);
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(root, "SignPost", new Vector3(s * 6.6f, 2.7f, 1.6f), new Vector3(0.35f, 5.4f, 0.35f), postMat, null, false);
            // spawn pad
            Kit.Cylinder(root, "StartPad", new Vector3(0f, 0.02f, -2f), 2.6f, 0.06f, padMat, null, false);

            // ---------- tall invisible side walls + visible hedge and tree lines behind them ----------
            for (int s = -1; s <= 1; s += 2)
            {
                AddInvisibleWall(root, "SideWall", new Vector3(s * wallX, wallCenterY, baseCz), new Vector3(0.5f, wallH, baseLen + 2f), invisibleMat);
                Kit.Box(root, "SideHedge", new Vector3(s * (roadW * 0.5f + 1.7f), 1.8f, baseCz), new Vector3(1.8f, 3.6f, baseLen), hedgeMat, null, false);
                const int treesPerSide = 84;
                for (int t = 0; t < treesPerSide; t++)
                {
                    float z = groundMinZ + 3f + t * (baseLen - 6f) / (treesPerSide - 1f) + ((float)rng.NextDouble() - 0.5f) * 2.6f;
                    float tx = s * (roadW * 0.5f + 3.0f + (float)rng.NextDouble() * 1.8f);
                    Tree(root, new Vector3(tx, 0f, z), 0.85f + (float)rng.NextDouble() * 0.7f, rng, trunk, leaf1, leaf2);
                }
            }
            // Back / front barriers, equally tall and wider than the side walls.
            for (int e = -1; e <= 1; e += 2)
            {
                float bz = e < 0 ? groundMinZ + 0.5f : groundMaxZ - 0.5f;
                AddInvisibleWall(root, "EndWall", new Vector3(0f, wallCenterY, bz), new Vector3(roadW + 14f, wallH, 0.6f), invisibleMat);
            }

            // ---------- per-lane traffic parameters ----------
            // Lanes are grouped in same-direction pairs (two lanes each way per 4-lane block:
            // 0,1 -> +X; 2,3 -> -X; medians every 4 lanes). Pairing lets lane-changing vehicles
            // merge into the adjacent second lane without driving head-on through oncoming cars.
            float[] laneSpeedAbs = new float[lanes];
            float[] laneDir = new float[lanes];
            float[] laneDamageFrac = new float[lanes];
            float[] laneKnockbackCar = new float[lanes];
            float[] secMin = { float.MaxValue, float.MaxValue, float.MaxValue };
            float[] secMax = { 0f, 0f, 0f };
            float[] secSum = { 0f, 0f, 0f };
            int[] secCnt = { 0, 0, 0 };
            int[] secChanges = { 0, 0, 0 };
            float dmgMinSeen = 9f, dmgMaxSeen = 0f;
            float speedMinSeen = float.MaxValue, speedMaxSeen = 0f;

            for (int i = 0; i < lanes; i++)
            {
                laneDir[i] = ((i / 2) % 2 == 0) ? 1f : -1f;
                float speedAbs;
                if ((i & 1) == 1)
                {
                    speedAbs = laneSpeedAbs[i - 1]; // both lanes of a pair share speed
                }
                else
                {
                    float pairT = (i / 2) / (float)(lanes / 2 - 1);
                    float u = (float)rng.NextDouble();
                    float exponent = Mathf.Lerp(1.9f, 0.7f, pairT);
                    float mult = 1f + 0.9f * Mathf.Pow(u, exponent); // 1x..1.9x
                    float baseSpeed = 5.0f + (float)rng.NextDouble() * 4.5f; // 5..9.5 m/s
                    speedAbs = Mathf.Clamp(baseSpeed * mult, 5.0f, 16.0f);
                }
                // Slower overall traffic, but damage scales steeply with lane speed and vehicle kind.
                float damageHP = Mathf.Lerp(22f, 68f, Mathf.InverseLerp(5.0f, 16.0f, speedAbs));
                float kbScale = Mathf.Lerp(0.85f, 1.05f, Mathf.InverseLerp(5.0f, 16.0f, speedAbs));
                laneSpeedAbs[i] = speedAbs;
                laneDamageFrac[i] = damageHP / 100f;
                laneKnockbackCar[i] = 26f * kbScale;

                int sec = Mathf.Min(2, i / 24);
                if (speedAbs < secMin[sec]) secMin[sec] = speedAbs;
                if (speedAbs > secMax[sec]) secMax[sec] = speedAbs;
                secSum[sec] += speedAbs;
                secCnt[sec]++;
            }

            // Randomised traffic: every lane has 4 vehicles with independent speeds and random spawn
            // delays; the car-following logic in UltraVehicle keeps faster cars from driving into
            // slower ones. Lane changes are disabled so mixed-speed traffic can never clip sideways.
            float[,] pairX = new float[lanes, 4];
            for (int i = 0; i < lanes; i++)
            {
                for (int k = 0; k < 4; k++)
                    pairX[i, k] = laneDir[i] > 0f ? -carRange : carRange;
            }

            // ---------- lanes, gaps, medians, vehicles ----------
            float carY = roadTopY + 0.85f * carScale - 0.15f;
            const float halfDepth = laneDepth * 0.5f;
            int[] kindCounts = new int[6];
            int[] kindVehicles = new int[3]; // vehicles per 24-lane road section
            int totalVehicles = 0;

            for (int i = 0; i < lanes; i++)
            {
                float zc = laneZ[i];
                // Asphalt slab covers the full vehicle travel range (x = -26..+26). Visual only.
                Kit.Box(root, "Road" + i, new Vector3(0f, 0.01f, zc), new Vector3(roadW, 0.08f, laneDepth), asphalt, null, false);
                for (int d = -2; d <= 2; d++)
                    Kit.Box(root, "RoadDash", new Vector3(d * 10f, 0.065f, zc), new Vector3(3.2f, 0.03f, 0.28f), dashMat, null, false);

                // gap after this lane: curbs live strictly inside the gap, never above the asphalt
                if (i < lanes - 1)
                {
                    float gapStart = zc + halfDepth;
                    float gapEnd = laneZ[i + 1] - halfDepth;
                    float gap = gapEnd - gapStart;
                    float curbD = 0.16f;
                    float curbTopY = 0.12f;
                    float curbCy = curbTopY - 0.08f;
                    Kit.Box(root, "CurbA" + i, new Vector3(0f, curbCy, gapStart + curbD * 0.5f), new Vector3(roadW, 0.16f, curbD), curbMat, null, false);
                    Kit.Box(root, "CurbB" + i, new Vector3(0f, curbCy, gapEnd - curbD * 0.5f), new Vector3(roadW, 0.16f, curbD), curbMat, null, false);
                    bool wide = gap > 2.5f;
                    if (wide)
                    {
                        float m0 = gapStart + curbD + 0.02f;
                        float m1 = gapEnd - curbD - 0.02f;
                        float mDepth = (m1 - m0) - 0.04f;
                        float mz = (m0 + m1) * 0.5f;
                        Kit.Box(root, "Median" + i, new Vector3(0f, 0.035f, mz), new Vector3(roadW, 0.09f, mDepth), grass, null, false);
                        bool checkpointMedian = (i == 23 || i == 47);
                        for (int t = -3; t <= 3; t++)
                        {
                            if (t == 0) continue;
                            if (checkpointMedian && Mathf.Abs(t) <= 1) continue; // keep checkpoint gantry clear
                            float tx = t * 6.4f + ((float)rng.NextDouble() - 0.5f) * 1.6f;
                            float tz = mz + ((float)rng.NextDouble() - 0.5f) * 1.1f;
                            Tree(root, new Vector3(tx, 0.08f, tz), 0.7f + (float)rng.NextDouble() * 0.45f, rng, trunk, leaf1, leaf2);
                        }
                    }
                }

                // 4 vehicles per lane; each has an independent speed variation and random spawn/respawn
                // timing. UltraVehicle's car-following keeps mixed speeds from colliding.
                float laneBaseSpeed = laneDir[i] * laneSpeedAbs[i];
                int vCount = 4;
                int secOfLane = Mathf.Min(2, i / 24);
                for (int k = 0; k < vCount; k++)
                {
                    float x0 = pairX[i, k];
                    var col = carColors[rng.Next(carColors.Length)];
                    VehicleKind kind = PickVehicleKind(rng);
                    int ki = (int)kind;
                    float var = R(rng, 0.72f, 1.28f);
                    float speed = Mathf.Clamp(Mathf.Abs(laneBaseSpeed) * var, 4.2f, 16.8f) * laneDir[i];
                    float speedAbs = Mathf.Abs(speed);
                    float baseDmgHP = Mathf.Lerp(22f, 68f, Mathf.InverseLerp(5.0f, 16.0f, speedAbs));
                    float dmgFrac = Mathf.Clamp((baseDmgHP / 100f) * KindDamageMult[ki], 0.05f, 0.90f);
                    int dmgHP = Mathf.RoundToInt(dmgFrac * 100f);
                    float lateralDelta = 0f;
                    string msg = KindHitLabels[ki] + dmgHP + " HP";
                    float kbScale = Mathf.Lerp(0.85f, 1.05f, Mathf.InverseLerp(5.0f, 16.0f, speedAbs));
                    float kb = 26f * kbScale * KindKnockbackMult[ki];
                    if (dmgFrac < dmgMinSeen) dmgMinSeen = dmgFrac;
                    if (dmgFrac > dmgMaxSeen) dmgMaxSeen = dmgFrac;
                    if (speedAbs < speedMinSeen) speedMinSeen = speedAbs;
                    if (speedAbs > speedMaxSeen) speedMaxSeen = speedAbs;
                    float firstDelay = R(rng, 0.2f, 12.0f);
                    float respawnLo = R(rng, 1.8f, 4.2f);
                    float respawnHi = respawnLo + R(rng, 2.2f, 6.5f);
                    bool accident = true;
                    VehicleKit.Vehicle(root, "Veh_" + i + "_" + k, new Vector3(x0, carY, zc), 0, -carRange, carRange, speed, col,
                        msg, kb, kind, carScale, 0f, dmgFrac, lateralDelta, 0.26f, 0.52f,
                        true, true, firstDelay, respawnLo, respawnHi, rng.Next(1, int.MaxValue), accident, 0.02f);
                    kindCounts[ki]++;
                    kindVehicles[secOfLane]++;
                    totalVehicles++;
                }
            }

            // ---------- 2 mid checkpoints on the wide medians after lanes 23 and 47 ----------
            float[] cpZs = { 0f, cp1Z, cp2Z };
            for (int n = 1; n <= 2; n++)
            {
                float mz = cpZs[n];
                string label = "Чекпоинт " + n + "/3";
                var cpTrig = Kit.TriggerBox(root, "MidCheckpoint" + n, new Vector3(0f, 1.6f, mz), new Vector3(roadW - 2f, 3.2f, 3.2f));
                var cp = cpTrig.AddComponent<UltraCheckpoint>();
                cp.respawnPoint = new Vector3(0f, 0.15f, mz);
                cp.yaw = 0f;
                cp.label = label;
                cp.giveBandage = true;
                for (int s = -1; s <= 1; s += 2)
                {
                    Kit.Cylinder(root, "CpPole" + n, new Vector3(s * 4.8f, 2.25f, mz), 0.09f, 4.5f, poleMat, null, false);
                    Kit.Box(root, "CpFlag" + n, new Vector3(s * (4.8f + 0.72f), 3.7f, mz), new Vector3(1.3f, 0.72f, 0.06f), cpFlagMat, null, false);
                }
                Kit.Sign(root, "CpSign" + n, new Vector3(0f, 4.78f, mz), 0f, 10.4f, 1.05f, cpSignBgMat, label, new Color(0.9f, 1f, 0.92f), 0.075f, 0.18f);
            }

            // ---------- finish area ----------
            Kit.Box(root, "FinishPad", new Vector3(0f, 0.025f, finZ), new Vector3(13f, 0.07f, 13f), finishPadMat, null, false);
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(root, "FinPost", new Vector3(s * 7.4f, 2.8f, finZ + 5.6f), new Vector3(0.55f, 5.6f, 0.55f), finPostMat, null, false);
            // Double-sided sign: TextMesh fronts toward -Z (approaching players) and +Z (from the campfire side).
            Kit.Sign(root, "FinBanner", new Vector3(0f, 5.3f, finZ + 5.6f), 0f, 15.8f, 1.5f, finBannerMat,
                "ФИНИШ · ЗАЖГИ КОСТЁР", new Color(0.15f, 0.1f, 0.02f), 0.075f, 0.3f);

            // ---------- ambient dust / motes + speed-line VFX ----------
            var dustColor = new Color(1f, 0.86f, 0.55f);
            var coolColor = new Color(0.45f, 0.85f, 1f);
            var finishGold = new Color(1f, 0.72f, 0.3f);
            for (int sIdx = 0; sIdx < 3; sIdx++)
            {
                float z0 = sIdx == 0 ? 0f : (sIdx == 1 ? cp1Z : cp2Z);
                float z1 = sIdx == 0 ? cp1Z : (sIdx == 1 ? cp2Z : finZ);
                UltraVfx.Ambient(root, "RoadDust" + sIdx, new Vector3(0f, 3.4f, (z0 + z1) * 0.5f),
                    new Vector3(roadW - 8f, 5.5f, Mathf.Abs(z1 - z0)), dustColor, 14);
            }
            UltraVfx.Ambient(root, "StartMotes", new Vector3(0f, 2.8f, -2f), new Vector3(18f, 4.5f, 12f), coolColor, 12);
            UltraVfx.Ambient(root, "Cp1Motes", new Vector3(0f, 3.2f, cp1Z), new Vector3(30f, 5f, 10f), new Color(0.45f, 1f, 0.6f), 14);
            UltraVfx.Ambient(root, "Cp2Motes", new Vector3(0f, 3.2f, cp2Z), new Vector3(30f, 5f, 10f), new Color(0.45f, 1f, 0.6f), 14);
            UltraVfx.Ambient(root, "FinishMotes", new Vector3(0f, 3.4f, finZ + 1f), new Vector3(24f, 5f, 14f), finishGold, 16);

            for (int s = -1; s <= 1; s += 2)
            {
                Kit.Box(root, "RoadEdgeLine", new Vector3(s * 28.75f, 0.12f, baseCz), new Vector3(0.14f, 0.06f, baseLen - 2f), speedLineMat, null, false);
                for (int k = 0; k < 20; k++)
                {
                    float z = groundMinZ + 8f + k * (baseLen - 16f) / 20f + ((float)rng.NextDouble() - 0.5f) * 3f;
                    float len = 3.5f + (float)rng.NextDouble() * 4.5f;
                    Kit.Box(root, "SpeedStreak", new Vector3(s * 29.9f, 3.68f, z), new Vector3(0.1f, 0.08f, len),
                        (k % 3 == 0) ? speedLineWarm : speedLineMat, null, false);
                }
            }

            res.spawnPoint = new Vector3(0f, 0.15f, -2f);
            res.spawnYaw = 0f;
            res.checkpointPoint = new Vector3(0f, 0.15f, -2f);
            res.checkpointYaw = 0f;
            res.campfirePoint = new Vector3(0f, 0.08f, finZ);

            Plugin.Log.LogInfo($"[LongRoad] lanes={lanes} vehicles={totalVehicles} perLane=4 roadW={roadW} roadHalf={roadW * 0.5f:F1} wallX=±{wallX:F1} wallH={wallH:F0} carRange={carRange} carScale={carScale} carY={carY:F3} baseLen={baseLen:F1} zEnd={zEnd:F1} finZ={finZ:F1} groundMaxZ={groundMaxZ:F1} cp1Z={cp1Z:F1} cp2Z={cp2Z:F1} treesPerSide=84 laneChanges=0 randomSpawn=on(0.2-12s respawn=1.8-10.7s) perVehicleSpeed=0.72-1.28x accidents=2% checkpointBandages=on truckBandageDrop=33%(1-2) seed={seed}");
            Plugin.Log.LogInfo($"[LongRoad] vehicle kinds car={kindCounts[0]} sports={kindCounts[1]} van={kindCounts[2]} bus={kindCounts[3]} truck={kindCounts[4]} moto={kindCounts[5]} speed={speedMinSeen:F1}-{speedMaxSeen:F1}m/s dmg={Mathf.RoundToInt(dmgMinSeen * 100f)}-{Mathf.RoundToInt(dmgMaxSeen * 100f)}HP knockback=base{26f:F0}*type sweeps=true");
            for (int sec = 0; sec < 3; sec++)
            {
                float avg = secCnt[sec] > 0 ? secSum[sec] / secCnt[sec] : 0f;
                int laneFrom = sec * 24;
                int laneTo = Mathf.Min(lanes - 1, sec * 24 + 23);
                Plugin.Log.LogInfo($"[LongRoad] section {sec + 1}/3 lanes={laneFrom}-{laneTo} vehicles={kindVehicles[sec]} speeds m/s min={secMin[sec]:F1} max={secMax[sec]:F1} avg={avg:F1} laneChanges={secChanges[sec]}");
            }
            return res;
        }

        private static void Tree(Transform root, Vector3 pos, float scale, System.Random rng, Material trunk, Material leaf1, Material leaf2)
        {
            Kit.Cylinder(root, "TreeTrunk", pos + new Vector3(0f, 1.6f * scale, 0f), 0.28f * scale, 3.2f * scale, trunk, null, false);
            Kit.Sphere(root, "TreeCrown", pos + new Vector3(0f, 4.0f * scale, 0f), 3.1f * scale, ((int)(rng.NextDouble() * 2) == 0) ? leaf1 : leaf2, null, false);
            Kit.Sphere(root, "TreeCrown2", pos + new Vector3(0.8f * scale, 3.3f * scale, 0.5f * scale), 2.2f * scale, leaf2, null, false);
        }
    }
}
