using System;
using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;

namespace UltraGen
{
    public enum LootKind
    {
        Food,
        Bandage,
        Rescue,
        Isotonic,
        Apple,
        AnySupply,
        LavaLoot,
        RandomFood,
        Auxiliary
    }

    /// <summary>Spawns vanilla PEAK pickup items through the room-item pipeline (host/offline only).</summary>
    public static class LootSpawner
    {
        private static readonly string[] FoodNames =
        {
            "Granola Bar", "GranolaBar", "Trail Mix", "TrailMix", "Coconut",
            "Apple Berry Yellow", "Apple Berry Green", "Apple Berry Red", "Apple Berry"
        };
        private static readonly string[] IsotonicNames = { "Sports Drink", "SportsDrink", "Energy Drink", "EnergyDrink", "Sports Drink", "SportsDrink" };
        private static readonly string[] AppleNames = { "Apple Berry Red", "Apple Berry Red", "Apple Berry Red", "Apple Berry" };
        private static readonly string[] BandageNames = { "Bandages", "Bandage" };
        private static readonly string[] MedkitNames = { "FirstAidKit", "firstaidkit", "First Aid Kit", "Bandages", "Bandage" };
        private static readonly string[] RescueNames = { "RescueHook", "Rescue Hook" };
        // Auxiliary / traversal supplies (rescue hook, ropes, climbing tools). All names are
        // resolved through ItemDatabase.TryGetItem, so absent prefabs are skipped gracefully.
        private static readonly string[] AuxiliaryNames =
        {
            "RescueHook", "Rescue Hook", "Rope", "RopeSpool", "ClimbingSpike",
            "Piton", "Flare", "Parachute", "Glider", "Anchor"
        };
        private static readonly string[] AnyNames =
        {
            "Trail Mix", "TrailMix", "Granola Bar", "GranolaBar", "Coconut", "Apple Berry Red", "Apple Berry",
            "Sports Drink", "SportsDrink", "Energy Drink", "EnergyDrink", "Bandages", "Bandage", "RescueHook"
        };
        private static bool _warned;

        public static Item Find(params string[] names)
        {
            if (names == null) return null;
            for (int i = 0; i < names.Length; i++)
            {
                string n = names[i];
                if (string.IsNullOrEmpty(n)) continue;
                try
                {
                    if (ItemDatabase.TryGetItem(n, out var it) && it != null) return it;
                }
                catch { }
            }
            return null;
        }

        public static string[] NamesFor(LootKind kind, System.Random rng)
        {
            switch (kind)
            {
                case LootKind.Bandage: return BandageNames;
                case LootKind.Rescue: return RescueNames;
                case LootKind.Isotonic: return IsotonicNames;
                case LootKind.Apple: return AppleNames;
                case LootKind.Auxiliary: return AuxiliaryNames;
                case LootKind.LavaLoot:
                {
                    // LavaFloor crate table: 15% medical (bandage/medkit), 20% food,
                    // 10% auxiliary traversal supplies, 55% isotonic drink.
                    double roll = rng != null ? rng.NextDouble() : 0.0;
                    if (roll < 0.15)
                    {
                        double sub = rng != null ? rng.NextDouble() : 0.0;
                        return sub < 0.5 ? MedkitNames : BandageNames;
                    }
                    if (roll < 0.25) return AuxiliaryNames;
                    if (roll < 0.45) return FoodNames;
                    return IsotonicNames;
                }
                case LootKind.AnySupply:
                    return AnyNames;
                case LootKind.Food:
                case LootKind.RandomFood:
                default:
                    return FoodNames;
            }
        }

        public static Item Pick(LootKind kind, System.Random rng)
        {
            var names = NamesFor(kind, rng);
            if (names == null) return null;
            if (rng != null && names.Length > 1)
            {
                // try a random name first, then the rest so missing prefabs fall back gracefully
                int start = rng.Next(names.Length);
                for (int i = 0; i < names.Length; i++)
                {
                    var it = Find(names[(start + i) % names.Length]);
                    if (it != null) return it;
                }
                return null;
            }
            return Find(names);
        }

        public static GameObject SpawnItem(Item item, Vector3 pos, Quaternion rot)
        {
            if (item == null) return null;
            try
            {
                bool inRealRoom = false;
                try { inRealRoom = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode; } catch { }
                if (inRealRoom && !PhotonNetwork.IsMasterClient) return null;
                var go = PhotonNetwork.InstantiateItemRoom(item.name, pos, rot);
                return go;
            }
            catch (Exception e)
            {
                if (!_warned) { _warned = true; Plugin.Log?.LogWarning("[Loot] InstantiateItemRoom('" + item.name + "') failed: " + e.Message); }
            }
            return null;
        }

        public static GameObject Spawn(LootKind kind, System.Random rng, Vector3 pos, Quaternion? rot = null)
        {
            var item = Pick(kind, rng);
            if (item == null)
            {
                string[] names = NamesFor(kind, rng);
                Plugin.Log?.LogWarning("[Loot] no vanilla item prefab found for " + kind + " (tried " + (names != null ? string.Join(",", names) : "?") + ")");
                return null;
            }
            return SpawnItem(item, pos, rot ?? Quaternion.identity);
        }

        /// <summary>
        /// Host-only: spawns a vanilla pickup item on the ground right under the target player's feet
        /// (normal vanilla pickup, never auto-added to the inventory). Returns true if host spawned it.
        /// </summary>
        public static bool Give(Character target, LootKind kind, Vector3 dropPos)
        {
            if (target == null || target.data == null || target.data.dead) return false;
            int actor = 0;
            try { actor = target.photonView != null ? target.photonView.OwnerActorNr : 0; } catch { }
            var item = Pick(kind, new System.Random(actor * 977 + (int)(Time.time * 3f) + (int)kind * 131));
            if (item == null) return false;
            try
            {
                bool inRealRoom = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode;
                if (inRealRoom && !PhotonNetwork.IsMasterClient) return false;
                Vector3 floorPos = new Vector3(target.transform.position.x, dropPos.y - 0.15f, target.transform.position.z);
                try
                {
                    Vector3 origin = target.Center + Vector3.up * 0.3f;
                    RaycastHit hit;
                    if (Physics.Raycast(origin, Vector3.down, out hit, 8f, 1 << Kit.MapLayer, QueryTriggerInteraction.Ignore))
                        floorPos = hit.point;
                }
                catch { }
                Vector3 spawnPos = new Vector3(floorPos.x, floorPos.y + 0.30f, floorPos.z);
                var go = SpawnItem(item, spawnPos, Quaternion.identity);
                if (go == null)
                {
                    int actor2 = actor;
                    if (!_giveWarnedAt.TryGetValue(actor2, out float last) || Time.time - last > 5f)
                    {
                        if (actor2 != 0) _giveWarnedAt[actor2] = Time.time;
                        Plugin.Log?.LogWarning("[Loot] Give spawn failed for " + kind + " (prefab " + item.name + ")");
                    }
                    return false;
                }
                return true;
            }
            catch (Exception e) { Plugin.Log?.LogWarning("[Loot] Give failed: " + e.Message); return false; }
        }

        /// <summary>
        /// Host-only: spawns one vanilla red apple on the ground and sets it cooked (amount 1).
        /// Returns the spawned object or null.
        /// </summary>
        public static GameObject SpawnCookedApple(Vector3 pos, Quaternion? rot = null)
        {
            var item = Find("Apple Berry Red", "Apple Berry");
            if (item == null) return null;
            var go = SpawnItem(item, pos, rot ?? Quaternion.identity);
            if (go == null) return null;
            try
            {
                var it = go.GetComponent<Item>();
                if (it != null)
                {
                    bool inRealRoom = false;
                    try { inRealRoom = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode; } catch { inRealRoom = false; }
                    if (inRealRoom && it.photonView != null) it.photonView.RPC("SetCookedAmountRPC", RpcTarget.All, 1);
                    else it.SetCookedAmountRPC(1);
                }
            }
            catch (Exception e) { Plugin.Log?.LogWarning("[Loot] cooked apple: " + e.Message); }
            return go;
        }

        private static readonly Dictionary<int, float> _giveWarnedAt = new Dictionary<int, float>();
    }

    /// <summary>Builds a convincing vanilla-style wooden loot crate with texturing, bands and a hinged lid.</summary>
    public static class CrateKit
    {
        public static GameObject Create(Transform parent, string name, Vector3 center, float size, float yaw, bool hingedLid,
            out Transform lidPivot, out Renderer lidRenderer)
        {
            lidPivot = null;
            lidRenderer = null;
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = center;
            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var col = root.AddComponent<BoxCollider>();
            col.size = new Vector3(size * 0.96f, size * 0.94f, size * 0.96f);
            col.center = new Vector3(0f, 0f, 0f);
            var wood = Kit.Lit("crate_wood_mat", Color.white, Kit.TexCrateWood(), 0.12f, 0.0f, null, new Vector2(1f, 1f));
            var band = Kit.Solid("crate_band", "#3a3d44", 0.35f, 0.55f);
            var nail = Kit.Emissive("crate_nail", "#ffd37a", 0.45f);
            float half = size * 0.5f;
            // body
            Kit.Box(root.transform, "CrateBody", center, new Vector3(size * 0.94f, size * 0.84f, size * 0.94f), wood, null, false);
            // four vertical edge posts and two dark metal bands
            float px = size * 0.445f, pz = size * 0.445f, ph = size * 0.88f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Kit.Box(root.transform, "CratePost", center + root.transform.TransformVector(new Vector3(sx * px, 0f, sz * pz)),
                        new Vector3(size * 0.09f, ph, size * 0.09f), band, Quaternion.Euler(0f, yaw, 0f), false);
            for (int s = -1; s <= 1; s += 2)
            {
                // horizontal bands around all four sides
                Kit.Box(root.transform, "CrateBandX", center + root.transform.TransformVector(new Vector3(0f, s * size * 0.30f, 0f)),
                    new Vector3(size * 0.965f, size * 0.07f, size * 0.965f), band, Quaternion.Euler(0f, yaw, 0f), false);
                Vector3 off = new Vector3(0f, s * size * 0.30f, 0f);
                Kit.Box(root.transform, "CrateNailF", center + root.transform.TransformVector(off + new Vector3(0f, 0f, half * 0.96f)),
                    new Vector3(size * 0.08f, size * 0.08f, size * 0.03f), nail, Quaternion.Euler(0f, yaw, 0f), false);
            }
            // top/lid
            if (hingedLid)
            {
                var hinge = new GameObject("LidPivot");
                hinge.transform.SetParent(root.transform, false);
                hinge.transform.position = center + root.transform.TransformVector(new Vector3(0f, size * 0.42f, -half));
                hinge.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                lidPivot = hinge.transform;
                var lidGo = Kit.Box(hinge.transform, "CrateLid",
                    hinge.transform.position + hinge.transform.TransformVector(new Vector3(0f, 0f, half)),
                    new Vector3(size * 0.98f, size * 0.12f, size * 0.98f), wood, Quaternion.Euler(0f, yaw, 0f), false);
                lidRenderer = lidGo.GetComponent<Renderer>();
                Kit.Box(hinge.transform, "CrateLidBand",
                    hinge.transform.position + hinge.transform.TransformVector(new Vector3(0f, size * 0.065f, half)),
                    new Vector3(size * 0.99f, size * 0.045f, size * 0.18f), band, Quaternion.Euler(0f, yaw, 0f), false);
            }
            else
            {
                var lidGo = Kit.Box(root.transform, "CrateTop", center + new Vector3(0f, size * 0.45f, 0f),
                    new Vector3(size * 0.98f, size * 0.12f, size * 0.98f), wood, Quaternion.Euler(0f, yaw, 0f), false);
                lidRenderer = lidGo.GetComponent<Renderer>();
            }
            return root;
        }
    }

    /// <summary>Hold-to-open loot crate (Backrooms: 7.5 s cast, spawns vanilla food; other stages can reuse it).</summary>
    public class UltraOpenCrate : MonoBehaviour, IInteractibleConstant, IInteractible
    {
        public static readonly Dictionary<int, UltraOpenCrate> All = new Dictionary<int, UltraOpenCrate>();
        public int netId;
        public float timeToOpen = 7.5f;
        public LootKind lootKind = LootKind.RandomFood;
        public int lootCountMin = 1;
        public int lootCountMax = 2;
        public string label = "Открыть ящик";
        public bool opened;
        public Transform lidPivot;
        public Renderer lidRenderer;
        public Vector3 lootOffset = new Vector3(0f, -0.5f, 0f);
        private Vector3 _center;
        private Quaternion _lidClosed;
        private bool _animating;

        public bool holdOnFinish => false;

        public void Bind(int id, Transform lid, Renderer lidR, Vector3 openOffset)
        {
            netId = id;
            lidPivot = lid;
            lidRenderer = lidR;
            lootOffset = openOffset;
            _center = transform.position;
            if (lidPivot != null) _lidClosed = lidPivot.localRotation;
            All[id] = this;
        }

        public bool IsInteractible(Character interactor) => !opened;
        public bool IsConstantlyInteractable(Character interactor) => !opened;
        public float GetInteractTime(Character interactor) => timeToOpen;
        public void Interact(Character interactor) { }
        public void CancelCast(Character interactor) { }
        public void ReleaseInteract(Character interactor) { }

        public void Interact_CastFinished(Character interactor)
        {
            if (opened) return;
            var ctl = UltraRunController.Instance;
            if (ctl != null && ctl.Active) ctl.InteractOpenCrate(this);
        }

        public void HoverEnter() { }
        public void HoverExit() { }
        public Vector3 Center() => transform.position;
        public Transform GetTransform() => transform;
        public string GetInteractionText() => label + " (удерживайте " + timeToOpen.ToString("0.#") + " с)";
        public string GetName() => "Ящик";

        /// <summary>Host-side open: plays lid animation, spawns vanilla loot, marks opened.</summary>
        public void OpenHost()
        {
            if (opened) return;
            opened = true;
            StartLid();
            try
            {
                var rng = new System.Random(netId * 7919 + 31);
                int n = rng.Next(lootCountMin, Mathf.Max(lootCountMin, lootCountMax) + 1);
                for (int i = 0; i < n; i++)
                {
                    float ang = (i / (float)Mathf.Max(1, n)) * Mathf.PI * 2f + (float)rng.NextDouble();
                    Vector3 p = _center + lootOffset + new Vector3(Mathf.Cos(ang) * 0.38f, 0f, Mathf.Sin(ang) * 0.38f);
                    // Keep pickup origin above the crate's own floor level (supports basements below y=0).
                    if (p.y < _center.y + 0.25f) p.y = _center.y + 0.25f;
                    LootSpawner.Spawn(lootKind, rng, p, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                }
                try { UltraPortableRadio.TryDropFromCrate(_center + Vector3.up * 0.25f, rng); } catch { }
                UltraVfx.Burst(_center + Vector3.up * 0.4f, new Color(1f, 0.86f, 0.42f), 16, 2.6f);
            }
            catch (Exception e) { Plugin.Log?.LogWarning("[Crate] open: " + e.Message); }
        }

        public void ApplyRemoteOpen()
        {
            if (opened) return;
            opened = true;
            StartLid();
        }

        private void StartLid()
        {
            if (lidPivot == null || _animating) return;
            _animating = true;
            StartCoroutine(LidRoutine());
        }

        private System.Collections.IEnumerator LidRoutine()
        {
            Quaternion target = _lidClosed * Quaternion.Euler(-102f, 0f, 0f);
            float t = 0f;
            while (t < 1f && lidPivot != null)
            {
                t += Time.deltaTime / 0.45f;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
                lidPivot.localRotation = Quaternion.Slerp(_lidClosed, target, k);
                yield return null;
            }
            _animating = false;
        }

        public static void ClearRegistry() { All.Clear(); }
        public static UltraOpenCrate Find(int id) { All.TryGetValue(id, out var c); return c; }
    }

    /// <summary>Smooth slide used when pushing crates.</summary>
    public class UltraSlide : MonoBehaviour
    {
        private Vector3 _from, _to;
        private float _t, _dur = 1.1f;
        private bool _active;

        public void Begin(Vector3 to, float duration = 1.1f)
        {
            _from = transform.position;
            _to = to;
            _dur = Mathf.Max(0.05f, duration);
            _t = 0f;
            _active = true;
        }

        private void Update()
        {
            if (!_active) return;
            _t += Time.deltaTime / _dur;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_t));
            transform.position = Vector3.Lerp(_from, _to, k);
            if (_t >= 1f) _active = false;
        }
    }

    /// <summary>Hold 30 s to shove a crate aside; reveals loot hidden underneath (Find The Button).</summary>
    public class UltraPushCrate : MonoBehaviour, IInteractibleConstant, IInteractible
    {
        public static readonly Dictionary<int, UltraPushCrate> All = new Dictionary<int, UltraPushCrate>();
        public int netId;
        public float holdSeconds = 30f;
        public Vector3 pushDelta = new Vector3(0f, 0f, 2.4f);
        public Vector3 lootRevealOffset = new Vector3(0f, -0.65f, 0f);
        public LootKind lootKind = LootKind.AnySupply;
        public string label = "Сдвинуть ящик";
        public bool pushed;

        public bool holdOnFinish => false;

        public void Bind(int id, Vector3 delta, Vector3 lootOffset)
        {
            netId = id;
            pushDelta = delta;
            lootRevealOffset = lootOffset;
            All[id] = this;
        }

        public bool IsInteractible(Character interactor) => !pushed;
        public bool IsConstantlyInteractable(Character interactor) => !pushed;
        public float GetInteractTime(Character interactor) => holdSeconds;
        public void Interact(Character interactor) { }
        public void CancelCast(Character interactor) { }
        public void ReleaseInteract(Character interactor) { }

        public void Interact_CastFinished(Character interactor)
        {
            if (pushed) return;
            var ctl = UltraRunController.Instance;
            if (ctl != null && ctl.Active) ctl.InteractPushCrate(this);
        }

        public void HoverEnter() { }
        public void HoverExit() { }
        public Vector3 Center() => transform.position;
        public Transform GetTransform() => transform;
        public string GetInteractionText() => label + " (удерживайте " + Mathf.RoundToInt(holdSeconds) + " с)";
        public string GetName() => "Тяжёлый ящик";

        public void ExecuteHost()
        {
            if (pushed) return;
            pushed = true;
            Vector3 revealPos = transform.position + lootRevealOffset;
            // Every Find The Button crate now drops 1-2 vanilla supply items after sliding aside
            // (previously a deterministic 50/50 roll left half the crates visibly empty).
            var rng = new System.Random(netId * 4127 + 91);
            int count = 1 + rng.Next(2);
            try { StartCoroutine(RevealLootAfterSlide(revealPos, count, rng)); }
            catch (Exception e) { Plugin.Log?.LogWarning("[PushCrate] loot: " + e.Message); }
            Slide();
        }

        private IEnumerator RevealLootAfterSlide(Vector3 revealPos, int count, System.Random rng)
        {
            yield return new WaitForSeconds(1.15f);
            try
            {
                Vector3 floor = revealPos;
                try
                {
                    RaycastHit hit;
                    Vector3 origin = new Vector3(revealPos.x, transform.position.y + 0.6f, revealPos.z);
                    if (Physics.Raycast(origin, Vector3.down, out hit, 5f, 1 << Kit.MapLayer, QueryTriggerInteraction.Ignore))
                        floor = hit.point;
                    else
                        floor = new Vector3(revealPos.x, transform.position.y, revealPos.z);
                }
                catch { floor = new Vector3(revealPos.x, transform.position.y, revealPos.z); }
                // Guaranteed fallback for the stage floor if the ray hit nothing (e.g. during teardown race).
                if (floor.y < -0.1f) floor.y = 0f;
                int spawned = 0;
                for (int i = 0; i < count; i++)
                {
                    float ang = (i / (float)count) * Mathf.PI * 2f + (float)rng.NextDouble() * 1.4f;
                    float rad = i == 0 ? 0f : 0.42f;
                    Vector3 p = new Vector3(floor.x + Mathf.Cos(ang) * rad, floor.y + 0.34f, floor.z + Mathf.Sin(ang) * rad);
                    if (LootSpawner.Spawn(lootKind, rng, p, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f)) != null)
                        spawned++;
                }
                try { UltraPortableRadio.TryDropFromCrate(floor + Vector3.up * 0.10f, rng); } catch { }
                UltraVfx.Burst(floor + Vector3.up * 0.5f, new Color(0.5f, 0.95f, 1f), 18, 2.8f);
                Plugin.Log?.LogInfo($"[PushCrate] crate #{netId}: spawned={spawned}/{count} loot near {floor}");
            }
            catch (Exception e) { Plugin.Log?.LogWarning("[PushCrate] loot: " + e.Message); }
        }

        public void ApplyRemotePush()
        {
            if (pushed) return;
            pushed = true;
            Slide();
        }

        private void Slide()
        {
            var s = gameObject.GetComponent<UltraSlide>();
            if (s == null) s = gameObject.AddComponent<UltraSlide>();
            s.Begin(transform.position + pushDelta, 1.15f);
        }

        public static void ClearRegistry() { All.Clear(); }
        public static UltraPushCrate Find(int id) { All.TryGetValue(id, out var c); return c; }
    }
}
