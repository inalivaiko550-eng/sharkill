using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EllenJoe
{
    // Fan-made ULTRAKILL modification written with an AI assistant. Not affiliated with the
    // ULTRAKILL team (Arsi "Hakita" Patala / New Blood Interactive) or HoYoverse (Ellen Joe, ZZZ).
    /// <summary>
    /// Stage 8: cold VFX retint. Runs on top of the game's own VFX objects, no extra
    /// GameObjects, no extra particle systems and no material instances:
    ///  * a small set of vanilla VFX materials (muzzle flash, spark, smoke, shockwave, flame,
    ///    blood) get cold-palette replacement textures loaded from assets\vfx (_MainTex swap,
    ///    tint set to the vanilla white so the palette comes from the texture);
    ///  * explosion flashes get a cold tint through their existing MaterialPropertyBlock;
    ///  * explosion / muzzle / parry lights get a cold Light.color while keeping intensity;
    ///  * gameplay-read colours stay untouched on purpose: enemy spawn telegraphs (blue),
    ///    projectiles, charge / rail beams, coin, checkpoint, HUD, health, ambient gas.
    /// Shared materials are restored (name, _MainTex and _Color) and generated textures are
    /// destroyed when the module is disabled (config [VFX] Enabled=false or live F5 toggle).
    /// </summary>
    internal static class EllenVfx
    {
        internal const string Prefix = "ellen_vfx_";

        // ---- palette: cold blue / ice white / black, restrained crimson only as an accent
        private static readonly Color IceWhite = new Color(0.93f, 0.97f, 1.00f, 1f);
        private static readonly Color IceBlue = new Color(0.55f, 0.78f, 1.00f, 1f);
        private static readonly Color Crimson = new Color(0.80f, 0.16f, 0.22f, 1f);

        // ---- vanilla material name (exact) -> asset key (assets\vfx\vfx_<key>.png)
        private static readonly Dictionary<string, string> MatMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Muzzleflash", "muzzleflash" },
            { "Muzzleflash 1", "muzzleflashwhite" },
            { "SlideFlash", "muzzleflash" },
            { "New Material", "spark" },
            { "New Material 2", "spark" },
            { "Spark", "spark" },
            { "Spark 1", "spark" },
            { "Smoke", "smokesprite" },
            { "Smoke4", "smokesprite" },
            { "ExplosionShockwave", "shockwavetex" },
            { "ExplosionShockwave 1", "shockwavetex" },
            { "ExplosionShockwave 3", "shockwavetex" },
            { "ExplosionShockwave 6", "shockwavetex" },
            { "Flame", "flame" },
            { "FlameBlue", "flamecolorless" },
            { "FlameStreetcleaner", "flame" },
            { "Bloodtrail", "blooddrop" },
        };

        // per-key _Color multiplier applied together with the texture (keeps vanilla brightness)
        private static float MatMul(string key)
        {
            if (key == "shockwavetex") return 0.55f;
            if (key == "flame" || key == "flamecolorless") return 0.9f;
            if (key == "blooddrop") return 0.9f;
            return 1f;
        }

        private struct MatOrig
        {
            public string key;
            public Texture tex;
            public Color color;
            public bool hadColor;
            public bool hadTex;
        }

        private struct LightOrig
        {
            public Color original;
            public Color applied;
        }

        private struct ExplOrig
        {
            public Renderer r;
            public Color applied;
        }

        private static readonly Dictionary<int, MatOrig> _matOrig = new Dictionary<int, MatOrig>();
        // ---- revolver beams (Revolver Beam* prefabs): LineRenderer tracer gradient + muzzle flash sprite.
        // The beam's LineRenderer, Light and MuzzleFlash sprite are created by the game on every shot,
        // right before the first frame they are visible; Tick() therefore checks freshly spawned beams
        // every frame (only Resources.FindObjectsOfTypeAll<RevolverBeam>, no allocations when nothing is alive).
        private struct BeamGradientOrig
        {
            public Gradient gradient;
        }

        private struct SpriteOrig
        {
            public MaterialPropertyBlock block;
        }

        private static readonly Dictionary<int, LightOrig> _lightOrig = new Dictionary<int, LightOrig>();
        private static readonly Dictionary<int, ExplOrig> _explosions = new Dictionary<int, ExplOrig>();
        private static readonly Dictionary<int, LightOrig> _beamLights = new Dictionary<int, LightOrig>();
        private static readonly Dictionary<int, BeamGradientOrig> _beamGradOrig = new Dictionary<int, BeamGradientOrig>();
        private static readonly Dictionary<int, SpriteOrig> _beamSprites = new Dictionary<int, SpriteOrig>();
        private static readonly Dictionary<string, Texture2D> _texCache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private static readonly HashSet<string> _failed = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> _logged = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> _rendererCount = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly List<int> _dead = new List<int>();

        private static MaterialPropertyBlock _block;
        private static GameObject _driverGo;
        private static bool _subscribed;
        private static bool _active;
        private static bool _wantScan;
        private static float _timer;
        private static int _lastTickFrame = -1;
        private static int _warnCount;
        private static int _expApplied;
        private static int _lightsApplied;
        private static int _beamsApplied;
        private static int _beamChecks;
        private static int _scanFrame = -10;
        private static int _matChecks;
        private static Exception _lastEx;

        private const float ScanInterval = 0.35f;
        private const int MaxWarnLogs = 25;

        internal static bool IsEnabled
        {
            get { return Plugin.VfxEnabled != null && Plugin.VfxEnabled.Value; }
        }

        internal static void Init()
        {
            if (!_subscribed)
            {
                try
                {
                    SceneManager.sceneLoaded -= OnSceneLoadedStatic;
                    SceneManager.sceneLoaded += OnSceneLoadedStatic;
                    _subscribed = true;
                }
                catch (Exception e)
                {
                    Warn("sceneLoaded subscribe failed: " + e.Message);
                }
            }
            if (Plugin.Log != null)
            {
                Plugin.Log.LogInfo("[VFX] module " + (IsEnabled ? "enabled" : "disabled")
                    + "; material rules=" + MatMap.Count + ", vfx dir=" + VfxDir);
            }
        }

        internal static void OnSceneLoaded()
        {
            _wantScan = true;
            _timer = 0f;
        }

        private static void OnSceneLoadedStatic(Scene scene, LoadSceneMode mode)
        {
            OnSceneLoaded();
        }

        private static string VfxDir
        {
            get { return Path.Combine(Plugin.AssetDir ?? "", "vfx"); }
        }

        // ------------------------------------------------------------------ per-frame
        internal static void Tick()
        {
            int frame = Time.frameCount;
            if (frame == _lastTickFrame) return;
            _lastTickFrame = frame;
            try
            {
                EnsureDriver();

                if (KeyDown(UnityEngine.InputSystem.Key.F5))
                {
                    bool next = !IsEnabled;
                    if (Plugin.VfxEnabled != null) Plugin.VfxEnabled.Value = next;
                    Plugin.SaveConfig();
                    Plugin.Log.LogInfo("[VFX] F5: VFX " + (next ? "enabled" : "disabled") + " (saved to config).");
                    if (!next)
                    {
                        RestoreAll();
                        return;
                    }
                    _wantScan = true;
                    _timer = 0f;
                }

                if (!IsEnabled)
                {
                    if (_active) RestoreAll();
                    return;
                }

                if (!_active)
                {
                    _active = true;
                    _wantScan = true;
                    _timer = 0f;
                }

                // spawned shots live for a few frames: recolour them on the frame they appear
                try { ScanBeams(false); }
                catch (Exception e) { Warn("beam check: " + e.Message); }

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
                    if (Plugin.Log != null) Plugin.Log.LogError("[VFX] Tick failed: " + e);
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

        private static void EnsureDriver()
        {
            if (_driverGo != null) return;
            try
            {
                _driverGo = new GameObject("EllenJoe.Vfx");
                UnityEngine.Object.DontDestroyOnLoad(_driverGo);
                _driverGo.hideFlags = HideFlags.HideInHierarchy;
                _driverGo.AddComponent<EllenVfxDriver>();
            }
            catch (Exception e)
            {
                Warn("driver create failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ scan
        private static void Scan()
        {
            float tStart = Time.realtimeSinceStartup;
            Material[] mats = Resources.FindObjectsOfTypeAll<Material>();
            Renderer[] renderers = Resources.FindObjectsOfTypeAll<Renderer>();
            _rendererCount.Clear();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                Material[] ms = r.sharedMaterials;
                if (ms == null) continue;
                for (int j = 0; j < ms.Length; j++)
                {
                    Material m = ms[j];
                    if (m == null) continue;
                    string nm = m.name;
                    if (!MatMap.ContainsKey(nm)) continue;
                    int n;
                    _rendererCount.TryGetValue(nm, out n);
                    _rendererCount[nm] = n + 1;
                }
            }

            _matChecks = 0;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                string nm = m.name;
                if (!MatMap.ContainsKey(nm)) continue;
                try { ApplyMaterial(m, nm); }
                catch (Exception e) { Warn("material '" + nm + "': " + e.Message); }
            }

            try { ScanExplosions(); }
            catch (Exception e) { Warn("explosion scan: " + e.Message); }

            try { ScanLights(); }
            catch (Exception e) { Warn("light scan: " + e.Message); }

            try { ScanBeams(true); }
            catch (Exception e) { Warn("beam scan: " + e.Message); }

            try { ScanWeaponVisuals(); }
            catch (Exception e) { Warn("weapon visual scan: " + e.Message); }

            float dt = Time.realtimeSinceStartup - tStart;
            int fr = Time.frameCount;
            if (_scanFrame != fr && Plugin.Log != null)
            {
                _scanFrame = fr;
                if (Plugin.Verbose.Value)
                    Plugin.Log.LogInfo("[VFX] scan " + dt.ToString("F1") + " ms: mats checked=" + _matChecks
                        + ", explosions=" + _expApplied + ", lights=" + _lightsApplied + ", beams=" + _beamsApplied
                        + ", tracked mats=" + _matOrig.Count + ", tracked lights=" + _lightOrig.Count);
            }
        }

        private static void ApplyMaterial(Material m, string nm)
        {
            string key = MatMap[nm];
            Texture2D cold = GetTexture(key);
            if (cold == null) return;
            _matChecks++;
            int id = m.GetInstanceID();
            MatOrig orig;
            bool tracked = _matOrig.TryGetValue(id, out orig);
            if (!tracked)
            {
                orig.key = key;
                orig.hadColor = m.HasProperty("_Color");
                orig.hadTex = m.HasProperty("_MainTex");
                orig.color = orig.hadColor ? m.GetColor("_Color") : Color.white;
                orig.tex = orig.hadTex ? m.GetTexture("_MainTex") : null;
                _matOrig[id] = orig;
            }
            else if (orig.key != key)
            {
                // same Material object reused under another rule: keep the original, switch asset
                orig.key = key;
                _matOrig[id] = orig;
            }
            float mul = MatMul(key);
            Color want = new Color(mul, mul, mul, orig.color.a);
            bool changed = false;
            if (orig.hadTex && !ReferenceEquals(m.GetTexture("_MainTex"), cold))
            {
                m.SetTexture("_MainTex", cold);
                changed = true;
            }
            if (orig.hadColor)
            {
                Color cur = m.GetColor("_Color");
                if (Mathf.Abs(cur.r - want.r) > 0.001f || Mathf.Abs(cur.g - want.g) > 0.001f
                    || Mathf.Abs(cur.b - want.b) > 0.001f || Mathf.Abs(cur.a - want.a) > 0.001f)
                {
                    m.SetColor("_Color", want);
                    changed = true;
                }
            }
            if (changed || !_logged.Contains("mat:" + nm))
            {
                int cnt;
                _rendererCount.TryGetValue(nm, out cnt);
                if (NoteOnce("mat:" + nm)) Plugin.Log.LogInfo("[VFX] material '" + nm + "' -> vfx_" + key + " (renderers=" + cnt + ")");
            }
        }

        private static void ScanExplosions()
        {
            Explosion[] exps = Resources.FindObjectsOfTypeAll<Explosion>();
            if (_block == null) _block = new MaterialPropertyBlock();
            _expApplied = 0;
            _dead.Clear();
            for (int i = 0; i < exps.Length; i++)
            {
                Explosion ex = exps[i];
                if (ex == null) continue;
                GameObject go = ex.gameObject;
                if (go == null) continue;
                Scene sc = go.scene;
                if (!sc.IsValid() || !sc.isLoaded) continue;
                if (!go.activeInHierarchy) continue;
                MeshRenderer mr = ex.GetComponent<MeshRenderer>();
                if (mr == null) continue;
                Material m = mr.sharedMaterial;
                if (m == null) continue;
                Color cur = m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                if (cur.a <= 0.001f) continue;
                int id = ex.GetInstanceID();
                ExplOrig eo;
                bool tracked = _explosions.TryGetValue(id, out eo);
                if (tracked)
                {
                    if (!IsWarm(cur) || !Approx(cur, eo.applied)) continue; // faded out / switched back
                }
                else if (!IsWarm(cur))
                {
                    continue; // white core or already cold
                }
                Color cold = RemapWarm(cur);
                _block.Clear();
                _block.SetColor("_Color", new Color(cold.r, cold.g, cold.b, 1f));
                mr.SetPropertyBlock(_block);
                _explosions[id] = new ExplOrig { r = mr, applied = cold };
                _expApplied++;
                if (Plugin.Verbose.Value && NoteOnce("explosion#" + id)) Plugin.Log.LogInfo("[VFX] explosion #" + id + " " + cur + " -> " + cold);
            }
            if (_dead.Count > 0)
            {
                for (int i = 0; i < _dead.Count; i++) _explosions.Remove(_dead[i]);
                _dead.Clear();
            }
        }

        private static void ScanLights()
        {
            Light[] ls = Resources.FindObjectsOfTypeAll<Light>();
            if (ls == null) return;
            _lightsApplied = 0;
            for (int i = 0; i < ls.Length; i++)
            {
                Light l = ls[i];
                if (l == null) continue;
                GameObject go = l.gameObject;
                if (go == null) continue;
                Scene sc = go.scene;
                if (!sc.IsValid() || !sc.isLoaded) continue;
                if (!go.activeInHierarchy || !l.enabled) continue;
                int id = l.GetInstanceID();
                Color cur = l.color;
                LightOrig orig;
                bool tracked = _lightOrig.TryGetValue(id, out orig);
                if (tracked)
                {
                    if (Approx(cur, orig.applied)) continue;     // still our colour
                    if (IsWarm(cur))
                    {
                        // the game started a new warm flash on the same light
                        Color c2 = RemapWarm(cur);
                        orig.applied = c2;
                        _lightOrig[id] = orig;
                        l.color = c2;
                        _lightsApplied++;
                    }
                    else
                    {
                        // the game restored a cold/white colour itself: drop our override
                        _lightOrig.Remove(id);
                    }
                    continue;
                }
                if (!IsWarm(cur)) continue;
                Color cold = RemapWarm(cur);
                _lightOrig[id] = new LightOrig { original = cur, applied = cold };
                l.color = cold;
                _lightsApplied++;
                if (Plugin.Verbose.Value && NoteOnce("light#" + id)) Plugin.Log.LogInfo("[VFX] light #" + id + " '" + l.name + "' " + cur + " -> " + cold);
            }
        }

        // ------------------------------------------------------------------ revolver beams
        /// <summary>
        /// Revolver shots (player "Revolver Beam*" and enemy revolver beams) are separate prefabs
        /// instantiated for every shot, outside the MatMap rules:
        ///  * the root Light is warm and fades out in RevolverBeam.Update (fixed on the first frame);
        ///  * the LineRenderer tracer uses its own gradient (white -> yellow / orange / red);
        ///  * the child MuzzleFlash sprite uses material "Sprites-Default", so the shared
        ///    "Muzzleflash" texture replacement never reaches it -> per-renderer _MainTex override.
        /// Only active-in-scene beams are touched. Full scans also visit inactive prefab templates
        /// (Resources.FindObjectsOfTypeAll), so the first shot of a type is already cold.
        /// </summary>
        private static void ScanBeams(bool full)
        {
            RevolverBeam[] beams = Resources.FindObjectsOfTypeAll<RevolverBeam>();
            if (beams == null) return;
            _beamsApplied = 0;
            _beamChecks = 0;
            for (int i = 0; i < beams.Length; i++)
            {
                RevolverBeam beam = beams[i];
                if (beam == null) continue;
                GameObject go = beam.gameObject;
                if (go == null) continue;
                int id = beam.GetInstanceID();
                Scene s0 = go.scene;
                bool sceneObj = s0.IsValid() && s0.isLoaded;
                if (!sceneObj) continue; // prefab assets (not instantiated) are never modified
                if (!full)
                {
                    // fast path for the per-frame check: only active beams not processed yet
                    if (_beamLights.ContainsKey(id) || _beamGradOrig.ContainsKey(id)) continue;
                    if (!go.activeInHierarchy) continue;
                }
                _beamChecks++;
                try { ApplyBeam(beam, id); }
                catch (Exception e) { Warn("beam #" + id + ": " + e.Message); }
            }
        }

        private static void ApplyBeam(RevolverBeam beam, int id)
        {
            GameObject go = beam.gameObject;
            string nm = go.name;
            // only shots that are actually rendering (or prefab templates): never touch prefab assets
            Scene sc = go.scene;
            if (!sc.IsValid() || !sc.isLoaded) return;

            // 1) shot light: RevolverBeam.Update only lowers intensity, the colour stays as authored
            Light light = beam.GetComponent<Light>();
            if (light == null) light = go.GetComponentInChildren<Light>(true);
            if (light != null)
            {
                int lid = light.GetInstanceID();
                Color cur = light.color;
                LightOrig lo;
                if (_beamLights.TryGetValue(lid, out lo))
                {
                    if (Approx(cur, lo.applied)) { /* already cold */ }
                    else if (IsWarm(cur)) { lo.applied = RemapWarm(cur); _beamLights[lid] = lo; light.color = lo.applied; }
                    else _beamLights.Remove(lid);
                }
                else if (IsWarm(cur))
                {
                    Color cold = RemapWarm(cur);
                    _beamLights[lid] = new LightOrig { original = cur, applied = cold };
                    light.color = cold;
                    _beamsApplied++;
                    if (NoteOnce("beamlight#" + lid))
                        Plugin.Log.LogInfo("[VFX] beam light '" + nm + "' " + cur + " -> " + cold);
                }
            }

            // 2) tracer line: recolor warm gradient keys, keep key times / alpha / number of keys
            LineRenderer lr = beam.GetComponent<LineRenderer>();
            if (lr != null)
            {
                int grid = lr.GetInstanceID();
                if (!_beamGradOrig.ContainsKey(grid))
                {
                    Gradient g = lr.colorGradient;
                    if (g != null && HasWarmKey(g))
                    {
                        Gradient cold = MakeColdGradient(g);
                        _beamGradOrig[grid] = new BeamGradientOrig { gradient = g };
                        lr.colorGradient = cold;
                        _beamsApplied++;
                        if (NoteOnce("beamgrad#" + grid))
                            Plugin.Log.LogInfo("[VFX] beam tracer '" + nm + "' gradient " + DescribeGradient(g) + " -> " + DescribeGradient(cold));
                    }
                }
            }

            // 3) muzzle flash sprite under the beam root (child "MuzzleFlash")
            SpriteRenderer sr = null;
            Transform root = beam.transform;
            for (int c = 0; c < root.childCount; c++)
            {
                Transform ch = root.GetChild(c);
                if (ch.name.StartsWith("MuzzleFlash", StringComparison.OrdinalIgnoreCase))
                {
                    sr = ch.GetComponent<SpriteRenderer>();
                    if (sr == null) sr = ch.GetComponentInChildren<SpriteRenderer>(true);
                    if (sr != null) break;
                }
            }
            if (sr == null) sr = FindDeepestSprite(root);
            if (sr != null)
            {
                int sid = sr.GetInstanceID();
                if (!_beamSprites.ContainsKey(sid))
                {
                    Texture2D cold = GetTexture("muzzleflash");
                    if (cold != null)
                    {
                        Material m = sr.sharedMaterial;
                        if (m == null || ReferenceEquals(m.GetTexture("_MainTex"), cold))
                        {
                            // already the shared cold texture (material already in MatMap) or nothing to do
                        }
                        else
                        {
                            MaterialPropertyBlock block = new MaterialPropertyBlock();
                            sr.GetPropertyBlock(block);
                            block.SetTexture("_MainTex", cold);
                            block.SetColor("_Color", Color.white);
                            sr.SetPropertyBlock(block);
                            _beamSprites[sid] = new SpriteOrig { block = block };
                            _beamsApplied++;
                            if (NoteOnce("beamflash#" + sid))
                                Plugin.Log.LogInfo("[VFX] beam muzzle flash '" + nm + "' material '" + m.name + "' -> vfx_muzzleflash override");
                        }
                    }
                }
            }
        }

        private static SpriteRenderer FindDeepestSprite(Transform root)
        {
            SpriteRenderer[] all = root.GetComponentsInChildren<SpriteRenderer>(true);
            if (all == null) return null;
            for (int i = 0; i < all.Length; i++)
            {
                SpriteRenderer s = all[i];
                if (s == null) continue;
                string n = s.name;
                if (n.IndexOf("muzzle", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("flash", StringComparison.OrdinalIgnoreCase) >= 0) return s;
            }
            return all.Length > 0 ? all[0] : null;
        }

        private static bool HasWarmKey(Gradient g)
        {
            GradientColorKey[] keys = g.colorKeys;
            if (keys == null) return false;
            for (int i = 0; i < keys.Length; i++) if (IsWarm(keys[i].color)) return true;
            return false;
        }

        private static Gradient MakeColdGradient(Gradient src)
        {
            GradientColorKey[] keys = src.colorKeys;
            for (int i = 0; i < keys.Length; i++)
            {
                Color k = keys[i].color;
                if (IsWarm(k)) keys[i].color = RemapWarm(k);
            }
            Gradient dst = new Gradient();
            dst.SetKeys(keys, src.alphaKeys);
            dst.mode = src.mode;
            return dst;
        }

        private static string DescribeGradient(Gradient g)
        {
            GradientColorKey[] keys = g.colorKeys;
            string s = "";
            for (int i = 0; i < keys.Length; i++)
            {
                Color c = keys[i].color;
                if (i > 0) s += " | ";
                s += "(" + c.r.ToString("F2") + "," + c.g.ToString("F2") + "," + c.b.ToString("F2") + ")@" + keys[i].time.ToString("F2");
            }
            return s;
        }

        // ------------------------------------------------------------------ weapon-module visuals
        // Vanilla weapon models carry their own VFX parts that are not in MatMap (they use shared
        // "Sprites-Default" / "Legacy Shaders/Particles/Additive" materials): the revolver charge
        // orb ("ChargeEffect" quad + its cyan Light), the twirl sprite, and the per-weapon muzzle
        // flash quad under the ShootPoint ("Muzzleflash" with an orange-ish per-weapon texture).
        // They are recoloured per instance through a MaterialPropertyBlock, the material itself is untouched.
        private static readonly Dictionary<int, SpriteOrig> _weaponVisuals = new Dictionary<int, SpriteOrig>();
        private static readonly Dictionary<int, LightOrig> _chargeLights = new Dictionary<int, LightOrig>();
        private static readonly HashSet<int> _weaponRootsLogged = new HashSet<int>();

        private static void ScanWeaponVisuals()
        {
            Revolver[] revolvers = Resources.FindObjectsOfTypeAll<Revolver>();
            if (revolvers == null) return;
            GunControl[] controls = Resources.FindObjectsOfTypeAll<GunControl>();
            for (int i = 0; i < revolvers.Length; i++)
            {
                Revolver rv = revolvers[i];
                if (rv == null) continue;
                GameObject go = rv.gameObject;
                if (go == null) continue;
                Scene sc = go.scene;
                if (!sc.IsValid() || !sc.isLoaded) continue;
                // world pick-ups: skip (they keep the vanilla glow)
                if (!go.activeInHierarchy) continue;
                GunControl gc = FindGunControl(controls, go.transform);
                if (gc == null) continue; // not part of the player's weapon set (pick-up, shop preview...)
                ApplyWeaponVisuals(rv);
                ApplyWeaponFlashQuads(rv.transform);
            }
        }

        /// <summary>per-weapon muzzle flash quads / sprite renderers under the weapon model</summary>
        private static void ApplyWeaponFlashQuads(Transform weaponRoot)
        {
            if (weaponRoot == null) return;
            SpriteRenderer[] srs = weaponRoot.GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < srs.Length; i++)
            {
                SpriteRenderer sr = srs[i];
                if (sr == null) continue;
                if (!IsFlashName(sr.name) && !IsFlashMaterial(sr.sharedMaterial)) continue;
                if (IsMuzzleAssetTextured(sr.sharedMaterial)) continue; // vanilla "Muzzleflash" rule already handles it
                ApplyColdSprite(sr, "muzzleflash");
            }
            MeshRenderer[] mrs = weaponRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                if (mr == null) continue;
                if (!IsFlashName(mr.name) && !IsFlashMaterial(mr.sharedMaterial)) continue;
                if (IsMuzzleAssetTextured(mr.sharedMaterial)) continue;
                ApplyColdSprite(mr, "muzzleflash");
            }
        }

        private static bool IsFlashName(string n)
        {
            return n.IndexOf("muzzle", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("flash", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsFlashMaterial(Material m)
        {
            if (m == null) return false;
            string n = m.name;
            return n.StartsWith("Muzzleflash", StringComparison.OrdinalIgnoreCase) || n == "SlideFlash" || n.IndexOf("MuzzleFlash", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsMuzzleAssetTextured(Material m)
        {
            if (m == null) return false;
            Texture2D cold = GetTexture("muzzleflash");
            if (cold == null) return false;
            return m.HasProperty("_MainTex") && ReferenceEquals(m.GetTexture("_MainTex"), cold);
        }

        private static GunControl FindGunControl(GunControl[] controls, Transform t)
        {
            if (controls == null || t == null) return null;
            Transform p = t.parent;
            int depth = 0;
            while (p != null && depth++ < 16)
            {
                for (int i = 0; i < controls.Length; i++)
                {
                    GunControl gc = controls[i];
                    if (gc != null && gc.transform == p) return gc;
                }
                p = p.parent;
            }
            return null;
        }

        private static void ApplyWeaponVisuals(Revolver rv)
        {
            GameObject go = rv.gameObject;
            // charge orb quad + charge light (pierce charge): cyan -> ice white/blue
            GameObject ce = rv.chargeEffect;
            if (ce != null)
            {
                MeshRenderer mr = ce.GetComponent<MeshRenderer>();
                if (mr != null) ApplyColdSprite(mr, "spark");
                Light[] cls = ce.GetComponentsInChildren<Light>(true);
                for (int k = 0; k < cls.Length; k++)
                {
                    Light l = cls[k];
                    if (l == null) continue;
                    int lid = l.GetInstanceID();
                    Color cur = l.color;
                    LightOrig lo;
                    if (_chargeLights.TryGetValue(lid, out lo))
                    {
                        if (Approx(cur, lo.applied)) continue;
                        if (cur.b > cur.r + 0.2f || IsWarm(cur))
                        {
                            lo.applied = IceWhite;
                            _chargeLights[lid] = lo;
                            l.color = lo.applied;
                        }
                        else _chargeLights.Remove(lid);
                        continue;
                    }
                    if (cur.b > cur.r + 0.2f || IsWarm(cur))
                    {
                        _chargeLights[lid] = new LightOrig { original = cur, applied = IceWhite };
                        l.color = IceWhite;
                        if (NoteOnce("chargelight#" + lid)) Plugin.Log.LogInfo("[VFX] revolver charge light '" + go.name + "' " + cur + " -> " + IceWhite);
                    }
                }
            }
            // twirl sprite (coin / quick twirl effect on the revolver)
            if (rv.twirlSprite != null) ApplyColdSprite(rv.twirlSprite, "spark");
        }

        private static void ApplyColdSprite(Renderer r, string key)
        {
            if (r == null) return;
            int id = r.GetInstanceID();
            if (_weaponVisuals.ContainsKey(id)) return;
            Texture2D cold = GetTexture(key);
            if (cold == null) return;
            if (_failed.Contains(key)) return;
            Material m = r.sharedMaterial;
            if (m == null) return;
            if (!m.HasProperty("_MainTex")) return;
            if (ReferenceEquals(m.GetTexture("_MainTex"), cold)) return;
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetTexture("_MainTex", cold);
            block.SetColor("_Color", Color.white);
            r.SetPropertyBlock(block);
            _weaponVisuals[id] = new SpriteOrig { block = block };
            if (NoteOnce("wvis#" + id)) Plugin.Log.LogInfo("[VFX] weapon visual '" + r.name + "' material '" + m.name + "' -> vfx_" + key);
        }

        // ------------------------------------------------------------------ colour helpers
        /// <summary>saturated warm colours (orange / red / yellow) that should turn cold</summary>
        private static bool IsWarm(Color c)
        {
            float r = c.r, g = c.g, b = c.b;
            if (r < 0.55f) return false;
            if (g > 0.82f && b > 0.72f) return false; // near-white flash stays ice white
            return r > b + 0.18f;
        }

        private static bool Approx(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 0.02f && Mathf.Abs(a.g - b.g) < 0.02f && Mathf.Abs(a.b - b.b) < 0.02f;
        }

        private static Color RemapWarm(Color c)
        {
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            float min = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            float sat = max > 0.001f ? (max - min) / max : 0f;
            float v = Mathf.Max(max, 0.8f);
            Color target;
            if (sat < 0.18f)
            {
                target = IceWhite;
            }
            else if (sat < 0.55f)
            {
                target = Color.Lerp(IceWhite, IceBlue, (sat - 0.18f) / 0.37f);
            }
            else
            {
                float redness = (c.r - Mathf.Max(c.g, c.b)) / Mathf.Max(c.r, 0.001f);
                target = redness > 0.55f ? Crimson : Color.Lerp(IceBlue, Crimson, Mathf.Clamp01((redness - 0.35f) / 0.25f));
            }
            return new Color(target.r * v, target.g * v, target.b * v, c.a);
        }

        // ------------------------------------------------------------------ assets
        private static Texture2D GetTexture(string key)
        {
            Texture2D t;
            if (_texCache.TryGetValue(key, out t) && t != null) return t;
            if (_failed.Contains(key)) return null;
            string path = Path.Combine(VfxDir, "vfx_" + key + ".png");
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
                if (Plugin.Log != null) Plugin.Log.LogInfo("[VFX] loaded vfx_" + key + " (" + tex.width + "x" + tex.height + ")");
                return tex;
            }
            catch (Exception e)
            {
                Fail(key, e.Message);
                return null;
            }
        }

        // ------------------------------------------------------------------ restore
        internal static void RestoreAll()
        {
            Material[] mats = Resources.FindObjectsOfTypeAll<Material>();
            int restored = 0;
            foreach (KeyValuePair<int, MatOrig> kv in _matOrig)
            {
                MatOrig o = kv.Value;
                Material m = FindMaterial(mats, kv.Key);
                if (m == null) continue;
                try
                {
                    if (o.hadTex) m.SetTexture("_MainTex", o.tex);
                    if (o.hadColor) m.SetColor("_Color", o.color);
                    restored++;
                }
                catch { }
            }
            _matOrig.Clear();

            int blocks = 0;
            foreach (KeyValuePair<int, ExplOrig> kv in _explosions)
            {
                try
                {
                    if (kv.Value.r != null) { kv.Value.r.SetPropertyBlock(null); blocks++; }
                }
                catch { }
            }
            _explosions.Clear();

            Light[] lightsAll = Resources.FindObjectsOfTypeAll<Light>();
            int lights = 0;
            foreach (KeyValuePair<int, LightOrig> kv in _lightOrig)
            {
                Light l = FindLight(lightsAll, kv.Key);
                if (l == null) continue;
                try { l.color = kv.Value.original; lights++; } catch { }
            }
            _lightOrig.Clear();

            // revolver beams: restore gradient + clear the muzzle flash override, then the light colour
            LineRenderer[] lrsAll = Resources.FindObjectsOfTypeAll<LineRenderer>();
            int beams = 0;
            foreach (KeyValuePair<int, BeamGradientOrig> kv in _beamGradOrig)
            {
                LineRenderer lr = FindLine(lrsAll, kv.Key);
                if (lr == null) continue;
                try { lr.colorGradient = kv.Value.gradient; beams++; } catch { }
            }
            _beamGradOrig.Clear();
            SpriteRenderer[] srsAll = Resources.FindObjectsOfTypeAll<SpriteRenderer>();
            foreach (KeyValuePair<int, SpriteOrig> kv in _beamSprites)
            {
                SpriteRenderer sr = FindSprite(srsAll, kv.Key);
                if (sr == null) continue;
                try { sr.SetPropertyBlock(null); beams++; } catch { }
            }
            _beamSprites.Clear();
            Renderer[] rsAll = Resources.FindObjectsOfTypeAll<Renderer>();
            int wvis = 0;
            foreach (KeyValuePair<int, SpriteOrig> kv in _weaponVisuals)
            {
                Renderer r = FindRenderer(rsAll, kv.Key);
                if (r == null) continue;
                try { r.SetPropertyBlock(null); wvis++; } catch { }
            }
            _weaponVisuals.Clear();
            foreach (KeyValuePair<int, LightOrig> kv in _chargeLights)
            {
                Light l = FindLight(lightsAll, kv.Key);
                if (l == null) continue;
                try { l.color = kv.Value.original; wvis++; } catch { }
            }
            _chargeLights.Clear();
            foreach (KeyValuePair<int, LightOrig> kv in _beamLights)
            {
                Light l = FindLight(lightsAll, kv.Key);
                if (l == null) continue;
                try { l.color = kv.Value.original; beams++; } catch { }
            }
            _beamLights.Clear();

            foreach (KeyValuePair<string, Texture2D> kv in _texCache)
            {
                try { if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value); } catch { }
            }
            _texCache.Clear();
            _failed.Clear();
            _logged.Clear();
            _expApplied = 0;
            _lightsApplied = 0;
            _beamsApplied = 0;
            _active = false;
            _wantScan = false;
            if (Plugin.Log != null) Plugin.Log.LogInfo("[VFX] disabled: restored materials=" + restored + ", explosion blocks=" + blocks
                + ", lights=" + lights + ", beams=" + beams + ", weapon visuals=" + wvis + ", generated textures released.");
        }

        private static Renderer FindRenderer(Renderer[] all, int id)
        {
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r != null && r.GetInstanceID() == id) return r;
            }
            return null;
        }

        private static LineRenderer FindLine(LineRenderer[] all, int id)
        {
            for (int i = 0; i < all.Length; i++)
            {
                LineRenderer l = all[i];
                if (l != null && l.GetInstanceID() == id) return l;
            }
            return null;
        }

        private static SpriteRenderer FindSprite(SpriteRenderer[] all, int id)
        {
            for (int i = 0; i < all.Length; i++)
            {
                SpriteRenderer s = all[i];
                if (s != null && s.GetInstanceID() == id) return s;
            }
            return null;
        }

        private static Material FindMaterial(Material[] mats, int id)
        {
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && m.GetInstanceID() == id) return m;
            }
            return null;
        }

        private static Light FindLight(Light[] ls, int id)
        {
            for (int i = 0; i < ls.Length; i++)
            {
                Light l = ls[i];
                if (l != null && l.GetInstanceID() == id) return l;
            }
            return null;
        }

        // ------------------------------------------------------------------ logging
        private static bool NoteOnce(string what)
        {
            return _logged.Add(what);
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
                Plugin.Log.LogWarning("[VFX] " + msg);
            }
            else if (_warnCount == MaxWarnLogs)
            {
                _warnCount++;
                Plugin.Log.LogWarning("[VFX] further warnings suppressed.");
            }
        }
    }

    /// <summary>Per-frame driver created on scene load (survives scene changes, hidden).</summary>
    public class EllenVfxDriver : MonoBehaviour
    {
        private void Update()
        {
            EllenVfx.Tick();
        }
    }
}
