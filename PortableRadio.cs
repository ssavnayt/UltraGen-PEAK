using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using Steamworks;
using UnityEngine;
using UnityEngine.Networking;
using Zorro.Core;
using Zorro.Core.Serizalization;

namespace UltraGen
{
    /// <summary>
    /// Wraps PhotonNetwork.PrefabPool so our registered custom Item ("0_Items/UltraPortableRadio")
    /// can be instantiated through vanilla PhotonNetwork.InstantiateItemRoom / ItemSlot / SyncInventoryRPC.
    /// </summary>
    public sealed class UltraPortableRadioPrefabPool : IPunPrefabPool
    {
        private readonly IPunPrefabPool _inner;
        public GameObject Prefab;

        public UltraPortableRadioPrefabPool(IPunPrefabPool inner, GameObject prefab)
        {
            _inner = inner;
            Prefab = prefab;
        }

        public GameObject Instantiate(string prefabId, Vector3 position, Quaternion rotation)
        {
            if (!string.IsNullOrEmpty(prefabId) &&
                (prefabId == "0_Items/" + UltraPortableRadio.ItemPrefabName || prefabId == UltraPortableRadio.ItemPrefabName) &&
                Prefab != null)
            {
                var go = UnityEngine.Object.Instantiate(Prefab, position, rotation);
                go.name = UltraPortableRadio.ItemPrefabName;
                go.SetActive(true);
                return go;
            }
            return _inner != null ? _inner.Instantiate(prefabId, position, rotation) : null;
        }

        public void Destroy(GameObject gameObject)
        {
            if (_inner != null) _inner.Destroy(gameObject);
            else if (gameObject != null) UnityEngine.Object.Destroy(gameObject);
        }
    }

    /// <summary>Independent playback state stored per physical portable radio Item (keyed by ItemInstanceData.guid).</summary>
    public sealed class PortableRadioState
    {
        public bool Playing;
        public int Track;
        public float PlaybackTime;
        public float LastUpdateTime;
    }

    /// <summary>
    /// Per-item component attached to every UltraPortableRadio instance.
    /// Each radio has its own ON/OFF state, track index, 3D AudioSource emitting from the item itself,
    /// Backrooms/Minefield interference filter + static hiss, and glow bar state.
    /// Toggling uses vanilla Item.OnPrimaryStarted.
    /// </summary>
    public class PortableRadioItem : MonoBehaviour
    {
        private Item _item;
        private Renderer _glowRenderer;
        private bool _lastPlaying;
        private bool _stateInit;
        private Guid _guid;
        private bool _guidBound;

        private AudioSource _src;
        private AudioLowPassFilter _lpf;
        private AudioSource _staticSrc;
        private int _loadedTrack = -1;
        private float _trackStartedAt;
        private float _noiseSeed;

        private void Awake()
        {
            UltraPortableRadio.Ensure();
            _item = GetComponent<Item>();
            if (_item != null)
            {
                _item.usingTimePrimary = 0f;
                _item.OnPrimaryStarted += OnPrimaryUse;
            }
            _noiseSeed = UnityEngine.Random.Range(0f, 100f);
            EnsureVisual();
            EnsureAudio();
        }

        private void Start()
        {
            EnsureVisual();
            EnsureAudio();
            TryBindGuid();
            SyncFromState(true);
        }

        private void EnsureVisual()
        {
            var r = UltraPortableRadio.BuildLocalRadioVisual(transform, gameObject.layer, out var glow);
            _glowRenderer = glow;
            if (_item != null && r != null && r.Length > 0)
            {
                _item.addtlRenderers = r;
            }
        }

        private void EnsureAudio()
        {
            if (_src != null) return;
            try
            {
                // Separate child objects so AudioLowPassFilter ONLY muffles the music and never kills the static hiss
                var musicGo = new GameObject("RadioMusicSource");
                musicGo.transform.SetParent(transform, false);
                musicGo.transform.localPosition = Vector3.zero;
                _src = musicGo.AddComponent<AudioSource>();
                _src.playOnAwake = false;
                _src.loop = false; // sequential playback per radio
                _src.spatialBlend = 1f; // true 3D audio from the radio itself
                _src.rolloffMode = AudioRolloffMode.Logarithmic;
                _src.minDistance = 2.5f;
                _src.maxDistance = 28f;
                _src.dopplerLevel = 0f;
                _src.spread = 25f;
                _src.volume = UltraPortableRadio.BaseVolume;
                _src.priority = 32;
                AssetLib.RouteToVanillaAudio(_src, true);

                _lpf = musicGo.AddComponent<AudioLowPassFilter>();
                _lpf.cutoffFrequency = 950f;
                _lpf.lowpassResonanceQ = 1.45f;
                _lpf.enabled = false;

                var staticGo = new GameObject("RadioStaticSource");
                staticGo.transform.SetParent(transform, false);
                staticGo.transform.localPosition = Vector3.zero;
                _staticSrc = staticGo.AddComponent<AudioSource>();
                _staticSrc.playOnAwake = false;
                _staticSrc.loop = true;
                _staticSrc.spatialBlend = 1f;
                _staticSrc.rolloffMode = AudioRolloffMode.Logarithmic;
                _staticSrc.minDistance = 2.5f;
                _staticSrc.maxDistance = 26f;
                _staticSrc.dopplerLevel = 0f;
                _staticSrc.volume = 0.14f;
                _staticSrc.priority = 34;
                AssetLib.RouteToVanillaAudio(_staticSrc, true);
                _staticSrc.clip = UltraPortableRadio.Ensure().StaticClip;
            }
            catch { _src = null; }
        }

        private void TryBindGuid()
        {
            if (_item != null && _item.data != null && _item.data.guid != Guid.Empty)
            {
                if (!_guidBound || _guid != _item.data.guid)
                {
                    _guid = _item.data.guid;
                    _guidBound = true;
                }
            }
        }

        private PortableRadioState GetState()
        {
            TryBindGuid();
            if (!_guidBound) return null;
            return UltraPortableRadio.Ensure().GetOrCreateState(_guid);
        }

        private void OnPrimaryUse()
        {
            if (_item == null || _item.holderCharacter == null || !_item.holderCharacter.IsLocal) return;
            var mgr = UltraPortableRadio.Ensure();
            var st = GetState();
            if (st == null)
            {
                // Fallback: assign a local Guid if item.data wasn't initialized yet
                _guid = Guid.NewGuid();
                _guidBound = true;
                st = mgr.GetOrCreateState(_guid);
            }
            st.Playing = !st.Playing;
            if (st.Playing && mgr.Clips.Count > 0)
            {
                st.Track = UltraRadio.PickTrackIndexForStart(mgr.Clips.Count, true);
                st.PlaybackTime = 0f;
            }
            st.LastUpdateTime = Time.unscaledTime;
            SyncFromState(true);
            mgr.NotifyToast(st.Playing ? Loc.F("radio.toast.on", mgr.GetTrackName(st.Track)) : Loc.T("radio.toast.off"), new Color(0.55f, 0.9f, 1f));
            mgr.BroadcastItemState(_guid, st.Playing, st.Track);
        }

        private void SyncFromState(bool forcePlayback)
        {
            var mgr = UltraPortableRadio.Ensure();
            var st = GetState();
            bool playing = st != null && st.Playing;
            int track = st != null ? st.Track : 0;

            if (_glowRenderer != null && (forcePlayback || !_stateInit || playing != _lastPlaying))
            {
                _stateInit = true;
                _lastPlaying = playing;
                _glowRenderer.sharedMaterial = playing ? UltraPortableRadio.GlowOnMat : UltraPortableRadio.GlowOffMat;
            }

            if (_src == null) return;
            if (_src.outputAudioMixerGroup == null) AssetLib.RouteToVanillaAudio(_src, true);

            if (!playing)
            {
                if (_src.isPlaying)
                {
                    if (st != null) st.PlaybackTime = _src.time;
                    _src.Stop();
                }
                if (_staticSrc != null && _staticSrc.isPlaying) _staticSrc.Stop();
                return;
            }

            var clips = mgr.Clips;
            if (clips.Count == 0) return;

            int tr = ((track % clips.Count) + clips.Count) % clips.Count;
            if (st != null) st.Track = tr;

            if (forcePlayback || !_src.isPlaying || _loadedTrack != tr)
            {
                _loadedTrack = tr;
                _src.Stop();
                _src.clip = clips[tr];
                _src.loop = false;
                float resumeAt = (st != null && st.PlaybackTime > 0f && st.PlaybackTime < clips[tr].length - 0.5f) ? st.PlaybackTime : 0f;
                try { _src.time = resumeAt; } catch { }
                _src.Play();
                _trackStartedAt = Time.unscaledTime;
            }
        }

        private void Update()
        {
            var mgr = UltraPortableRadio.Ensure();
            var st = GetState();

            if (st != null && st.Playing)
            {
                var clips = mgr.Clips;
                if (clips.Count > 0 && _src != null)
                {
                    if (!_src.isPlaying && _loadedTrack >= 0 && Time.unscaledTime - _trackStartedAt > 0.75f)
                    {
                        // Auto-advance sequentially for this specific radio only
                        st.Track = (st.Track + 1) % clips.Count;
                        st.PlaybackTime = 0f;
                        st.LastUpdateTime = Time.unscaledTime;
                        SyncFromState(true);
                        mgr.BroadcastItemState(_guid, st.Playing, st.Track);
                    }
                    else if (_loadedTrack != ((st.Track % clips.Count) + clips.Count) % clips.Count || !_src.isPlaying)
                    {
                        SyncFromState(false);
                    }
                    else
                    {
                        st.PlaybackTime = _src.time;
                    }
                }
            }
            else if (_src != null && _src.isPlaying)
            {
                SyncFromState(false);
            }

            // Update glow bar state even if clips haven't loaded yet
            if (_glowRenderer != null)
            {
                bool playing = st != null && st.Playing;
                if (!_stateInit || playing != _lastPlaying)
                {
                    _stateInit = true;
                    _lastPlaying = playing;
                    _glowRenderer.sharedMaterial = playing ? UltraPortableRadio.GlowOnMat : UltraPortableRadio.GlowOffMat;
                }
            }

            // Heavy radio interference in Backrooms & Minefield (music almost completely muffled + AM/FM static)
            bool interference = UltraPortableRadio.IsInterferenceStage();
            bool isOn = st != null && st.Playing;
            if (_lpf != null) _lpf.enabled = interference && isOn;
            if (_src != null)
            {
                if (interference && isOn)
                {
                    float t = Time.unscaledTime;
                    float n = Mathf.PerlinNoise(t * 1.4f + _noiseSeed, 3.7f);
                    float flutter = Mathf.PerlinNoise(t * 7.5f + _noiseSeed, 11.2f);
                    float signal = Mathf.Clamp01(n * 0.78f + flutter * 0.22f);
                    if (_lpf != null)
                    {
                        _lpf.lowpassResonanceQ = 1.45f;
                        _lpf.cutoffFrequency = Mathf.Lerp(600f, 1300f, signal);
                    }
                    // Music remains recognizable underneath (18%–42%), while strong unfiltered static dominates on top
                    _src.volume = UltraPortableRadio.BaseVolume * Mathf.Lerp(0.18f, 0.42f, signal);
                    if (_staticSrc != null)
                    {
                        if (_staticSrc.clip == null) _staticSrc.clip = mgr.StaticClip;
                        if (!_staticSrc.isPlaying) _staticSrc.Play();
                        _staticSrc.volume = Mathf.Lerp(0.11f, 0.22f, 1f - signal);
                    }
                }
                else
                {
                    _src.volume = UltraPortableRadio.BaseVolume;
                    if (_staticSrc != null && _staticSrc.isPlaying) _staticSrc.Stop();
                }
            }
        }

        private void OnDestroy()
        {
            if (_item != null) _item.OnPrimaryStarted -= OnPrimaryUse;
            try
            {
                if (_src != null && _src.isPlaying && _guidBound)
                {
                    var st = UltraPortableRadio.Instance?.GetOrCreateState(_guid);
                    if (st != null) st.PlaybackTime = _src.time;
                }
                if (_src != null) _src.Stop();
                if (_staticSrc != null) _staticSrc.Stop();
            }
            catch { }
        }
    }

    /// <summary>
    /// Shared asset loader, item registrar, owner auto-granter, and per-Guid state registry for Portable Radio items.
    /// Every physical radio item operates completely independently (own ON/OFF, own track, own 3D audio).
    /// </summary>
    public class UltraPortableRadio : MonoBehaviour
    {
        public const ushort ItemId = 49001;
        public const string ItemPrefabName = "UltraPortableRadio";
        public const double CrateDropChance = 0.003; // 0.3%
        public const float BaseVolume = 0.225f;

        // Immutable owner Steam IDs (all refer to the same Steam account)
        private const string OwnerSteamId = "STEAM_0:0:639909272";
        private const string OwnerSteamId3 = "[U:1:1279818544]";
        private const ulong OwnerSteamId64 = 76561199240084272UL;
        private const uint OwnerAccountId = 1279818544U;

        public static UltraPortableRadio Instance { get; private set; }

        private static Item _registeredItem;
        private static GameObject _registeredPrefab;
        private static Texture2D _iconTex;
        private static bool _poolInstalled;

        private static Material _bodyMat;
        private static Material _trimMat;
        private static Material _darkMat;
        private static Material _glowOnMat;
        private static Material _glowOffMat;

        public static Material GlowOnMat => _glowOnMat ?? (_glowOnMat = Kit.Emissive("pradio_glow_on", new Color(0.35f, 0.9f, 1f), 2.6f));
        public static Material GlowOffMat => _glowOffMat ?? (_glowOffMat = Kit.Solid("pradio_glow_off", "#25333a", 0.2f));

        private bool _isOwner;
        private bool _ownerChecked;
        private float _nextOwnerCheck;
        private float _nextGrantCheck;
        private int _grantedSceneHandle = -1;
        private bool _wasDead;

        private bool _mp3ScanStarted;
        private AudioClip _staticClip;
        private readonly List<AudioClip> _clips = new List<AudioClip>();
        private readonly List<string> _names = new List<string>();
        private readonly List<UnityWebRequest> _requests = new List<UnityWebRequest>();
        private readonly Dictionary<Guid, PortableRadioState> _states = new Dictionary<Guid, PortableRadioState>();

        public List<AudioClip> Clips => _clips;
        public AudioClip StaticClip => _staticClip ?? (_staticClip = BuildStaticClip());

        public static UltraPortableRadio Ensure()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("UltraPortableRadioHost");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<UltraPortableRadio>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            if (_staticClip == null) _staticClip = BuildStaticClip();
            StartMp3Scan();
            CheckOwnerSteamId(true);
            GetOrRegisterItem();
        }

        public PortableRadioState GetOrCreateState(Guid guid)
        {
            if (!_states.TryGetValue(guid, out var st))
            {
                st = new PortableRadioState();
                _states[guid] = st;
            }
            return st;
        }

        // ---- Local-space boombox visual ----

        private static GameObject LocalPrim(PrimitiveType type, Transform parent, string name, Vector3 localPos, Vector3 localScale, Quaternion localRot, Material mat, int layer)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.layer = layer;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            var rend = go.GetComponent<Renderer>();
            if (rend != null)
            {
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                rend.receiveShadows = true;
            }
            return go;
        }

        public static Renderer[] BuildLocalRadioVisual(Transform itemTransform, int layer, out Renderer glowBarRenderer)
        {
            glowBarRenderer = null;
            if (itemTransform == null) return null;

            foreach (var tr in itemTransform.GetComponentsInChildren<Renderer>(true))
            {
                if (tr != null && !tr.transform.IsChildOf(itemTransform.Find("PortableRadioVisual") ?? itemTransform))
                    tr.enabled = false;
            }

            var existing = itemTransform.Find("PortableRadioVisual");
            if (existing != null)
            {
                var g = existing.Find("GlowBar");
                if (g != null) glowBarRenderer = g.GetComponent<Renderer>();
                return existing.GetComponentsInChildren<Renderer>(true);
            }

            if (_bodyMat == null) _bodyMat = Kit.Solid("pradio_body", "#1e242e", 0.35f, 0.55f);
            if (_trimMat == null) _trimMat = Kit.Solid("pradio_trim", "#d9b14e", 0.45f, 0.75f);
            if (_darkMat == null) _darkMat = Kit.Solid("pradio_spk", "#0d0f13", 0.2f, 0.3f);

            var vis = new GameObject("PortableRadioVisual");
            vis.layer = layer;
            vis.transform.SetParent(itemTransform, false);
            vis.transform.localPosition = Vector3.zero;
            vis.transform.localRotation = Quaternion.identity;
            vis.transform.localScale = Vector3.one;

            LocalPrim(PrimitiveType.Cube, vis.transform, "Body", new Vector3(0f, 0f, 0f), new Vector3(0.36f, 0.22f, 0.16f), Quaternion.identity, _bodyMat, layer);
            LocalPrim(PrimitiveType.Cube, vis.transform, "TopTrim", new Vector3(0f, 0.118f, 0f), new Vector3(0.38f, 0.032f, 0.18f), Quaternion.identity, _trimMat, layer);
            LocalPrim(PrimitiveType.Cube, vis.transform, "BottomTrim", new Vector3(0f, -0.116f, 0f), new Vector3(0.37f, 0.024f, 0.17f), Quaternion.identity, _trimMat, layer);
            LocalPrim(PrimitiveType.Cube, vis.transform, "HandleL", new Vector3(-0.105f, 0.165f, 0f), new Vector3(0.026f, 0.07f, 0.03f), Quaternion.identity, _trimMat, layer);
            LocalPrim(PrimitiveType.Cube, vis.transform, "HandleR", new Vector3(0.105f, 0.165f, 0f), new Vector3(0.026f, 0.07f, 0.03f), Quaternion.identity, _trimMat, layer);
            LocalPrim(PrimitiveType.Cube, vis.transform, "HandleTop", new Vector3(0f, 0.20f, 0f), new Vector3(0.24f, 0.026f, 0.034f), Quaternion.identity, _darkMat, layer);
            var glowGo = LocalPrim(PrimitiveType.Cube, vis.transform, "GlowBar", new Vector3(0f, 0.068f, 0.086f), new Vector3(0.25f, 0.034f, 0.02f), Quaternion.identity, GlowOffMat, layer);
            glowBarRenderer = glowGo.GetComponent<Renderer>();
            Quaternion spkRot = Quaternion.Euler(90f, 0f, 0f);
            LocalPrim(PrimitiveType.Cylinder, vis.transform, "SpkL", new Vector3(-0.095f, -0.025f, 0.084f), new Vector3(0.115f, 0.012f, 0.115f), spkRot, _darkMat, layer);
            LocalPrim(PrimitiveType.Cylinder, vis.transform, "SpkR", new Vector3(0.095f, -0.025f, 0.084f), new Vector3(0.115f, 0.012f, 0.115f), spkRot, _darkMat, layer);
            LocalPrim(PrimitiveType.Cylinder, vis.transform, "CapL", new Vector3(-0.095f, -0.025f, 0.092f), new Vector3(0.042f, 0.008f, 0.042f), spkRot, _trimMat, layer);
            LocalPrim(PrimitiveType.Cylinder, vis.transform, "CapR", new Vector3(0.095f, -0.025f, 0.092f), new Vector3(0.042f, 0.008f, 0.042f), spkRot, _trimMat, layer);
            LocalPrim(PrimitiveType.Cylinder, vis.transform, "KnobL", new Vector3(-0.145f, 0.068f, 0.088f), new Vector3(0.028f, 0.014f, 0.028f), spkRot, _trimMat, layer);
            LocalPrim(PrimitiveType.Cylinder, vis.transform, "KnobR", new Vector3(0.145f, 0.068f, 0.088f), new Vector3(0.028f, 0.014f, 0.028f), spkRot, _trimMat, layer);
            LocalPrim(PrimitiveType.Cylinder, vis.transform, "Antenna", new Vector3(0.15f, 0.23f, -0.05f), new Vector3(0.014f, 0.14f, 0.014f), Quaternion.Euler(0f, 0f, -15f), _trimMat, layer);

            return vis.GetComponentsInChildren<Renderer>(true);
        }

        // ---- Vanilla Item Registration ----

        private static Texture2D BuildIcon()
        {
            if (_iconTex != null) return _iconTex;
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var clear = new Color(0f, 0f, 0f, 0f);
            var body = new Color(0.14f, 0.17f, 0.22f, 1f);
            var trim = new Color(0.85f, 0.70f, 0.30f, 1f);
            var glow = new Color(0.35f, 0.90f, 1f, 1f);
            var dark = new Color(0.05f, 0.06f, 0.08f, 1f);
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    Color c = clear;
                    if (x >= 10 && x <= 53 && y >= 10 && y <= 40) c = body;
                    if (x >= 9 && x <= 54 && y >= 39 && y <= 44) c = trim;
                    if (x >= 18 && x <= 45 && y >= 32 && y <= 36) c = glow;
                    int dxL = x - 21, dyL = y - 20;
                    int dxR = x - 42, dyR = y - 20;
                    if (dxL * dxL + dyL * dyL <= 64 || dxR * dxR + dyR * dyR <= 64) c = dark;
                    if (dxL * dxL + dyL * dyL <= 12 || dxR * dxR + dyR * dyR <= 12) c = trim;
                    int ax = 44 + (y - 44) / 3;
                    if (y >= 44 && y <= 58 && Mathf.Abs(x - ax) <= 1) c = trim;
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            tex.name = "UltraPortableRadioIcon";
            _iconTex = tex;
            return _iconTex;
        }

        private static Item FindTemplateItem()
        {
            var db = SingletonAsset<ItemDatabase>.Instance;
            if (db == null || db.itemLookup == null || db.itemLookup.Count == 0) return null;
            string[] preferred = { "Compass", "Binoculars", "BingBong", "Bing Bong", "Bugle", "Lantern" };
            for (int i = 0; i < preferred.Length; i++)
            {
                if (ItemDatabase.TryGetItem(preferred[i], out var it) && it != null)
                    return it;
            }
            foreach (var kv in db.itemLookup)
            {
                if (kv.Value != null && kv.Value.gameObject != null) return kv.Value;
            }
            return null;
        }

        public static Item GetOrRegisterItem()
        {
            if (_registeredItem != null) return _registeredItem;
            try
            {
                var db = SingletonAsset<ItemDatabase>.Instance;
                if (db == null || db.itemLookup == null) return null;

                if (db.itemLookup.TryGetValue(ItemId, out var existing) && existing != null)
                {
                    _registeredItem = existing;
                    return _registeredItem;
                }

                Item template = FindTemplateItem();
                if (template == null || template.gameObject == null) return null;

                var prefab = UnityEngine.Object.Instantiate(template.gameObject);
                prefab.name = ItemPrefabName;
                prefab.SetActive(false);
                DontDestroyOnLoad(prefab);

                foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
                    r.enabled = false;

                foreach (var mb in prefab.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) continue;
                    if (mb is Item || mb is PhotonView || mb is PortableRadioItem) continue;
                    string tn = mb.GetType().Name;
                    if (tn.Contains("Compass") || tn.Contains("Binocular") || tn.Contains("Bugle") ||
                        tn.Contains("Action_") || tn.Contains("Lantern") || tn.Contains("Light") ||
                        tn.Contains("Consume") || tn.Contains("Food") || tn.Contains("Audio"))
                    {
                        UnityEngine.Object.Destroy(mb);
                    }
                }

                prefab.transform.position = Vector3.zero;
                prefab.transform.rotation = Quaternion.identity;
                prefab.transform.localScale = Vector3.one;
                var radioRends = BuildLocalRadioVisual(prefab.transform, template.gameObject.layer, out _);

                var item = prefab.GetComponent<Item>();
                item.itemID = ItemId;
                if (radioRends != null && radioRends.Length > 0) item.addtlRenderers = radioRends;

                // Remove mismatched template colliders and install one tight BoxCollider matching the boombox
                foreach (var oldCol in prefab.GetComponentsInChildren<Collider>(true))
                {
                    if (oldCol != null) UnityEngine.Object.DestroyImmediate(oldCol);
                }
                var boxCol = prefab.AddComponent<BoxCollider>();
                boxCol.center = new Vector3(0f, 0.03f, 0f);
                boxCol.size = new Vector3(0.38f, 0.28f, 0.18f);
                item.colliders = new Collider[] { boxCol };

                item.UIData = new Item.ItemUIData
                {
                    itemName = "Портативное радио",
                    icon = BuildIcon(),
                    hasMainInteract = true,
                    mainInteractPrompt = "ЛКМ — вкл./выкл.",
                    canDrop = true,
                    canPocket = true,
                    canBackpack = true,
                    canThrow = true,
                    iconScaleOffset = 1f
                };
                item.itemTags = Item.ItemTags.NonCloneable;
                item.mass = 3f;
                item.usingTimePrimary = 0f;

                if (prefab.GetComponent<PortableRadioItem>() == null)
                    prefab.AddComponent<PortableRadioItem>();

                _registeredPrefab = prefab;
                _registeredItem = item;
                db.itemLookup[ItemId] = item;

                if (!_poolInstalled)
                {
                    _poolInstalled = true;
                    PhotonNetwork.PrefabPool = new UltraPortableRadioPrefabPool(PhotonNetwork.PrefabPool, prefab);
                }

                Plugin.Log?.LogInfo($"[PortableRadio] Registered independent item '{ItemPrefabName}' (id={ItemId}, template='{template.name}')");
                return _registeredItem;
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[PortableRadio] RegisterItem failed: " + e.Message);
                return null;
            }
        }

        // ---- Interference detection ----

        public static bool IsInterferenceStage()
        {
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active || ctl.Plan == null || ctl.Plan.Stages == null) return false;
            int idx = ctl.StageIndex;
            if (idx < 0 || idx >= ctl.Plan.Stages.Count) return false;
            var entry = ctl.Plan.Stages[idx];
            if (entry == null || entry.Vanilla) return false;
            return entry.Stage == ModStage.Backrooms || entry.Stage == ModStage.Minefield;
        }

        // ---- Inventory & Owner Auto-Grant ----

        private static bool PlayerHasPortableRadio(Player player)
        {
            if (player == null) return false;
            try
            {
                if (player.itemSlots != null)
                {
                    for (int i = 0; i < player.itemSlots.Length; i++)
                    {
                        var s = player.itemSlots[i];
                        if (s != null && !s.IsEmpty() && s.prefab != null &&
                            (s.prefab.itemID == ItemId || s.prefab.name == ItemPrefabName))
                            return true;
                    }
                }
                if (player.tempFullSlot != null && !player.tempFullSlot.IsEmpty() && player.tempFullSlot.prefab != null &&
                    (player.tempFullSlot.prefab.itemID == ItemId || player.tempFullSlot.prefab.name == ItemPrefabName))
                    return true;
                var localC = Character.localCharacter;
                if (localC != null && localC.player == player && localC.data != null &&
                    localC.data.currentItem != null && localC.data.currentItem.itemID == ItemId)
                    return true;
                if (player.backpackSlot != null && !player.backpackSlot.IsEmpty() &&
                    player.backpackSlot.data != null &&
                    player.backpackSlot.data.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData bp) &&
                    bp != null && bp.itemSlots != null)
                {
                    for (int i = 0; i < bp.itemSlots.Length; i++)
                    {
                        var s = bp.itemSlots[i];
                        if (s != null && !s.IsEmpty() && s.prefab != null &&
                            (s.prefab.itemID == ItemId || s.prefab.name == ItemPrefabName))
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TryGiveItemToLocalPlayer()
        {
            var c = Character.localCharacter;
            if (c == null || c.player == null || c.player.itemSlots == null) return false;
            if (c.data != null && c.data.dead) return false;
            if (PlayerHasPortableRadio(c.player)) return true;

            Item item = GetOrRegisterItem();
            if (item == null) return false;

            int freeIdx = -1;
            for (int i = 0; i < c.player.itemSlots.Length; i++)
            {
                if (c.player.itemSlots[i] != null && c.player.itemSlots[i].IsEmpty())
                {
                    freeIdx = i;
                    break;
                }
            }
            if (freeIdx < 0) return false;

            try
            {
                var instData = new ItemInstanceData(Guid.NewGuid());
                ItemInstanceDataHandler.AddInstanceData(instData);
                c.player.itemSlots[freeIdx].SetItem(item, instData);

                var pv = c.player.GetComponent<PhotonView>();
                if (pv != null && PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
                {
                    var sync = new InventorySyncData(c.player.itemSlots, c.player.backpackSlot, c.player.tempFullSlot);
                    byte[] payload = IBinarySerializable.ToManagedArray(sync);
                    pv.RPC("SyncInventoryRPC", RpcTarget.Others, payload, true);
                }

                try { c.player.itemsChangedAction?.Invoke(c.player.itemSlots); } catch { }
                Plugin.Log?.LogInfo($"[PortableRadio] Auto-granted item '{ItemPrefabName}' (guid={instData.guid}) to owner slot {freeIdx}.");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[PortableRadio] TryGiveItemToLocalPlayer failed: " + e.Message);
                return false;
            }
        }

        private bool IsLocalOwner()
        {
            if (_ownerChecked) return _isOwner;
            if (Time.unscaledTime >= _nextOwnerCheck) CheckOwnerSteamId(false);
            return _isOwner;
        }

        private void CheckOwnerSteamId(bool force)
        {
            if (!force && _ownerChecked) return;
            _nextOwnerCheck = Time.unscaledTime + 2.0f;
            try
            {
                if (!SteamManager.Initialized) return;
                CSteamID sid = SteamUser.GetSteamID();
                ulong id64 = sid.m_SteamID;
                if (id64 == 0) return;

                _ownerChecked = true;
                uint accountId = sid.GetAccountID().m_AccountID;
                string sid3 = "[U:1:" + accountId + "]";
                ulong z = accountId / 2UL;
                ulong y = accountId & 1UL;
                string sidLegacy = "STEAM_0:" + y + ":" + z;

                _isOwner =
                    id64 == OwnerSteamId64 ||
                    accountId == OwnerAccountId ||
                    string.Equals(sid3, OwnerSteamId3, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(sidLegacy, OwnerSteamId, StringComparison.OrdinalIgnoreCase);

                if (_isOwner)
                    Plugin.Log?.LogInfo("[PortableRadio] Owner SteamID matched — portable radio auto-granted once per scene/revive.");
            }
            catch { }
        }

        // ---- Crate 0.3% Drop ----

        public static void TryDropFromCrate(Vector3 pos, System.Random rng)
        {
            if (rng == null) return;
            if (rng.NextDouble() >= CrateDropChance) return;
            Item item = GetOrRegisterItem();
            if (item == null) return;
            var go = LootSpawner.SpawnItem(item, pos + Vector3.up * 0.30f, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
            if (go != null)
                Plugin.Log?.LogInfo($"[PortableRadio] Lucky 0.3% crate drop spawned '{ItemPrefabName}' at {pos}");
        }

        // ---- Audio & Track Loading ----

        private static AudioClip BuildStaticClip()
        {
            // Band-pass filtered AM/FM radio static (~600 Hz – 2.8 kHz) with subtle RF flutter and short crackles
            const int sr = 22050;
            const int len = sr * 3;
            var data = new float[len];
            var rng = new System.Random(1337);

            float lp = 0f;
            float hp = 0f;
            float prevLp = 0f;
            float env = 0.6f;
            int popRemaining = 0;
            float popAmp = 0f;

            const float lpAlpha = 0.45f; // ~2.8 kHz low-pass at 22.05 kHz
            const float hpAlpha = 0.84f; // ~600 Hz high-pass at 22.05 kHz

            for (int i = 0; i < len; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);

                // Warm low-pass + high-pass shaping for authentic radio hiss
                lp += lpAlpha * (white - lp);
                hp = hpAlpha * (hp + lp - prevLp);
                prevLp = lp;

                // Smooth RF drifting envelope (gentle fading like a detuned station)
                float t = (float)i / sr;
                float drift = 0.58f + 0.28f * Mathf.Sin(t * 2.1f) + 0.14f * Mathf.Sin(t * 6.7f + 1.3f);
                env += 0.01f * (drift - env);

                // Short soft crackle pops (decays quickly instead of harsh digital clicks)
                float pop = 0f;
                if (popRemaining > 0)
                {
                    pop = white * popAmp * (popRemaining / 12f);
                    popRemaining--;
                }
                else if (rng.NextDouble() < 0.00055)
                {
                    popRemaining = rng.Next(4, 14);
                    popAmp = 0.55f + (float)rng.NextDouble() * 0.45f;
                }

                data[i] = Mathf.Clamp((hp * env * 1.45f) + pop * 0.4f, -0.95f, 0.95f);
            }

            // Crossfade loop seam so there is no click when repeating
            const int fade = 512;
            for (int i = 0; i < fade; i++)
            {
                float k = (float)i / fade;
                data[i] = Mathf.Lerp(data[len - fade + i], data[i], k);
            }

            var clip = AudioClip.Create("ultraportable_static", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void StartMp3Scan()
        {
            if (_mp3ScanStarted) return;
            _mp3ScanStarted = true;
            try { StartCoroutine(LoadAllTracks()); }
            catch (Exception e) { Plugin.Log?.LogWarning("[PortableRadio] mp3 scan start failed: " + e.Message); }
        }

        private IEnumerator LoadAllTracks()
        {
            var found = new List<(string path, string name)>();
            int embeddedCount = UltraRadio.EmbeddedTrackCount;
            for (int i = 0; i < embeddedCount; i++)
            {
                string file = UltraRadio.EmbeddedTrackFileName(i);
                if (string.IsNullOrEmpty(file)) continue;
                string p = UltraRadio.EnsureEmbeddedTrack(i);
                if (!string.IsNullOrEmpty(p))
                    found.Add((p, UltraRadio.EmbeddedTrackDisplayName(i) ?? Path.GetFileNameWithoutExtension(file)));
            }

            if (found.Count == 0) yield break;

            for (int i = 0; i < found.Count; i++)
            {
                string url;
                try { url = new Uri(found[i].path).AbsoluteUri; }
                catch { url = "file://" + found[i].path.Replace('\\', '/').Replace(" ", "%20"); }
                UnityWebRequest req = null;
                try
                {
                    req = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.MPEG);
                    _requests.Add(req);
                }
                catch
                {
                    if (req != null) try { req.Dispose(); } catch { }
                    continue;
                }
                yield return req.SendWebRequest();
                try
                {
                    if (req.result == UnityWebRequest.Result.Success)
                    {
                        var clip = DownloadHandlerAudioClip.GetContent(req);
                        if (clip != null)
                        {
                            clip.name = found[i].name;
                            _clips.Add(clip);
                            _names.Add(found[i].name);
                        }
                    }
                }
                catch { }
            }
        }

        public string GetTrackName(int idx)
        {
            if (idx >= 0 && idx < _names.Count) return _names[idx];
            return _clips.Count == 0 ? Loc.T("radio.loading") : "?";
        }

        public void NotifyToast(string msg, Color color)
        {
            try
            {
                var ctl = UltraRunController.Instance;
                if (ctl != null && ctl.Active) ctl.Toast(msg, color);
                else Plugin.Log?.LogInfo("[PortableRadio] " + msg);
            }
            catch { }
        }

        // ---- Per-Guid Network Sync ----

        public void BroadcastItemState(Guid guid, bool playing, int track)
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || guid == Guid.Empty) return;
                byte[] payload = new byte[25];
                payload[0] = 1; // action: per-item state sync
                Array.Copy(guid.ToByteArray(), 0, payload, 1, 16);
                Array.Copy(BitConverter.GetBytes(playing ? 1 : 0), 0, payload, 17, 4);
                Array.Copy(BitConverter.GetBytes(track), 0, payload, 21, 4);
                PhotonNetwork.RaiseEvent(Plugin.EventPortableRadio, payload,
                    new RaiseEventOptions { Receivers = ReceiverGroup.Others }, SendOptions.SendReliable);
            }
            catch { }
        }

        public void HandleNetworkEvent(byte[] data, int senderActor)
        {
            if (data == null || data.Length < 25 || data[0] != 1) return;
            byte[] gBytes = new byte[16];
            Array.Copy(data, 1, gBytes, 0, 16);
            Guid guid = new Guid(gBytes);
            bool on = BitConverter.ToInt32(data, 17) != 0;
            int track = BitConverter.ToInt32(data, 21);

            var st = GetOrCreateState(guid);
            if (st.Track != track) st.PlaybackTime = 0f;
            st.Playing = on;
            st.Track = track;
            st.LastUpdateTime = Time.unscaledTime;
        }

        private void Update()
        {
            if (!_ownerChecked && Time.unscaledTime >= _nextOwnerCheck)
                CheckOwnerSteamId(false);

            if (Time.unscaledTime >= _nextGrantCheck)
            {
                _nextGrantCheck = Time.unscaledTime + 1.5f;
                if (_registeredItem == null) GetOrRegisterItem();
                if (IsLocalOwner() && _registeredItem != null)
                {
                    var lc = Character.localCharacter;
                    bool isDead = lc != null && lc.data != null && lc.data.dead;
                    if (isDead)
                    {
                        _wasDead = true;
                    }
                    else if (lc != null && lc.player != null)
                    {
                        int sceneHandle = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
                        if (_wasDead)
                        {
                            _wasDead = false;
                            _grantedSceneHandle = -1; // allow re-grant after revive
                        }
                        if (_grantedSceneHandle != sceneHandle)
                        {
                            if (PlayerHasPortableRadio(lc.player) || TryGiveItemToLocalPlayer())
                                _grantedSceneHandle = sceneHandle;
                        }
                    }
                }
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            for (int i = 0; i < _requests.Count; i++)
                try { if (_requests[i] != null) _requests[i].Dispose(); } catch { }
            _requests.Clear();
            for (int i = 0; i < _clips.Count; i++)
                try { if (_clips[i] != null) Destroy(_clips[i]); } catch { }
            _clips.Clear();
            _names.Clear();
            if (_staticClip != null) try { Destroy(_staticClip); } catch { }
            _states.Clear();
        }
    }
}
