using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace EllenJoe
{
    // Fan-made ULTRAKILL modification written with an AI assistant. Not affiliated with the
    // ULTRAKILL team (Arsi "Hakita" Patala / New Blood Interactive) or HoYoverse (Ellen Joe, ZZZ).
    /// <summary>
    /// Stage 9: music replacement.
    ///
    /// The 8 user-supplied tracks (converted offline to WAV by tools\stage9\convert_audio.py) live
    /// in BepInEx\config\EllenJoe\music. Every game music AudioClip is mapped, by its original name,
    /// to one WAV track (see ClipTable):
    ///   track2_frozone  -> original clip "0-E Cold"        (boss theme: boss only)
    ///   track8_chalice  -> original clip "0-E Cold Clean"  (boss clean theme: boss only)
    ///   other clips     -> one of the 6 non-boss tracks (calm "Clean" themes, driving battle themes,
    ///                      scene-local themes, shop music, ambience drones, hero fights).
    /// With [Music] Track2ModeFrozone=false frozone stays on the 0-E boss theme only and chalice of
    /// mind becomes the boss theme for every other boss.
    ///
    /// How it works (vanilla MusicManager / MusicChanger logic untouched):
    /// - Harmony prefix on MusicChanger.Change(): the component's clean/battle/boss clip fields are
    ///   swapped for the replacement clips before the vanilla code stores them on the MusicManager
    ///   AudioSources and calls StartMusic(). The vanilla start/pause/restart logic then works on the
    ///   replacement clips unchanged. The prefix also resets pitch to 1: the game data stores
    ///   pitch=0.0 on every MusicChanger, and a zero pitch never fades the source in.
    /// - Harmony postfix on MusicManager.StartMusic(): allThemes holds the level's MusicChanger
    ///   sources (clean, battle, boss...). Index 0 is the initial theme swapped by the prefix; the
    ///   others (still stopped, volume 0, holding original clips) get the replacement for their own
    ///   role so the next busy/clean/boss switch starts the right track from the beginning.
    /// - Harmony postfix on MusicManager.ArenaMusicStart(): if the arena start played a source that
    ///   still held an original clip (arena started while the module was disabled), it is swapped
    ///   and restarted at the same position.
    /// - Per-frame Tick(): hotkey F4, config changes ([Music] Enabled, Track2ModeFrozone), a late
    ///   scene swap fallback and the generic boss net (boss scripts that install a boss theme
    ///   without Change() get the main boss track, frozone by default, on MusicManager.bossTheme).
    ///   While [Music] Enabled=false the original clips are put back on the live sources without
    ///   restarting them.
    ///
    /// With [Music] Enabled=false the prefix/postfixes do nothing: vanilla behaviour.
    /// </summary>
    internal static class EllenMusic
    {
        // ---------------------------------------------------------------- layout (8 user tracks)
        // Neutral names (no spaces); the same names are the WAV file base names.
        private const string Tr1 = "track1";          // Rory in early 20s - De Kieru
        private const string Tr2 = "track2_frozone";  // STAKILLAZ - frozone      (boss only)
        private const string Tr3 = "track3";          // end - mad arieri, jdmfessh
        private const string Tr4 = "track4";          // hkmori - anybody can find love except you
        private const string Tr5 = "track5";          // i wxnt to slxxp - lxneliness and isxlation
        private const string Tr6 = "track6";          // jdmfessh, nudness - my heart
        private const string Tr7 = "track7";          // she dont luv you (speed up)
        private const string Tr8 = "track8_chalice";  // yabujin - chalice of mind (sped up) (boss only)

        private const string FrozoneTrack = Tr2;
        private const string ChaliceTrack = Tr8;

        // Original clip name -> replacement track. Keys are the AudioClip.m_Name values of the game
        // (layer clips from tools\music\clips.json, scene-local clips from the level bundles).
        // Missing names stay vanilla.
        //
        // Design:
        //  * calm "Clean" themes        -> track1 / track4 / track5 (ambience)
        //  * driving battle themes      -> track3 / track6 / track7
        //  * shop music, music box, menu -> track1
        //  * ambience drones            -> track5
        //  * hero / boss fights that use MusicChanger or scene-local music objects -> track3 / track6 / track7
        //  * the two boss-only tracks: frozone -> "0-E Cold" (the 0-E final boss theme, boss source only),
        //    chalice of mind -> "0-E Cold Clean" (the 0-E boss clean theme). Every other boss theme is
        //    caught by the generic boss net (ApplyBossNet): frozone when Track2ModeFrozone=true (default),
        //    chalice of mind otherwise. Neither track is ever used for a non-boss cue.
        //  * "0-E Cold" / "0-E Hot" are the level themes of 0-E / 0-E Hot (those levels have no boss);
        //    on the boss source of the MusicManager they are mapped by BuildRoleRepl.
        private static readonly Dictionary<string, string> ClipTable = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // ---------------- calm themes (level Clean themes)
            { "0-1 Clean", "track1" },
            { "0-2 Clean", "track1" },
            { "0-E Cold Clean", "track8_chalice" },            // boss-only: 0-E boss clean theme
            { "0-E Hot Clean", "track7" },
            { "1-1 Clean", "track1" },
            { "1-2 Dark Clean", "track1" },
            { "1-2 Noise Clean", "track4" },
            { "1-3 Clean", "track4" },
            { "1-E Ambiance Clean", "track1" },
            { "1-E Jazz Clean", "track5" },
            { "2-1 Clean", "track1" },
            { "2-2 Clean", "track1" },
            { "2-3 Clean", "track1" },
            { "3-1 Glory Clean", "track5" },
            { "3-1 Guts Clean", "track4" },
            { "4-1 Clean", "track1" },
            { "4-2 Clean", "track1" },
            { "4-3 Phase 1 Clean", "track1" },
            { "4-3 Phase 2 Clean", "track1" },
            { "5-3 Clean", "track1" },
            { "5-3 Aftermath Clean", "track4" },
            { "5-3 Aftermath Intro", "track4" },
            { "6-1 Clean", "track1" },
            { "P-2 Clean", "track1" },
            { "5-1 Clean", "track1" },

            // ---------------- battle themes (level Battle themes)
            { "0-1", "track3" },
            { "0-2", "track3" },
            { "0-E Cold", "track3" },                           // 0-E level (no boss); on the boss source: frozone
            { "0-E Hot", "track7" },                            // 0-E Hot level; on the boss source: main boss track
            { "1-1", "track3" },
            { "1-2 Dark Battle", "track3" },
            { "1-2 Noise Battle", "track3" },
            { "1-3", "track3" },
            { "1-E Ambiance", "track3" },
            { "1-E Jazz", "track6" },
            { "2-1", "track3" },
            { "2-2", "track7" },
            { "2-3", "track6" },
            { "3-1 Glory", "track3" },
            { "3-1 Guts", "track3" },
            { "4-2", "track3" },
            { "4-3 Phase 1", "track3" },
            { "4-3 Phase 2", "track6" },
            { "4-3 Phase 3", "track7" },
            { "5-1", "track7" },
            { "5-3", "track3" },
            { "5-3 Aftermath", "track6" },
            { "6-1", "track4" },
            { "P-2", "track3" },
            { "7-1", "track3" }, { "7-2", "track7" }, { "7-3", "track7" },

            // ---------------- level intros / hero-fight themes
            { "0-1 Mars Intro", "track7" },
            { "themeofcancer", "track7" },                      // scene-local themeofcancer (1-2, 4-3)
            { "V2 1-4", "track7" }, { "V2 Intro", "track7" },
            { "V2 4-4", "track7" }, { "Versus2Outro", "track7" },
            { "Minos Corpse A", "track7" }, { "Minos Corpse B", "track7" },
            { "Gabriel 3-2 Intro", "track6" }, { "Gabriel 3-2", "track3" },
            { "Gabriel 6-2 Intro A", "track6" }, { "Gabriel 6-2 Intro B", "track6" }, { "Gabriel 6-2", "track3" },
            { "Ferryman Intro", "track7" }, { "Ferryman A", "track3" }, { "Ferryman B", "track6" },
            { "Ferryman C", "track7" },
            { "Leviathan A", "track3" }, { "Leviathan B", "track6" },
            { "Minotaur Intro", "track6" }, { "Minotaur A", "track3" }, { "Minotaur B", "track7" },
            { "7-1 Intro", "track6" }, { "7-1 Clean", "track4" },
            { "7-2 Intro Clean", "track6" }, { "7-2 Intro Battle", "track7" }, { "7-2 Clean", "track6" },
            { "7-3 Intro Clean", "track6" }, { "7-3 Clean", "track6" },
            { "Minos Prime Intro", "track6" }, { "Minos Prime", "track3" }, { "Flesh Prison", "track7" },
            { "Sisyphus Prime Intro", "track6" }, { "Sisyphus Prime", "track3" },
            { "Flesh panopticon", "track7" },
            { "Cerberus A", "track3" }, { "Cerberus B", "track7" },
            { "Level 0-5 Mars Guitar Hit", "track7" }, { "MarsLong", "track7" }, { "marsguitarhit2shorter", "track7" },
            { "Centaur A-1", "track3" }, { "Centaur A-2", "track3" }, { "Centaur A-3", "track3" },
            { "Centaur A-4", "track7" }, { "Centaur A-5", "track7" }, { "Centaur A-6", "track7" },
            { "Centaur B-1", "track7" }, { "Centaur B-2", "track7" }, { "Centaur B-3", "track7" },
            { "Centaur B-4", "track7" }, { "Centaur B-5", "track7" }, { "Centaur B-6", "track7" },
            { "Centaur B-6 (No Countdown)", "track7" },
            { "ThemeOfDawg", "track7" },
            { "A Thousand Greetings", "track6" },
            { "A Thousand Greetings (Alternate)", "track6" },
            { "6-1 Chord Loop", "track6" }, { "6-1 Hall of Sacreligious Remains", "track6" },
            { "4-1", "track7" }, { "4-S A", "track7" }, { "4-S B", "track7" }, { "4-S C", "track5" }, { "4-S D", "track6" },
            { "5-S A", "track6" }, { "5-S B", "track7" }, { "5-S C", "track3" }, { "5-S D", "track4" }, { "5-S E", "track5" },
            { "2-S Anime", "track6" }, { "2-S Angelic", "track1" },
            { "7-S", "track7" },
            { "The Cyber Grind - Final Version 1 (seamless loop without intro)", "track7" },

            // ---------------- shop / music box / menu / intermissions / museum
            { "shopmusic", "track1" }, { "shopmusic3", "track1" }, { "shopmusic4", "track1" },
            { "Theme on Music Box", "track1" }, { "musicboxloopable", "track1" },
            { "Theme on Piano and Horns", "track1" },
            { "Clair_de_lune_(Claude_Debussy)_Suite_bergamasque (CREATIVE COMMONS)", "track1" },
            { "Beethoven Symphony 7 Piano", "track1" },
            { "insurrectionhorns", "track7" },
            { "MusicForVirtualMuseums1", "track5" }, { "MusicForVirtualMuseums2", "track5" },
            { "MusicForVirtualMuseums3", "track5" }, { "MusicForVirtualMuseums4", "track5" },

            // ---------------- ambience drones
            { "Throat Drone", "track5" }, { "Calm Drone 1", "track5" }, { "Calm Drone 2", "track5" },
            { "Calm Drone 3", "track5" }, { "Rain Drone 1", "track5" }, { "Rain Drone 2", "track5" },
            { "Tension Drone", "track5" }, { "Mars Drone", "track1" }, { "Sax Drone", "track5" },
            { "Lust Ambiance", "track5" }, { "Lust Ambiance 3", "track5" }, { "Flesh Ambiance", "track5" },
            { "Tanpura Drone", "track5" }, { "Chimes", "track5" }, { "gong", "track7" },
            { "superharshnoise", "track7" }, { "Level 5-2 Ferryman Transition Chord", "track7" },
            { "MollyCorrupted4", "track7" }, { "6-1 Guitar Drone", "track5" }, { "7-S Clock", "track5" },
            { "Abyssal Cave Drone", "track5" }, { "Deep Drone 3", "track5" }, { "Deep Drone 3B", "track5" },
            { "Deep Drone 5B", "track5" },
        };

        // Clip names that are NOT music (jingle on level start / fail jingle / UI clicks): never remapped,
        // even by the generic boss net.
        private static readonly HashSet<string> DenyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Jingle Music", "jingle", "jingle2", "GameOver", "Game Over", "Death", "Fail", "Success",
            "Click", "Hover", "Select", "Confirm", "Back", "Checkpoint", "Level Start", "Intro Jingle",
            "FallSound", "PunchZone (1)", "Text", "Arm2", "Challenge", "Extra Info", "Secrets -  Title",
            "KickBackPos", "Slider (3)", "Style - Rank", "Total Rank", "WallCheck",
        };

        private const string CfgSection = "Music";
        private const string CfgTrack2 = "Track2ModeFrozone";
        private const int MinRate = 8000;
        private const int MaxRate = 192000;

        private static Harmony _harmony;
        private static bool _hooked;
        private static bool _initialised;
        private static string _musicDir;
        private static Type _mmType;
        private static Type _mcType;
        private static FieldInfo _fClean, _fBattle, _fBoss;
        private static FieldInfo _fAllThemes, _fTargetTheme, _fOff, _fArenaMode;
        private static FieldInfo _mcClean, _mcBattle, _mcBoss, _mcPitch;

        private static readonly Dictionary<string, AudioClip> _replClip = new Dictionary<string, AudioClip>(StringComparer.Ordinal);   // track -> clip
        private static readonly Dictionary<string, string> _trackErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly HashSet<AudioSource> _warned = new HashSet<AudioSource>();

        // Scene state: StartMusic has run once in the current scene (its postfix or the fallback).
        private static bool _swapDone;
        // Boss sources that received the main boss track through the generic boss net.
        private static readonly List<AudioSource> _netSources = new List<AudioSource>();
        // Replacement clips that have been heard playing in the current scene (stats).
        private static readonly HashSet<string> _playedRepl = new HashSet<string>(StringComparer.Ordinal);
        // Throttled playback diagnostic (Verbose=true): original clip name + where.
        private static readonly Dictionary<string, string> _seenPlayed = new Dictionary<string, string>(StringComparer.Ordinal);
        private static int _seenPlayedTotal;
        private static float _nextPlayCheck;

        private static bool _warnedInactive;
        private static float _nextCheck;
        private static int _lastLogFrame = -1;
        private static Exception _lastErr;

        // ------------------------------------------------------------------ config helpers
        private static bool Enabled { get { return Plugin.MusicEnabled != null && Plugin.MusicEnabled.Value; } }

        private static bool Track2IsFrozone
        {
            get
            {
                ConfigEntry<bool> e = Plugin.Instance != null ? Plugin.Instance.Config.Bind(CfgSection, CfgTrack2, true,
                    "Stage 9: true = frozone is the main boss track (final bosses and every boss theme without a dedicated boss theme); "
                    + "false = chalice of mind is the main boss track and frozone is used only on the 0-E level (0-E Hot) boss theme.") : null;
                return e == null || e.Value;
            }
        }

        // ------------------------------------------------------------------ lifecycle
        internal static void Init(Harmony harmony, string configDir, string gameDir)
        {
            _harmony = harmony;
            _initialised = true;
            List<string> dirs = new List<string>();
            if (!string.IsNullOrEmpty(configDir))
            {
                try { dirs.Add(Path.Combine(Path.Combine(configDir, "EllenJoe"), "music")); } catch { }
            }
            if (!string.IsNullOrEmpty(gameDir))
            {
                try { dirs.Add(Path.Combine(Path.Combine(Path.Combine(gameDir, "BepInEx"), "config"), "EllenJoe\\music")); } catch { }
            }
            try { if (!string.IsNullOrEmpty(Plugin.AssetDir)) dirs.Add(Path.Combine(Plugin.AssetDir, "music")); } catch { }
            _musicDir = null;
            foreach (string d in dirs)
            {
                try
                {
                    if (Directory.Exists(d)) { _musicDir = d; break; }
                }
                catch { }
            }
            if (_musicDir == null && dirs.Count > 0) _musicDir = dirs[0];

            // Force the config entries to exist so the keys are always documented in the cfg file.
            try { bool b = Track2IsFrozone; } catch { }
            BuildRoleRepl();

            Hook();
            Log("init: enabled=" + Enabled + ", musicDir=" + (_musicDir ?? "<none>") + ", track2ModeFrozone=" + SafeTrack2());
        }

        private static bool SafeTrack2()
        {
            try { return Track2IsFrozone; } catch { return true; }
        }

        /// <summary>Boss-source mapping for the 0-E clips (see ReplacementFor).</summary>
        private static void BuildRoleRepl()
        {
            _roleRepl.Clear();
            bool t2 = SafeTrack2();
            // Track names only; the WAVs are read on first use (GetReplacement).
            _roleRepl["0-E Cold|2"] = FrozoneTrack;                        // 0-E boss theme: frozone (main boss track when Track2ModeFrozone=false)
            _roleRepl["0-E Hot|2"] = t2 ? FrozoneTrack : ChaliceTrack;     // 0-E Hot boss theme: main boss track
        }

        private static void Hook()
        {
            if (_hooked || _harmony == null) return;
            _mmType = AccessTools.TypeByName("MusicManager");
            _mcType = AccessTools.TypeByName("MusicChanger");
            if (_mmType == null || _mcType == null)
            {
                Warn("Harmony: MusicManager/MusicChanger type not found (MusicManager=" + (_mmType != null) + ", MusicChanger=" + (_mcType != null) + "); music replacement inactive.");
                return;
            }
            _fClean = AccessTools.Field(_mmType, "cleanTheme");
            _fBattle = AccessTools.Field(_mmType, "battleTheme");
            _fBoss = AccessTools.Field(_mmType, "bossTheme");
            _fAllThemes = AccessTools.Field(_mmType, "allThemes");
            _fTargetTheme = AccessTools.Field(_mmType, "targetTheme");
            _fOff = AccessTools.Field(_mmType, "off");
            _fArenaMode = AccessTools.Field(_mmType, "arenaMode");
            _mcClean = AccessTools.Field(_mcType, "clean");
            _mcBattle = AccessTools.Field(_mcType, "battle");
            _mcBoss = AccessTools.Field(_mcType, "boss");
            _mcPitch = AccessTools.Field(_mcType, "pitch");
            if (_fClean == null || _fBattle == null || _fBoss == null || _fAllThemes == null || _fTargetTheme == null
                || _mcClean == null || _mcBattle == null || _mcBoss == null || _mcPitch == null)
            {
                Warn("Harmony: MusicManager/MusicChanger fields not found; music replacement inactive.");
                return;
            }
            int ok = 0;
            ok += PatchChange();
            ok += PatchPostfix("StartMusic", "MusicOnStart");
            ok += PatchPostfix("ArenaMusicStart", "MusicOnArenaStart");
            _hooked = ok == 3;
            Log("harmony hooks: " + ok + "/3 (MusicChanger.Change prefix, MusicManager.StartMusic postfix, MusicManager.ArenaMusicStart postfix)");
        }

        private static int PatchChange()
        {
            try
            {
                MethodInfo target = AccessTools.Method(_mcType, "Change");
                if (target == null) { Warn("Harmony: MusicChanger.Change not found."); return 0; }
                MethodInfo prefix = typeof(EllenMusic).GetMethod("ChangePrefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                MethodInfo postfix = typeof(EllenMusic).GetMethod("ChangePostfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                _harmony.Patch(target, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
                return 1;
            }
            catch (Exception e)
            {
                Warn("Harmony: MusicChanger.Change patch failed: " + e.Message);
                return 0;
            }
        }

        private static int PatchPostfix(string methodName, string postfixName)
        {
            try
            {
                MethodInfo target = AccessTools.Method(_mmType, methodName);
                if (target == null) { Warn("Harmony: MusicManager." + methodName + " not found."); return 0; }
                MethodInfo postfix = typeof(EllenMusic).GetMethod(postfixName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                _harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                return 1;
            }
            catch (Exception e)
            {
                Warn("Harmony: MusicManager." + methodName + " patch failed: " + e.Message);
                return 0;
            }
        }

        internal static void OnSceneLoaded(string sceneName)
        {
            ResetSceneState();
            _nextCheck = 0f;
            if (!Enabled) return;
            // Tracks are loaded on demand: the first ReplacementFor() of a track reads its WAV.
            Log("scene '" + sceneName + "': music replacement active (" + _replClip.Count + "/8 tracks loaded, hooked=" + _hooked + ")");
        }

        private static void ResetSceneState()
        {
            _swapDone = false;
            _netSources.Clear();
            _warned.Clear();
            _playedRepl.Clear();
            _seenPlayed.Clear();
            _seenPlayedTotal = 0;
        }

        // ------------------------------------------------------------------ audio loading
        private static void EnsureDir()
        {
            if (!string.IsNullOrEmpty(_musicDir)) return;
            string dll = null;
            try { if (Plugin.Instance != null && Plugin.Instance.Info != null) dll = Plugin.Instance.Info.Location; } catch { }
            if (!string.IsNullOrEmpty(dll)) _musicDir = Path.Combine(Path.GetDirectoryName(dll), "music");
        }

        private static void Preload()
        {
            EnsureDir();
            if (string.IsNullOrEmpty(_musicDir) || !Directory.Exists(_musicDir))
            {
                if (!_warnedInactive)
                {
                    _warnedInactive = true;
                    Warn("music folder not found: " + (_musicDir ?? "<null>") + "; original game music stays active.");
                }
                return;
            }
            string[] tracks = { Tr1, Tr2, Tr3, Tr4, Tr5, Tr6, Tr7, Tr8 };
            foreach (string t in tracks) GetReplacement(t);
        }

        private static AudioClip GetReplacement(string track)
        {
            if (string.IsNullOrEmpty(track)) return null;
            AudioClip c;
            if (_replClip.TryGetValue(track, out c) && c != null) return c;
            _replClip.Remove(track);
            EnsureDir();
            if (string.IsNullOrEmpty(_musicDir)) return null;
            string path = Path.Combine(_musicDir, track + ".wav");
            if (!File.Exists(path))
            {
                if (!_trackErrors.ContainsKey(track))
                {
                    _trackErrors[track] = "file not found: " + path;
                    Warn(_trackErrors[track]);
                }
                return null;
            }
            try
            {
                int rate, ch;
                float[] data = ReadWav(path, out rate, out ch);
                if (data == null) throw new Exception("unsupported wav file");
                int frames = data.Length / ch;
                // Unity AudioClip.Create(name, lengthSamples, channels, frequency, stream=false):
                // lengthSamples is per channel, SetData expects interleaved samples.
                c = AudioClip.Create(track, frames, ch, rate, false);
                if (c == null) throw new Exception("AudioClip.Create returned null");
                if (!c.SetData(data, 0)) throw new Exception("AudioClip.SetData failed");
                _replClip[track] = c;
                _trackErrors.Remove(track);
                Log("loaded " + track + ".wav: " + frames + " frames, " + ch + " ch, " + rate + " Hz, " + (frames / (float)rate).ToString("F1") + " s");
                return c;
            }
            catch (Exception e)
            {
                _trackErrors[track] = e.Message;
                Warn("track " + track + " failed: " + e.Message);
                return null;
            }
        }

        /// <summary>Minimal RIFF/WAVE reader: 8/16/24/32-bit PCM, mono or stereo; returns stereo interleaved floats.</summary>
        private static float[] ReadWav(string path, out int rate, out int ch)
        {
            rate = 0; ch = 0;
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") return null;
            int pos = 12;
            int fmtTag = 0, bits = 0, chn = 0, sr = 0;
            int dataOff = -1, dataLen = 0;
            while (pos + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, pos, 4);
                int len = BitConverter.ToInt32(b, pos + 4);
                int body = pos + 8;
                if (id == "fmt ")
                {
                    fmtTag = BitConverter.ToInt16(b, body);
                    chn = BitConverter.ToInt16(b, body + 2);
                    sr = BitConverter.ToInt32(b, body + 4);
                    bits = BitConverter.ToInt16(b, body + 14);
                    if (fmtTag == 0xFFFE && len >= 40) fmtTag = BitConverter.ToInt16(b, body + 24); // WAVE_FORMAT_EXTENSIBLE
                }
                else if (id == "data")
                {
                    dataOff = body;
                    dataLen = Math.Min(len, b.Length - body);
                    break;
                }
                pos = body + len + (len & 1);
            }
            if (dataOff < 0 || fmtTag != 1 || chn < 1 || chn > 2 || sr < MinRate || sr > MaxRate || (bits != 8 && bits != 16 && bits != 24 && bits != 32))
                throw new Exception("unsupported wav format (tag=" + fmtTag + ", ch=" + chn + ", rate=" + sr + ", bits=" + bits + ")");
            int bytesPer = bits / 8;
            int frames = dataLen / (bytesPer * chn);
            float[] o = new float[frames * 2];
            int p = dataOff;
            for (int i = 0; i < frames; i++)
            {
                float l, r;
                if (bits == 16)
                {
                    l = BitConverter.ToInt16(b, p) / 32768f; p += 2;
                    if (chn == 2) { r = BitConverter.ToInt16(b, p) / 32768f; p += 2; } else r = l;
                }
                else if (bits == 8)
                {
                    l = (b[p] - 128) / 128f; p += 1;
                    if (chn == 2) { r = (b[p] - 128) / 128f; p += 1; } else r = l;
                }
                else if (bits == 24)
                {
                    int v = b[p] | (b[p + 1] << 8) | ((sbyte)b[p + 2] << 16); l = v / 8388608f; p += 3;
                    if (chn == 2) { v = b[p] | (b[p + 1] << 8) | ((sbyte)b[p + 2] << 16); r = v / 8388608f; p += 3; } else r = l;
                }
                else
                {
                    l = BitConverter.ToInt32(b, p) / 2147483648f; p += 4;
                    if (chn == 2) { r = BitConverter.ToInt32(b, p) / 2147483648f; p += 4; } else r = l;
                }
                o[i * 2] = l;
                o[i * 2 + 1] = r;
            }
            rate = sr;
            ch = 2;
            return o;
        }

        // ------------------------------------------------------------------ clip state helpers
        // Every original clip name the plugin has seen -> the original clip object.
        private static readonly Dictionary<string, AudioClip> _origByName = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        // Per AudioSource state: the vanilla clip the source held before our replacement, the
        // replacement currently placed on it and the role key (original name + role) it was chosen for.
        private static readonly Dictionary<AudioSource, AudioClip> _srcOriginal = new Dictionary<AudioSource, AudioClip>();
        private static readonly Dictionary<AudioSource, AudioClip> _srcReplacement = new Dictionary<AudioSource, AudioClip>();
        private static readonly Dictionary<AudioSource, string> _srcRoleKey = new Dictionary<AudioSource, string>();
        // (original clip, role) -> replacement clip for sources in that role (bossTheme only);
        // see ReplacementFor / BuildRoleRepl.
        private static readonly Dictionary<string, string> _roleRepl = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Vanilla clip name of a clip (the clip itself if it is not a replacement).</summary>
        private static string OrigName(AudioClip c)
        {
            if (c == null) return null;
            AudioClip orig;
            AudioSource s;
            if (TryFindOriginal(c, out orig, out s)) return orig.name;
            if (!_origByName.ContainsKey(c.name)) _origByName[c.name] = c;
            return c.name;
        }

        private static bool IsReplacement(AudioClip c)
        {
            if (c == null) return false;
            AudioClip orig; AudioSource s;
            return TryFindOriginal(c, out orig, out s);
        }

        /// <summary>
        /// The vanilla clip a replacement clip stands for. Replacements are the 8 created clips; the
        /// original is taken from the source state, else from the (unique) vanilla clip mapped to
        /// the same track.
        /// </summary>
        private static bool TryFindOriginal(AudioClip c, out AudioClip orig, out AudioSource src)
        {
            orig = null; src = null;
            if (c == null) return false;
            bool repl = false;
            foreach (AudioClip r in _replClip.Values) if (ReferenceEquals(r, c)) { repl = true; break; }
            if (!repl) return false;
            foreach (KeyValuePair<AudioSource, AudioClip> kv in _srcReplacement)
            {
                if (!ReferenceEquals(kv.Value, c)) continue;
                AudioClip o;
                if (_srcOriginal.TryGetValue(kv.Key, out o) && o != null) { orig = o; src = kv.Key; return true; }
            }
            string track = c.name;
            foreach (KeyValuePair<string, string> kv in ClipTable)
            {
                if (kv.Value != track) continue;
                AudioClip o;
                if (_origByName.TryGetValue(kv.Key, out o) && o != null) { orig = o; return true; }
            }
            return false;
        }

        private static AudioClip OriginalOf(AudioClip c)
        {
            if (c == null) return null;
            AudioClip orig; AudioSource s;
            if (TryFindOriginal(c, out orig, out s) && orig != null) return orig;
            AudioClip o;
            if (_origByName.TryGetValue(c.name, out o) && o != null) return o;
            return c;
        }

        /// <summary>
        /// Replacement for a vanilla clip in the given role (0 clean, 1 battle, 2 boss); null = vanilla.
        /// Clips take their track from ClipTable. The boss source (role 2) may instead be mapped by a
        /// (original, role) entry of _roleRepl: "0-E Cold" is the boss theme of 0-E, but 0-E itself has
        /// no boss, so it stays frozone on the boss source and gets its own level track elsewhere.
        /// </summary>
        private static AudioClip ReplacementFor(AudioClip vanilla, int role)
        {
            string track = TrackFor(OrigName(vanilla), role);
            return track != null ? GetReplacement(track) : null;
        }

        /// <summary>Track name a vanilla clip maps to in the given role (null = vanilla clip stays).</summary>
        private static string TrackFor(string name, int role)
        {
            if (name == null) return null;
            if (role == 2)
            {
                string rr;
                if (_roleRepl.TryGetValue(name + "|2", out rr)) return rr;
            }
            string track;
            if (!ClipTable.TryGetValue(name, out track)) return null;
            if (track == FrozoneTrack && !SafeTrack2() && name != "0-E Cold") track = ChaliceTrack;
            return track;
        }

        private static bool SourceState(AudioSource s, out AudioClip orig, out AudioClip repl, out string roleKey)
        {
            orig = null; repl = null; roleKey = null;
            if (s == null) return false;
            return _srcOriginal.TryGetValue(s, out orig) && _srcReplacement.TryGetValue(s, out repl) && _srcRoleKey.TryGetValue(s, out roleKey);
        }

        private static void SetSourceState(AudioSource s, AudioClip orig, AudioClip repl, string roleKey)
        {
            if (s == null) return;
            if (orig == null) { _srcOriginal.Remove(s); _srcReplacement.Remove(s); _srcRoleKey.Remove(s); return; }
            _srcOriginal[s] = orig;
            if (repl != null) _srcReplacement[s] = repl; else _srcReplacement.Remove(s);
            if (roleKey != null) _srcRoleKey[s] = roleKey; else _srcRoleKey.Remove(s);
        }

        // ------------------------------------------------------------------ source swap (preserves playback)
        /// <summary>
        /// Moves an AudioSource to the clip it should hold for the given role (0 clean, 1 battle, 2 boss,
        /// -1 unknown). Works for a source holding its original clip and for a source that already
        /// holds a replacement mapped for another role (config change). A playing source is restarted
        /// at the same playback position, but only when allowRestart and the clip actually changes.
        /// </summary>
        private static bool ApplyToSource(AudioSource s, int role, bool allowRestart)
        {
            if (s == null) return false;
            AudioClip cur = s.clip;
            if (cur == null) return false;
            bool playing = s.isPlaying;
            float t = 0f;
            try { if (playing) t = s.time; } catch { }

            AudioClip orig; AudioClip oldRepl; string oldKey;
            bool known = SourceState(s, out orig, out oldRepl, out oldKey);
            if (!known) orig = OriginalOf(cur);
            if (orig == null) return false;
            if (!_origByName.ContainsKey(orig.name)) _origByName[orig.name] = orig;

            string roleKey = role >= 0 ? orig.name + "|" + role : orig.name;
            AudioClip want = cur;
            if (role >= 0) want = ReplacementFor(orig, role);

            if (ReferenceEquals(want, cur))
            {
                if (!known || oldKey != roleKey) SetSourceState(s, orig, IsReplacement(cur) ? cur : null, roleKey);
                return false;
            }
            if (playing && !allowRestart) return false;

            s.clip = want;
            if (playing)
            {
                float len = want != null ? want.length : 0f;
                s.Stop();
                s.Play();
                try { if (t > 0f && len > 0.05f) s.time = Mathf.Min(t, len - 0.02f); } catch { }
            }
            SetSourceState(s, orig, IsReplacement(want) ? want : null, roleKey);
            return true;
        }

        private static int RoleOf(MusicManager mm, AudioSource s)
        {
            if (s == null) return -1;
            if (ReferenceEquals(s, _fBoss.GetValue(mm))) return 2;
            if (ReferenceEquals(s, _fBattle.GetValue(mm))) return 1;
            if (ReferenceEquals(s, _fClean.GetValue(mm))) return 0;
            return -1;
        }

        // ------------------------------------------------------------------ Harmony: MusicChanger.Change prefix
        /// <summary>
        /// Runs before MusicChanger.Change(). Swaps the component's clean/battle/boss clip fields for
        /// the replacement clips and resets pitch to 1 (the game data has pitch 0.0 on every
        /// MusicChanger, and a zero pitch never fades in). The vanilla Change() then installs the
        /// replacements on the MusicManager sources and starts them.
        /// </summary>
        private static void ChangePrefix(object __instance)
        {
            try
            {
                if (!Enabled) return;
                MonoBehaviour mc = __instance as MonoBehaviour;
                if (mc == null) return;
                if (!_hooked) return;

                // Original clip -> replacement. A field already holding a replacement (a trigger
                // repeated on the same source, or one left over from another role) keeps it: the
                // per-source state in ApplyToSource corrects the role when the source is installed.
                AudioClip origClean = _mcClean.GetValue(mc) as AudioClip;
                AudioClip origBattle = _mcBattle.GetValue(mc) as AudioClip;
                AudioClip origBoss = _mcBoss.GetValue(mc) as AudioClip;
                AudioClip repClean = ReplacementFor(origClean, 0);
                AudioClip repBattle = ReplacementFor(origBattle, 1);
                AudioClip repBoss = ReplacementFor(origBoss, 2);
                if (repClean != null && !ReferenceEquals(repClean, origClean)) _mcClean.SetValue(mc, repClean);
                if (repBattle != null && !ReferenceEquals(repBattle, origBattle)) _mcBattle.SetValue(mc, repBattle);
                if (repBoss != null && !ReferenceEquals(repBoss, origBoss)) _mcBoss.SetValue(mc, repBoss);

                float p = (float)_mcPitch.GetValue(mc);
                if (!(p > 0.01f)) _mcPitch.SetValue(mc, 1f);

                if (Plugin.Verbose.Value)
                {
                    Log("[MC] Change '" + mc.name + "': clean " + NameOf(origClean) + " -> " + NameOf(repClean)
                        + ", battle " + NameOf(origBattle) + " -> " + NameOf(repBattle)
                        + ", boss " + NameOf(origBoss) + " -> " + NameOf(repBoss));
                }
            }
            catch (Exception e)
            {
                Err("ChangePrefix", e);
            }
        }

        /// <summary>
        /// Runs after MusicChanger.Change(). The vanilla Change() calls StartMusic(), which returns
        /// early while the manager is still marked off (e.g. the first theme of a scene, right after
        /// StopMusic() from a previous Change). In that case the three MusicManager sources are left
        /// holding original clips; they are swapped here (not playing, so a plain clip assignment).
        /// </summary>
        private static void ChangePostfix(object __instance)
        {
            try
            {
                if (!Enabled) return;
                if (!_hooked) return;
                MusicManager mm = MusicManager.Instance;
                if (mm == null) return;
                AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
                AudioSource clean = _fClean.GetValue(mm) as AudioSource;
                AudioSource battle = _fBattle.GetValue(mm) as AudioSource;
                AudioSource boss = _fBoss.GetValue(mm) as AudioSource;
                for (int i = 0; i < 3; i++)
                {
                    AudioSource s = i == 0 ? clean : (i == 1 ? battle : boss);
                    if (s == null || s.clip == null) continue;
                    if (all != null && Array.IndexOf(all, s) < 0) continue; // not a MusicManager theme source
                    ApplyToSource(s, i, false);
                }
            }
            catch (Exception e)
            {
                Err("ChangePostfix", e);
            }
        }

        // ------------------------------------------------------------------ Harmony: MusicManager postfixes
        /// <summary>
        /// After MusicManager.StartMusic(): allThemes holds the level's MusicChanger AudioSources
        /// (clean, battle, boss...). The initial theme was swapped by the Change prefix; the others
        /// (still stopped, volume 0, holding original clips) get the replacement for their own role
        /// so the next busy/clean/boss switch starts the right track from the beginning.
        /// </summary>
        private static void MusicOnStart(object __instance)
        {
            try
            {
                if (!Enabled) return;
                if (!_hooked) return;
                if (_swapDone) return;
                MusicManager mm = __instance as MusicManager;
                if (mm == null) return;
                AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
                if (all == null) return;
                _swapDone = true;
                // Only sources that are silent right now are swapped here (plain clip assignment, no
                // restart). A source that StartMusic() has just started playing still holds its
                // original clip: it is swapped by the playback watchdog in Tick (restart at the same
                // position) or by the arena-start postfix, so nothing is ever left silent.
                for (int i = 0; i < all.Length; i++)
                {
                    AudioSource s = all[i];
                    if (s == null || s.clip == null) continue;
                    if (s.isPlaying) continue;
                    ApplyToSource(s, RoleOf(mm, s), false);
                }
                if (Plugin.Verbose.Value)
                {
                    AudioSource c = _fClean.GetValue(mm) as AudioSource, b = _fBattle.GetValue(mm) as AudioSource, o = _fBoss.GetValue(mm) as AudioSource;
                    Log("StartMusic: clean=" + NameOf(c != null ? c.clip : null) + " battle=" + NameOf(b != null ? b.clip : null) + " boss=" + NameOf(o != null ? o.clip : null) + " (allThemes=" + all.Length + ")");
                }
            }
            catch (Exception e)
            {
                Err("MusicOnStart", e);
            }
        }

        /// <summary>
        /// After MusicManager.ArenaMusicStart(): the vanilla method may have called Play() on a source
        /// that still held an original clip (arena started before the Change prefix ran, or while the
        /// module was disabled). Swap it and restart it from the position it had started at.
        /// </summary>
        private static void MusicOnArenaStart(object __instance)
        {
            try
            {
                if (!Enabled) return;
                if (!_hooked) return;
                MusicManager mm = __instance as MusicManager;
                if (mm == null) return;
                AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
                if (all == null) return;
                for (int i = 0; i < all.Length; i++)
                {
                    AudioSource s = all[i];
                    if (s == null || s.clip == null) continue;
                    string k = OrigName(s.clip);
                    if (k == null || !ClipTable.ContainsKey(k)) continue;
                    if (ApplyToSource(s, RoleOf(mm, s), true))
                        WarnOnce(s, "arena start: replaced original '" + k + "' with " + NameOf(s.clip) + " on '" + s.name + "'");
                }
            }
            catch (Exception e)
            {
                Err("MusicOnArenaStart", e);
            }
        }

        // ------------------------------------------------------------------ per-frame tick
        internal static void Tick()
        {
            try
            {
                if (!_initialised) return;
                // Scene change detection. The game's sceneLoaded event is not delivered to this
                // plugin for level scenes, so the active scene name is compared here instead
                // (one string compare per frame; the whole reset runs once per scene).
                UnityEngine.SceneManagement.Scene act = SceneManager.GetActiveScene();
                string actName = act.name;
                if (actName != _activeSceneName)
                {
                    _activeSceneName = actName;
                    OnSceneLoaded(actName);
                }
                if (!_initialised) return;
                int frame = Time.frameCount;
                if (frame == _lastLogFrame) return;
                _lastLogFrame = frame;

                // Hotkey F4: toggle [Music] Enabled live (saved to config).
                Keyboard kb = Keyboard.current;
                if (kb != null && kb[Key.F4].wasPressedThisFrame && Plugin.MusicEnabled != null)
                {
                    Plugin.MusicEnabled.Value = !Plugin.MusicEnabled.Value;
                    Plugin.SaveConfig();
                    Log("F4: [Music] Enabled=" + Plugin.MusicEnabled.Value);
                    if (Plugin.MusicEnabled.Value)
                    {
                        _swapDone = false;
                        _warnedInactive = false;
                        _reapply = true;
                    }
                    _nextCheck = 0f;
                }

                MusicManager mm = MusicManager.Instance;
                if (mm == null) return;
                float now = Time.unscaledTime;

                if (!Enabled)
                {
                    if (now >= _nextCheck) { _nextCheck = now + 0.2f; RestoreSources(mm); }
                    return;
                }

                if (_reapply)
                {
                    _reapply = false;
                    ReapplyAfterEnable(mm);
                }

                // Generic boss net: cheap when the boss source is not audible (one field read + one
                // property read); run every frame so a boss theme that is switched on directly is
                // swapped before it is heard.
                ApplyBossNet(mm);

                // Playback watchdog: a vanilla music clip that is audible on a MusicManager theme
                // source (level started its music without our Change prefix, e.g. StartMusic() while
                // the manager was still off) is swapped for its replacement at the same position.
                if (now >= _nextWatch)
                {
                    _nextWatch = now + 0.1f;
                    WatchPlayback(mm);
                }

                if (now >= _nextCheck)
                {
                    _nextCheck = now + 0.15f;
                    if (!_swapDone && !IsOff(mm) && HasVanillaOnThemes(mm)) EnsureSwap(mm);
                    bool t2 = Track2IsFrozone;
                    if (t2 != _lastTrack2Mode)
                    {
                        _lastTrack2Mode = t2;
                        RefreshBossSources(mm);
                    }
                }

                // Playback watchdog (Verbose=true only): logs once per scene which replacement clips
                // are heard, and any vanilla music clip that is heard playing on a non-boss source.
                if (Plugin.Verbose.Value && now >= _nextPlayCheck)
                {
                    _nextPlayCheck = now + 0.5f;
                    CheckPlayback(mm);
                }
            }
            catch (Exception e)
            {
                Err("Tick", e);
            }
        }

        /// <summary>
        /// Verbose-only diagnostic. Walks the AudioSources of the MusicManager (and its children)
        /// plus the remembered theme sources; every clip that is actually playing is classified as
        /// a replacement (track -> original clip) or as a vanilla music clip (ClipTable key).
        /// </summary>
        private static void CheckPlayback(MusicManager mm)
        {
            AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
            AudioSource clean = _fClean.GetValue(mm) as AudioSource;
            AudioSource battle = _fBattle.GetValue(mm) as AudioSource;
            AudioSource boss = _fBoss.GetValue(mm) as AudioSource;
            if (all == null) return;
            for (int i = 0; i < all.Length; i++)
            {
                AudioSource s = all[i];
                if (s == null || s.clip == null) continue;
                bool playing = false;
                try { playing = s.isPlaying; } catch { }
                if (!playing) continue;
                float vol = 0f;
                try { vol = s.volume; } catch { }
                if (vol <= 0.001f) continue;
                AudioClip c = s.clip;
                if (IsReplacement(c))
                {
                    AudioClip o = OriginalOf(c);
                    string on = o != null ? o.name : "?";
                    if (_playedRepl.Add(on))
                        Log("playing: " + c.name + " for '" + on + "' on '" + s.name + "' (vol=" + vol.ToString("F2") + ")");
                }
                else if (ClipTable.ContainsKey(c.name) || (boss != null && ReferenceEquals(s, boss)))
                {
                    string key = c.name + "@" + s.name;
                    if (!_seenPlayed.ContainsKey(key) && _seenPlayedTotal < 12)
                    {
                        _seenPlayed[key] = key;
                        _seenPlayedTotal++;
                        Warn("vanilla music still playing: '" + c.name + "' on '" + s.name + "' (vol=" + vol.ToString("F2")
                            + ", role=" + RoleOf(mm, s) + ", state=" + (_srcOriginal.ContainsKey(s) ? _srcRoleKey.ContainsKey(s) ? _srcRoleKey[s] : "?" : "-") + ")");
                    }
                }
            }
        }

        private static bool _lastTrack2Mode = true;
        private static float _nextWatch;
        private static bool _reapply;

        /// <summary>
        /// After [Music] Enabled was switched back on at runtime: the clips of the scene's current
        /// theme were replaced by originals while disabled (RestoreSource). Put the replacement
        /// back on the audible source(s) of the MusicManager, and only on those, at the same
        /// position (other sources are picked up by Change()/ArenaMusicStart/EnsureSwap).
        /// </summary>
        private static void ReapplyAfterEnable(MusicManager mm)
        {
            if (!_hooked || IsOff(mm)) return;
            AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
            if (all == null) return;
            for (int i = 0; i < all.Length; i++)
            {
                AudioSource s = all[i];
                if (s == null || s.clip == null || !s.isPlaying) continue;
                if (s.volume <= 0.001f) continue;
                if (IsReplacement(s.clip)) continue;
                string k = OrigName(s.clip);
                if (k == null || !ClipTable.ContainsKey(k)) continue;
                if (ApplyToSource(s, RoleOf(mm, s), true))
                    WarnOnce(s, "re-enabled: swapped playing original '" + k + "' -> " + NameOf(s.clip) + " on '" + s.name + "'");
            }
        }

        /// <summary>
        /// Swaps any audible vanilla music clip on a MusicManager theme source for the replacement
        /// mapped to that source's role, keeping the playback position. Covers levels whose music
        /// was started by vanilla code that ran while the module's prefix did not apply (the first
        /// StartMusic() after a load can run while the manager is still marked off).
        /// </summary>
        private static void WatchPlayback(MusicManager mm)
        {
            if (IsOff(mm)) return;
            AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
            if (all == null) return;
            for (int i = 0; i < all.Length; i++)
            {
                AudioSource s = all[i];
                if (s == null || s.clip == null || !s.isPlaying) continue;
                float vol = s.volume;
                if (vol <= 0.001f) continue;
                if (IsReplacement(s.clip)) continue;
                string k = OrigName(s.clip);
                if (k == null || !ClipTable.ContainsKey(k)) continue;
                if (ApplyToSource(s, RoleOf(mm, s), true))
                    WarnOnce(s, "swapped playing original '" + k + "' -> " + NameOf(s.clip) + " on '" + s.name + "'");
            }
        }
        private static string _activeSceneName;

        /// <summary>
        /// Fallback when StartMusic() ran while the module was disabled (MusicOnStart did not swap):
        /// swaps the AudioSources in allThemes that still hold original clips.
        /// </summary>
        private static bool IsOff(MusicManager mm)
        {
            return _fOff != null && (bool)_fOff.GetValue(mm);
        }

        private static bool HasVanillaOnThemes(MusicManager mm)
        {
            AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
            if (all == null) return false;
            for (int i = 0; i < all.Length; i++) if (HoldsVanillaReplaceable(mm, all[i])) return true;
            return false;
        }

        /// <summary>True when the source still holds a vanilla clip that this module replaces.</summary>
        private static bool HoldsVanillaReplaceable(MusicManager mm, AudioSource s)
        {
            if (s == null || s.clip == null) return false;
            if (IsReplacement(s.clip)) return false;
            string k = OrigName(s.clip);
            if (k == null) return false;
            return ReplacementFor(s.clip, RoleOf(mm, s)) != null;
        }

        /// <summary>
        /// Fallback for the moment a level's music manager starts playing a vanilla clip without
        /// going through MusicChanger.Change() with our prefix (e.g. StartMusic() was called by the
        /// level while the module was still off, or by a script after the module was re-enabled).
        /// Swaps every allThemes source that still holds a vanilla clip this module replaces.
        /// </summary>
        private static void EnsureSwap(MusicManager mm)
        {
            AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
            if (all == null || all.Length == 0) return;
            bool any = false;
            for (int i = 0; i < all.Length; i++)
            {
                AudioSource s = all[i];
                if (!HoldsVanillaReplaceable(mm, s)) continue;
                string k = OrigName(s.clip);
                if (ApplyToSource(s, RoleOf(mm, s), true))
                    WarnOnce(s, "swapped original '" + k + "' -> " + NameOf(s.clip) + " on '" + s.name + "'");
                any = true;
            }
            if (any) _swapDone = true;
        }

        /// <summary>
        /// Generic boss net. Boss scripts that do not use MusicChanger.Change() install the boss
        /// theme directly on MusicManager.bossTheme (PlayBossMusic / BossHealthBar / TimeOfDayChanger
        /// and the boss music objects). Such a boss theme has no entry in ClipTable, so it is caught
        /// here: once the boss source is audible with a vanilla clip that is not handled by
        /// Change()/StartMusic, it gets the main boss track (frozone; chalice when
        /// Track2ModeFrozone=false). Only boss sources are ever touched.
        /// </summary>
        private static void ApplyBossNet(MusicManager mm)
        {
            AudioSource boss = _fBoss.GetValue(mm) as AudioSource;
            if (boss == null) return;

            bool off = _fOff != null && (bool)_fOff.GetValue(mm);
            if (off) return;
            float vol = boss.volume;
            if (vol <= 0.001f) return;
            AudioClip bc = boss.clip;
            if (bc == null) return;
            if (IsReplacement(bc)) return;

            AudioClip origBc = OriginalOf(bc);
            if (origBc == null) return;
            string name = origBc.name;
            // Already handled by Change()/StartMusic (boss themes listed in ClipTable, the 0-E boss
            // clips mapped by BuildRoleRepl) -> nothing to do.
            if (ReplacementFor(origBc, 2) != null) return; // mapped by Change()/StartMusic (or about to be)
            if (DenyNames.Contains(name)) return;
            if (name.EndsWith(" Clean", StringComparison.Ordinal)) return;
            // Only the boss source itself or a source the net already handled may be swapped: other
            // sources (the scene's clean/battle themes, boss-specific AudioSources) are left to the
            // prefix / StartMusic.
            bool tracked = _netSources.Contains(boss);
            if (!tracked)
            {
                foreach (KeyValuePair<AudioSource, AudioClip> kv in _srcOriginal)
                {
                    if (!ReferenceEquals(kv.Value, origBc)) continue;
                    if (ReferenceEquals(kv.Key, boss)) { tracked = true; break; }
                    AudioClip sr; string sk;
                    if (_srcRoleKey.TryGetValue(kv.Key, out sk) && sk == name + "|2" && _srcReplacement.TryGetValue(kv.Key, out sr) && ReferenceEquals(sr, bc)) { tracked = true; break; }
                }
            }
            if (!tracked) return;

            AudioClip rep = ReplacementFor(origBc, 2);
            if (rep == null) return;
            if (!_origByName.ContainsKey(name)) _origByName[name] = origBc;
            float t = 0f;
            try { t = boss.time; } catch { }
            bool playing = boss.isPlaying;
            boss.clip = rep;
            try { if (t > 0f) boss.time = Mathf.Min(t, Mathf.Max(0f, rep.length - 0.02f)); } catch { }
            SetSourceState(boss, origBc, rep, name + "|2");
            _netSources.Add(boss);
            Log("boss theme '" + name + "' -> " + rep.name + " (generic boss swap; vol=" + vol.ToString("F2") + ", playing=" + playing + ")");
        }

        /// <summary>Track2ModeFrozone changed while running: re-map the active boss source.</summary>
        private static void RefreshBossSources(MusicManager mm)
        {
            Log("Track2ModeFrozone=" + SafeTrack2() + ": boss theme re-mapped");
            BuildRoleRepl();
            AudioSource boss = _fBoss.GetValue(mm) as AudioSource;
            if (boss != null && boss.clip != null) ApplyToSource(boss, 2, true);
            for (int i = 0; i < _netSources.Count; i++)
            {
                AudioSource s = _netSources[i];
                if (s == null || s.clip == null) continue;
                ApplyToSource(s, 2, true);
            }
        }

        /// <summary>
        /// Restores the original clips on the live MusicManager sources without restarting them
        /// (used while [Music] Enabled=false), keeping the playback position.
        /// </summary>
        private static void RestoreSources(MusicManager mm)
        {
            if (!_hooked) return;
            RestoreSource(_fClean.GetValue(mm) as AudioSource);
            RestoreSource(_fBattle.GetValue(mm) as AudioSource);
            RestoreSource(_fBoss.GetValue(mm) as AudioSource);
            RestoreSource(_fTargetTheme.GetValue(mm) as AudioSource);
            AudioSource[] all = _fAllThemes.GetValue(mm) as AudioSource[];
            if (all != null) for (int i = 0; i < all.Length; i++) RestoreSource(all[i]);
        }

        private static int _restoredCounter;

        private static void RestoreSource(AudioSource s)
        {
            if (s == null) return;
            AudioClip c = s.clip;
            if (c == null || !IsReplacement(c)) return;
            AudioClip orig = OriginalOf(c);
            if (orig == null || ReferenceEquals(orig, c)) return;
            try
            {
                float t = 0f; bool playing = false;
                try { playing = s.isPlaying; if (playing) t = s.time; } catch { }
                // Assigning a different clip to a playing AudioSource stops it in Unity: restart the
                // original clip at the same position so the music keeps playing while disabled.
                s.clip = orig;
                if (playing)
                {
                    try
                    {
                        s.time = t > 0f && orig.length > 0.05f ? Mathf.Min(t, orig.length - 0.02f) : 0f;
                        s.Play();
                    }
                    catch (Exception) { }
                }
                SetSourceState(s, null, null, null);
                _netSources.Remove(s);
                if (_restoredCounter < 8)
                {
                    _restoredCounter++;
                    Log("restored original clip '" + orig.name + "' on '" + s.name + "'");
                }
            }
            catch (Exception e) { Err("RestoreSource", e); }
        }

        // ------------------------------------------------------------------ misc
        private static string NameOf(AudioClip c)
        {
            return c == null ? "<none>" : c.name;
        }

        private static void WarnOnce(AudioSource s, string msg)
        {
            if (s == null || _warned.Contains(s)) return;
            _warned.Add(s);
            if (Plugin.Log != null) Plugin.Log.LogWarning("[Music] " + msg);
        }

        private static void Log(string msg)
        {
            if (Plugin.Log != null) Plugin.Log.LogInfo("[Music] " + msg);
        }

        private static void Debug(string msg)
        {
            if (Plugin.Log != null) Plugin.Log.LogInfo("[Music] " + msg);
        }

        private static void Warn(string msg)
        {
            if (Plugin.Log != null) Plugin.Log.LogWarning("[Music] " + msg);
        }

        private static void Err(string where, Exception e)
        {
            if (_lastErr == null || _lastErr.Message != e.Message)
            {
                _lastErr = e;
                if (Plugin.Log != null) Plugin.Log.LogError("[Music] " + where + " failed: " + e);
            }
        }
    }
}
