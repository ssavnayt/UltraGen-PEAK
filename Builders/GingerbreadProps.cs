using System.Collections.Generic;
using UnityEngine;

namespace UltraGen
{
    /// <summary>Material and prop helpers for the Gingerbread House stage.</summary>
    public class GingerbreadMats
    {
        public Material snow, snowPath, snowDrift, ice, gingerWall, woodFloor, wood, trim, roof, stone, stoneDark, iron, steel;
        public Material brass, keyGold, keySilver, canisterRed, glassDark, windowLit, lampLit, lampOff;
        public Material pineLeaf, pineTrunk, manCoat, manPants, manSkin, manHair, signBg, signBgRed, signBgGreen;
        public Material generatorBody, candyRed, candyGreen, doorWood, fairyLight;
    }

    public static class GingerbreadKit
    {
        public static GingerbreadMats BuildMats()
        {
            var m = new GingerbreadMats();
            m.snow = Kit.Lit("gb_snow", new Color(0.84f, 0.89f, 0.95f), Kit.TexConcrete(), 0.05f, 0f, null, new Vector2(16f, 16f));
            m.snowPath = Kit.Lit("gb_snow_path", new Color(0.70f, 0.77f, 0.87f), Kit.TexConcrete(), 0.07f, 0f, null, new Vector2(4f, 10f));
            m.snowDrift = Kit.Lit("gb_snowdrift", new Color(0.92f, 0.95f, 0.99f), null, 0.05f, 0f);
            m.ice = Kit.Lit("gb_ice", new Color(0.55f, 0.76f, 0.90f), null, 0.85f, 0.05f);
            m.gingerWall = Kit.Lit("gb_ginger_wall", new Color(0.97f, 0.93f, 0.88f), Kit.TexGingerbread(), 0.12f, 0f, null, new Vector2(4f, 2f));
            m.woodFloor = Kit.Lit("gb_floor", new Color(0.94f, 0.88f, 0.80f), Kit.TexPlanks(), 0.2f, 0f, null, new Vector2(6f, 6f));
            m.wood = Kit.Solid("gb_darkwood", "#3b2a1b", 0.18f);
            m.trim = Kit.Solid("gb_icing", "#f3ecdd", 0.25f);
            m.roof = Kit.Lit("gb_roof", new Color(0.38f, 0.16f, 0.12f), Kit.TexConcrete(), 0.18f, 0f, null, new Vector2(5f, 3f));
            m.stone = Kit.Lit("gb_stone", new Color(0.42f, 0.42f, 0.44f), Kit.TexConcrete(), 0.12f, 0f, null, new Vector2(4f, 2f));
            m.stoneDark = Kit.Lit("gb_stone_dark", new Color(0.25f, 0.26f, 0.29f), Kit.TexConcrete(), 0.12f, 0f, null, new Vector2(4f, 2f));
            m.iron = Kit.Solid("gb_iron", "#2a2d33", 0.35f, 0.55f);
            m.steel = Kit.Solid("gb_steel", "#707784", 0.4f, 0.65f);
            m.brass = Kit.Solid("gb_brass", "#b98a2e", 0.45f, 0.7f);
            m.keyGold = Kit.Emissive("gb_key_gold", new Color(1f, 0.82f, 0.25f), 1.15f);
            m.keySilver = Kit.Emissive("gb_key_silver", new Color(0.72f, 0.88f, 1f), 1.05f);
            m.canisterRed = Kit.Lit("gb_canister_red", new Color(0.72f, 0.10f, 0.08f), null, 0.32f, 0.35f);
            m.glassDark = Kit.Lit("gb_glass_dark", new Color(0.09f, 0.13f, 0.20f), null, 0.78f, 0.1f);
            m.windowLit = Kit.Emissive("gb_window_lit", new Color(1f, 0.78f, 0.42f), 1.45f);
            m.lampLit = Kit.Emissive("gb_lamp_lit", new Color(1f, 0.86f, 0.60f), 1.9f);
            m.lampOff = Kit.Solid("gb_lamp_off", "#4a4d52", 0.3f);
            m.pineLeaf = Kit.Lit("gb_pine_leaf", new Color(0.10f, 0.26f, 0.18f), null, 0.08f, 0f);
            m.pineTrunk = Kit.Solid("gb_pine_trunk", "#3a2718", 0.12f);
            m.manCoat = Kit.Solid("gb_man_coat", "#1b2430", 0.22f);
            m.manPants = Kit.Solid("gb_man_pants", "#22242a", 0.18f);
            m.manSkin = Kit.Solid("gb_man_skin", "#d8b08d", 0.16f);
            m.manHair = Kit.Solid("gb_man_hair", "#2a1c12", 0.15f);
            m.signBg = Kit.Solid("gb_sign_bg", "#231711", 0.2f);
            m.signBgRed = Kit.Solid("gb_sign_red", "#3a120e", 0.2f);
            m.signBgGreen = Kit.Solid("gb_sign_green", "#0e2a17", 0.2f);
            m.generatorBody = Kit.Lit("gb_generator", new Color(0.26f, 0.34f, 0.28f), Kit.TexMetalPlate(), 0.28f, 0.45f, null, new Vector2(2f, 1f));
            m.candyRed = Kit.Emissive("gb_candy_red", new Color(1f, 0.18f, 0.18f), 1.2f);
            m.candyGreen = Kit.Emissive("gb_candy_green", new Color(0.25f, 1f, 0.42f), 1.2f);
            m.doorWood = Kit.Lit("gb_door_wood", new Color(0.86f, 0.78f, 0.68f), Kit.TexPlanks(), 0.2f, 0f, null, new Vector2(1f, 2f));
            m.fairyLight = Kit.Emissive("gb_fairy_light", new Color(1f, 0.70f, 0.34f), 2.2f);
            return m;
        }

        public static GameObject BuildPine(Transform root, string name, Vector3 groundPos, float height, GingerbreadMats m, bool collider)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.position = groundPos;
            Kit.Cylinder(root, name + "_Trunk", groundPos + Vector3.up * (height * 0.2f), Mathf.Max(0.12f, height * 0.035f), height * 0.4f, m.pineTrunk, null, collider);
            Kit.Ellipsoid(root, name + "_Tier0", groundPos + Vector3.up * (height * 0.36f), new Vector3(height * 0.58f, height * 0.38f, height * 0.58f), m.pineLeaf, null, false);
            Kit.Ellipsoid(root, name + "_Tier1", groundPos + Vector3.up * (height * 0.57f), new Vector3(height * 0.44f, height * 0.34f, height * 0.44f), m.pineLeaf, null, false);
            Kit.Ellipsoid(root, name + "_Tier2", groundPos + Vector3.up * (height * 0.77f), new Vector3(height * 0.30f, height * 0.30f, height * 0.30f), m.pineLeaf, null, false);
            Kit.Ellipsoid(root, name + "_SnowCap", groundPos + Vector3.up * (height * 0.86f), new Vector3(height * 0.20f, height * 0.13f, height * 0.20f), m.snowDrift, null, false);
            return go;
        }

        public static GameObject BuildSnowDrift(Transform root, string name, Vector3 center, Vector3 size, GingerbreadMats m, bool collider = true)
        {
            return Kit.Prim(PrimitiveType.Sphere, root, name, center, size, m.snowDrift, null, collider, false);
        }

        public static void BuildWindow(Transform root, string name, Vector3 center, float yaw, float w, float h,
            GingerbreadMats m, List<GameObject> litObjects)
        {
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            Vector3 right = q * Vector3.right;
            Kit.Box(root, name + "_Glass", center, new Vector3(w, h, 0.10f), m.glassDark, q, false);
            var lit = Kit.Box(root, name + "_Lit", center + q * new Vector3(0f, 0f, 0.075f), new Vector3(w * 0.92f, h * 0.92f, 0.05f), m.windowLit, q, false);
            lit.SetActive(false);
            if (litObjects != null) litObjects.Add(lit);
            Kit.Box(root, name + "_FrameT", center + Vector3.up * (h * 0.5f + 0.09f), new Vector3(w + 0.34f, 0.17f, 0.17f), m.trim, q, false);
            Kit.Box(root, name + "_FrameB", center - Vector3.up * (h * 0.5f + 0.09f), new Vector3(w + 0.34f, 0.17f, 0.17f), m.trim, q, false);
            Kit.Box(root, name + "_FrameL", center - right * (w * 0.5f + 0.09f), new Vector3(0.17f, h + 0.34f, 0.17f), m.trim, q, false);
            Kit.Box(root, name + "_FrameR", center + right * (w * 0.5f + 0.09f), new Vector3(0.17f, h + 0.34f, 0.17f), m.trim, q, false);
            Kit.Box(root, name + "_MullionV", center, new Vector3(0.08f, h, 0.14f), m.trim, q, false);
            Kit.Box(root, name + "_MullionH", center, new Vector3(w, 0.08f, 0.14f), m.trim, q, false);
        }

        public static GameObject BuildBlocker(Transform root, string name, Vector3 center, Vector3 size,
            GingerbreadMats m, string signText)
        {
            var blocker = new GameObject(name);
            blocker.transform.SetParent(root, false);
            blocker.transform.position = center;
            blocker.layer = Kit.MapLayer;
            var col = blocker.AddComponent<BoxCollider>();
            col.size = size;
            Kit.Box(blocker.transform, name + "_Slab", center, new Vector3(size.x * 0.95f, size.y * 0.95f, size.z * 0.55f), m.doorWood, null, false);
            int bars = Mathf.Max(2, Mathf.RoundToInt(size.x / 0.75f));
            for (int i = 0; i < bars; i++)
            {
                float t = bars <= 1 ? 0f : (i / (float)(bars - 1) - 0.5f);
                float x = center.x + t * (size.x * 0.82f);
                Kit.Box(blocker.transform, name + "_Bar", new Vector3(x, center.y, center.z - size.z * 0.31f),
                    new Vector3(0.11f, size.y * 0.92f, 0.09f), m.iron, null, false);
            }
            Kit.Box(blocker.transform, name + "_Lock", new Vector3(center.x, center.y, center.z - size.z * 0.35f),
                new Vector3(0.42f, 0.42f, 0.14f), m.brass, null, false);
            Kit.Box(blocker.transform, name + "_Glow", new Vector3(center.x, center.y + size.y * 0.38f, center.z - size.z * 0.33f),
                new Vector3(size.x * 0.55f, 0.08f, 0.08f), m.candyRed, null, false);
            if (!string.IsNullOrEmpty(signText))
            {
                float sw = Mathf.Min(5.2f, size.x * 1.4f);
                float signY = center.y + size.y * 0.5f - 0.42f;
                Kit.Sign(blocker.transform, name + "_Sign", new Vector3(center.x, signY, center.z - size.z * 0.34f),
                    0f, sw, 0.55f, m.signBgRed, signText, new Color(1f, 0.42f, 0.35f), 0.036f, 0.12f);
                Kit.Sign(blocker.transform, name + "_SignB", new Vector3(center.x, signY, center.z + size.z * 0.34f),
                    180f, sw, 0.55f, m.signBgRed, signText, new Color(1f, 0.42f, 0.35f), 0.036f, 0.12f);
            }
            return blocker;
        }

        public static void BuildKeyVisual(Transform parent, string name, Vector3 center, Material mat, float scale = 1f, float yaw = 0f)
        {
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            Kit.Box(parent, name + "_Shaft", center, new Vector3(0.56f, 0.10f, 0.09f) * scale, mat, q, false);
            Kit.Box(parent, name + "_Bow", center + q * new Vector3(-0.34f * scale, 0f, 0f), new Vector3(0.28f, 0.28f, 0.09f) * scale, mat, q, false);
            Kit.Box(parent, name + "_Hole", center + q * new Vector3(-0.34f * scale, 0f, -0.05f * scale), new Vector3(0.10f, 0.10f, 0.02f) * scale, Kit.Solid("gb_key_hole", "#1c130a", 0.4f), q, false);
            Kit.Box(parent, name + "_Tooth1", center + q * new Vector3(0.20f * scale, -0.13f * scale, 0f), new Vector3(0.10f, 0.18f, 0.09f) * scale, mat, q, false);
            Kit.Box(parent, name + "_Tooth2", center + q * new Vector3(0.08f * scale, -0.11f * scale, 0f), new Vector3(0.09f, 0.14f, 0.09f) * scale, mat, q, false);
        }

        public static void BuildCanisterVisual(Transform parent, string name, Vector3 center, GingerbreadMats m, float scale = 1f)
        {
            Kit.Box(parent, name + "_Body", center, new Vector3(0.52f, 0.72f, 0.36f) * scale, m.canisterRed, null, false);
            Kit.Box(parent, name + "_Handle", center + new Vector3(0f, 0.40f, 0f) * scale, new Vector3(0.34f, 0.10f, 0.30f) * scale, m.iron, null, false);
            Kit.Box(parent, name + "_HandleGap", center + new Vector3(0f, 0.34f, 0f) * scale, new Vector3(0.20f, 0.08f, 0.40f) * scale, m.wood, null, false);
            Kit.Cylinder(parent, name + "_Cap", center + new Vector3(0.15f, 0.35f, 0f) * scale, 0.07f * scale, 0.14f * scale, m.brass, null, false);
            Kit.Box(parent, name + "_Stripe", center + new Vector3(0f, 0.06f, 0.19f) * scale, new Vector3(0.42f, 0.10f, 0.02f) * scale, m.trim, null, false);
        }

        public static void BuildGeneratorVisual(Transform genRoot, Vector3 center, GingerbreadMats m,
            out GameObject lampOn, out GameObject lampOff)
        {
            Kit.Box(genRoot, "GenSkid", center + new Vector3(0f, -0.92f, 0f), new Vector3(2.7f, 0.18f, 1.75f), m.iron, null, false);
            Kit.Box(genRoot, "GenBody", center + new Vector3(0f, -0.22f, 0f), new Vector3(2.2f, 1.18f, 1.35f), m.generatorBody, null, false);
            Kit.Box(genRoot, "GenHead", center + new Vector3(0.98f, -0.14f, 0f), new Vector3(0.62f, 1.02f, 1.15f), m.steel, null, false);
            Kit.Cylinder(genRoot, "GenTank", center + new Vector3(-0.1f, 0.58f, 0f), 0.34f, 1.75f, m.canisterRed, Quaternion.Euler(0f, 0f, 90f), false);
            Kit.Cylinder(genRoot, "GenExhaust", center + new Vector3(-0.82f, 0.62f, 0.48f), 0.07f, 0.78f, m.steel, null, false);
            Kit.Box(genRoot, "GenPanel", center + new Vector3(-1.13f, -0.10f, 0f), new Vector3(0.12f, 0.78f, 0.86f), m.iron, null, false);
            Kit.Box(genRoot, "GenGauge", center + new Vector3(-1.21f, 0.08f, -0.18f), new Vector3(0.06f, 0.22f, 0.22f), m.trim, null, false);
            Kit.Box(genRoot, "GenLever", center + new Vector3(-1.22f, -0.24f, 0.16f), new Vector3(0.10f, 0.30f, 0.08f), m.brass, null, false);
            for (int s = -1; s <= 1; s += 2)
            {
                Kit.Cylinder(genRoot, "GenWheel" + (s < 0 ? "L" : "R"), center + new Vector3(s * 0.72f, -0.82f, 0.86f), 0.32f, 0.18f, m.wood, Quaternion.Euler(90f, 0f, 0f), false);
                Kit.Cylinder(genRoot, "GenWheelB" + (s < 0 ? "L" : "R"), center + new Vector3(s * 0.72f, -0.82f, -0.86f), 0.32f, 0.18f, m.wood, Quaternion.Euler(90f, 0f, 0f), false);
            }
            lampOff = Kit.Prim(PrimitiveType.Sphere, genRoot, "GenLampOff", center + new Vector3(-1.20f, 0.42f, 0.26f), new Vector3(0.22f, 0.22f, 0.22f), m.candyRed, null, false, false);
            lampOn = Kit.Prim(PrimitiveType.Sphere, genRoot, "GenLampOn", center + new Vector3(-1.20f, 0.42f, 0.26f), new Vector3(0.24f, 0.24f, 0.24f), m.candyGreen, null, false, false);
            lampOn.SetActive(false);
        }

        public static MazellovMan BuildManVisual(Transform root, Vector3 pos, float yaw, GingerbreadMats m, out GameObject manObject)
        {
            manObject = new GameObject("Mazellov");
            manObject.transform.SetParent(root, false);
            manObject.transform.position = pos;
            manObject.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            Vector3 At(float x, float y, float z) => pos + q * new Vector3(x, y, z);
            // legs and shoes
            Kit.Box(manObject.transform, "ManLegL", At(-0.15f, 0.48f, 0f), new Vector3(0.22f, 0.86f, 0.24f), m.manPants, q, false);
            Kit.Box(manObject.transform, "ManLegR", At(0.15f, 0.48f, 0f), new Vector3(0.22f, 0.86f, 0.24f), m.manPants, q, false);
            Kit.Box(manObject.transform, "ManShoeL", At(-0.15f, 0.08f, 0.05f), new Vector3(0.24f, 0.16f, 0.38f), m.wood, q, false);
            Kit.Box(manObject.transform, "ManShoeR", At(0.15f, 0.08f, 0.05f), new Vector3(0.24f, 0.16f, 0.38f), m.wood, q, false);
            // coat
            Kit.Box(manObject.transform, "ManTorso", At(0f, 1.22f, 0f), new Vector3(0.62f, 0.78f, 0.36f), m.manCoat, q, false);
            Kit.Box(manObject.transform, "ManHem", At(0f, 0.90f, 0f), new Vector3(0.68f, 0.22f, 0.40f), m.manCoat, q, false);
            Kit.Box(manObject.transform, "ManArmL", At(-0.42f, 1.22f, 0.02f), new Vector3(0.18f, 0.72f, 0.24f), m.manCoat, q * Quaternion.Euler(0f, 0f, 8f), false);
            Kit.Box(manObject.transform, "ManArmR", At(0.42f, 1.22f, 0.02f), new Vector3(0.18f, 0.72f, 0.24f), m.manCoat, q * Quaternion.Euler(0f, 0f, -8f), false);
            Kit.Box(manObject.transform, "ManHandL", At(-0.47f, 0.84f, 0.03f), new Vector3(0.16f, 0.18f, 0.20f), m.manSkin, q, false);
            Kit.Box(manObject.transform, "ManHandR", At(0.47f, 0.84f, 0.03f), new Vector3(0.16f, 0.18f, 0.20f), m.manSkin, q, false);
            // scarf, head, hair, face
            Kit.Box(manObject.transform, "ManScarf", At(0f, 1.62f, 0f), new Vector3(0.48f, 0.14f, 0.40f), m.candyRed, q, false);
            Kit.Box(manObject.transform, "ManHead", At(0f, 1.82f, 0f), new Vector3(0.36f, 0.40f, 0.34f), m.manSkin, q, false);
            Kit.Box(manObject.transform, "ManHair", At(0f, 2.05f, -0.02f), new Vector3(0.40f, 0.14f, 0.38f), m.manHair, q, false);
            Kit.Box(manObject.transform, "ManHairBack", At(0f, 1.86f, -0.17f), new Vector3(0.38f, 0.36f, 0.08f), m.manHair, q, false);
            Kit.Box(manObject.transform, "ManEyeL", At(-0.09f, 1.86f, 0.175f), new Vector3(0.06f, 0.05f, 0.03f), m.wood, q, false);
            Kit.Box(manObject.transform, "ManEyeR", At(0.09f, 1.86f, 0.175f), new Vector3(0.06f, 0.05f, 0.03f), m.wood, q, false);
            Kit.Box(manObject.transform, "ManBrow", At(0f, 1.925f, 0.18f), new Vector3(0.28f, 0.035f, 0.03f), m.manHair, q, false);
            Kit.Box(manObject.transform, "ManMouth", At(0f, 1.73f, 0.175f), new Vector3(0.14f, 0.035f, 0.03f), m.wood, q, false);
            manObject.layer = Kit.MapLayer;
            var hit = manObject.AddComponent<CapsuleCollider>();
            hit.center = new Vector3(0f, 1.05f, 0f);
            hit.radius = 0.55f;
            hit.height = 2.15f;
            hit.direction = 1;
            hit.isTrigger = true;
            var comp = manObject.AddComponent<MazellovMan>();
            comp.age = 21;
            return comp;
        }
    }
}
