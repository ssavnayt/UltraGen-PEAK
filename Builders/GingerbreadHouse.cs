using System.Collections.Generic;
using UnityEngine;

namespace UltraGen
{
    /// <summary>
    /// "Пряничный домик": a three-level gingerbread house in a night snowstorm.
    /// Exposed snow zones apply Petrify +1.25 per touch while the storm rages (11 s first delay,
    /// 9 s on, 19 s calm between cycles like LavaFloor); the house and porch are always safe.
    /// Once all players reach the porch, the 21-year-old host locks the front door and sends them
    /// for the generator key and gasoline (ground floor). Fuelling the outdoor generator restores
    /// electricity and opens the 2nd floor and the basement hatch; each of those holds one key.
    /// With power on and both keys found the host reveals himself as Мазеллов, opens the north
    /// palisade gate and attacks (20-40 HP, 15% 40-80 HP, 3% 100 HP). Players run north through
    /// the long blizzard escape to the campfire glade, light the campfire, and finish beside an ancient statue.
    /// </summary>
    public static class GingerbreadHouseStage
    {
        private const float GY = 0.08f;   // ground floor top
        private const float F2 = 4.78f;   // second floor top
        private const float BY = -3.2f;   // basement floor top
        private const float GZ = 420f;     // campfire glade centre (north)

        public static StageResult Build(Transform root, RunPlan plan, int stageIndex, int seed)
        {
            var env = new StageEnv
            {
                ambient = new Color(0.34f, 0.40f, 0.52f),
                fog = true,
                fogExponential = false,
                fogColor = new Color(0.42f, 0.50f, 0.62f),
                fogStart = 10f,
                fogEnd = 82f,
                fogDensity = 0.012f,
                sunColor = new Color(0.62f, 0.72f, 0.92f),
                sunIntensity = 0.35f,
                sunEnabled = false,
                moonEnabled = true,
                skyTop = new Color(0.04f, 0.06f, 0.12f),
                skyMid = new Color(0.09f, 0.13f, 0.22f),
                skyBottom = new Color(0.18f, 0.24f, 0.36f),
                timeOfDay = 1.5f,
                solidBackground = true,
                backgroundColor = new Color(0.07f, 0.09f, 0.14f),
                reflectionIntensity = 0.35f
            };
            var res = new StageResult { env = env };
            var rng = new System.Random(seed + 9001);
            var m = GingerbreadKit.BuildMats();

            var poweredObjects = new List<GameObject>();
            var poweredLights = new List<Light>();
            var stormCenters = new List<Vector3>();
            var stormSizes = new List<Vector3>();
            var stormEscape = new List<bool>();
            var stormObjects = new List<GameObject>();
            var shelterCenters = new List<Vector3>();
            var cratePoints = new List<Vector3>();
            var pickupPoints = new List<Vector3>();

            float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);

            // ------------------------------------------------------------------ terrain & bounds
            // Snow ground is split into four slabs leaving the house footprint x[-11,11], z[6,26]
            // open underneath: otherwise the 1 m snow collider plugged the basement stairwell at y=0
            // and nobody could descend below ground even after the hatch opened.
            Kit.Box(root, "SnowGroundS", new Vector3(0f, -0.5f, -16.5f), new Vector3(60f, 1f, 45f), m.snow);
            Kit.Box(root, "SnowGroundN", new Vector3(0f, -0.5f, 63.5f), new Vector3(60f, 1f, 75f), m.snow);
            Kit.Box(root, "SnowGroundW", new Vector3(-20.5f, -0.5f, 16f), new Vector3(19f, 1f, 20f), m.snow);
            Kit.Box(root, "SnowGroundE", new Vector3(20.5f, -0.5f, 16f), new Vector3(19f, 1f, 20f), m.snow);
            // Playable bounds (x -22..22, z -34..96) as invisible anti-climb walls.
            Kit.Barrier(root, "BoundE", new Vector3(28.4f, 4f, -2f), new Vector3(1f, 8f, 878f));
            Kit.Barrier(root, "BoundW", new Vector3(-28.4f, 4f, -2f), new Vector3(1f, 8f, 878f));
            Kit.Barrier(root, "BoundS", new Vector3(0f, 4f, -440f), new Vector3(58f, 8f, 1f));
            Kit.Barrier(root, "BoundN", new Vector3(0f, 4f, 436f), new Vector3(58f, 8f, 1f));

            // Visual boundary pine rows.
            for (int i = 0; i < 21; i++)
            {
                float z = -32f + i * 6.2f;
                var pE = new Vector3(23.2f + Rand(-0.6f, 0.9f), 0f, z + Rand(-1.5f, 1.5f));
                var pW = new Vector3(-23.2f + Rand(-0.9f, 0.6f), 0f, z + Rand(-1.5f, 1.5f));
                if (z < 27f || z > 50f)
                {
                    GingerbreadKit.BuildPine(root, "BoundPineE" + i, pE, Rand(5.5f, 8f), m, false);
                    GingerbreadKit.BuildPine(root, "BoundPineW" + i, pW, Rand(5.5f, 8f), m, false);
                }
            }
            for (int i = 0; i < 7; i++)
            {
                float x = -21f + i * 7f;
                GingerbreadKit.BuildPine(root, "BoundPineN" + i, new Vector3(x + Rand(-1f, 1f), 0f, 97.4f), Rand(6f, 8.5f), m, false);
                GingerbreadKit.BuildPine(root, "BoundPineS" + i, new Vector3(x + Rand(-1f, 1f), 0f, -35.4f), Rand(5.5f, 8f), m, false);
            }

            // Snow paths (thin non-colliding visual strips).
            void PathStrip(string name, Vector3 center, Vector3 size)
            {
                Kit.Box(root, name, center, size, m.snowPath, null, false);
            }
            PathStrip("PathSpawn", new Vector3(0f, 0.025f, -210f), new Vector3(8f, 0.05f, 440f));
            PathStrip("PathApproach", new Vector3(0f, 0.025f, -12f), new Vector3(4.8f, 0.05f, 34f));
            PathStrip("PathPorch", new Vector3(0f, 0.03f, 2.2f), new Vector3(6f, 0.06f, 4.2f));
            PathStrip("PathYardS", new Vector3(14f, 0.025f, 4.6f), new Vector3(10f, 0.05f, 4.2f));
            PathStrip("PathYardE", new Vector3(12.2f, 0.025f, 12.5f), new Vector3(3.4f, 0.05f, 16f));
            PathStrip("PathEscape1", new Vector3(0f, 0.03f, 29f), new Vector3(4f, 0.06f, 6f));
            PathStrip("PathEscape2", new Vector3(0f, 0.03f, 38f), new Vector3(5.2f, 0.06f, 14f));
            PathStrip("PathEscape3", new Vector3(0f, 0.03f, 53f), new Vector3(4.6f, 0.06f, 18f));
            PathStrip("PathEscape4", new Vector3(0f, 0.03f, 70.5f), new Vector3(5f, 0.06f, 19f));
            PathStrip("PathGlade", new Vector3(0f, 0.03f, GZ - 0.5f), new Vector3(7f, 0.06f, 15f));

            // ------------------------------------------------------------------ house shell
            // Outer footprint x [-11,11], z [6,26]. Interior x [-10.5,10.5], z [6.5,25.5].
            const float wallH = 4.2f;      // clear height per floor
            float wallGTop = GY + wallH;   // 4.28
            float slabT = 0.5f;
            // Ground floor outer walls y GY..wallGTop (we extend slightly below GY to seal).
            float gWallY = (GY + wallGTop) * 0.5f;
            float gWallH = wallGTop - GY;
            // South wall (z 6.0..6.5): front door opening x [-1.6,1.6], y GY..GY+3.4.
            float doorH = 3.4f;
            float lintelH = gWallH - doorH;
            float lintelY = GY + doorH + lintelH * 0.5f;
            Kit.NoClimb(Kit.Box(root, "WallS_L", new Vector3(-6.3f, gWallY, 6.25f), new Vector3(9.4f, gWallH, 0.5f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallS_R", new Vector3(6.3f, gWallY, 6.25f), new Vector3(9.4f, gWallH, 0.5f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallS_Top", new Vector3(0f, lintelY, 6.25f), new Vector3(3.2f, lintelH, 0.5f), m.gingerWall));
            // North wall (z 25.5..26.0): rear escape door opening x [-1.6,1.6].
            Kit.NoClimb(Kit.Box(root, "WallN_L", new Vector3(-6.3f, gWallY, 25.75f), new Vector3(9.4f, gWallH, 0.5f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallN_R", new Vector3(6.3f, gWallY, 25.75f), new Vector3(9.4f, gWallH, 0.5f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallN_Top", new Vector3(0f, lintelY, 25.75f), new Vector3(3.2f, lintelH, 0.5f), m.gingerWall));
            // West wall solid.
            Kit.NoClimb(Kit.Box(root, "WallW_G", new Vector3(-10.75f, gWallY, 16f), new Vector3(0.5f, gWallH, 20f), m.gingerWall));
            // East wall (x 10.5..11.0): side door to generator yard z [14,16.6], height 3.2.
            float sideDoorH = 3.2f;
            float sideLintelH = gWallH - sideDoorH;
            Kit.NoClimb(Kit.Box(root, "WallE_G_S", new Vector3(10.75f, gWallY, 10f), new Vector3(0.5f, gWallH, 8f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallE_G_N", new Vector3(10.75f, gWallY, 21.3f), new Vector3(0.5f, gWallH, 9.4f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallE_G_Top", new Vector3(10.75f, GY + sideDoorH + sideLintelH * 0.5f, 15.3f), new Vector3(0.5f, sideLintelH, 2.6f), m.gingerWall));

            // Upper floor perimeter walls: y F2..F2+wallH (4.78..8.98).
            float f2WallY = F2 + wallH * 0.5f;
            Kit.NoClimb(Kit.Box(root, "WallS_2", new Vector3(0f, f2WallY, 6.25f), new Vector3(22f, wallH, 0.5f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallN_2", new Vector3(0f, f2WallY, 25.75f), new Vector3(22f, wallH, 0.5f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallW_2", new Vector3(-10.75f, f2WallY, 16f), new Vector3(0.5f, wallH, 20f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "WallE_2", new Vector3(10.75f, f2WallY, 16f), new Vector3(0.5f, wallH, 20f), m.gingerWall));
            // Roof slab / second-floor ceiling y 8.98..9.48.
            Kit.Box(root, "RoofSlab", new Vector3(0f, F2 + wallH + slabT * 0.5f, 16f), new Vector3(22f, slabT, 20f), m.roof);

            // Basement outer walls: y BY..0.0.
            float bWallY = BY * 0.5f;
            Kit.NoClimb(Kit.Box(root, "WallS_B", new Vector3(0f, bWallY, 6.25f), new Vector3(22f, -BY, 0.5f), m.stoneDark));
            Kit.NoClimb(Kit.Box(root, "WallN_B", new Vector3(0f, bWallY, 25.75f), new Vector3(22f, -BY, 0.5f), m.stoneDark));
            Kit.NoClimb(Kit.Box(root, "WallW_B", new Vector3(-10.75f, bWallY, 16f), new Vector3(0.5f, -BY, 20f), m.stoneDark));
            Kit.NoClimb(Kit.Box(root, "WallE_B", new Vector3(10.75f, bWallY, 16f), new Vector3(0.5f, -BY, 20f), m.stoneDark));
            // Basement floor slab top BY=-3.2.
            Kit.Box(root, "BasementFloor", new Vector3(0f, BY - 0.25f, 16f), new Vector3(22f, 0.5f, 20f), m.stoneDark);

            // Ground floor slab top GY, with basement stairwell hole x [5.8,9.4], z [8.6,15.2].
            float gSlabY = GY - 0.25f;
            Kit.Box(root, "GroundFloor_W", new Vector3(-2.35f, gSlabY, 16f), new Vector3(16.3f, 0.5f, 19f), m.woodFloor);
            Kit.Box(root, "GroundFloor_EStrip", new Vector3(9.95f, gSlabY, 16f), new Vector3(1.1f, 0.5f, 19f), m.woodFloor);
            Kit.Box(root, "GroundFloor_SS", new Vector3(7.6f, gSlabY, 7.55f), new Vector3(3.6f, 0.5f, 2.1f), m.woodFloor);
            Kit.Box(root, "GroundFloor_NS", new Vector3(7.6f, gSlabY, 20.35f), new Vector3(3.6f, 0.5f, 10.3f), m.woodFloor);
            // Door thresholds fill wall openings at floor level.
            Kit.Box(root, "ThresholdFront", new Vector3(0f, GY - 0.24f, 6.22f), new Vector3(3.2f, 0.48f, 0.58f), m.woodFloor);
            Kit.Box(root, "ThresholdRear", new Vector3(0f, GY - 0.24f, 25.78f), new Vector3(3.2f, 0.48f, 0.58f), m.woodFloor);
            Kit.Box(root, "ThresholdEast", new Vector3(10.76f, GY - 0.24f, 15.3f), new Vector3(0.58f, 0.48f, 2.6f), m.woodFloor);
            // Basement stairs ramp (down toward +z).
            Kit.Ramp(root, "BasementStairs", new Vector3(7.6f, GY, 8.6f), new Vector3(7.6f, BY, 15.2f), 3.6f, 0.24f, m.woodFloor);
            // Second-floor slab top F2, with stair hole x [-9.6,-6.0], z [16.0,24.8].
            float f2SlabY = F2 - 0.25f;
            Kit.Box(root, "Floor2_East", new Vector3(2.5f, f2SlabY, 16f), new Vector3(17f, 0.5f, 20f), m.woodFloor);
            Kit.Box(root, "Floor2_WStrip", new Vector3(-10.3f, f2SlabY, 16f), new Vector3(1.4f, 0.5f, 20f), m.woodFloor);
            Kit.Box(root, "Floor2_South", new Vector3(-7.8f, f2SlabY, 11f), new Vector3(3.6f, 0.5f, 10f), m.woodFloor);
            Kit.Box(root, "Floor2_North", new Vector3(-7.8f, f2SlabY, 25.4f), new Vector3(3.6f, 0.5f, 1.2f), m.woodFloor);
            // Second floor stairs ramp (climb toward -z).
            Kit.Ramp(root, "SecondFloorStairs", new Vector3(-7.8f, GY, 24.8f), new Vector3(-7.8f, F2, 16.0f), 3.6f, 0.24f, m.woodFloor);
            // Stair shaft east wall sealing the ramp from the ground floor and upper room.
            Kit.Box(root, "StairShaftWallE", new Vector3(-5.95f, (GY + F2 + 1.0f) * 0.5f, 20.8f), new Vector3(0.28f, (F2 + 1.0f) - GY, 7.6f), m.gingerWall);
            // Foot-of-stairs blocker for 2nd floor (removed when power is on).
            var floor2Blocker = GingerbreadKit.BuildBlocker(root, "Floor2Gate",
                new Vector3(-7.7f, GY + wallH * 0.5f, 25.0f), new Vector3(4.1f, wallH, 0.3f), m, "2-Й ЭТАЖ ЗАКРЫТ · включите генератор");
            Kit.NoClimb(floor2Blocker);
            // Basement locked hatch covers the entire stairwell hole.
            var basementBlocker = new GameObject("BasementHatch");
            basementBlocker.transform.SetParent(root, false);
            basementBlocker.transform.position = new Vector3(7.6f, GY + 0.11f, 11.9f);
            basementBlocker.layer = Kit.MapLayer;
            var hatchCol = basementBlocker.AddComponent<BoxCollider>();
            hatchCol.size = new Vector3(3.8f, 0.22f, 6.8f);
            Kit.Box(basementBlocker.transform, "HatchPlank0", new Vector3(6.25f, GY + 0.19f, 11.9f), new Vector3(0.78f, 0.14f, 6.7f), m.doorWood, null, false);
            Kit.Box(basementBlocker.transform, "HatchPlank1", new Vector3(7.15f, GY + 0.19f, 11.9f), new Vector3(0.78f, 0.14f, 6.7f), m.doorWood, null, false);
            Kit.Box(basementBlocker.transform, "HatchPlank2", new Vector3(8.05f, GY + 0.19f, 11.9f), new Vector3(0.78f, 0.14f, 6.7f), m.doorWood, null, false);
            Kit.Box(basementBlocker.transform, "HatchPlank3", new Vector3(8.95f, GY + 0.19f, 11.9f), new Vector3(0.78f, 0.14f, 6.7f), m.doorWood, null, false);
            Kit.Box(basementBlocker.transform, "HatchBandS", new Vector3(7.6f, GY + 0.27f, 9.4f), new Vector3(3.7f, 0.08f, 0.22f), m.iron, null, false);
            Kit.Box(basementBlocker.transform, "HatchBandN", new Vector3(7.6f, GY + 0.27f, 14.4f), new Vector3(3.7f, 0.08f, 0.22f), m.iron, null, false);
            Kit.Box(basementBlocker.transform, "HatchLock", new Vector3(7.6f, GY + 0.3f, 8.95f), new Vector3(0.55f, 0.22f, 0.45f), m.brass, null, false);
            Kit.NoClimb(basementBlocker);
            var hatchComp = basementBlocker.AddComponent<GingerbreadHatch>();
            hatchComp.holdTime = 0.8f;
            hatchComp.opened = false;
            GameObject hatchClosedSign = null;
            GameObject hatchOpenSign = null;

            // ------------------------------------------------------------------ roof, trim, windows
            // Pitched roof (decorative; ceiling slab above is solid).
            float roofRise = 3.9f, roofHalf = 11.6f;
            float roofAngle = Mathf.Atan2(roofRise, roofHalf) * Mathf.Rad2Deg;
            float roofLen = Mathf.Sqrt(roofRise * roofRise + roofHalf * roofHalf);
            float ridgeY = F2 + wallH + slabT + roofRise;
            Kit.Prim(PrimitiveType.Cube, root, "RoofSlopeR", new Vector3(roofHalf * 0.5f, ridgeY - roofRise * 0.5f, 16f),
                new Vector3(roofLen + 0.5f, 0.42f, 21.8f), m.roof, Quaternion.Euler(0f, 0f, -roofAngle), false, false);
            Kit.Prim(PrimitiveType.Cube, root, "RoofSlopeL", new Vector3(-roofHalf * 0.5f, ridgeY - roofRise * 0.5f, 16f),
                new Vector3(roofLen + 0.5f, 0.42f, 21.8f), m.roof, Quaternion.Euler(0f, 0f, roofAngle), false, false);
            Kit.Prim(PrimitiveType.Cube, root, "RoofSnowR", new Vector3(roofHalf * 0.5f - 0.05f, ridgeY - roofRise * 0.5f + 0.25f, 16f),
                new Vector3(roofLen - 0.4f, 0.10f, 21.6f), m.snowDrift, Quaternion.Euler(0f, 0f, -roofAngle), false, false);
            Kit.Prim(PrimitiveType.Cube, root, "RoofSnowL", new Vector3(-roofHalf * 0.5f + 0.05f, ridgeY - roofRise * 0.5f + 0.25f, 16f),
                new Vector3(roofLen - 0.4f, 0.10f, 21.6f), m.snowDrift, Quaternion.Euler(0f, 0f, roofAngle), false, false);
            Kit.Box(root, "RoofRidgeTrim", new Vector3(0f, ridgeY + 0.18f, 16f), new Vector3(0.38f, 0.26f, 22f), m.trim, null, false);
            // Eave icing + candy bulbs.
            for (int s = -1; s <= 1; s += 2)
            {
                float ex = s * 11.85f, ey = F2 + wallH + slabT + 0.06f;
                Kit.Box(root, "EaveTrim" + s, new Vector3(ex, ey, 16f), new Vector3(0.34f, 0.34f, 22f), m.trim, null, false);
                for (int k = 0; k < 9; k++)
                {
                    float z = 6.8f + k * 2.3f;
                    Kit.Sphere(root, "EaveCandy" + s + "_" + k, new Vector3(ex + s * 0.12f, ey - 0.18f, z), 0.42f,
                        (k + (s > 0 ? 1 : 0)) % 2 == 0 ? m.candyRed : m.candyGreen, null, false);
                }
            }
            // Gable end fill (stepped boxes) on south and north.
            for (int end = 0; end < 2; end++)
            {
                float gz = end == 0 ? 6.2f : 25.8f;
                for (int st = 0; st < 7; st++)
                {
                    float t = st / 7f;
                    float w = Mathf.Lerp(21.2f, 3.2f, t);
                    float y = F2 + wallH + slabT + 0.32f + st * 0.52f;
                    Kit.Box(root, "Gable_" + end + "_" + st, new Vector3(0f, y, gz), new Vector3(w, 0.56f, 0.26f), m.gingerWall, null, false);
                    Kit.Box(root, "GableTrim_" + end + "_" + st, new Vector3(0f, y - 0.31f, gz + (end == 0 ? -0.16f : 0.16f)), new Vector3(w, 0.09f, 0.08f), m.trim, null, false);
                }
            }
            // Chimney.
            Kit.Box(root, "Chimney", new Vector3(5.6f, 12.3f, 19.2f), new Vector3(1.35f, 4.8f, 1.35f), m.stone, null, false);
            Kit.Box(root, "ChimneyCap", new Vector3(5.6f, 14.78f, 19.2f), new Vector3(1.65f, 0.24f, 1.65f), m.trim, null, false);
            Kit.Box(root, "ChimneySnow", new Vector3(5.6f, 14.95f, 19.2f), new Vector3(1.45f, 0.14f, 1.45f), m.snowDrift, null, false);

            // Windows (dark glass + frames always; lit pane toggled with power).
            void Window(string name, Vector3 pos, float yaw, float w, float h)
            {
                GingerbreadKit.BuildWindow(root, name, pos, yaw, w, h, m, poweredObjects);
            }
            Window("WinS_G_L", new Vector3(-5.6f, 2.15f, 5.95f), 180f, 1.8f, 1.9f);
            Window("WinS_G_R", new Vector3(5.6f, 2.15f, 5.95f), 180f, 1.8f, 1.9f);
            Window("WinN_G_L", new Vector3(-5.6f, 2.15f, 26.05f), 0f, 1.8f, 1.9f);
            Window("WinN_G_R", new Vector3(5.6f, 2.15f, 26.05f), 0f, 1.8f, 1.9f);
            Window("WinE_G", new Vector3(11.05f, 2.15f, 10.4f), 90f, 1.7f, 1.8f);
            Window("WinW_G", new Vector3(-11.05f, 2.15f, 10.4f), -90f, 1.7f, 1.8f);
            Window("WinW_G2", new Vector3(-11.05f, 2.15f, 20.6f), -90f, 1.7f, 1.8f);
            Window("WinE_G2", new Vector3(11.05f, 2.15f, 21.0f), 90f, 1.7f, 1.8f);
            Window("WinS_U_L", new Vector3(-5.6f, F2 + 2.1f, 5.95f), 180f, 1.7f, 1.8f);
            Window("WinS_U_R", new Vector3(5.6f, F2 + 2.1f, 5.95f), 180f, 1.7f, 1.8f);
            Window("WinN_U_L", new Vector3(-5.6f, F2 + 2.1f, 26.05f), 0f, 1.7f, 1.8f);
            Window("WinN_U_R", new Vector3(5.6f, F2 + 2.1f, 26.05f), 0f, 1.7f, 1.8f);
            Window("WinW_U", new Vector3(-11.05f, F2 + 2.1f, 16.0f), -90f, 1.8f, 1.9f);
            Window("WinE_U", new Vector3(11.05f, F2 + 2.1f, 16.0f), 90f, 1.8f, 1.9f);

            // Door trims.
            Kit.Box(root, "FrontTrimL", new Vector3(-1.78f, GY + 1.7f, 6.25f), new Vector3(0.24f, 3.4f, 0.68f), m.trim, null, false);
            Kit.Box(root, "FrontTrimR", new Vector3(1.78f, GY + 1.7f, 6.25f), new Vector3(0.24f, 3.4f, 0.68f), m.trim, null, false);
            Kit.Box(root, "FrontTrimT", new Vector3(0f, GY + 3.48f, 6.25f), new Vector3(3.8f, 0.25f, 0.68f), m.trim, null, false);
            Kit.Box(root, "RearTrimL", new Vector3(-1.78f, GY + 1.7f, 25.75f), new Vector3(0.24f, 3.4f, 0.68f), m.trim, null, false);
            Kit.Box(root, "RearTrimR", new Vector3(1.78f, GY + 1.7f, 25.75f), new Vector3(0.24f, 3.4f, 0.68f), m.trim, null, false);
            Kit.Box(root, "RearTrimT", new Vector3(0f, GY + 3.48f, 25.75f), new Vector3(3.8f, 0.25f, 0.68f), m.trim, null, false);
            Kit.Box(root, "EastTrimS", new Vector3(10.75f, GY + 1.6f, 13.78f), new Vector3(0.68f, 3.2f, 0.24f), m.trim, null, false);
            Kit.Box(root, "EastTrimN", new Vector3(10.75f, GY + 1.6f, 16.82f), new Vector3(0.68f, 3.2f, 0.24f), m.trim, null, false);
            Kit.Box(root, "EastTrimT", new Vector3(10.75f, GY + 3.28f, 15.3f), new Vector3(0.68f, 0.25f, 3.3f), m.trim, null, false);
            // Side door leaf swung open outward (decorative).
            Kit.Box(root, "SideDoorLeaf", new Vector3(11.55f, GY + 1.55f, 16.75f), new Vector3(0.14f, 3.05f, 2.3f), m.doorWood, Quaternion.Euler(0f, 78f, 0f), false);

            // ------------------------------------------------------------------ porch
            Kit.Box(root, "PorchDeck", new Vector3(0f, 0f, 4.75f), new Vector3(8.2f, 0.32f, 2.55f), m.wood);
            Kit.Box(root, "PorchDeckSnow", new Vector3(0f, 0.15f, 3.75f), new Vector3(8.1f, 0.03f, 0.6f), m.snowPath, null, false);
            Kit.Box(root, "PorchPostL", new Vector3(-3.75f, 1.95f, 3.65f), new Vector3(0.30f, 3.8f, 0.30f), m.wood);
            Kit.Box(root, "PorchPostR", new Vector3(3.75f, 1.95f, 3.65f), new Vector3(0.30f, 3.8f, 0.30f), m.wood);
            Kit.Box(root, "PorchRoof", new Vector3(0f, 3.98f, 4.6f), new Vector3(8.7f, 0.30f, 3.3f), m.roof, null, false);
            Kit.Box(root, "PorchRoofSnow", new Vector3(0f, 4.20f, 4.6f), new Vector3(8.55f, 0.12f, 3.15f), m.snowDrift, null, false);
            Kit.Box(root, "PorchRailL", new Vector3(-3.85f, 0.92f, 4.7f), new Vector3(0.14f, 0.14f, 2.3f), m.wood, null, false);
            Kit.Box(root, "PorchRailR", new Vector3(3.85f, 0.92f, 4.7f), new Vector3(0.14f, 0.14f, 2.3f), m.wood, null, false);
            for (int i = 0; i < 5; i++)
                for (int s = -1; s <= 1; s += 2)
                    Kit.Box(root, "PorchBaluster", new Vector3(s * 3.85f, 0.55f, 3.8f + i * 0.45f), new Vector3(0.09f, 0.7f, 0.09f), m.trim, null, false);

            // Front door blocker (appears when the host locks everyone in) + rear palisade gate.
            var frontDoorBlocker = GingerbreadKit.BuildBlocker(root, "FrontDoorLock",
                new Vector3(0f, GY + 1.7f, 6.25f), new Vector3(3.34f, 3.4f, 0.52f), m, "ЗАПЕРТО · ХОЗЯИН НЕ ВЫПУСКАЕТ");
            Kit.NoClimb(frontDoorBlocker);
            frontDoorBlocker.SetActive(false);
            var palisadeGate = GingerbreadKit.BuildBlocker(root, "NorthPalisadeGate",
                new Vector3(0f, GY + 1.7f, 25.75f), new Vector3(3.34f, 3.4f, 0.52f), m, "ВЫХОД ЗАВАЛЕН · НЕ ВЫБРАТЬСЯ");
            Kit.NoClimb(palisadeGate);
            palisadeGate.SetActive(true);

            // ------------------------------------------------------------------ full-width palisade wall north of the house
            Kit.NoClimb(Kit.Box(root, "PalisadeW", new Vector3(-11.8f, 2.25f, 26.25f), new Vector3(20.4f, 4.5f, 0.55f), m.gingerWall));
            Kit.NoClimb(Kit.Box(root, "PalisadeE", new Vector3(11.8f, 2.25f, 26.25f), new Vector3(20.4f, 4.5f, 0.55f), m.gingerWall));
            Kit.Box(root, "PalisadeW_Snow", new Vector3(-11.8f, 4.58f, 26.25f), new Vector3(20.4f, 0.16f, 0.75f), m.snowDrift, null, false);
            Kit.Box(root, "PalisadeE_Snow", new Vector3(11.8f, 4.58f, 26.25f), new Vector3(20.4f, 0.16f, 0.75f), m.snowDrift, null, false);
            for (int i = 0; i < 10; i++)
            {
                float xw = -20f + i * 1.95f;
                if (Mathf.Abs(xw) < 2.2f) continue;
                Kit.Box(root, "PalisadePost", new Vector3(xw, 2.35f, 26.25f), new Vector3(0.28f, 4.7f, 0.72f), m.wood, null, false);
            }

            // ------------------------------------------------------------------ interior ground floor
            // Fireplace on the west wall.
            Kit.Box(root, "FireplaceHearth", new Vector3(-9.75f, GY + 1.15f, 11.2f), new Vector3(1.3f, 2.3f, 4.4f), m.stone);
            Kit.Box(root, "FireplaceMantel", new Vector3(-9.6f, GY + 2.15f, 11.2f), new Vector3(1.7f, 0.24f, 4.9f), m.wood, null, false);
            Kit.Box(root, "FireplaceMouth", new Vector3(-9.05f, GY + 0.8f, 11.2f), new Vector3(0.12f, 1.25f, 2.5f), m.stoneDark, null, false);
            Kit.Box(root, "FireplaceGlow", new Vector3(-8.98f, GY + 0.55f, 11.2f), new Vector3(0.10f, 0.5f, 1.7f), m.fairyLight, null, false);
            Kit.PointLight(root, new Vector3(-8.3f, GY + 1.2f, 11.2f), new Color(1f, 0.55f, 0.25f), 1.15f, 8.5f, "FireplaceGlowLight");
            // Main ground-floor table with generator key and gasoline.
            void Table(string name, Vector3 center, float w, float d, Material mat)
            {
                Kit.Box(root, name + "_Top", new Vector3(center.x, GY + 0.88f, center.z), new Vector3(w, 0.14f, d), mat);
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        Kit.Box(root, name + "_Leg", new Vector3(center.x + sx * (w * 0.5f - 0.16f), GY + 0.42f, center.z + sz * (d * 0.5f - 0.16f)),
                            new Vector3(0.16f, 0.84f, 0.16f), mat);
            }
            Table("GroundTable", new Vector3(0f, 0f, 11.4f), 3.4f, 1.4f, m.wood);
            Kit.Box(root, "GroundTableCloth", new Vector3(0f, GY + 0.955f, 11.4f), new Vector3(3.2f, 0.03f, 1.2f), m.trim, null, false);
            // Kitchen counter along east wall south of side door.
            Kit.Box(root, "KitchenCounter", new Vector3(9.85f, GY + 0.5f, 10.2f), new Vector3(1.05f, 1.0f, 5.6f), m.wood);
            Kit.Box(root, "KitchenTop", new Vector3(9.85f, GY + 1.03f, 10.2f), new Vector3(1.15f, 0.08f, 5.8f), m.stone, null, false);
            Kit.Box(root, "KitchenShelf", new Vector3(10.05f, GY + 2.3f, 10.2f), new Vector3(0.45f, 0.08f, 4.2f), m.wood, null, false);
            for (int k = 0; k < 5; k++)
                Kit.Cylinder(root, "KitchenJar" + k, new Vector3(10.02f, GY + 2.55f, 8.6f + k * 0.8f), 0.16f, 0.42f,
                    k % 2 == 0 ? m.candyRed : m.candyGreen, null, false);
            // Ground floor rug near the door.
            Kit.Box(root, "GroundRug", new Vector3(0f, GY + 0.02f, 8.1f), new Vector3(4.2f, 0.03f, 2.4f), m.canisterRed, null, false);
            // Partition wall / archway to give the ground floor some shape and cover.
            Kit.Box(root, "GroundPartitionS", new Vector3(-3.4f, GY + 1.5f, 15.4f), new Vector3(0.4f, 3.0f, 4.4f), m.gingerWall);
            Kit.Box(root, "GroundPartitionShelf", new Vector3(-3.4f, GY + 2.6f, 13.4f), new Vector3(0.7f, 0.12f, 1.4f), m.wood, null, false);
            // Powered ground floor lights.
            void PoweredLight(string name, Vector3 pos, Color color, float intensity, float range)
            {
                var l = Kit.PointLight(root, pos, color, intensity, range, name);
                if (l != null) { l.enabled = false; poweredLights.Add(l); }
            }
            PoweredLight("GroundLight0", new Vector3(-5.2f, GY + 3.55f, 10.5f), new Color(1f, 0.84f, 0.58f), 1.3f, 12f);
            PoweredLight("GroundLight1", new Vector3(4.2f, GY + 3.55f, 10.8f), new Color(1f, 0.84f, 0.58f), 1.3f, 12f);
            PoweredLight("GroundLight2", new Vector3(-3.5f, GY + 3.55f, 21.0f), new Color(1f, 0.84f, 0.58f), 1.25f, 12f);
            PoweredLight("GroundLight3", new Vector3(4.0f, GY + 3.55f, 21.0f), new Color(1f, 0.84f, 0.58f), 1.25f, 12f);
            PoweredLight("PorchLight", new Vector3(0f, 3.35f, 7.0f), new Color(1f, 0.80f, 0.52f), 1.2f, 10f);
            // Ceiling fixture visuals (dark fixture body + lit glow cube toggled with power).
            for (int i = 0; i < 4; i++)
            {
                Vector3[] fp = { new Vector3(-5.2f, GY + 3.95f, 10.5f), new Vector3(4.2f, GY + 3.95f, 10.8f), new Vector3(-3.5f, GY + 3.95f, 21f), new Vector3(4f, GY + 3.95f, 21f) };
                Kit.Box(root, "GroundFixture" + i, fp[i], new Vector3(1.1f, 0.18f, 0.5f), m.iron, null, false);
                var glow = Kit.Box(root, "GroundFixtureLit" + i, fp[i] - new Vector3(0f, 0.11f, 0f), new Vector3(0.9f, 0.06f, 0.34f), m.lampLit, null, false);
                glow.SetActive(false);
                poweredObjects.Add(glow);
            }

            // ------------------------------------------------------------------ interior second floor
            Table2("SecondTable", new Vector3(3.0f, 0f, 19.4f), 3.0f, 1.4f);
            void Table2(string name, Vector3 center, float w, float d)
            {
                Kit.Box(root, name + "_Top", new Vector3(center.x, F2 + 0.88f, center.z), new Vector3(w, 0.14f, d), m.wood);
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        Kit.Box(root, name + "_Leg", new Vector3(center.x + sx * (w * 0.5f - 0.16f), F2 + 0.42f, center.z + sz * (d * 0.5f - 0.16f)),
                            new Vector3(0.16f, 0.84f, 0.16f), m.wood);
                Kit.Box(root, name + "_Cloth", new Vector3(center.x, F2 + 0.955f, center.z), new Vector3(w * 0.94f, 0.03f, d * 0.88f), m.trim, null, false);
            }
            // Bed in the second floor corner.
            Kit.Box(root, "BedBase", new Vector3(7.4f, F2 + 0.28f, 10.2f), new Vector3(2.2f, 0.42f, 4.4f), m.wood);
            Kit.Box(root, "BedMattress", new Vector3(7.4f, F2 + 0.58f, 10.2f), new Vector3(2.0f, 0.22f, 4.2f), m.trim, null, false);
            Kit.Box(root, "BedBlanket", new Vector3(7.4f, F2 + 0.70f, 9.6f), new Vector3(2.04f, 0.07f, 2.6f), m.candyRed, null, false);
            Kit.Box(root, "BedPillow", new Vector3(7.4f, F2 + 0.74f, 11.9f), new Vector3(1.3f, 0.16f, 0.6f), m.trim, null, false);
            // Wardrobe / shelves.
            Kit.Box(root, "Wardrobe", new Vector3(8.8f, F2 + 1.35f, 23.8f), new Vector3(1.6f, 2.7f, 2.0f), m.doorWood);
            Kit.Box(root, "WardrobeTrim", new Vector3(8.8f, F2 + 2.74f, 23.8f), new Vector3(1.8f, 0.12f, 2.2f), m.trim, null, false);
            Kit.Box(root, "UpperRug", new Vector3(2.2f, F2 + 0.02f, 11.8f), new Vector3(4.6f, 0.03f, 3.0f), m.canisterRed, null, false);
            // Railing along the second-floor stair opening east edge (shaft wall already blocks it) + north gap rail.
            Kit.Box(root, "StairRail2F", new Vector3(-5.72f, F2 + 0.55f, 16.4f), new Vector3(0.12f, 0.14f, 0.9f), m.trim, null, false);
            PoweredLight("UpperLight0", new Vector3(-2.0f, F2 + 3.55f, 12.0f), new Color(1f, 0.84f, 0.58f), 1.3f, 13f);
            PoweredLight("UpperLight1", new Vector3(4.0f, F2 + 3.55f, 20.0f), new Color(1f, 0.84f, 0.58f), 1.3f, 13f);
            for (int i = 0; i < 2; i++)
            {
                Vector3 fp = i == 0 ? new Vector3(-2f, F2 + 3.95f, 12f) : new Vector3(4f, F2 + 3.95f, 20f);
                Kit.Box(root, "UpperFixture" + i, fp, new Vector3(1.1f, 0.18f, 0.5f), m.iron, null, false);
                var glow = Kit.Box(root, "UpperFixtureLit" + i, fp - new Vector3(0f, 0.11f, 0f), new Vector3(0.9f, 0.06f, 0.34f), m.lampLit, null, false);
                glow.SetActive(false);
                poweredObjects.Add(glow);
            }

            // ------------------------------------------------------------------ interior basement
            // Pillars and debris.
            Vector3[] bPillars = { new Vector3(-4.2f, 0f, 10.6f), new Vector3(4.2f, 0f, 10.6f), new Vector3(-4.2f, 0f, 21.4f), new Vector3(4.2f, 0f, 21.4f) };
            foreach (var bp in bPillars)
            {
                Kit.Box(root, "BasementPillar", new Vector3(bp.x, BY + 1.39f, bp.z), new Vector3(0.8f, 2.78f, 0.8f), m.stone);
                Kit.Box(root, "BasementPillarCap", new Vector3(bp.x, BY + 2.66f, bp.z), new Vector3(1.05f, 0.22f, 1.05f), m.stoneDark, null, false);
            }
            TableB("BasementTable", new Vector3(-7.5f, 0f, 21.0f), 2.8f, 1.3f);
            void TableB(string name, Vector3 center, float w, float d)
            {
                Kit.Box(root, name + "_Top", new Vector3(center.x, BY + 0.88f, center.z), new Vector3(w, 0.14f, d), m.wood);
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        Kit.Box(root, name + "_Leg", new Vector3(center.x + sx * (w * 0.5f - 0.16f), BY + 0.42f, center.z + sz * (d * 0.5f - 0.16f)),
                            new Vector3(0.16f, 0.84f, 0.16f), m.wood);
            }
            Kit.Box(root, "BasementShelf", new Vector3(8.8f, BY + 1.1f, 22.6f), new Vector3(2.8f, 2.0f, 0.6f), m.wood);
            for (int k = 0; k < 4; k++)
                Kit.Box(root, "BasementShelfBoard" + k, new Vector3(8.8f, BY + 0.35f + k * 0.62f, 22.6f), new Vector3(3.0f, 0.08f, 0.75f), m.doorWood, null, false);
            Kit.Box(root, "BasementBoiler", new Vector3(-9.2f, BY + 0.9f, 10.2f), new Vector3(1.8f, 1.8f, 1.8f), m.iron);
            Kit.Cylinder(root, "BasementPipeA", new Vector3(-9.2f, BY + 2.2f, 10.2f), 0.18f, 1.4f, m.steel, null, false);
            Kit.Box(root, "BasementBoilerGlow", new Vector3(-8.28f, BY + 0.9f, 10.2f), new Vector3(0.08f, 0.4f, 0.6f), m.fairyLight, null, false);
            PoweredLight("BasementLight0", new Vector3(-4.4f, BY + 2.05f, 11.0f), new Color(0.56f, 0.74f, 1f), 1.0f, 11f);
            PoweredLight("BasementLight1", new Vector3(3.6f, BY + 2.05f, 21.0f), new Color(0.56f, 0.74f, 1f), 1.0f, 11f);

            // ------------------------------------------------------------------ pickups
            var pickups = new GingerbreadPickup[4];
            GingerbreadPickup MakePickup(int id, int kind, string nm, Vector3 pos, bool canister, Material visMat, float visScale, float yaw)
            {
                var go = new GameObject("Pickup_" + id + "_" + (canister ? "Canister" : "Key"));
                go.transform.SetParent(root, false);
                go.transform.position = pos;
                go.layer = Kit.MapLayer;
                var col = go.AddComponent<BoxCollider>();
                col.size = canister ? new Vector3(0.7f, 0.9f, 0.6f) : new Vector3(1.0f, 0.55f, 0.7f);
                col.center = Vector3.zero;
                var p = go.AddComponent<GingerbreadPickup>();
                p.Bind(id, kind, nm);
                p.holdTime = 0.7f;
                if (canister) GingerbreadKit.BuildCanisterVisual(go.transform, go.name + "_Vis", pos, m, visScale);
                else GingerbreadKit.BuildKeyVisual(go.transform, go.name + "_Vis", pos, visMat, visScale, yaw);
                // subtle marker glow
                var gl = Kit.PointLight(go.transform, pos + Vector3.up * 0.35f, canister ? new Color(1f, 0.35f, 0.25f) : new Color(1f, 0.86f, 0.4f), 0.55f, 2.6f, go.name + "_Glow");
                if (gl != null) gl.enabled = true;
                pickups[id] = p;
                pickupPoints.Add(pos);
                return p;
            }
            MakePickup(0, GingerbreadPickup.KindGeneratorKey, "Ключ зажигания", new Vector3(-0.55f, GY + 1.19f, 11.35f), false, m.keyGold, 1.0f, 20f);
            MakePickup(1, GingerbreadPickup.KindGasoline, "Канистра с бензином", new Vector3(0.95f, GY + 1.25f, 11.35f), true, m.canisterRed, 0.8f, 0f);
            MakePickup(2, GingerbreadPickup.KindFloorKey1, "Ключ от 2-го этажа", new Vector3(3.0f, F2 + 1.19f, 19.4f), false, m.keyGold, 1.0f, -15f);
            MakePickup(3, GingerbreadPickup.KindFloorKey2, "Ключ из подвала", new Vector3(-7.5f, BY + 1.19f, 21.0f), false, m.keySilver, 1.0f, 35f);

            // ------------------------------------------------------------------ generator yard
            const float genX = 15.5f, genY = 1.14f, genZ = 15.5f;
            var genRoot = new GameObject("Generator");
            genRoot.transform.SetParent(root, false);
            genRoot.transform.position = new Vector3(genX, genY, genZ);
            genRoot.layer = Kit.MapLayer;
            var genCol = genRoot.AddComponent<BoxCollider>();
            genCol.size = new Vector3(2.8f, 2.15f, 1.8f);
            genCol.center = new Vector3(0f, -0.06f, 0f);
            GameObject lampOn, lampOff;
            GingerbreadKit.BuildGeneratorVisual(genRoot.transform, new Vector3(genX, genY, genZ), m, out lampOn, out lampOff);
            var gen = genRoot.AddComponent<GingerbreadGenerator>();
            gen.holdTime = 1.6f;
            gen.lampOn = lampOn;
            gen.lampOff = lampOff;
            gen.running = false;
            // Generator pad and yard lamps/fences.
            Kit.Box(root, "GeneratorPad", new Vector3(genX, 0.03f, genZ), new Vector3(4.2f, 0.06f, 3.4f), m.stone, null, false);
            var yardFenceN = KitchenFence(root, "YardFenceN", new Vector3(16.5f, 1.8f, 22.0f), new Vector3(11f, 3.6f, 0.5f), m);
            var yardFenceE = KitchenFence(root, "YardFenceE", new Vector3(22.0f, 1.8f, 14.5f), new Vector3(0.5f, 3.6f, 15f), m);
            var yardFenceS = KitchenFence(root, "YardFenceS", new Vector3(20.0f, 1.8f, 7.0f), new Vector3(4f, 3.6f, 0.5f), m);
            Kit.Box(root, "YardFenceSnowN", new Vector3(16.5f, 3.66f, 22.0f), new Vector3(11.2f, 0.14f, 0.72f), m.snowDrift, null, false);
            Kit.Box(root, "YardFenceSnowE", new Vector3(22.0f, 3.66f, 14.5f), new Vector3(0.72f, 0.14f, 15.2f), m.snowDrift, null, false);
            // Yard lamp post (powered).
            Kit.Box(root, "YardLampPost", new Vector3(19.8f, 2.0f, 19.0f), new Vector3(0.18f, 4.0f, 0.18f), m.iron);
            Kit.Box(root, "YardLampHead", new Vector3(19.8f, 4.05f, 19.0f), new Vector3(0.55f, 0.5f, 0.55f), m.iron, null, false);
            var yardLampGlow = Kit.Prim(PrimitiveType.Sphere, root, "YardLampGlow", new Vector3(19.8f, 3.98f, 19.0f), new Vector3(0.36f, 0.36f, 0.36f), m.lampLit, null, false, false);
            yardLampGlow.SetActive(false);
            poweredObjects.Add(yardLampGlow);
            PoweredLight("YardLampLight", new Vector3(19.6f, 3.75f, 19.0f), new Color(1f, 0.82f, 0.55f), 1.15f, 15f);

            // ------------------------------------------------------------------ escape path, fences, cover
            KitchenFence(root, "EscapeFenceW", new Vector3(-3.2f, 1.3f, 28.7f), new Vector3(0.45f, 2.6f, 5.2f), m);
            KitchenFence(root, "EscapeFenceE", new Vector3(3.2f, 1.3f, 28.7f), new Vector3(0.45f, 2.6f, 5.2f), m);
            Kit.Box(root, "EscapeGateSnowW", new Vector3(-3.2f, 2.68f, 28.7f), new Vector3(0.65f, 0.14f, 5.3f), m.snowDrift, null, false);
            Kit.Box(root, "EscapeGateSnowE", new Vector3(3.2f, 2.68f, 28.7f), new Vector3(0.65f, 0.14f, 5.3f), m.snowDrift, null, false);
            // Cover pocket before the glade (no storm zone there): drifts, pines and sign.
            var driftL = GingerbreadKit.BuildSnowDrift(root, "EscapeDriftL", new Vector3(-4.4f, 1.0f, 56.4f), new Vector3(4.6f, 2.1f, 3.4f), m);
            var driftR = GingerbreadKit.BuildSnowDrift(root, "EscapeDriftR", new Vector3(4.4f, 1.0f, 56.4f), new Vector3(4.6f, 2.1f, 3.4f), m);
            shelterCenters.Add(new Vector3(-4.4f, 1.0f, 56.4f));
            shelterCenters.Add(new Vector3(4.4f, 1.0f, 56.4f));

            // ------------------------------------------------------------------ campfire glade
            Vector3 campfirePoint = new Vector3(0f, 0.02f, GZ);
            Vector3 safeCenter = new Vector3(0f, 0f, GZ);
            // Fire ring stones.
            for (int i = 0; i < 10; i++)
            {
                float a = i / 10f * Mathf.PI * 2f;
                Vector3 p = new Vector3(Mathf.Cos(a) * 1.18f, 0.13f, GZ + Mathf.Sin(a) * 1.18f);
                Kit.Ellipsoid(root, "FireRingStone" + i, p, new Vector3(0.42f, 0.24f, 0.36f), m.stone, Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f), false);
            }
            // Log benches around the fire.
            for (int i = 0; i < 3; i++)
            {
                float a = (i / 3f) * Mathf.PI * 2f + 0.5f;
                Vector3 p = new Vector3(Mathf.Cos(a) * 3.7f, 0.24f, GZ + Mathf.Sin(a) * 3.7f);
                float yaw = -a * Mathf.Rad2Deg + 90f;
                Kit.Box(root, "GladeBench" + i, p, new Vector3(2.6f, 0.34f, 0.52f), m.wood, Quaternion.Euler(0f, yaw, 0f), true);
            }
            // Warm static glade lights.
            var gladeLight = Kit.PointLight(root, new Vector3(0f, 2.7f, GZ), new Color(1f, 0.72f, 0.44f), 1.0f, 17f, "GladeWarmLight");
            Kit.PointLight(root, new Vector3(-4.0f, 2.5f, GZ - 2.4f), new Color(0.55f, 1f, 0.88f), 0.8f, 9f, "GladeStatueLight");
            Kit.PointLight(root, new Vector3(0f, 2.8f, GZ - 7.4f), new Color(1f, 0.82f, 0.58f), 0.9f, 14f, "GladeGateLight");
            // Ancient statue beside the campfire.
            Kit.AncientStatue(root, "CampfireAncientStatue", new Vector3(-4.1f, 0f, GZ - 2.4f), 0.9f, 150f);
            // Glade pine ring (skip the south entrance sector).
            for (int i = 0; i < 12; i++)
            {
                float deg = -55f + i * 26f;
                if (deg > 235f) deg -= 360f;
                float rad = deg * Mathf.Deg2Rad;
                float rr = 10.6f + Rand(-0.8f, 0.9f);
                Vector3 p = new Vector3(Mathf.Cos(rad) * rr, 0f, GZ + Mathf.Sin(rad) * rr);
                GingerbreadKit.BuildPine(root, "GladePine" + i, p, Rand(5.2f, 7.6f), m, false);
            }

            // ------------------------------------------------------------------ path pines, drifts and lamps
            // Spawn area.
            Kit.PointLight(root, new Vector3(0f, 2.4f, -433.2f), new Color(1f, 0.84f, 0.6f), 0.85f, 14f, "SpawnLampLight");

            // ---------- radio table + radio near spawn (same UltraRadio as Find The Button)
            const float radioX = 2.0f, radioZ = 14.5f, radioTableTop = GY + 0.84f, radioYaw = 180f;
            Kit.Box(root, "RadioTableTop", new Vector3(radioX, radioTableTop - 0.06f, radioZ), new Vector3(1.6f, 0.12f, 1.15f), m.wood, null, false);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Kit.Box(root, "RadioTableLeg", new Vector3(radioX + sx * 0.68f, 0.39f, radioZ + sz * 0.45f), new Vector3(0.12f, 0.78f, 0.12f), m.wood, null, false);
            int embeddedCount = UltraRadio.EmbeddedTrackCount;
            var radio = UltraRadio.Create(root, new Vector3(radioX, radioTableTop, radioZ), radioYaw, seed % Mathf.Max(1, embeddedCount));
            if (radio != null) radio.gameObject.layer = Kit.MapLayer;
            Kit.Sign(root, "RadioSign", new Vector3(radioX, 2.9f, radioZ - 0.35f), 0f, 4.8f, 1.3f, m.signBg,
                "РАДИО · E — вкл/выкл\nF7 — следующий трек\nВстроенных песен в DLL: " + embeddedCount,
                new Color(0.62f, 0.92f, 1f), 0.04f, 0.12f);

            // Extended blizzard approach (-432 -> 6) and escape (26 -> 420) ground & cover drifts
            Kit.Box(root, "StormGroundLongS", new Vector3(0f, -0.5f, -230f), new Vector3(80f, 1.0f, 480f), m.snow);
            Kit.Box(root, "StormGroundLongN", new Vector3(0f, -0.5f, 235f), new Vector3(80f, 1.0f, 440f), m.snow);
            // Continuous snow blanket and solid snow banks lining the full approach and escape routes.
            Kit.Box(root, "SnowBlanketApproach", new Vector3(0f, 0.005f, -231f), new Vector3(58f, 0.02f, 412f), m.snowDrift, null, false);
            Kit.Box(root, "SnowBlanketEscape", new Vector3(0f, 0.005f, 248f), new Vector3(58f, 0.02f, 356f), m.snowDrift, null, false);
            PathStrip("PathApproachLong", new Vector3(0f, 0.02f, -231f), new Vector3(5.4f, 0.04f, 408f));
            PathStrip("PathEscapeLong", new Vector3(0f, 0.02f, 248f), new Vector3(5.4f, 0.04f, 340f));
            Kit.Box(root, "ApproachBankW_Full", new Vector3(-4.8f, 0.18f, -231f), new Vector3(4.2f, 0.36f, 408f), m.snowDrift, null, false);
            Kit.Box(root, "ApproachBankE_Full", new Vector3(4.8f, 0.18f, -231f), new Vector3(4.2f, 0.36f, 408f), m.snowDrift, null, false);
            Kit.Box(root, "EscapeBankW_Full", new Vector3(-4.8f, 0.18f, 248f), new Vector3(4.2f, 0.36f, 340f), m.snowDrift, null, false);
            Kit.Box(root, "EscapeBankE_Full", new Vector3(4.8f, 0.18f, 248f), new Vector3(4.2f, 0.36f, 340f), m.snowDrift, null, false);
            for (float pz = -426f; pz <= -38f; pz += 14f)
            {
                float xo = 10.5f + Rand(0f, 5.5f);
                GingerbreadKit.BuildPine(root, "ApproachPineW_" + (int)Mathf.Abs(pz), new Vector3(-xo, 0f, pz), Rand(5.0f, 8.2f), m, false);
                GingerbreadKit.BuildPine(root, "ApproachPineE_" + (int)Mathf.Abs(pz), new Vector3(xo, 0f, pz + Rand(-3f, 3f)), Rand(5.0f, 8.2f), m, false);
            }
            for (float pz = 90f; pz <= GZ - 14f; pz += 14f)
            {
                float xo = 10.5f + Rand(0f, 5.5f);
                GingerbreadKit.BuildPine(root, "EscapePineW_" + (int)pz, new Vector3(-xo, 0f, pz), Rand(5.0f, 8.2f), m, false);
                GingerbreadKit.BuildPine(root, "EscapePineE_" + (int)pz, new Vector3(xo, 0f, pz + Rand(-3f, 3f)), Rand(5.0f, 8.2f), m, false);
            }
            for (float sz = -400f; sz <= -30f; sz += 36f)
            {
                float sx = ((int)(Mathf.Abs(sz) / 36f) % 2 == 0) ? -7.5f : 7.5f;
                Vector3 sdp = new Vector3(sx, 0.85f, sz);
                GingerbreadKit.BuildSnowDrift(root, "ApproachDrift_" + (int)Mathf.Abs(sz), sdp, new Vector3(5.5f, 1.7f, 4.2f), m, true);
                shelterCenters.Add(sdp);
                Kit.PointLight(root, new Vector3(0f, 2.8f, sz), new Color(1f, 0.80f, 0.48f), 0.7f, 16f, "ApproachLamp_" + (int)Mathf.Abs(sz));
            }
            for (float nz = 55f; nz <= GZ - 20f; nz += 38f)
            {
                float nx = ((int)(nz / 38f) % 2 == 0) ? -7.2f : 7.2f;
                Vector3 edp = new Vector3(nx, 0.85f, nz);
                GingerbreadKit.BuildSnowDrift(root, "EscapeDrift_" + (int)nz, edp, new Vector3(5.2f, 1.7f, 4.0f), m, true);
                shelterCenters.Add(edp);
                Kit.PointLight(root, new Vector3(0f, 2.8f, nz), new Color(1f, 0.76f, 0.42f), 0.7f, 16f, "EscapeLamp_" + (int)nz);
            }

            // Path pines, drifts, cover pocket.
            Vector3[] pathPines =
            {
                new Vector3(-7.5f, 0f, -28f), new Vector3(8.2f, 0f, -26.5f), new Vector3(-8.8f, 0f, -22f), new Vector3(9.0f, 0f, -20.5f),
                new Vector3(-7.2f, 0f, -15.5f), new Vector3(7.8f, 0f, -14.5f), new Vector3(-9.4f, 0f, -9.5f), new Vector3(9.1f, 0f, -7f),
                new Vector3(-8.2f, 0f, -1.5f), new Vector3(8.4f, 0f, 0.8f), new Vector3(-10.5f, 0f, 4.2f), new Vector3(12.5f, 0f, 1.2f),
                new Vector3(-15.5f, 0f, 8.5f), new Vector3(-16.8f, 0f, 18f), new Vector3(-16f, 0f, 24f), new Vector3(19.5f, 0f, 3.2f),
                new Vector3(-9.2f, 0f, 29f), new Vector3(9.6f, 0f, 28.5f), new Vector3(-11.2f, 0f, 34.5f), new Vector3(11.5f, 0f, 35.2f),
                new Vector3(-12.6f, 0f, 41f), new Vector3(12.2f, 0f, 42f), new Vector3(-9.4f, 0f, 45.2f), new Vector3(9.8f, 0f, 44.6f),
                new Vector3(-12f, 0f, 49.5f), new Vector3(12.4f, 0f, 50f), new Vector3(-9.8f, 0f, 58f), new Vector3(10.6f, 0f, 59.5f),
                new Vector3(-12.4f, 0f, 64.5f), new Vector3(12.8f, 0f, 66f), new Vector3(-13f, 0f, 72f), new Vector3(12.6f, 0f, 73.5f),
                new Vector3(-10.2f, 0f, 78f), new Vector3(10.6f, 0f, 79f), new Vector3(-14f, 0f, 85.5f), new Vector3(14.2f, 0f, 86.5f)
            };
            for (int i = 0; i < pathPines.Length; i++)
                GingerbreadKit.BuildPine(root, "PathPine" + i, pathPines[i], Rand(4.8f, 7.4f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftSpawnL", new Vector3(-5.8f, 0.7f, -29.5f), new Vector3(4.8f, 1.5f, 3.4f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftSpawnR", new Vector3(5.6f, 0.7f, -29.8f), new Vector3(4.8f, 1.5f, 3.4f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftCoverL", new Vector3(-5.4f, 0.8f, -14.0f), new Vector3(4.4f, 1.7f, 3.0f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftCoverR", new Vector3(5.2f, 0.8f, -14.2f), new Vector3(4.4f, 1.7f, 3.0f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftPathL", new Vector3(-6.8f, 0.6f, -4.5f), new Vector3(4.0f, 1.3f, 5.0f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftPathR", new Vector3(6.8f, 0.6f, -2.2f), new Vector3(4.0f, 1.3f, 4.4f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftEscapeL", new Vector3(-8.2f, 0.7f, 37f), new Vector3(4.6f, 1.5f, 5.6f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftEscapeR", new Vector3(8.0f, 0.7f, 39f), new Vector3(4.6f, 1.5f, 5.4f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftEscape2L", new Vector3(-8.4f, 0.7f, 63.5f), new Vector3(4.6f, 1.5f, 5.2f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftEscape2R", new Vector3(8.3f, 0.7f, 66.5f), new Vector3(4.6f, 1.5f, 5.4f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftEscape3L", new Vector3(-8.2f, 0.7f, 75.5f), new Vector3(4.6f, 1.5f, 5.0f), m, false);
            GingerbreadKit.BuildSnowDrift(root, "DriftEscape3R", new Vector3(8.0f, 0.7f, 74.2f), new Vector3(4.6f, 1.5f, 5.0f), m, false);
            // Warm path lanterns (always on, low intensity).
            Vector3[] lanternPos = { new Vector3(4.4f, 0f, -20f), new Vector3(-4.5f, 0f, -13.8f), new Vector3(4.5f, 0f, 2.2f), new Vector3(13.5f, 0f, 5.2f), new Vector3(-5.8f, 0f, 28.6f), new Vector3(5.6f, 0f, 44.2f), new Vector3(-4.6f, 0f, 56.2f), new Vector3(5.4f, 0f, 70f), new Vector3(-4.8f, 0f, 80.5f) };
            for (int i = 0; i < lanternPos.Length; i++)
            {
                Vector3 lp = lanternPos[i];
                Kit.Box(root, "LanternPost" + i, lp + Vector3.up * 1.0f, new Vector3(0.12f, 2.0f, 0.12f), m.iron, null, false);
                var lg = Kit.Prim(PrimitiveType.Cube, root, "LanternGlow" + i, lp + Vector3.up * 2.1f, new Vector3(0.34f, 0.42f, 0.34f), m.fairyLight, null, false, false);
                Kit.PointLight(root, lp + Vector3.up * 2.05f, new Color(1f, 0.78f, 0.48f), 0.85f, 10f, "LanternLight" + i);
            }


            // Objectives and hints are rendered on-screen by UltraGenUI (no world billboards).
            TextMesh tm = null;

            // ------------------------------------------------------------------ food crates
            int crateIdx = 0;
            void AddCrate(Vector3 pos, float yaw)
            {
                crateIdx++;
                Transform lidPivot; Renderer lidR;
                var crate = CrateKit.Create(root, "GingerbreadCrate_" + crateIdx, pos, 1.15f, yaw, true, out lidPivot, out lidR);
                var oc = crate.AddComponent<UltraOpenCrate>();
                oc.timeToOpen = 5.5f;
                oc.lootKind = LootKind.Food;
                oc.lootCountMin = 2;
                oc.lootCountMax = 3;
                oc.label = "Открыть ящик с едой";
                oc.Bind(crateIdx, lidPivot, lidR, new Vector3(0f, -0.28f, 0f));
                cratePoints.Add(pos);
            }
            const float cs = 0.575f;
            AddCrate(new Vector3(-8.4f, GY + cs, 9.0f), 15f);
            AddCrate(new Vector3(8.6f, GY + cs, 21.4f), -12f);
            AddCrate(new Vector3(8.2f, F2 + cs, 22.0f), 22f);
            AddCrate(new Vector3(-3.0f, F2 + cs, 8.1f), 0f);
            AddCrate(new Vector3(-3.3f, BY + cs, 10.2f), 28f);
            AddCrate(new Vector3(2.0f, BY + cs, 22.4f), -18f);
            AddCrate(new Vector3(3.6f, 0.575f, 46.4f), 10f);
            AddCrate(new Vector3(-3.5f, 0.575f, 57.4f), 25f);
            AddCrate(new Vector3(3.4f, 0.575f, 59.2f), -15f);

            // ------------------------------------------------------------------ man (Мазеллов)
            Vector3 manSpawn = new Vector3(0f, GY, 8.8f);
            GameObject manObject;
            var manComp = GingerbreadKit.BuildManVisual(root, manSpawn, 180f, m, out manObject);
            manObject.SetActive(true);

            // ------------------------------------------------------------------ storm zones & entrance trigger
            void AddStorm(string name, Vector3 center, Vector3 size, bool escapeOnly)
            {
                var go = Kit.TriggerBox(root, name, center, size);
                stormObjects.Add(go);
                stormCenters.Add(center);
                stormSizes.Add(size);
                stormEscape.Add(escapeOnly);
            }
            // Exposed bands cover the full playable width so nobody can skirt the storm;
            // calm pockets: spawn (-34..-27.5), before the porch (-16.5..-13.5), the
            // mid-escape cover pocket (53.2..58.6) and the glade itself (z >= 81).
            // Escape rooms: EscapeA 26.0..53.2, EscapeB 58.6..81.0 (49.6 m of storm vs 21.2 m before).
            AddStorm("StormZone_ApproachLong", new Vector3(0f, 3.0f, -227.75f), new Vector3(56f, 10f, 400.5f), false); // z -428.0 .. -27.5
            AddStorm("StormZone_ApproachA", new Vector3(0f, 3.0f, -22.0f), new Vector3(46f, 8f, 11.0f), false);
            AddStorm("StormZone_ApproachB", new Vector3(0f, 3.0f, -5.75f), new Vector3(46f, 8f, 15.5f), false);
            AddStorm("StormZone_EscapeA", new Vector3(0f, 3.0f, 39.6f), new Vector3(46f, 8f, 27.2f), true);
            AddStorm("StormZone_EscapeB", new Vector3(0f, 3.0f, 69.8f), new Vector3(46f, 8f, 22.4f), true);
            AddStorm("StormZone_EscapeLong", new Vector3(0f, 3.0f, 244.5f), new Vector3(56f, 10f, 327.0f), true);     // z 81.0 .. 408.0

            var entranceTrigger = Kit.TriggerBox(root, "EntranceTrigger", new Vector3(0f, 2.0f, 4.7f), new Vector3(9.2f, 4.0f, 5.2f));

            // ------------------------------------------------------------------ runtime wiring
            var rtGo = new GameObject("GingerbreadHouseRuntime");
            rtGo.transform.SetParent(root, false);
            var rt = rtGo.AddComponent<GingerbreadHouseRuntime>();
            rt.env = env;
            rt.spawnPoint = new Vector3(0f, 0.15f, -432f);
            rt.entrancePoint = new Vector3(0f, 0.2f, 4.7f);
            rt.entranceRadius = 4.6f;
            rt.generatorPoint = new Vector3(genX, genY, genZ);
            rt.campfirePoint = campfirePoint;
            rt.safeZoneCenter = safeCenter;
            rt.safeZoneRadius = 12f;
            rt.shelterCenters = shelterCenters.ToArray();
            rt.shelterRadius = 5.5f;
            rt.manSpawnPoint = manSpawn;
            rt.escapeGatePoint = new Vector3(0f, 1.7f, 25.75f);
            rt.frontDoorBlocker = frontDoorBlocker;
            rt.floor2Blocker = floor2Blocker;
            rt.basementBlocker = basementBlocker;
            rt.hatch = hatchComp;
            rt.hatchClosedSign = hatchClosedSign;
            rt.hatchOpenSign = hatchOpenSign;
            hatchComp.runtime = rt;
            rt.palisadeGate = palisadeGate;
            rt.manObject = manObject;
            rt.man = manComp;
            rt.generatorObject = genRoot;
            rt.generator = gen;
            rt.pickups = pickups;
            rt.poweredObjects = poweredObjects.ToArray();
            rt.poweredLights = poweredLights.ToArray();
            rt.objectiveText = tm;
            rt.stormZoneObjects = stormObjects.ToArray();
            rt.stormZoneCenters = stormCenters.ToArray();
            rt.stormZoneSizes = stormSizes.ToArray();
            rt.stormZoneEscape = stormEscape.ToArray();
            rt.pickupPoints = pickupPoints.ToArray();
            rt.cratePoints = cratePoints.ToArray();
            rt.foodCrateCount = crateIdx;
            rt.playersRequired = Mathf.Max(1, plan != null ? plan.Players : 1);
            rt.stormCycleEnabled = true;
            // Same cadence as LavaFloor: first event after 11 s, active 9 s, calm between events 19 s.
            rt.stormInitialDelay = 11f;
            rt.stormOnDuration = 9f;
            rt.stormOffDuration = 13f;
            rt.stormOffMin = 8f;
            rt.stormOffMax = 18f;
            rt.stormTouchGrace = 0.5f;
            rt.petrifyPerTouch = 1.25f;
            rt.safeZoneRadius = 7f;
            gen.runtime = rt;

            // Blizzard visuals (Alpine-style wind-driven snow streaks/puffs, wraps around the local player).
            var fxGo = new GameObject("UltraBlizzardFx");
            fxGo.transform.SetParent(rtGo.transform, false);
            fxGo.transform.position = new Vector3(0f, 3f, 0f);
            var blizzardFx = fxGo.AddComponent<UltraBlizzardFx>();
            blizzardFx.runtime = rt;
            blizzardFx.Build();
            rt.blizzardFx = blizzardFx;
            var fpGo = new GameObject("SnowFootprints");
            fpGo.transform.SetParent(root, false);
            var fpTracker = fpGo.AddComponent<SnowFootprintTracker>();
            fpTracker.runtime = rt;
            for (int i = 0; i < stormObjects.Count; i++)
            {
                var zc = stormObjects[i].AddComponent<GingerbreadStormZone>();
                zc.runtime = rt;
                zc.isEscapeZone = stormEscape[i];
            }
            var ec = entranceTrigger.AddComponent<GingerbreadEntranceZone>();
            ec.runtime = rt;

            // ------------------------------------------------------------------ ambient vfx
            UltraVfx.Ambient(root, "GingerbreadSnowMotes", new Vector3(0f, 4.0f, 31f), new Vector3(46f, 9f, 130f), new Color(0.82f, 0.9f, 1f), 40);
            UltraVfx.Ambient(root, "GingerbreadGladeEmbers", new Vector3(0f, 1.8f, GZ - 0.5f), new Vector3(14f, 4f, 14f), new Color(1f, 0.7f, 0.35f), 16);

            res.spawnPoint = rt.spawnPoint;
            res.spawnYaw = 0f;
            res.checkpointPoint = rt.spawnPoint;
            res.checkpointYaw = 0f;
            res.campfirePoint = campfirePoint;
            res.runtime = rt;
            res.fallLimitY = -12f;
            res.maxLegalY = 11f;
            Plugin.Log.LogInfo($"[Gingerbread] house=22x20 floors=3(ground+2nd+basement) spawn={rt.spawnPoint} entrance={rt.entrancePoint} generator=({genX},{genY},{genZ}) campfire={campfirePoint} pickups={pickups.Length} crates={crateIdx} stormZones={stormObjects.Count} delay={rt.stormInitialDelay}s on={rt.stormOnDuration}s off={rt.stormOffDuration}s petrify={rt.petrifyPerTouch} blizzardFx={blizzardFx.streakCount}+{blizzardFx.puffCount} radio=UltraRadio({embeddedCount} tracks) man=Мазеллов(21) damage=20-40/15%40-80/3%100 statue=ancient seed={seed}");
            return res;
        }

        private static GameObject KitchenFence(Transform root, string name, Vector3 center, Vector3 size, GingerbreadMats m)
        {
            var go = Kit.Box(root, name, center + Vector3.up * 0f, size, m.gingerWall);
            Kit.NoClimb(go);
            // dark wood posts along the long axis
            bool alongX = size.x >= size.z;
            float len = alongX ? size.x : size.z;
            int posts = Mathf.Max(2, Mathf.RoundToInt(len / 1.6f) + 1);
            for (int i = 0; i < posts; i++)
            {
                float t = posts <= 1 ? 0f : (i / (float)(posts - 1) - 0.5f);
                Vector3 p = alongX ? center + new Vector3(t * size.x, 0f, 0f) : center + new Vector3(0f, 0f, t * size.z);
                Kit.Box(go.transform, name + "_Post" + i, new Vector3(p.x, 1.85f, p.z), new Vector3(alongX ? 0.22f : size.x + 0.14f, 3.7f, alongX ? size.z + 0.14f : 0.22f), m.wood, null, false);
            }
            return go;
        }
    }
}
