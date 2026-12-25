using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Audio;

namespace UltraGen
{
    /// <summary>Loads embedded PNG textures and WAV sounds (Roblox assets supplied by the user).</summary>
    public static class AssetLib
    {
        private static readonly Dictionary<string, UnityEngine.Object> Cache = new Dictionary<string, UnityEngine.Object>();

        public static byte[] ReadBytes(string fileName)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("UltraGen.Assets." + fileName))
                {
                    if (s == null) return null;
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        return ms.ToArray();
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[Assets] read " + fileName + " failed: " + e.Message);
                return null;
            }
        }

        public static Texture2D Tex(string name)
        {
            if (Cache.TryGetValue("tex_" + name, out var cached)) return cached as Texture2D;
            var bytes = ReadBytes(name + ".png");
            if (bytes == null || bytes.Length == 0) { Cache["tex_" + name] = null; return null; }
            Texture2D tex = null;
            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!tex.LoadImage(bytes, false))
                {
                    UnityEngine.Object.Destroy(tex);
                    tex = null;
                }
                else
                {
                    tex.name = name;
                    tex.wrapMode = TextureWrapMode.Repeat;
                    tex.filterMode = FilterMode.Bilinear;
                    tex.anisoLevel = 4;
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[Assets] texture " + name + " failed: " + e.Message);
                tex = null;
            }
            Cache["tex_" + name] = tex;
            return tex;
        }

        public static AudioClip Clip(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string key = name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
                ? name.Substring(0, name.Length - 4)
                : name;
            if (Cache.TryGetValue("clip_" + key, out var cached)) return cached as AudioClip;
            var bytes = ReadBytes(key + ".wav");
            AudioClip clip = bytes != null ? ParseWav(key, bytes) : null;
            Cache["clip_" + key] = clip;
            return clip;
        }


        private static AudioMixerGroup _cachedSfxGroup;
        private static AudioMixerGroup _cachedMusicGroup;

        /// <summary>
        /// Routes an AudioSource into PEAK's vanilla AudioMixer (Master + SFX or Music sliders)
        /// so all mod audio obeys the game's built-in sound settings with zero custom volume sliders.
        /// </summary>
        public static void RouteToVanillaAudio(AudioSource src, bool isMusic = false)
        {
            if (src == null) return;
            try
            {
                AudioMixerGroup grp = GetVanillaMixerGroup(isMusic);
                if (grp != null) src.outputAudioMixerGroup = grp;
            }
            catch { }
        }

        public static AudioMixerGroup GetVanillaMixerGroup(bool isMusic = false)
        {
            if (isMusic && _cachedMusicGroup != null) return _cachedMusicGroup;
            if (!isMusic && _cachedSfxGroup != null) return _cachedSfxGroup;
            try
            {
                AudioMixerGroup sfxDefault = null;
                if (SFX_Player.instance != null)
                    sfxDefault = SFX_Player.instance.defaultMixerGroup;

                AudioMixer mixer = sfxDefault != null ? sfxDefault.audioMixer : null;
                if (mixer != null)
                {
                    if (isMusic)
                    {
                        var musicMatches = mixer.FindMatchingGroups("Music");
                        if (musicMatches != null && musicMatches.Length > 0)
                        {
                            _cachedMusicGroup = musicMatches[0];
                            return _cachedMusicGroup;
                        }
                    }
                    else
                    {
                        var sfxMatches = mixer.FindMatchingGroups("SFX");
                        if (sfxMatches != null && sfxMatches.Length > 0)
                        {
                            _cachedSfxGroup = sfxMatches[0];
                            return _cachedSfxGroup;
                        }
                    }
                }

                if (sfxDefault != null)
                {
                    if (!isMusic) _cachedSfxGroup = sfxDefault;
                    return sfxDefault;
                }
            }
            catch { }
            return null;
        }

        public static void Play(string clipName, Vector3 pos, float volume = 1f)
        {
            Play(clipName, pos, volume, 1f);
        }

        public static void Play2D(string clipName, float volume = 0.5f, float pitch = 1f)
        {
            var clip = Clip(clipName);
            if (clip == null) return;
            try
            {
                var go = new GameObject("UltraGenSfx2D_" + clipName);
                UnityEngine.Object.DontDestroyOnLoad(go);
                var src = go.AddComponent<AudioSource>();
                src.clip = clip;
                src.volume = Mathf.Clamp01(volume);
                src.pitch = Mathf.Clamp(pitch, 0.25f, 3f);
                src.spatialBlend = 0f;
                RouteToVanillaAudio(src, false);
                src.Play();
                UnityEngine.Object.Destroy(go, Mathf.Min(12f, clip.length / Mathf.Max(0.25f, Mathf.Abs(src.pitch)) + 0.25f));
            }
            catch { }
        }

        public static AudioSource CreateLoop(GameObject host, string clipName, float volume = 0.2f)
        {
            if (host == null) return null;
            var clip = Clip(clipName);
            if (clip == null) return null;
            try
            {
                var src = host.AddComponent<AudioSource>();
                src.clip = clip;
                src.loop = true;
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                src.volume = Mathf.Clamp01(volume);
                RouteToVanillaAudio(src, false);
                return src;
            }
            catch { return null; }
        }

        public static void Play(string clipName, Vector3 pos, float volume, float pitch)
        {
            var clip = Clip(clipName);
            if (clip == null) return;
            try
            {
                var go = new GameObject("UltraGenSfx_" + clipName);
                go.transform.position = pos;
                var src = go.AddComponent<AudioSource>();
                src.clip = clip;
                src.volume = Mathf.Clamp01(volume);
                src.pitch = Mathf.Clamp(pitch, 0.25f, 3f);
                src.spatialBlend = 0.85f;
                src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 3f;
                src.maxDistance = 55f;
                RouteToVanillaAudio(src, false);
                src.Play();
                UnityEngine.Object.Destroy(go, Mathf.Min(12f, clip.length / Mathf.Max(0.25f, Mathf.Abs(src.pitch)) + 0.25f));
            }
            catch { }
        }

        private static AudioClip ParseWav(string name, byte[] data)
        {
            try
            {
                if (data.Length < 44) return null;
                int pos = 12;
                int channels = 1, sampleRate = 22050, bits = 16;
                int dataPos = -1, dataLen = 0;
                while (pos + 8 <= data.Length)
                {
                    string id = System.Text.Encoding.ASCII.GetString(data, pos, 4);
                    int len = BitConverter.ToInt32(data, pos + 4);
                    int body = pos + 8;
                    if (id == "fmt ")
                    {
                        channels = BitConverter.ToInt16(data, body + 2);
                        sampleRate = BitConverter.ToInt32(data, body + 4);
                        bits = BitConverter.ToInt16(data, body + 14);
                    }
                    else if (id == "data")
                    {
                        dataPos = body;
                        dataLen = Mathf.Min(len, data.Length - body);
                        break;
                    }
                    pos = body + len + (len & 1);
                }
                if (dataPos < 0 || dataLen <= 0 || bits != 16) return null;
                int sampleCount = dataLen / 2;
                int frames = sampleCount / Mathf.Max(1, channels);
                if (frames <= 0) return null;
                var samples = new float[sampleCount];
                for (int i = 0; i < sampleCount; i++)
                {
                    short v = BitConverter.ToInt16(data, dataPos + i * 2);
                    samples[i] = v / 32768f;
                }
                var clip = AudioClip.Create(name, frames, channels, sampleRate, false);
                clip.SetData(samples, 0);
                return clip;
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("[Assets] wav " + name + " failed: " + e.Message);
                return null;
            }
        }
    }
}
