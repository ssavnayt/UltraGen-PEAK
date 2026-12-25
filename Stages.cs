using System;
using UnityEngine;

namespace UltraGen
{
    public class StageResult
    {
        public StageEnv env;
        public Vector3 spawnPoint;
        public float spawnYaw;
        public Vector3 checkpointPoint;
        public float checkpointYaw;
        public Vector3 campfirePoint;
        public UltraStageRuntime runtime;
        /// <summary>If local player's torso center falls below this Y, warp back to checkpoint. NegativeInfinity disables.</summary>
        public float fallLimitY = float.NegativeInfinity;
        /// <summary>HP fraction (0.05 = 5 HP) applied when the fallLimitY safety warps the player back to the checkpoint.</summary>
        public float fallDamage = 0f;
        /// <summary>Anti-cheat: sustained torso centre above this Y in a modded stage counts as out-of-bounds/fly.</summary>
        public float maxLegalY = 80f;
    }

    public static class StageFactory
    {
        public static StageResult Build(ModStage stage, Transform arena, RunPlan plan, int stageIndex)
        {
            int seed = (int)(PlanGenerator.DeriveSeed(plan.Seed, stageIndex) & 0x7fffffff);
            GeoDump.Begin(stage.ToString());
            try
            {
                switch (stage)
                {
                    case ModStage.RobloxParkour: return RobloxParkourStage.Build(arena, plan, stageIndex);
                    case ModStage.LongRoad: return LongRoadStage.Build(arena, plan, stageIndex);
                    case ModStage.Backrooms: return BackroomsStage.Build(arena, plan, stageIndex, seed);
                    case ModStage.Minefield: return MinefieldStage.Build(arena, plan, stageIndex, seed);
                    case ModStage.LavaFloor: return LavaFloorStage.Build(arena, plan, stageIndex, seed);
                    case ModStage.TowerOfHell: return TowerOfHellStage.Build(arena, plan, stageIndex, seed);
                    case ModStage.FindTheButton: return FindTheButtonStage.Build(arena, plan, stageIndex, seed);
                    case ModStage.MinecraftParkour: return MinecraftParkourStage.Build(arena, plan, stageIndex, seed);
                    case ModStage.GingerbreadHouse: return GingerbreadHouseStage.Build(arena, plan, stageIndex, seed);
                    case ModStage.RedLightGreenLight: return RedLightGreenLightStage.Build(arena, plan, stageIndex, seed);
                }
                return null;
            }
            finally { GeoDump.End(); }
        }
    }

    public enum VehicleKind : byte
    {
        Car = 0,
        SportsCar = 1,
        Van = 2,
        Bus = 3,
        Truck = 4,
        Motorcycle = 5
    }

    /// <summary>Shared helpers for building cars & trains with the UltraVehicle hazard component.</summary>
    public static class VehicleKit
    {
        public static GameObject Car(Transform parent, string name, Vector3 pos, int axis, float minPos, float maxPos, float speed, Color color,
            string message = "Машина сбила! −50 HP", float knockback = 11f, bool truck = false, float scale = 1f, float yaw = 0f,
            float damageOverride = -1f, float lateralDelta = 0f, float lateralStart = 0.26f, float lateralEnd = 0.52f)
        {
            return Vehicle(parent, name, pos, axis, minPos, maxPos, speed, color, message, knockback,
                truck ? VehicleKind.Truck : VehicleKind.Car, scale, yaw, damageOverride, lateralDelta, lateralStart, lateralEnd);
        }

        /// <summary>Builds any LongRoad traffic vehicle type with a shared trigger collider and deterministic drive.</summary>
        public static GameObject Vehicle(Transform parent, string name, Vector3 pos, int axis, float minPos, float maxPos, float speed, Color color,
            string message = "Машина сбила! −50 HP", float knockback = 11f, VehicleKind kind = VehicleKind.Car, float scale = 1f, float yaw = 0f,
            float damageOverride = -1f, float lateralDelta = 0f, float lateralStart = 0.26f, float lateralEnd = 0.52f,
            bool roadTraffic = false, bool useSpawnCycle = false, float firstSpawnDelay = 0f,
            float respawnDelayMin = 2.5f, float respawnDelayMax = 9f, int rngSeed = 0, bool accidentEnabled = false, float accidentChance = 0.02f)
        {
            float len, h, width, wheelR, wheelThick, wheelZ;
            float[] wheelX;
            switch (kind)
            {
                case VehicleKind.SportsCar:
                    len = 4.5f; h = 1.32f; width = 2.2f; wheelR = 0.39f; wheelThick = 0.26f; wheelZ = 1.02f; wheelX = new[] { 1.46f, -1.46f }; break;
                case VehicleKind.Van:
                    len = 5.3f; h = 2.3f; width = 2.3f; wheelR = 0.42f; wheelThick = 0.30f; wheelZ = 1.00f; wheelX = new[] { 1.72f, -1.72f }; break;
                case VehicleKind.Bus:
                    len = 8.4f; h = 2.95f; width = 2.5f; wheelR = 0.46f; wheelThick = 0.36f; wheelZ = 1.08f; wheelX = new[] { 2.65f, -2.65f }; break;
                case VehicleKind.Truck:
                    len = 6.6f; h = 2.5f; width = 2.25f; wheelR = 0.4f; wheelThick = 0.32f; wheelZ = 0.98f; wheelX = new[] { 2.15f, -1.55f }; break;
                case VehicleKind.Motorcycle:
                    len = 2.35f; h = 1.8f; width = 0.88f; wheelR = 0.33f; wheelThick = 0.14f; wheelZ = 0f; wheelX = new[] { 0.78f, -0.78f }; break;
                default:
                    len = 4.3f; h = 1.75f; width = 2.25f; wheelR = 0.4f; wheelThick = 0.28f; wheelZ = 0.98f; wheelX = new[] { 1.35f, -1.35f }; break;
            }
            float wheelCy = -0.85f + wheelR; // keeps tyre bottoms at local -0.85 (world road surface after scale)
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            var root = Kit.Box(parent, name, pos + new Vector3(0f, 0.15f, 0f), new Vector3(len, h, width), null, q, true, true);
            // make invisible collider (trigger) and add visuals as children
            var mr = root.GetComponent<MeshRenderer>();
            if (mr != null) UnityEngine.Object.Destroy(mr);
            var col = root.GetComponent<BoxCollider>();
            if (col != null) { col.isTrigger = true; col.center = new Vector3(0f, 0f, 0f); col.size = new Vector3(len, h, width); }
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false;
            var bodyMat = Kit.Lit("car_" + ColorUtility.ToHtmlStringRGB(color), color, null, 0.55f, 0.25f);
            var darkMat = Kit.Solid("car_dark", "#15181d", 0.25f, 0.2f);
            var glassMat = Kit.Lit("car_glass", new Color(0.35f, 0.55f, 0.72f), null, 0.85f, 0.1f, new Color(0.05f, 0.1f, 0.14f));
            var headMat = Kit.Emissive("car_headlight", "#fff3b0", 2.6f);
            var tailMat = Kit.Emissive("car_taillight", "#ff3b2f", 1.8f);
            Transform vis = new GameObject("Vis").transform;
            vis.SetParent(root.transform, false);
            vis.position = root.transform.position;
            float dir = speed >= 0f ? 1f : -1f;
            Vector3 baseC = pos + new Vector3(0f, 0.15f, 0f);
            Func<float, float, float, Vector3> W = (x, y, z) => baseC + q * new Vector3(x * dir, y, z);
            var wheelMat = Kit.Solid("car_wheel", "#101114", 0.15f);

            if (kind == VehicleKind.Motorcycle)
            {
                // --- motorcycle + rider (narrow silhouette, distinct handling stats) ---
                Kit.Cylinder(vis, "WheelF", W(0.78f, wheelCy, 0f), wheelR, wheelThick, wheelMat, q * Quaternion.Euler(90f, 0f, 0f), false);
                Kit.Cylinder(vis, "WheelR", W(-0.78f, wheelCy, 0f), wheelR, wheelThick, wheelMat, q * Quaternion.Euler(90f, 0f, 0f), false);
                Kit.Box(vis, "Frame", W(0f, -0.08f, 0f), new Vector3(1.32f, 0.30f, 0.34f), bodyMat, q, false);
                Kit.Box(vis, "Engine", W(0.02f, -0.22f, 0f), new Vector3(0.62f, 0.32f, 0.38f), darkMat, q, false);
                Kit.Box(vis, "Tank", W(0.14f, 0.20f, 0f), new Vector3(0.62f, 0.28f, 0.44f), bodyMat, q, false);
                Kit.Box(vis, "Seat", W(-0.48f, 0.25f, 0f), new Vector3(0.62f, 0.14f, 0.4f), darkMat, q, false);
                Kit.Box(vis, "Tail", W(-0.92f, 0.24f, 0f), new Vector3(0.5f, 0.18f, 0.32f), bodyMat, q, false);
                Kit.Box(vis, "Fork", W(0.70f, 0.08f, 0f), new Vector3(0.12f, 0.78f, 0.12f), Kit.Solid("moto_fork", "#9aa0aa", 0.5f, 0.6f), q * Quaternion.Euler(0f, 0f, -18f), false);
                Kit.Box(vis, "Handlebar", W(0.58f, 0.56f, 0f), new Vector3(0.08f, 0.08f, 0.78f), darkMat, q, false);
                Kit.Box(vis, "Headlight", W(0.68f, 0.32f, 0f), new Vector3(0.14f, 0.22f, 0.26f), headMat, q, false);
                Kit.Box(vis, "Taillight", W(-1.19f, 0.22f, 0f), new Vector3(0.08f, 0.14f, 0.22f), tailMat, q, false);
                Kit.Box(vis, "Exhaust", W(-0.55f, -0.36f, 0.26f), new Vector3(0.85f, 0.1f, 0.12f), Kit.Solid("moto_chrome", "#b9bec7", 0.6f, 0.8f), q, false);
                // rider
                Kit.Box(vis, "RiderTorso", W(-0.20f, 0.66f, 0f), new Vector3(0.40f, 0.58f, 0.46f), bodyMat, q * Quaternion.Euler(0f, 0f, 14f), false);
                Kit.Sphere(vis, "RiderHelmet", W(-0.02f, 1.12f, 0f), 0.36f, Kit.Solid("moto_helmet", "#20232a", 0.45f, 0.2f), q, false);
                Kit.Box(vis, "RiderVisor", W(0.16f, 1.13f, 0f), new Vector3(0.06f, 0.13f, 0.26f), glassMat, q, false);
                Kit.Box(vis, "RiderArmL", W(0.16f, 0.78f, 0.25f), new Vector3(0.52f, 0.12f, 0.12f), bodyMat, q * Quaternion.Euler(0f, 0f, -10f), false);
                Kit.Box(vis, "RiderArmR", W(0.16f, 0.78f, -0.25f), new Vector3(0.52f, 0.12f, 0.12f), bodyMat, q * Quaternion.Euler(0f, 0f, -10f), false);
                Kit.Box(vis, "RiderLegL", W(-0.22f, 0.12f, 0.30f), new Vector3(0.5f, 0.2f, 0.16f), darkMat, q * Quaternion.Euler(0f, 0f, 18f), false);
                Kit.Box(vis, "RiderLegR", W(-0.22f, 0.12f, -0.30f), new Vector3(0.5f, 0.2f, 0.16f), darkMat, q * Quaternion.Euler(0f, 0f, 18f), false);
            }
            else if (kind == VehicleKind.Truck)
            {
                Kit.Box(vis, "Cargo", W(-1.1f, 0.55f, 0f), new Vector3(4.3f, 1.85f, 2.25f), Kit.Solid("truck_cargo", "#d8dbe0", 0.2f), q, false);
                Kit.Box(vis, "CargoStripe", W(-1.1f, 0.55f, 1.14f), new Vector3(4.1f, 0.36f, 0.04f), Kit.Solid("truck_stripe", "#e04835", 0.2f), q, false);
                Kit.Box(vis, "CargoStripeB", W(-1.1f, 0.55f, -1.14f), new Vector3(4.1f, 0.36f, 0.04f), Kit.Solid("truck_stripe", "#e04835", 0.2f), q, false);
                Kit.Box(vis, "Cab", W(2.15f, 0.28f, 0f), new Vector3(2.0f, 1.65f, 2.2f), bodyMat, q, false);
                Kit.Box(vis, "Windshield", W(2.85f, 0.62f, 0f), new Vector3(0.16f, 0.6f, 1.9f), glassMat, q, false);
                Kit.Box(vis, "HeadlightL", W(3.18f, -0.18f, 0.75f), new Vector3(0.1f, 0.25f, 0.42f), headMat, q, false);
                Kit.Box(vis, "HeadlightR", W(3.18f, -0.18f, -0.75f), new Vector3(0.1f, 0.25f, 0.42f), headMat, q, false);
                Kit.Box(vis, "TaillightL", W(-3.28f, -0.25f, 0.82f), new Vector3(0.08f, 0.22f, 0.36f), tailMat, q, false);
                Kit.Box(vis, "TaillightR", W(-3.28f, -0.25f, -0.82f), new Vector3(0.08f, 0.22f, 0.36f), tailMat, q, false);
                Kit.Box(vis, "Bumper", W(3.18f, -0.55f, 0f), new Vector3(0.2f, 0.28f, 2.15f), darkMat, q, false);
            }
            else if (kind == VehicleKind.SportsCar)
            {
                Kit.Box(vis, "Body", W(0f, -0.08f, 0f), new Vector3(4.45f, 0.62f, 2.1f), bodyMat, q, false);
                Kit.Box(vis, "Nose", W(1.75f, -0.26f, 0f), new Vector3(1.05f, 0.34f, 2.02f), bodyMat, q, false);
                Kit.Box(vis, "Cabin", W(-0.28f, 0.38f, 0f), new Vector3(1.72f, 0.46f, 1.72f), bodyMat, q, false);
                Kit.Box(vis, "Windshield", W(0.62f, 0.42f, 0f), new Vector3(0.14f, 0.34f, 1.58f), glassMat, q, false);
                Kit.Box(vis, "Stripe", W(0.1f, 0.235f, 0f), new Vector3(3.9f, 0.03f, 0.28f), Kit.Solid("sports_stripe", "#e6e8f0", 0.3f), q, false);
                Kit.Box(vis, "Spoiler", W(-2.02f, 0.46f, 0f), new Vector3(0.42f, 0.08f, 2.0f), darkMat, q, false);
                Kit.Box(vis, "SpoilerPostL", W(-1.95f, 0.30f, 0.72f), new Vector3(0.12f, 0.28f, 0.12f), darkMat, q, false);
                Kit.Box(vis, "SpoilerPostR", W(-1.95f, 0.30f, -0.72f), new Vector3(0.12f, 0.28f, 0.12f), darkMat, q, false);
                Kit.Box(vis, "Bumper", W(2.23f, -0.25f, 0f), new Vector3(0.18f, 0.28f, 2.05f), darkMat, q, false);
                Kit.Box(vis, "HeadlightL", W(2.2f, 0.0f, 0.72f), new Vector3(0.12f, 0.16f, 0.4f), headMat, q, false);
                Kit.Box(vis, "HeadlightR", W(2.2f, 0.0f, -0.72f), new Vector3(0.12f, 0.16f, 0.4f), headMat, q, false);
                Kit.Box(vis, "TaillightL", W(-2.24f, 0.06f, 0.72f), new Vector3(0.08f, 0.14f, 0.4f), tailMat, q, false);
                Kit.Box(vis, "TaillightR", W(-2.24f, 0.06f, -0.72f), new Vector3(0.08f, 0.14f, 0.4f), tailMat, q, false);
                // Wheel-arch flares aligned with the sports car's wider wheels (z = ±1.02).
                for (int s = -1; s <= 1; s += 2)
                {
                    Kit.Box(vis, "ArchF" + s, W(1.46f, -0.30f, s * 1.08f), new Vector3(1.02f, 0.16f, 0.12f), darkMat, q, false);
                    Kit.Box(vis, "ArchR" + s, W(-1.46f, -0.30f, s * 1.08f), new Vector3(1.02f, 0.16f, 0.12f), darkMat, q, false);
                }
            }
            else if (kind == VehicleKind.Van)
            {
                Kit.Box(vis, "BodyLower", W(0f, -0.05f, 0f), new Vector3(5.0f, 0.98f, 2.16f), bodyMat, q, false);
                Kit.Box(vis, "BodyUpper", W(-0.35f, 0.68f, 0f), new Vector3(4.25f, 0.92f, 2.08f), bodyMat, q, false);
                Kit.Box(vis, "Windshield", W(1.62f, 0.64f, 0f), new Vector3(0.16f, 0.62f, 1.88f), glassMat, q, false);
                Kit.Box(vis, "RoofRailL", W(-0.4f, 1.17f, 0.92f), new Vector3(3.9f, 0.08f, 0.12f), darkMat, q, false);
                Kit.Box(vis, "RoofRailR", W(-0.4f, 1.17f, -0.92f), new Vector3(3.9f, 0.08f, 0.12f), darkMat, q, false);
                Kit.Box(vis, "SidePanelL", W(-0.45f, 0.68f, 1.045f), new Vector3(3.15f, 0.66f, 0.04f), Kit.Solid("van_panel", "#c9ccd2", 0.3f), q, false);
                Kit.Box(vis, "SidePanelR", W(-0.45f, 0.68f, -1.045f), new Vector3(3.15f, 0.66f, 0.04f), Kit.Solid("van_panel", "#c9ccd2", 0.3f), q, false);
                Kit.Box(vis, "SideWindowL", W(1.1f, 0.72f, 1.06f), new Vector3(0.92f, 0.46f, 0.05f), glassMat, q, false);
                Kit.Box(vis, "SideWindowR", W(1.1f, 0.72f, -1.06f), new Vector3(0.92f, 0.46f, 0.05f), glassMat, q, false);
                Kit.Box(vis, "BumperF", W(2.46f, -0.33f, 0f), new Vector3(0.18f, 0.3f, 2.1f), darkMat, q, false);
                Kit.Box(vis, "BumperR", W(-2.46f, -0.33f, 0f), new Vector3(0.18f, 0.3f, 2.1f), darkMat, q, false);
                Kit.Box(vis, "HeadlightL", W(2.45f, -0.02f, 0.76f), new Vector3(0.1f, 0.2f, 0.38f), headMat, q, false);
                Kit.Box(vis, "HeadlightR", W(2.45f, -0.02f, -0.76f), new Vector3(0.1f, 0.2f, 0.38f), headMat, q, false);
                Kit.Box(vis, "TaillightL", W(-2.52f, 0.02f, 0.82f), new Vector3(0.08f, 0.18f, 0.3f), tailMat, q, false);
                Kit.Box(vis, "TaillightR", W(-2.52f, 0.02f, -0.82f), new Vector3(0.08f, 0.18f, 0.3f), tailMat, q, false);
            }
            else if (kind == VehicleKind.Bus)
            {
                Kit.Box(vis, "Body", W(0f, 0.28f, 0f), new Vector3(8.2f, 1.95f, 2.38f), bodyMat, q, false);
                Kit.Box(vis, "Roof", W(0f, 1.33f, 0f), new Vector3(7.95f, 0.22f, 2.28f), Kit.Solid("bus_roof", "#d7d9de", 0.3f), q, false);
                Kit.Box(vis, "RoofAC", W(-1.6f, 1.50f, 0f), new Vector3(1.8f, 0.22f, 1.5f), Kit.Solid("bus_ac", "#b9bdc6", 0.3f), q, false);
                Kit.Box(vis, "Skirt", W(0f, -0.55f, 0f), new Vector3(8.1f, 0.32f, 2.3f), darkMat, q, false);
                Kit.Box(vis, "Windshield", W(4.12f, 0.42f, 0f), new Vector3(0.12f, 0.95f, 2.05f), glassMat, q, false);
                Kit.Box(vis, "Destination", W(4.15f, 1.10f, 0f), new Vector3(0.08f, 0.24f, 1.5f), Kit.Emissive("bus_dest", "#ffd27a", 1.6f), q, false);
                Kit.Box(vis, "BumperF", W(4.21f, -0.80f, 0f), new Vector3(0.22f, 0.28f, 2.35f), darkMat, q, false);
                Kit.Box(vis, "BumperR", W(-4.21f, -0.80f, 0f), new Vector3(0.22f, 0.28f, 2.35f), darkMat, q, false);
                Kit.Box(vis, "Door", W(3.25f, 0.30f, 1.20f), new Vector3(0.72f, 1.35f, 0.05f), darkMat, q, false);
                for (int wi = 0; wi < 7; wi++)
                {
                    float wx0 = 2.9f - wi * 0.92f;
                    for (int s = -1; s <= 1; s += 2)
                        Kit.Box(vis, "Window", W(wx0, 0.62f, s * 1.20f), new Vector3(0.76f, 0.58f, 0.05f), glassMat, q, false);
                }
                Kit.Box(vis, "HeadlightL", W(4.18f, -0.55f, 0.82f), new Vector3(0.1f, 0.22f, 0.42f), headMat, q, false);
                Kit.Box(vis, "HeadlightR", W(4.18f, -0.55f, -0.82f), new Vector3(0.1f, 0.22f, 0.42f), headMat, q, false);
                Kit.Box(vis, "TaillightL", W(-4.20f, -0.55f, 0.82f), new Vector3(0.08f, 0.22f, 0.42f), tailMat, q, false);
                Kit.Box(vis, "TaillightR", W(-4.20f, -0.55f, -0.82f), new Vector3(0.08f, 0.22f, 0.42f), tailMat, q, false);
            }
            else
            {
                // classic sedan
                Kit.Box(vis, "Body", W(0f, -0.05f, 0f), new Vector3(4.3f, 0.95f, 2.15f), bodyMat, q, false);
                Kit.Box(vis, "Cabin", W(-0.25f, 0.72f, 0f), new Vector3(2.15f, 0.72f, 1.95f), bodyMat, q, false);
                Kit.Box(vis, "Windshield", W(0.55f, 0.74f, 0f), new Vector3(0.16f, 0.5f, 1.75f), glassMat, q, false);
                Kit.Box(vis, "Bumper", W(2.12f, -0.28f, 0f), new Vector3(0.24f, 0.34f, 2.1f), darkMat, q, false);
                Kit.Box(vis, "HeadlightL", W(2.16f, 0.05f, 0.72f), new Vector3(0.1f, 0.22f, 0.4f), headMat, q, false);
                Kit.Box(vis, "HeadlightR", W(2.16f, 0.05f, -0.72f), new Vector3(0.1f, 0.22f, 0.4f), headMat, q, false);
                Kit.Box(vis, "TaillightL", W(-2.16f, 0.05f, 0.72f), new Vector3(0.08f, 0.18f, 0.36f), tailMat, q, false);
                Kit.Box(vis, "TaillightR", W(-2.16f, 0.05f, -0.72f), new Vector3(0.08f, 0.18f, 0.36f), tailMat, q, false);
            }

            if (kind != VehicleKind.Motorcycle)
            {
                foreach (float x in wheelX)
                    for (int s = -1; s <= 1; s += 2)
                        Kit.Cylinder(vis, "Wheel", W(x, wheelCy, s * wheelZ), wheelR, wheelThick, wheelMat, q * Quaternion.Euler(90f, 0f, 0f), false);
            }

            var uv = root.AddComponent<UltraVehicle>();
            uv.axis = axis;
            uv.kind = kind;
            uv.halfLength = len * 0.5f * scale;
            uv.minPos = minPos;
            uv.maxPos = maxPos;
            uv.speed = speed;
            uv.damage = damageOverride >= 0f ? damageOverride : 0.5f;
            uv.hitCooldown = 1.0f;
            uv.knockback = knockback;
            uv.message = message;
            uv.roadMode = roadTraffic;
            uv.useSpawnCycle = useSpawnCycle;
            uv.firstSpawnDelay = firstSpawnDelay;
            uv.respawnDelayMin = respawnDelayMin;
            uv.respawnDelayMax = respawnDelayMax;
            uv.rngSeed = rngSeed;
            uv.accidentEnabled = accidentEnabled;
            uv.accidentChance = accidentChance;
            if (Mathf.Abs(lateralDelta) > 0.001f)
            {
                uv.lateralAxis = 2;
                uv.lateralDelta = lateralDelta;
                uv.lateralStart = lateralStart;
                uv.lateralEnd = lateralEnd;
            }
            if (scale != 1f)
            {
                root.transform.localScale = Vector3.one * scale;
                uv.knockback *= scale;
            }
            if (yaw != 0f) root.transform.rotation = q;
            return root;
        }

        /// <summary>
        /// Train built along its local +X axis in real local space, then rotated so +X (front)
        /// points along the travel direction. Fixes the previous axis/visual mismatch.
        /// </summary>
        public static GameObject Train(Transform parent, string name, Vector3 pos, int axis, float minPos, float maxPos, float speed, int wagons,
            int colorVariant = 0, float yaw = 0f, float damageOverride = -1f, string messageOverride = null)
        {
            float locoLen = 10f;
            float wagonLen = 8.6f;
            float gap = 0.55f;
            float total = locoLen + wagons * (wagonLen + gap);
            float half = total * 0.5f;
            float dir = speed >= 0f ? 1f : -1f;
            // orientation: local +X must map to world travel direction
            float yawAuto = axis == 2 ? (dir > 0f ? -90f : 90f) : (dir > 0f ? 0f : 180f);
            Vector3 center = pos + new Vector3(0f, 1.9f, 0f);
            Quaternion q = Quaternion.Euler(0f, yawAuto, 0f);
            var root = Kit.Box(parent, name, center, new Vector3(total, 3.7f, 3.0f), null, q, true, true);
            var mr = root.GetComponent<MeshRenderer>();
            if (mr != null) UnityEngine.Object.Destroy(mr);
            var col = root.GetComponent<BoxCollider>();
            if (col != null) { col.isTrigger = true; col.center = Vector3.zero; col.size = new Vector3(total, 3.7f, 3.0f); }
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false;
            var bodyMat = Kit.Lit("train_side_" + colorVariant, Color.white, Kit.TexTrainSide(), 0.35f, 0.3f, null, new Vector2(1.5f, 1f));
            var roofMat = Kit.Solid("train_roof", "#2a2f36", 0.3f, 0.4f);
            var darkMat = Kit.Solid("train_dark", "#0f1114", 0.2f, 0.2f);
            var lightMat = Kit.Emissive("train_headlight", "#fff2b0", 3.2f);
            var tailMat = Kit.Emissive("train_taillight", "#ff3b2f", 2.2f);
            var windowMat = Kit.Emissive("train_windows", "#ffd98a", 1.6f);
            Transform vis = new GameObject("Vis").transform;
            vis.SetParent(root.transform, false);
            vis.localPosition = Vector3.zero;
            vis.localRotation = Quaternion.identity;
            vis.position = root.transform.position;
            // world-position helper anchored to the root; children remain parented under vis and follow the root cleanly
            Func<float, float, float, Vector3> W = (x, y, z) => root.transform.position + q * new Vector3(x, y, z);
            float front = half;
            // locomotive
            float locoCenter = front - locoLen * 0.5f;
            Kit.Box(vis, "LocoBody", W(locoCenter, -0.1f, 0f), new Vector3(locoLen, 2.9f, 2.9f), bodyMat, q, false);
            Kit.Box(vis, "LocoRoof", W(locoCenter, 1.45f, 0f), new Vector3(locoLen - 0.4f, 0.3f, 2.8f), roofMat, q, false);
            Kit.Box(vis, "LocoNose", W(front - 0.35f, -0.55f, 0f), new Vector3(0.6f, 1.9f, 2.7f), roofMat, q, false);
            Kit.Box(vis, "LocoHeadlight", W(front + 0.04f, 0.15f, 0f), new Vector3(0.14f, 0.5f, 1.0f), lightMat, q, false);
            Kit.Box(vis, "LocoWindowL", W(locoCenter + 2.6f, 0.45f, 1.47f), new Vector3(1.6f, 0.62f, 0.05f), windowMat, q, false);
            Kit.Box(vis, "LocoWindowR", W(locoCenter + 2.6f, 0.45f, -1.47f), new Vector3(1.6f, 0.62f, 0.05f), windowMat, q, false);
            Kit.Box(vis, "LocoUnder", W(locoCenter, -1.55f, 0f), new Vector3(locoLen - 0.6f, 0.5f, 2.2f), darkMat, q, false);
            for (int w = 0; w < 3; w++)
            {
                float wx = front - 2f - w * 3f;
                for (int s = -1; s <= 1; s += 2)
                    Kit.Cylinder(vis, "LocoWheel", W(wx, -1.55f, s * 1.25f), 0.52f, 0.3f, darkMat, q * Quaternion.Euler(90f, 0f, 0f), false);
            }
            // wagons
            for (int i = 0; i < wagons; i++)
            {
                float cpos = locoCenter - locoLen * 0.5f - gap - wagonLen * 0.5f - i * (wagonLen + gap);
                Kit.Box(vis, "WagonBody", W(cpos, -0.1f, 0f), new Vector3(wagonLen, 2.85f, 2.9f), bodyMat, q, false);
                Kit.Box(vis, "WagonRoof", W(cpos, 1.42f, 0f), new Vector3(wagonLen - 0.3f, 0.28f, 2.8f), roofMat, q, false);
                Kit.Box(vis, "WagonWindowL", W(cpos, 0.4f, 1.47f), new Vector3(wagonLen - 2.4f, 0.58f, 0.05f), windowMat, q, false);
                Kit.Box(vis, "WagonWindowR", W(cpos, 0.4f, -1.47f), new Vector3(wagonLen - 2.4f, 0.58f, 0.05f), windowMat, q, false);
                Kit.Box(vis, "WagonUnder", W(cpos, -1.56f, 0f), new Vector3(wagonLen - 0.6f, 0.5f, 2.2f), darkMat, q, false);
                for (int w = 0; w < 2; w++)
                {
                    float wx = cpos + (w == 0 ? 2.7f : -2.7f);
                    for (int s = -1; s <= 1; s += 2)
                        Kit.Cylinder(vis, "WagonWheel", W(wx, -1.55f, s * 1.25f), 0.48f, 0.3f, darkMat, q * Quaternion.Euler(90f, 0f, 0f), false);
                }
            }
            // tail light at back
            Kit.Box(vis, "TailLight", W(-half - 0.03f, 0.15f, 0f), new Vector3(0.1f, 0.4f, 0.8f), tailMat, q, false);
            // real headlight so trains are clearly visible in the dark tunnel
            try
            {
                var hl = Kit.PointLight(vis, W(front + 0.6f, 0.25f, 0f), new Color(1f, 0.92f, 0.72f), 3.2f, 18f, "TrainHeadlight");
                if (hl != null) hl.transform.SetParent(vis, true);
            }
            catch { }
            var uv = root.AddComponent<UltraVehicle>();
            uv.axis = axis;
            uv.minPos = minPos;
            uv.maxPos = maxPos;
            uv.speed = speed;
            uv.damage = damageOverride >= 0f ? damageOverride : 0.5f;
            uv.hitCooldown = 1.0f;
            uv.knockback = 22f;
            uv.message = string.IsNullOrEmpty(messageOverride) ? "Поезд сбил! −50 HP" : messageOverride;
            return root;
        }
    }
}
