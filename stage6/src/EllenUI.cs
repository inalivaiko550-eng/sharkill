using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace EllenJoe
{
    // Fan-made ULTRAKILL modification written with an AI assistant. Not affiliated with the
    // ULTRAKILL team (Arsi "Hakita" Patala / New Blood Interactive) or HoYoverse (Ellen Joe, ZZZ).
    /// <summary>
    /// Fan-made ULTRAKILL mod, written with an AI assistant. ULTRAKILL is by Arsi "Hakita" Patala
    /// (New Blood Interactive) and its team; Ellen Joe (Zenless Zone Zero) belongs to HoYoverse.
    /// This mod is not affiliated with or endorsed by either.
    /// Stage 7: light Ellen Joe UI theming. Replaces selected game UI sprites/textures with
    /// themed assets loaded from assets\ui (chibi Ellen art, cold palette masks, level tiles,
    /// ranks, wordmark, circuit background) at runtime. Original files are never modified:
    /// every replaced Image.sprite / RawImage.texture is remembered and restored when the
    /// module is disabled (config [UI] Enabled=false or live F6 toggle). The game's own
    /// texts, layout, buttons, hit areas and behaviour stay untouched.
    /// </summary>
    internal static class EllenUI
    {
        internal const string Prefix = "ellen_ui_";
        private const float ScanInterval = 1.0f;
        private const int MaxWarnLogs = 25;

        private struct BorderInfo
        {
            public float L, B, R, T, Ppu;
            public BorderInfo(float l, float b, float r, float t, float ppu) { L = l; B = b; R = r; T = t; Ppu = ppu; }
        }

        private sealed class ImgEntry
        {
            public Image img;
            public Sprite origSprite;
            public Sprite appliedSprite;
            public bool hidden;
        }

        private sealed class RawEntry
        {
            public RawImage raw;
            public Texture origTex;
            public Texture appliedTex;
        }

        // original sprite name -> asset key (file name without .png in assets\ui)
        private static readonly Dictionary<string, string> SpriteMap = new Dictionary<string, string>(StringComparer.Ordinal);
        // original RawImage texture name -> asset key
        private static readonly Dictionary<string, string> TexMap = new Dictionary<string, string>(StringComparer.Ordinal);
        // sprites replaced with a 1x1 transparent sprite (V1 overlay parts covered by the chibi art)
        private static readonly HashSet<string> HideSet = new HashSet<string>(StringComparer.Ordinal);
        // sprite geometry for sliced/PPU preservation (original values from textures.bundle)
        private static readonly Dictionary<string, BorderInfo> Borders = new Dictionary<string, BorderInfo>(StringComparer.Ordinal);

        private static readonly Dictionary<int, ImgEntry> _imgs = new Dictionary<int, ImgEntry>();
        private static readonly Dictionary<int, RawEntry> _raws = new Dictionary<int, RawEntry>();
        private static readonly Dictionary<string, Sprite> _spriteCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Texture2D> _texCache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private static readonly HashSet<string> _failed = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> _loggedApply = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<int> _seenImg = new HashSet<int>();
        private static readonly HashSet<int> _seenRaw = new HashSet<int>();
        private static readonly List<int> _dead = new List<int>();

        private static Sprite _transparent;
        private static Texture2D _transparentTex;
        private static GameObject _driverGo;
        private static bool _active;
        private static bool _wantScan;
        private static bool _mapsBuilt;
        private static float _timer;
        private static int _warnCount;
        private static int _lastTickFrame = -1;
        private static Exception _lastEx;

        internal static void Init()
        {
            BuildMaps();
            // Subscribe statically: the plugin component is destroyed by BepInEx right after
            // startup (Plugin.OnDestroy unsubscribes its own handler), so the UI driver must be
            // created from a handler owned by this static class.
            try
            {
                SceneManager.sceneLoaded -= OnSceneLoadedStatic;
                SceneManager.sceneLoaded += OnSceneLoadedStatic;
            }
            catch (Exception e)
            {
                Warn("sceneLoaded subscribe failed: " + e.Message);
            }
            if (Plugin.Log != null)
            {
                Plugin.Log.LogInfo("[UI] theming " + (Plugin.UIEnabled != null && Plugin.UIEnabled.Value ? "enabled" : "disabled")
                    + "; sprite rules=" + SpriteMap.Count + ", hidden overlays=" + HideSet.Count
                    + ", raw textures=" + TexMap.Count + ", ui dir=" + Path.Combine(Plugin.AssetDir ?? "", "ui"));
            }
        }

        private static void BuildMaps()
        {
            if (_mapsBuilt) return;
            _mapsBuilt = true;

            // ---- generic cold-themed masks (shape-preserving recolors of the vanilla white masks)
            AddMask("Round_FillLarge", new BorderInfo(37, 37, 37, 37, 100));
            AddMask("Round_FillSmall", new BorderInfo(25, 25, 25, 25, 100));
            AddMask("Background", new BorderInfo(10, 10, 10, 10, 200));
            AddMask("Round_BorderLarge", new BorderInfo(41, 41, 41, 41, 100));
            AddMask("Round_BorderSmall", new BorderInfo(29, 29, 29, 29, 100));
            AddMask("Round_BorderLargeBlack", new BorderInfo(41, 41, 41, 41, 100));
            AddMask("Round_DropdownPanel", new BorderInfo(41, 42, 41, 45, 100));
            AddMask("Round_VertHandle_Invert", new BorderInfo(0, 117, 0, 25, 100));
            AddMask("Round_VertHandle_Invert 1", new BorderInfo(117, 117, 117, 117, 100));
            AddMask("Round_HorizHandle_Invert", new BorderInfo(117, 0, 25, 0, 100));
            AddMask("Round_HorizHandle", new BorderInfo(105, 0, 30, 0, 100));
            AddMask("Round_SliderFill", new BorderInfo(24, 24, 24, 24, 100));
            AddMask("Round_Meter", new BorderInfo(31, 31, 31, 31, 100));
            AddMask("Round_MeterLeft", new BorderInfo(25, 25, 25, 25, 100));
            AddMask("Round_MeterRight", new BorderInfo(25, 25, 25, 25, 100));
            AddMask("Round_AntiHealth", new BorderInfo(25, 25, 25, 25, 100));
            AddMask("Check", new BorderInfo(0, 0, 0, 0, 100));
            AddMask("checkmark", new BorderInfo(0, 0, 0, 0, 100));
            AddMask("arrow", new BorderInfo(0, 0, 0, 0, 100));
            AddMask("backarrow", new BorderInfo(0, 0, 0, 0, 100));
            AddMask("Knob", new BorderInfo(0, 0, 0, 0, 200));
            AddMask("circle", new BorderInfo(0, 0, 0, 0, 100));
            AddMask("circlethick", new BorderInfo(0, 0, 0, 0, 100));
            AddMask("meter", new BorderInfo(2, 2, 2, 2, 100));

            // ---- main menu / difficulty select art
            Map("TextmodeV1", "art_textmode_v1");
            Map("TextmodeLogo", "art_logo");
            Map("logowideborderless", "art_logo_wide");
            Map("logowideborderlesssmaller", "art_logo_smaller");
            Map("logowideborderlesssmallest", "art_logo_smallest");
            Hide("TextmodeV1Arm1");
            Hide("TextmodeV1Arm2");
            Hide("TextmodeV1Wings");
            TexMap["TextmodeCircuit"] = "tex_circuit";

            // ---- level select tiles (640x480 cards)
            string[] tiles = new string[]
            {
                "0-1 Into the Fire", "0-2 The Meatgrinder", "0-3 Double Down", "0-4 A One-Machine Army",
                "0-5 Cerberus", "0-E This Heat This Evil Heat",
                "1-1 Heart of the Sunrise", "1-2 The Burning World", "1-3 Halls of Sacred Remains",
                "1-4 Clair de Lune", "1-E And Then Fell the Ashes", "1-S The Witless",
                "2-1 In the Air Tonight", "2-2 Death at 20,000 Volts", "2-3 Sheer Heart Attack",
                "2-4 Court of the Corpse King", "2-S All-Imperfect Love Song",
                "3-1 Belly of the Beast", "3-1 Belly of the Beast Alternate", "3-2 In the Flesh",
                "4-1 Slaves to Power", "4-2 God Damn the Sun", "4-3 A Shot in the Dark", "4-4 Clair de Soleil",
                "4-S Clash of the Brandicoot",
                "5-1 In the Wake of Poseidon", "5-2 Waves of the Starless Sea", "5-3 Ship of Fools",
                "5-4 Leviathan", "5-S I Only Say Morning",
                "6-1 Cry for the Weeper", "6-2 Aesthetics of Hate",
                "7-1 Garden of Forking Paths", "7-2 Light Up the Night", "7-3 No Sound No Memory",
                "7-4 Like Antennas to Heaven", "7-S Hell Bath No Fury",
                "P-1 Soul Survivor", "P-2 Wait of the World", "Developer Museum",
            };
            foreach (string t in tiles) Map(t, TileKey(t));

            // ---- locked cards
            Map("Locked", "card_locked");
            Map("Locked2", "card_locked2");
            Map("Locked3", "card_locked3");

            // ---- style ranks
            Map("RankD", "rank_D");
            Map("RankC", "rank_C");
            Map("RankB", "rank_B");
            Map("RankA", "rank_A");
            Map("RankS", "rank_S");
            Map("RankSS", "rank_SS");
            Map("RankSSS", "rank_SSS");
            Map("RankU", "rank_U");

            // ---- chibi pose / background art
            for (int i = 1; i <= 7; i++)
            {
                Map("v1-chan-paint-pose" + i, "pose_chan_" + i);
                Map("v1schoolpose" + i, "pose_school_" + i);
            }
            Map("v1schoolbackgroundtest", "art_school_bg");
            Map("v1schoolbackgroundtest 1", "art_school_bg");
            Map("v1schooltest", "art_school_test");
        }

        private static void AddMask(string spriteName, BorderInfo b)
        {
            string key = spriteName.Replace(' ', '_');
            Map(spriteName, key);
            Borders[spriteName] = b;
        }

        private static void Map(string spriteName, string key)
        {
            SpriteMap[spriteName] = key;
        }

        private static void Hide(string spriteName)
        {
            HideSet.Add(spriteName);
        }

        private static string TileKey(string name)
        {
            if (name == "Developer Museum") return "tile_museum";
            if (name == "3-1 Belly of the Beast Alternate") return "tile_3-1_alt";
            int sp = name.IndexOf(' ');
            return sp > 0 ? "tile_" + name.Substring(0, sp) : "tile_" + name;
        }

        private static string ResolveKey(string spriteName)
        {
            string key;
            if (SpriteMap.TryGetValue(spriteName, out key)) return key;
            if (spriteName.StartsWith("Intermission ", StringComparison.Ordinal)) return "art_intermission";
            if (spriteName == "vn-intro" || spriteName.StartsWith("vn-intro ", StringComparison.Ordinal)) return "art_vn_intro";
            if (spriteName.StartsWith("v1-chan-paint-pose", StringComparison.Ordinal) && spriteName.Length > 18)
            {
                char c = spriteName[18];
                if (c >= '1' && c <= '7') return "pose_chan_" + c;
            }
            return null;
        }

        private static void OnSceneLoadedStatic(Scene scene, LoadSceneMode mode)
        {
            OnSceneLoaded();
            if (Plugin.Log != null)
            {
                Plugin.Log.LogInfo("[UI] scene '" + scene.name + "' -> driver " + (_driverGo != null ? "ready" : "not created")
                    + ", enabled=" + (Plugin.UIEnabled != null && Plugin.UIEnabled.Value));
            }
        }

        /// <summary>Called on scene load (Plugin handler + static handler).</summary>
        internal static void OnSceneLoaded()
        {
            _wantScan = true;
            EnsureDriver();
        }

        private static void EnsureDriver()
        {
            try
            {
                if (_driverGo != null) return;
                _driverGo = new GameObject("EllenJoe.UI");
                UnityEngine.Object.DontDestroyOnLoad(_driverGo);
                _driverGo.hideFlags = HideFlags.HideInHierarchy;
                _driverGo.AddComponent<EllenUIDriver>();
            }
            catch (Exception e)
            {
                Warn("driver create failed: " + e.Message);
            }
        }

        internal static void Tick()
        {
            int frame = Time.frameCount;
            if (frame == _lastTickFrame) return;
            _lastTickFrame = frame;
            try
            {
                bool enabled = Plugin.UIEnabled != null && Plugin.UIEnabled.Value;

                // F6 live toggle (both directions), saved to the config.
                // The game runs on the new Input System package, so read the keyboard from there
                // (legacy UnityEngine.Input does not see keys in this game).
                if (KeyDown(UnityEngine.InputSystem.Key.F6))
                {
                    bool next = !enabled;
                    if (Plugin.UIEnabled != null) Plugin.UIEnabled.Value = next;
                    Plugin.SaveConfig();
                    enabled = next;
                    Plugin.Log.LogInfo("[UI] F6: UI theming " + (enabled ? "enabled" : "disabled") + " (saved to config).");
                    if (!enabled)
                    {
                        RestoreAll();
                        return;
                    }
                    _wantScan = true;
                    _timer = 0f;
                }

                if (!enabled)
                {
                    if (_active)
                    {
                        RestoreAll();
                        Plugin.Log.LogInfo("[UI] Disabled: vanilla UI sprites restored.");
                    }
                    return;
                }

                if (!_active)
                {
                    _active = true;
                    _wantScan = true;
                    _timer = 0f;
                }

                _timer -= Time.unscaledDeltaTime;
                if (_wantScan || _timer <= 0f)
                {
                    _wantScan = false;
                    _timer = ScanInterval;
                    Scan();
                }
            }
            catch (Exception e)
            {
                if (_lastEx == null || _lastEx.Message != e.Message)
                {
                    _lastEx = e;
                    if (Plugin.Log != null) Plugin.Log.LogError("[UI] Tick failed: " + e);
                }
            }
        }

        private static bool KeyDown(UnityEngine.InputSystem.Key key)
        {
            try
            {
                UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
                return kb != null && kb[key].wasPressedThisFrame;
            }
            catch
            {
                return false;
            }
        }

        private static void Scan()
        {
            _seenImg.Clear();
            _seenRaw.Clear();
            int newApplies = 0;

            Image[] allImgs = Resources.FindObjectsOfTypeAll<Image>();
            for (int i = 0; i < allImgs.Length; i++)
            {
                Image img = allImgs[i];
                if (img == null) continue;
                GameObject go = img.gameObject;
                if (go == null) continue;
                Scene sc = go.scene;
                if (!sc.IsValid() || !sc.isLoaded) continue;
                int id = img.GetInstanceID();
                if (!_seenImg.Add(id)) continue;

                ImgEntry ent;
                _imgs.TryGetValue(id, out ent);
                Sprite cur = img.sprite;
                if (ent != null && ent.appliedSprite != null && ReferenceEquals(cur, ent.appliedSprite))
                {
                    continue; // our sprite is still in place
                }
                if (ent != null)
                {
                    // the game changed the sprite underneath us: re-evaluate against the new original
                    ent.appliedSprite = null;
                    ent.hidden = false;
                    ent.origSprite = cur;
                    if (cur == null)
                    {
                        _imgs.Remove(id);
                        ent = null;
                    }
                }
                if (cur == null) continue;
                string nm = cur.name;
                if (HideSet.Contains(nm))
                {
                    Sprite tr = GetTransparent();
                    if (tr == null) continue;
                    if (ent == null)
                    {
                        ent = new ImgEntry { img = img, origSprite = cur };
                        _imgs[id] = ent;
                    }
                    ent.origSprite = cur;
                    ent.appliedSprite = tr;
                    ent.hidden = true;
                    img.sprite = tr;
                    if (NoteApply("hide:" + nm)) newApplies++;
                    continue;
                }
                string key = ResolveKey(nm);
                if (key != null)
                {
                    Sprite rep = GetSprite(key, nm);
                    if (rep == null) continue;
                    if (ent == null)
                    {
                        ent = new ImgEntry { img = img, origSprite = cur };
                        _imgs[id] = ent;
                    }
                    ent.origSprite = cur;
                    ent.appliedSprite = rep;
                    ent.hidden = false;
                    img.sprite = rep;
                    if (NoteApply(nm + " -> " + key)) newApplies++;
                }
            }

            RawImage[] allRaws = Resources.FindObjectsOfTypeAll<RawImage>();
            for (int i = 0; i < allRaws.Length; i++)
            {
                RawImage raw = allRaws[i];
                if (raw == null) continue;
                GameObject go = raw.gameObject;
                if (go == null) continue;
                Scene sc = go.scene;
                if (!sc.IsValid() || !sc.isLoaded) continue;
                int id = raw.GetInstanceID();
                if (!_seenRaw.Add(id)) continue;

                RawEntry ent;
                _raws.TryGetValue(id, out ent);
                Texture cur = raw.texture;
                if (ent != null && ent.appliedTex != null && ReferenceEquals(cur, ent.appliedTex))
                {
                    continue;
                }
                if (ent != null)
                {
                    ent.appliedTex = null;
                    ent.origTex = cur;
                    if (cur == null)
                    {
                        _raws.Remove(id);
                        ent = null;
                    }
                }
                if (cur == null) continue;
                string nm = cur.name;
                string key;
                if (!TexMap.TryGetValue(nm, out key)) continue;
                Texture2D rep = GetTexture(key);
                if (rep == null) continue;
                if (ent == null)
                {
                    ent = new RawEntry { raw = raw, origTex = cur };
                    _raws[id] = ent;
                }
                ent.origTex = cur;
                ent.appliedTex = rep;
                raw.texture = rep;
                if (NoteApply("tex:" + nm + " -> " + key)) newApplies++;
            }

            // drop entries whose Unity objects were destroyed (scene unloaded)
            _dead.Clear();
            foreach (KeyValuePair<int, ImgEntry> kv in _imgs)
            {
                if (kv.Value.img == null) _dead.Add(kv.Key);
            }
            for (int i = 0; i < _dead.Count; i++) _imgs.Remove(_dead[i]);
            _dead.Clear();
            foreach (KeyValuePair<int, RawEntry> kv in _raws)
            {
                if (kv.Value.raw == null) _dead.Add(kv.Key);
            }
            for (int i = 0; i < _dead.Count; i++) _raws.Remove(_dead[i]);

            if (newApplies > 0 && Plugin.Verbose.Value && Plugin.Log != null)
            {
                Plugin.Log.LogInfo("[UI] scan: " + newApplies + " new replacement(s); tracked images=" + _imgs.Count
                    + ", raw images=" + _raws.Count + ", cached sprites=" + _spriteCache.Count);
            }
        }

        /// <summary>Restores every replaced sprite/texture/color and frees the generated Unity objects.</summary>
        internal static void RestoreAll()
        {
            int restored = 0;
            foreach (KeyValuePair<int, ImgEntry> kv in _imgs)
            {
                ImgEntry e = kv.Value;
                if (e.img == null) continue;
                if (e.appliedSprite != null && ReferenceEquals(e.img.sprite, e.appliedSprite))
                {
                    e.img.sprite = e.origSprite;
                    restored++;
                }
            }
            _imgs.Clear();
            foreach (KeyValuePair<int, RawEntry> kv in _raws)
            {
                RawEntry e = kv.Value;
                if (e.raw == null) continue;
                if (e.appliedTex != null && ReferenceEquals(e.raw.texture, e.appliedTex))
                {
                    e.raw.texture = e.origTex;
                    restored++;
                }
            }
            _raws.Clear();
            ReleaseCache();
            _active = false;
            _wantScan = false;
            if (Plugin.Log != null) Plugin.Log.LogInfo("[UI] restored " + restored + " UI element(s), caches released.");
        }

        private static void ReleaseCache()
        {
            foreach (KeyValuePair<string, Sprite> kv in _spriteCache)
            {
                try { if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value); } catch { }
            }
            _spriteCache.Clear();
            foreach (KeyValuePair<string, Texture2D> kv in _texCache)
            {
                try { if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value); } catch { }
            }
            _texCache.Clear();
            try { if (_transparent != null) UnityEngine.Object.Destroy(_transparent); } catch { }
            try { if (_transparentTex != null) UnityEngine.Object.Destroy(_transparentTex); } catch { }
            _transparent = null;
            _transparentTex = null;
            _failed.Clear();
            _loggedApply.Clear();
        }

        private static bool NoteApply(string label)
        {
            if (_loggedApply.Add(label))
            {
                if (Plugin.Log != null) Plugin.Log.LogInfo("[UI] replaced " + label);
                return true;
            }
            return false;
        }

        private static Sprite GetTransparent()
        {
            if (_transparent != null) return _transparent;
            try
            {
                _transparentTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _transparentTex.name = Prefix + "transparent";
                _transparentTex.SetPixel(0, 0, new Color(0f, 0f, 0f, 0f));
                _transparentTex.Apply();
                _transparent = Sprite.Create(_transparentTex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 100f);
                _transparent.name = Prefix + "transparent";
                return _transparent;
            }
            catch (Exception e)
            {
                Warn("transparent sprite failed: " + e.Message);
                return null;
            }
        }

        private static string UiDir
        {
            get { return Path.Combine(Plugin.AssetDir ?? "", "ui"); }
        }

        private static Sprite GetSprite(string key, string origName)
        {
            Sprite s;
            if (_spriteCache.TryGetValue(key, out s)) return s;
            if (_failed.Contains(key)) return null;
            string path = Path.Combine(UiDir, key + ".png");
            try
            {
                if (!File.Exists(path))
                {
                    Fail(key, "missing asset " + path);
                    return null;
                }
                byte[] bytes = File.ReadAllBytes(path);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(tex, bytes, false))
                {
                    Fail(key, "LoadImage failed for " + path);
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                tex.name = Prefix + key;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                tex.anisoLevel = 1;
                BorderInfo bi;
                if (!Borders.TryGetValue(origName, out bi)) bi = new BorderInfo(0, 0, 0, 0, 100);
                if (bi.Ppu <= 0f) bi.Ppu = 100f;
                Vector4 border = new Vector4(bi.L, bi.B, bi.R, bi.T);
                s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f),
                    bi.Ppu, 0, SpriteMeshType.FullRect, border);
                s.name = Prefix + key;
                _spriteCache[key] = s;
                return s;
            }
            catch (Exception e)
            {
                Fail(key, "load " + path + " failed: " + e.Message);
                return null;
            }
        }

        private static Texture2D GetTexture(string key)
        {
            Texture2D t;
            if (_texCache.TryGetValue(key, out t)) return t;
            if (_failed.Contains(key)) return null;
            string path = Path.Combine(UiDir, key + ".png");
            try
            {
                if (!File.Exists(path))
                {
                    Fail(key, "missing asset " + path);
                    return null;
                }
                byte[] bytes = File.ReadAllBytes(path);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(tex, bytes, false))
                {
                    Fail(key, "LoadImage failed for " + path);
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                tex.name = Prefix + key;
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.filterMode = FilterMode.Bilinear;
                tex.anisoLevel = 1;
                _texCache[key] = tex;
                return tex;
            }
            catch (Exception e)
            {
                Fail(key, "load " + path + " failed: " + e.Message);
                return null;
            }
        }

        private static void Fail(string key, string msg)
        {
            _failed.Add(key);
            Warn("asset '" + key + "': " + msg);
        }

        private static void Warn(string msg)
        {
            if (Plugin.Log == null) return;
            if (_warnCount < MaxWarnLogs)
            {
                _warnCount++;
                Plugin.Log.LogWarning("[UI] " + msg);
            }
            else if (_warnCount == MaxWarnLogs)
            {
                _warnCount++;
                Plugin.Log.LogWarning("[UI] further warnings suppressed.");
            }
        }
    }

    /// <summary>Per-frame driver created on scene load (survives scene changes, hidden).</summary>
    public class EllenUIDriver : MonoBehaviour
    {
        private void Update()
        {
            EllenUI.Tick();
        }
    }
}
