using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Networking;

namespace F4PhantomMod
{
    public enum WsoMood
    {
        Calm = 0,
        Tense = 1,
        Panicked = 2,
        Wounded = 3
    }

    public enum WsoPriority
    {
        Ambient = 0,
        Normal = 1,
        High = 2,
        Critical = 3
    }

    public enum WsoStressAnchor
    {
        MidLeft = 0,
        TopLeft = 1,
        TopRight = 2,
        BottomCenter = 3
    }

    public enum CassetteMountSpot
    {
        LeftPanelWing = 0,
        RightPanelWing = 1,
        CenterPedestal = 2,
        RightGlareShelf = 3
    }

    /// <summary>
    /// Discovers, trims, caches, and stitches external WSO voice clips across Calm/Tense/Panicked/Wounded folders.
    /// </summary>
    public static class WsoVoiceLibrary
    {
        internal sealed class VoiceClipData
        {
            public string FilePath;
            public string FileName;
            public WsoMood Mood;
            public string Tag;
            public int SampleRate;
            public float[] Samples;
        }

        private static readonly string[] KnownEventTags =
        {
            "contact_bandit_multi",
            "sys_both_engines_out",
            "wso_bailout_wounded",
            "wso_jam_target_blind",
            "wso_jam_locked_tgt",
            "wso_jam_cap_ready",
            "wso_jam_engaging",
            "wso_jam_cap_low",
            "wso_jam_online",
            "wso_jam_off",
            "warn_friendly_fire",
            "evade_break_right",
            "bda_nuke_detonate",
            "carrier_hook_down",
            "flow_hard_landing",
            "warn_fuel_starved",
            "evade_break_left",
            "sys_avionics_out",
            "flow_wing_unfold",
            "carrier_cat_shot",
            "sys_engine_fire",
            "sys_canopy_gone",
            "wounded_breathe",
            "wso_check_pilot",
            "bda_winchester",
            "contact_bandit",
            "flow_touchdown",
            "flow_scope_hot",
            "flow_low_level",
            "missile_launch",
            "sys_comp_stall",
            "bda_sam_killed",
            "sys_engine_out",
            "flow_music_on",
            "warn_cm_empty",
            "evade_defend",
            "flow_gear_up",
            "flow_startup",
            "threat_clear",
            "multi_launch",
            "wounded_pain",
            "bda_guns_dry",
            "mood_recover",
            "carrier_trap",
            "contact_sam",
            "evade_chaff",
            "evade_flare",
            "six_warning",
            "warn_pull_up",
            "wpn_rockets",
            "warn_over_g",
            "warn_bingo",
            "warn_eject",
            "bda_splash",
            "sam_launch",
            "wpn_magnum",
            "wpn_pickle",
            "flow_chute",
            "flow_mach1",
            "flow_mach2",
            "hit_react",
            "wpn_rifle",
            "alt_close",
            "alt_level",
            "bda_miss",
            "wpn_fox1",
            "wpn_fox2",
            "wpn_guns",
            "wpn_nuke",
            "flow_rtb",
            "alt_high",
            "bda_hit",
            "alt_low",
            "clock_01", "clock_02", "clock_03", "clock_04",
            "clock_05", "clock_06", "clock_07", "clock_08",
            "clock_09", "clock_10", "clock_11", "clock_12",
            "spike",
            "ack"
        };

        private static readonly Dictionary<WsoMood, WsoMood[]> MoodFallbackOrder = new Dictionary<WsoMood, WsoMood[]>
        {
            { WsoMood.Calm,     new[] { WsoMood.Calm, WsoMood.Tense, WsoMood.Panicked, WsoMood.Wounded } },
            { WsoMood.Tense,    new[] { WsoMood.Tense, WsoMood.Calm, WsoMood.Panicked, WsoMood.Wounded } },
            { WsoMood.Panicked, new[] { WsoMood.Panicked, WsoMood.Tense, WsoMood.Calm, WsoMood.Wounded } },
            { WsoMood.Wounded,  new[] { WsoMood.Wounded, WsoMood.Panicked, WsoMood.Tense, WsoMood.Calm } }
        };

        // Used ONLY when a combat tag has zero recorded files across all 4 mood folders.
        private static readonly Dictionary<string, string[]> SecondaryTagFallbacks = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "sam_launch",           new[] { "missile_launch", "spike", "contact_sam" } },
            { "missile_launch",       new[] { "spike" } },
            { "multi_launch",         new[] { "missile_launch", "spike" } },
            { "six_warning",          new[] { "contact_bandit" } },
            { "wounded_pain",         new[] { "hit_react" } },
            { "sys_canopy_gone",      new[] { "hit_react" } },
            { "wpn_nuke",             new[] { "wpn_pickle" } },
            { "bda_sam_killed",       new[] { "bda_hit" } },
            { "sys_both_engines_out", new[] { "sys_engine_out", "sys_engine_fire" } },
            { "sys_engine_out",       new[] { "sys_engine_fire" } },
            { "wso_bailout_wounded",  new[] { "warn_eject" } },
            { "wso_check_pilot",      new[] { "hit_react" } },
            { "flow_hard_landing",    new[] { "flow_touchdown" } },
            { "carrier_trap",         new[] { "flow_touchdown" } },
            { "warn_cm_empty",        new[] { "evade_defend" } },
            { "wso_jam_online",       new[] { "flow_scope_hot", "ack" } },
            { "wso_jam_off",          new[] { "ack" } },
            { "wso_jam_engaging",     new[] { "evade_chaff", "contact_sam" } },
            { "wso_jam_locked_tgt",   new[] { "ack", "evade_chaff" } },
            { "wso_jam_target_blind", new[] { "threat_clear", "bda_hit" } },
            { "wso_jam_cap_low",      new[] { "warn_cm_empty", "evade_defend" } },
            { "wso_jam_cap_ready",    new[] { "ack", "flow_scope_hot" } }
        };

        private static readonly Dictionary<string, string> SubtitleLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "flow_startup",         "Systems green, ready to roll" },
            { "flow_gear_up",         "Gear up" },
            { "flow_scope_hot",       "Radar's up, scanning" },
            { "flow_mach1",           "Past Mach 1 — supersonic" },
            { "flow_mach2",           "Mach 2! She's hauling!" },
            { "flow_chute",           "Drag chute deployed" },
            { "flow_low_level",       "In the weeds" },
            { "flow_rtb",             "RTB, heading home" },
            { "flow_touchdown",       "Touchdown" },
            { "flow_hard_landing",    "Hard landing — check the gear!" },
            { "flow_wing_unfold",     "Wings spread and locked" },
            { "flow_music_on",        "Turn that up — love this track!" },
            { "carrier_cat_shot",     "Salute! Here we go!" },
            { "carrier_hook_down",    "Hook's down, ready for the wire" },
            { "carrier_trap",         "Caught the wire! Good trap!" },
            { "ack",                  "Copy" },
            { "mood_recover",         "Catching breath" },
            { "spike",                "Spike on RWR" },
            { "missile_launch",       "Missile launch!" },
            { "sam_launch",           "SAM launch!" },
            { "multi_launch",         "Multiple launches!" },
            { "evade_break_left",     "Break left!" },
            { "evade_break_right",    "Break right!" },
            { "evade_defend",         "Defend!" },
            { "evade_flare",          "Flares!" },
            { "evade_chaff",          "Chaff!" },
            { "threat_clear",         "Threat clear" },
            { "wpn_fox1",             "Fox One" },
            { "wpn_fox2",             "Fox Two" },
            { "wpn_magnum",           "Magnum" },
            { "wpn_rifle",            "Rifle" },
            { "wpn_pickle",           "Pickle, bombs away" },
            { "wpn_rockets",          "Rockets away!" },
            { "wpn_nuke",             "Special weapon away!" },
            { "wpn_guns",             "Guns" },
            { "bda_splash",           "Splash one!" },
            { "bda_sam_killed",       "Shack! SAM site destroyed!" },
            { "bda_nuke_detonate",    "Flash! Flash! Nuclear detonation!" },
            { "bda_hit",              "Direct hit" },
            { "bda_miss",             "No joy, missed" },
            { "bda_winchester",       "Winchester" },
            { "bda_guns_dry",         "Vulcan's dry!" },
            { "contact_bandit",       "Bandit" },
            { "contact_bandit_multi", "Multiple bandits!" },
            { "contact_sam",          "SAM threat" },
            { "six_warning",          "Check six!" },
            { "hit_react",            "We're hit!" },
            { "wounded_pain",         "I'm hit!" },
            { "wounded_breathe",      "..." },
            { "wso_check_pilot",      "Pilot! You okay up there?!" },
            { "wso_bailout_wounded",  "I'm hit too bad — bailing out!" },
            { "wso_jam_online",       "APR-38 hot — Wild Weasel jammer standing by" },
            { "wso_jam_off",          "APR-38 standby — you've got the jammer" },
            { "wso_jam_engaging",     "Music's on — jamming hostile radar!" },
            { "wso_jam_locked_tgt",   "Copy, burning your locked emitter!" },
            { "wso_jam_target_blind", "Radar's blinded — take the shot!" },
            { "wso_jam_cap_low",      "Capacitor low — cooling the jammer!" },
            { "wso_jam_cap_ready",    "Capacitor's up — jammer back hot!" },
            { "sys_engine_fire",      "Engine fire!" },
            { "sys_engine_out",       "Lost an engine! Down to one!" },
            { "sys_both_engines_out", "Both engines are out!" },
            { "sys_comp_stall",       "Compressor stall!" },
            { "sys_avionics_out",     "Lost radar / RWR!" },
            { "sys_canopy_gone",      "Canopy shattered!" },
            { "warn_pull_up",         "Pull up!" },
            { "warn_over_g",          "Watch the G's!" },
            { "warn_bingo",           "Bingo fuel" },
            { "warn_fuel_starved",    "Negative G — fuel starvation!" },
            { "warn_cm_empty",        "Countermeasures dry! Kinematically defeat it!" },
            { "warn_friendly_fire",   "Check fire! That's a friendly!" },
            { "warn_eject",           "EJECT! EJECT!" },
            { "alt_high",             "high" },
            { "alt_low",              "low" },
            { "alt_level",            "level" },
            { "alt_close",            "close" },
            { "clock_01", "1 o'clock" }, { "clock_02", "2 o'clock" }, { "clock_03", "3 o'clock" },
            { "clock_04", "4 o'clock" }, { "clock_05", "5 o'clock" }, { "clock_06", "6 o'clock" },
            { "clock_07", "7 o'clock" }, { "clock_08", "8 o'clock" }, { "clock_09", "9 o'clock" },
            { "clock_10", "10 o'clock" }, { "clock_11", "11 o'clock" }, { "clock_12", "12 o'clock" }
        };

        private static readonly string[] SortedKnownTags = KnownEventTags.OrderByDescending(t => t.Length).ToArray();
        private static readonly Dictionary<WsoMood, Dictionary<string, List<VoiceClipData>>> Clips =
            new Dictionary<WsoMood, Dictionary<string, List<VoiceClipData>>>();
        private static readonly Dictionary<string, int> LastVariantByBucket = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, (float[] pttIn, float[] pttOut)> RadioNoiseCache =
            new Dictionary<int, (float[] pttIn, float[] pttOut)>();

        private static bool loaded;
        private static int totalClipCount;

        public static int TotalClipCount => totalClipCount;
        public static bool HasAnyClips => totalClipCount > 0;

        public static void EnsureLoaded()
        {
            if (loaded) return;
            Reload();
        }

        public static void Reload()
        {
            Clips.Clear();
            foreach (WsoMood m in Enum.GetValues(typeof(WsoMood)))
                Clips[m] = new Dictionary<string, List<VoiceClipData>>(StringComparer.OrdinalIgnoreCase);

            LastVariantByBucket.Clear();
            totalClipCount = 0;

            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int skippedUnmatched = 0;
            var loadedRoots = new List<string>();
            bool hasCustomFolder = !string.IsNullOrEmpty(Plugin.WsoVoiceFolder?.Value?.Trim());

            foreach (string root in GetCandidateRoots())
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                int rootAdded = 0;

                foreach (string subDir in Directory.GetDirectories(root))
                {
                    if (!TryParseMoodFolder(Path.GetFileName(subDir), out WsoMood mood))
                        continue;

                    string[] audioFiles = Directory.GetFiles(subDir)
                        .Where(f => f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
                                    f.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                        .ToArray();

                    foreach (string filePath in audioFiles)
                    {
                        string fileName = Path.GetFileName(filePath);
                        if (!TryPrepareTargetSlot(fileName, mood, seenFiles, ref skippedUnmatched, out string tag))
                            continue;

                        if (!TryLoadAudioFile(filePath, mood, tag, out VoiceClipData clipData))
                            continue;

                        RegisterClip(clipData);
                        rootAdded++;
                    }
                }

                if (rootAdded > 0)
                    loadedRoots.Add($"{root} ({rootAdded})");
            }

            if (!hasCustomFolder || totalClipCount == 0)
            {
                int embeddedAdded = LoadEmbeddedVoiceResources(seenFiles, ref skippedUnmatched);
                if (embeddedAdded > 0)
                    loadedRoots.Add($"built-in DLL ({embeddedAdded})");
            }

            loaded = true;
            string rootsDesc = loadedRoots.Count > 0 ? string.Join(", ", loadedRoots) : "none found";
            Plugin.Log?.LogInfo(
                $"[F4 WSO] Loaded {totalClipCount} voice clips " +
                $"(Calm={CountMood(WsoMood.Calm)}, Tense={CountMood(WsoMood.Tense)}, " +
                $"Panicked={CountMood(WsoMood.Panicked)}, Wounded={CountMood(WsoMood.Wounded)}; " +
                $"skippedUnrecognized={skippedUnmatched}) from [{rootsDesc}].");
        }

        private static bool TryPrepareTargetSlot(
            string fileName,
            WsoMood mood,
            HashSet<string> seenFiles,
            ref int skippedUnmatched,
            out string tag)
        {
            tag = null;
            if (string.IsNullOrEmpty(fileName)) return false;

            string dedupKey = mood + "|" + fileName;
            if (!seenFiles.Add(dedupKey)) return false;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            tag = MatchEventTag(stem);
            if (string.IsNullOrEmpty(tag))
            {
                skippedUnmatched++;
                return false;
            }
            return true;
        }

        private static void RegisterClip(VoiceClipData clipData)
        {
            if (!Clips[clipData.Mood].TryGetValue(clipData.Tag, out var list))
            {
                list = new List<VoiceClipData>();
                Clips[clipData.Mood][clipData.Tag] = list;
            }
            list.Add(clipData);
            totalClipCount++;
        }

        private static int LoadEmbeddedVoiceResources(HashSet<string> seenFiles, ref int skippedUnmatched)
        {
            const string marker = ".F4_WSO_Voices.";
            Assembly asm = Assembly.GetExecutingAssembly();
            string[] names = asm.GetManifestResourceNames()
                .Where(n => n.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0 &&
                            (n.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
                             n.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            int added = 0;
            foreach (string resName in names)
            {
                int idx = resName.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                string rest = resName.Substring(idx + marker.Length);
                int dot = rest.IndexOf('.');
                if (dot <= 0) continue;

                string moodDir = rest.Substring(0, dot);
                string fileName = rest.Substring(dot + 1);
                if (!TryParseMoodFolder(moodDir, out WsoMood mood)) continue;
                if (!TryPrepareTargetSlot(fileName, mood, seenFiles, ref skippedUnmatched, out string tag)) continue;

                try
                {
                    using (Stream stream = asm.GetManifestResourceStream(resName))
                    {
                        if (stream == null) continue;
                        byte[] rawBytes;
                        using (var ms = new MemoryStream())
                        {
                            stream.CopyTo(ms);
                            rawBytes = ms.ToArray();
                        }

                        if (!TryLoadAudioBytes(rawBytes, "res://" + resName, fileName, mood, tag, out VoiceClipData clipData))
                            continue;

                        RegisterClip(clipData);
                        added++;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[F4 WSO] Failed loading embedded voice '{resName}': {ex.Message}");
                }
            }
            return added;
        }

        public static bool HasTagInAnyMood(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return false;
            EnsureLoaded();
            foreach (var dict in Clips.Values)
            {
                if (dict.TryGetValue(tag, out var list) && list.Count > 0)
                    return true;
            }
            return false;
        }

        public static string GetMoodSummary()
        {
            EnsureLoaded();
            return $"Total={totalClipCount} (Calm={CountMood(WsoMood.Calm)}, Tense={CountMood(WsoMood.Tense)}, Panicked={CountMood(WsoMood.Panicked)}, Wounded={CountMood(WsoMood.Wounded)})";
        }

        internal static bool TryBuildTransmission(
            WsoMood requestedMood,
            string[] segmentTags,
            bool withRadioClicks,
            out AudioClip compositeClip,
            out string subtitle,
            out WsoMood effectiveMood)
        {
            compositeClip = null;
            subtitle = string.Empty;
            effectiveMood = requestedMood;

            EnsureLoaded();
            if (totalClipCount == 0 || segmentTags == null || segmentTags.Length == 0)
                return false;

            // Resolve primary tag (allow secondary fallback only if primary tag has 0 clips anywhere).
            var resolvedSegments = new List<VoiceClipData>(segmentTags.Length);
            var resolvedTags = new List<string>(segmentTags.Length);

            if (!TryResolveSegment(segmentTags[0], requestedMood, allowSecondaryTag: true, out VoiceClipData primaryClip, out string primaryTag, out WsoMood resolvedMood))
                return false;

            effectiveMood = resolvedMood;
            resolvedSegments.Add(primaryClip);
            resolvedTags.Add(primaryTag);

            for (int i = 1; i < segmentTags.Length; i++)
            {
                if (string.IsNullOrEmpty(segmentTags[i])) continue;
                if (TryResolveSegment(segmentTags[i], resolvedMood, allowSecondaryTag: false, out VoiceClipData extraClip, out string extraTag, out _))
                {
                    resolvedSegments.Add(extraClip);
                    resolvedTags.Add(extraTag);
                }
            }

            compositeClip = StitchSegments(resolvedSegments, withRadioClicks);
            if (compositeClip == null) return false;

            subtitle = FormatSubtitle(resolvedTags);
            return true;
        }

        private static int CountMood(WsoMood mood)
        {
            if (!Clips.TryGetValue(mood, out var dict)) return 0;
            int sum = 0;
            foreach (var kv in dict) sum += kv.Value.Count;
            return sum;
        }

        private static IEnumerable<string> GetCandidateRoots()
        {
            string configured = Plugin.WsoVoiceFolder?.Value?.Trim();
            if (!string.IsNullOrEmpty(configured))
            {
                yield return configured;
                yield break;
            }

            if (Directory.Exists(@"F:\f4 voice line"))
                yield return @"F:\f4 voice line";

            string pluginDir = Plugin.GetModRootDirectory();
            if (!string.IsNullOrEmpty(pluginDir))
                yield return Path.Combine(pluginDir, "F4_WSO_Voices");
        }

        private static bool TryParseMoodFolder(string dirName, out WsoMood mood)
        {
            mood = WsoMood.Calm;
            if (string.IsNullOrEmpty(dirName)) return false;

            if (dirName.Equals("calm", StringComparison.OrdinalIgnoreCase) ||
                dirName.Equals("clam", StringComparison.OrdinalIgnoreCase))
            {
                mood = WsoMood.Calm;
                return true;
            }
            if (dirName.Equals("tense", StringComparison.OrdinalIgnoreCase))
            {
                mood = WsoMood.Tense;
                return true;
            }
            if (dirName.Equals("panicked", StringComparison.OrdinalIgnoreCase) ||
                dirName.Equals("panic", StringComparison.OrdinalIgnoreCase))
            {
                mood = WsoMood.Panicked;
                return true;
            }
            if (dirName.Equals("wounded", StringComparison.OrdinalIgnoreCase) ||
                dirName.Equals("critically_wounded", StringComparison.OrdinalIgnoreCase))
            {
                mood = WsoMood.Wounded;
                return true;
            }
            return false;
        }

        private static string MatchEventTag(string stem)
        {
            if (string.IsNullOrEmpty(stem)) return null;
            foreach (string tag in SortedKnownTags)
            {
                if (stem.Equals(tag, StringComparison.OrdinalIgnoreCase) ||
                    stem.StartsWith(tag + "_", StringComparison.OrdinalIgnoreCase))
                {
                    return tag;
                }
            }
            return null;
        }

        private static bool TryResolveSegment(
            string requestedTag,
            WsoMood preferredMood,
            bool allowSecondaryTag,
            out VoiceClipData clip,
            out string usedTag,
            out WsoMood usedMood)
        {
            if (TryPickClipForTag(requestedTag, preferredMood, out clip, out usedMood))
            {
                usedTag = requestedTag;
                return true;
            }

            if (allowSecondaryTag &&
                SecondaryTagFallbacks.TryGetValue(requestedTag, out string[] fallbacks))
            {
                foreach (string fbTag in fallbacks)
                {
                    if (TryPickClipForTag(fbTag, preferredMood, out clip, out usedMood))
                    {
                        usedTag = fbTag;
                        return true;
                    }
                }
            }

            clip = null;
            usedTag = null;
            usedMood = preferredMood;
            return false;
        }

        private static bool TryPickClipForTag(string tag, WsoMood preferredMood, out VoiceClipData clip, out WsoMood resolvedMood)
        {
            clip = null;
            resolvedMood = preferredMood;

            WsoMood[] order = MoodFallbackOrder[preferredMood];
            foreach (WsoMood m in order)
            {
                if (!Clips.TryGetValue(m, out var dict)) continue;
                if (!dict.TryGetValue(tag, out var list) || list.Count == 0) continue;

                string bucketKey = m + "|" + tag;
                int chosenIdx = PickNonRepeatingIndex(bucketKey, list.Count);
                clip = list[chosenIdx];
                resolvedMood = m;
                return true;
            }
            return false;
        }

        private static int PickNonRepeatingIndex(string bucketKey, int count)
        {
            if (count <= 1) return 0;
            int prev = LastVariantByBucket.TryGetValue(bucketKey, out int last) ? last : -1;
            int idx = UnityEngine.Random.Range(0, count);
            if (idx == prev)
                idx = (idx + UnityEngine.Random.Range(1, count)) % count;
            LastVariantByBucket[bucketKey] = idx;
            return idx;
        }

        private static string FormatSubtitle(List<string> tags)
        {
            var parts = new List<string>(tags.Count);
            foreach (string t in tags)
            {
                if (SubtitleLabels.TryGetValue(t, out string label))
                    parts.Add(label);
                else
                    parts.Add(t.Replace('_', ' '));
            }
            return string.Join(" — ", parts);
        }

        private static bool BuildTrimmedClip(
            string sourcePath,
            string fileName,
            WsoMood mood,
            string tag,
            float[] monoSamples,
            int sampleRate,
            out VoiceClipData clipData)
        {
            clipData = null;
            if (monoSamples == null || monoSamples.Length == 0 || sampleRate <= 0)
                return false;

            clipData = new VoiceClipData
            {
                FilePath = sourcePath,
                FileName = fileName,
                Mood = mood,
                Tag = tag,
                SampleRate = sampleRate,
                Samples = TrimSilencePcm(monoSamples, sampleRate)
            };
            return true;
        }

        private static bool TryLoadAudioBytes(
            byte[] rawBytes,
            string sourceLabel,
            string fileName,
            WsoMood mood,
            string tag,
            out VoiceClipData clipData)
        {
            clipData = null;
            if (rawBytes == null || rawBytes.Length == 0) return false;

            if (fileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                return TryDecodeWavMono(rawBytes, out float[] monoSamples, out int sampleRate) &&
                       BuildTrimmedClip(sourceLabel, fileName, mood, tag, monoSamples, sampleRate, out clipData);
            }

            if (fileName.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
            {
                string tmpPath = Path.Combine(Path.GetTempPath(), "f4_wso_" + Guid.NewGuid().ToString("N") + ".ogg");
                try
                {
                    File.WriteAllBytes(tmpPath, rawBytes);
                    return TryDecodeOggMono(tmpPath, out float[] monoSamples, out int sampleRate) &&
                           BuildTrimmedClip(sourceLabel, fileName, mood, tag, monoSamples, sampleRate, out clipData);
                }
                finally
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                }
            }

            return false;
        }

        private static bool TryLoadAudioFile(string path, WsoMood mood, string tag, out VoiceClipData clipData)
        {
            clipData = null;
            try
            {
                string fileName = Path.GetFileName(path);
                if (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                {
                    return TryLoadAudioBytes(File.ReadAllBytes(path), path, fileName, mood, tag, out clipData);
                }
                if (path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                {
                    return TryDecodeOggMono(path, out float[] monoSamples, out int sampleRate) &&
                           BuildTrimmedClip(path, fileName, mood, tag, monoSamples, sampleRate, out clipData);
                }
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[F4 WSO] Failed loading voice file '{path}': {ex.Message}");
                return false;
            }
        }

        private static float[] MixDownToMono(float[] interleaved, int channels, int frames)
        {
            if (interleaved == null || channels <= 0 || frames <= 0) return Array.Empty<float>();
            if (channels == 1 && interleaved.Length == frames) return interleaved;
            float[] mono = new float[frames];
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int baseIdx = f * channels;
                for (int c = 0; c < channels; c++)
                    sum += interleaved[baseIdx + c];
                mono[f] = Mathf.Clamp(sum / channels, -1f, 1f);
            }
            return mono;
        }

        internal static bool TryParseWavSamples(byte[] bytes, out float[] interleaved, out int channels, out int sampleRate)
        {
            interleaved = null;
            channels = 1;
            sampleRate = 0;
            if (bytes == null || bytes.Length < 44) return false;
            if (System.Text.Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF") return false;
            if (System.Text.Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE") return false;

            int audioFormat = 1;
            int bitsPerSample = 16;
            int dataOffset = -1;
            int dataSize = 0;

            int idx = 12;
            while (idx + 8 <= bytes.Length)
            {
                string chunkId = System.Text.Encoding.ASCII.GetString(bytes, idx, 4);
                int chunkSize = BitConverter.ToInt32(bytes, idx + 4);
                int payloadOffset = idx + 8;
                if (chunkSize < 0 || payloadOffset + chunkSize > bytes.Length)
                    chunkSize = Math.Max(0, bytes.Length - payloadOffset);

                if (chunkId == "fmt " && chunkSize >= 16)
                {
                    audioFormat = BitConverter.ToInt16(bytes, payloadOffset);
                    channels = Math.Max(1, (int)BitConverter.ToInt16(bytes, payloadOffset + 2));
                    sampleRate = BitConverter.ToInt32(bytes, payloadOffset + 4);
                    bitsPerSample = BitConverter.ToInt16(bytes, payloadOffset + 14);
                }
                else if (chunkId == "data")
                {
                    dataOffset = payloadOffset;
                    dataSize = chunkSize;
                    break;
                }

                idx = payloadOffset + chunkSize + (chunkSize & 1);
            }

            if (dataOffset < 0 || dataSize <= 0 || sampleRate <= 0) return false;

            int bytesPerSample = Math.Max(1, bitsPerSample / 8);
            int totalFrames = dataSize / (bytesPerSample * channels);
            if (totalFrames <= 0) return false;

            interleaved = new float[totalFrames * channels];
            for (int f = 0; f < totalFrames; f++)
            {
                int frameByte = dataOffset + f * channels * bytesPerSample;
                int outBase = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    int off = frameByte + c * bytesPerSample;
                    float s = 0f;
                    if (audioFormat == 3 && bitsPerSample == 32)
                    {
                        s = BitConverter.ToSingle(bytes, off);
                    }
                    else if (bitsPerSample == 16)
                    {
                        s = BitConverter.ToInt16(bytes, off) / 32768f;
                    }
                    else if (bitsPerSample == 24)
                    {
                        int v = bytes[off] | (bytes[off + 1] << 8) | ((sbyte)bytes[off + 2] << 16);
                        s = v / 8388608f;
                    }
                    else if (bitsPerSample == 32)
                    {
                        s = BitConverter.ToInt32(bytes, off) / 2147483648f;
                    }
                    else if (bitsPerSample == 8)
                    {
                        s = (bytes[off] - 128) / 128f;
                    }
                    interleaved[outBase + c] = Mathf.Clamp(s, -1f, 1f);
                }
            }
            return true;
        }

        private static bool TryDecodeWavMono(byte[] bytes, out float[] mono, out int sampleRate)
        {
            mono = null;
            if (!TryParseWavSamples(bytes, out float[] interleaved, out int channels, out sampleRate))
                return false;
            mono = MixDownToMono(interleaved, channels, interleaved.Length / channels);
            return mono.Length > 0;
        }

        private static bool TryDecodeOggMono(string filePath, out float[] mono, out int sampleRate)
        {
            mono = null;
            sampleRate = 0;
            string uri = new Uri(filePath).AbsoluteUri;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS))
            {
                var op = req.SendWebRequest();
                var deadline = DateTime.UtcNow.AddSeconds(3);
                while (!op.isDone && DateTime.UtcNow < deadline)
                    System.Threading.Thread.Sleep(1);

                if (req.result != UnityWebRequest.Result.Success)
                    return false;

                AudioClip tmp = DownloadHandlerAudioClip.GetContent(req);
                if (tmp == null) return false;

                try
                {
                    sampleRate = tmp.frequency;
                    int channels = Math.Max(1, tmp.channels);
                    int frames = tmp.samples;
                    float[] raw = new float[frames * channels];
                    if (!tmp.GetData(raw, 0)) return false;

                    mono = MixDownToMono(raw, channels, frames);
                    return true;
                }
                finally
                {
                    UnityEngine.Object.Destroy(tmp);
                }
            }
        }

        private static float[] TrimSilencePcm(float[] samples, int sampleRate)
        {
            if (samples.Length < 64) return samples;

            const float primaryThresh = 0.014f;
            const float softThresh = 0.0045f;

            int FindStart(float t)
            {
                for (int i = 0; i < samples.Length; i++)
                    if (Mathf.Abs(samples[i]) > t) return i;
                return -1;
            }

            int FindEnd(float t)
            {
                for (int i = samples.Length - 1; i >= 0; i--)
                    if (Mathf.Abs(samples[i]) > t) return i;
                return -1;
            }

            int first = FindStart(primaryThresh);
            int last = FindEnd(primaryThresh);
            if (first < 0 || last <= first || (last - first) < sampleRate / 12)
            {
                first = FindStart(softThresh);
                last = FindEnd(softThresh);
            }
            if (first < 0 || last <= first) return samples;

            int padLead = Mathf.RoundToInt(sampleRate * 0.024f);
            int padTrail = Mathf.RoundToInt(sampleRate * 0.036f);
            int start = Math.Max(0, first - padLead);
            int end = Math.Min(samples.Length - 1, last + padTrail);
            int len = end - start + 1;
            if (len <= 0 || len >= samples.Length) return samples;

            float[] trimmed = new float[len];
            Array.Copy(samples, start, trimmed, 0, len);

            int fadeSamples = Math.Min(len / 4, Mathf.RoundToInt(sampleRate * 0.008f));
            for (int i = 0; i < fadeSamples; i++)
            {
                float gain = (i + 1) / (float)fadeSamples;
                trimmed[i] *= gain;
                trimmed[len - 1 - i] *= gain;
            }
            return trimmed;
        }

        private static float[] ResampleLinear(float[] src, int srcRate, int dstRate)
        {
            if (srcRate == dstRate || src.Length == 0) return src;
            int outLen = Math.Max(1, Mathf.RoundToInt((float)src.Length * dstRate / srcRate));
            float[] dst = new float[outLen];
            double ratio = (double)(src.Length - 1) / Math.Max(1, outLen - 1);
            for (int i = 0; i < outLen; i++)
            {
                double pos = i * ratio;
                int i0 = (int)pos;
                int i1 = Math.Min(src.Length - 1, i0 + 1);
                float frac = (float)(pos - i0);
                dst[i] = Mathf.Lerp(src[i0], src[i1], frac);
            }
            return dst;
        }

        private static (float[] pttIn, float[] pttOut) GetRadioClicks(int sampleRate)
        {
            if (RadioNoiseCache.TryGetValue(sampleRate, out var cached))
                return cached;

            var rng = new System.Random(197204);
            int inLen = Math.Max(16, Mathf.RoundToInt(sampleRate * 0.018f));
            float[] pttIn = new float[inLen];
            for (int i = 0; i < inLen; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Exp(-t * 210f);
                float pop = Mathf.Sin(2f * Mathf.PI * 1650f * t) * 0.10f + Mathf.Sin(2f * Mathf.PI * 340f * t) * 0.05f;
                float grit = ((float)rng.NextDouble() * 2f - 1f) * 0.07f;
                pttIn[i] = (pop + grit) * env;
            }

            int outLen = Math.Max(32, Mathf.RoundToInt(sampleRate * 0.048f));
            float[] pttOut = new float[outLen];
            for (int i = 0; i < outLen; i++)
            {
                float u = i / (float)outLen;
                float env = u < 0.15f ? (u / 0.15f) : Mathf.Exp(-(u - 0.15f) * 5.5f);
                float click = i < sampleRate * 0.006f ? Mathf.Sin(2f * Mathf.PI * 1200f * (i / (float)sampleRate)) * 0.06f : 0f;
                float hiss = ((float)rng.NextDouble() * 2f - 1f) * 0.055f;
                pttOut[i] = (hiss + click) * env;
            }

            RadioNoiseCache[sampleRate] = (pttIn, pttOut);
            return (pttIn, pttOut);
        }

        private static AudioClip StitchSegments(List<VoiceClipData> segments, bool withRadioClicks)
        {
            if (segments == null || segments.Count == 0) return null;
            int rate = segments[0].SampleRate;
            int gapSamples = Mathf.RoundToInt(rate * 0.045f);
            var (pttIn, pttOut) = withRadioClicks ? GetRadioClicks(rate) : (Array.Empty<float>(), Array.Empty<float>());

            var resampled = new List<float[]>(segments.Count);
            int voiceSamples = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                float[] s = ResampleLinear(segments[i].Samples, segments[i].SampleRate, rate);
                resampled.Add(s);
                voiceSamples += s.Length;
                if (i < segments.Count - 1)
                    voiceSamples += gapSamples;
            }

            int totalLen = pttIn.Length + voiceSamples + pttOut.Length;
            float[] combined = new float[totalLen];
            int writePos = 0;

            if (pttIn.Length > 0)
            {
                Array.Copy(pttIn, 0, combined, writePos, pttIn.Length);
                writePos += pttIn.Length;
            }

            for (int i = 0; i < resampled.Count; i++)
            {
                float[] s = resampled[i];
                Array.Copy(s, 0, combined, writePos, s.Length);
                writePos += s.Length;
                if (i < resampled.Count - 1)
                    writePos += gapSamples;
            }

            if (pttOut.Length > 0)
            {
                Array.Copy(pttOut, 0, combined, writePos, pttOut.Length);
            }

            var clip = AudioClip.Create("F4_WSO_Tx", combined.Length, 1, rate, false);
            clip.SetData(combined, 0);
            return clip;
        }
    }

    /// <summary>
    /// Attaches to F-4E Phantom II aircraft and drives contextual GHPC-style WSO voice callouts for the local human player.
    /// </summary>
    public sealed class F4WsoVoiceController : MonoBehaviour
    {
        private struct QueuedCallout
        {
            public string[] Tags;
            public WsoMood Mood;
            public WsoPriority Priority;
            public float ExpiresAt;
            public string EventKey;
            public float Cooldown;
        }

        private readonly struct TestCalloutSpec
        {
            public readonly WsoMood Mood;
            public readonly string[] Tags;
            public TestCalloutSpec(WsoMood mood, params string[] tags)
            {
                Mood = mood;
                Tags = tags;
            }
        }

        private static F4WsoVoiceController activeLocalController;
        private static readonly TestCalloutSpec[] WsoTestCycle =
        {
            new TestCalloutSpec(WsoMood.Calm, "flow_startup"),
            new TestCalloutSpec(WsoMood.Calm, "flow_wing_unfold"),
            new TestCalloutSpec(WsoMood.Calm, "carrier_cat_shot"),
            new TestCalloutSpec(WsoMood.Calm, "flow_mach1"),
            new TestCalloutSpec(WsoMood.Calm, "flow_mach2"),
            new TestCalloutSpec(WsoMood.Calm, "flow_music_on"),
            new TestCalloutSpec(WsoMood.Calm, "contact_bandit", "clock_02", "alt_high"),
            new TestCalloutSpec(WsoMood.Calm, "wpn_pickle"),
            new TestCalloutSpec(WsoMood.Calm, "wpn_nuke"),
            new TestCalloutSpec(WsoMood.Calm, "mood_recover"),
            new TestCalloutSpec(WsoMood.Calm, "carrier_hook_down"),
            new TestCalloutSpec(WsoMood.Calm, "carrier_trap"),
            new TestCalloutSpec(WsoMood.Calm, "flow_hard_landing"),
            new TestCalloutSpec(WsoMood.Calm, "flow_chute"),
            new TestCalloutSpec(WsoMood.Tense, "contact_bandit_multi"),
            new TestCalloutSpec(WsoMood.Tense, "contact_sam", "clock_11"),
            new TestCalloutSpec(WsoMood.Tense, "flow_low_level"),
            new TestCalloutSpec(WsoMood.Tense, "wpn_rockets"),
            new TestCalloutSpec(WsoMood.Tense, "bda_sam_killed"),
            new TestCalloutSpec(WsoMood.Tense, "warn_fuel_starved"),
            new TestCalloutSpec(WsoMood.Tense, "warn_friendly_fire"),
            new TestCalloutSpec(WsoMood.Tense, "spike", "clock_06"),
            new TestCalloutSpec(WsoMood.Tense, "sam_launch", "clock_04", "alt_low"),
            new TestCalloutSpec(WsoMood.Tense, "warn_pull_up"),
            new TestCalloutSpec(WsoMood.Tense, "bda_guns_dry"),
            new TestCalloutSpec(WsoMood.Tense, "bda_splash"),
            new TestCalloutSpec(WsoMood.Panicked, "missile_launch", "clock_09", "alt_level"),
            new TestCalloutSpec(WsoMood.Panicked, "multi_launch"),
            new TestCalloutSpec(WsoMood.Panicked, "evade_defend"),
            new TestCalloutSpec(WsoMood.Panicked, "evade_break_left"),
            new TestCalloutSpec(WsoMood.Panicked, "evade_flare"),
            new TestCalloutSpec(WsoMood.Panicked, "warn_cm_empty"),
            new TestCalloutSpec(WsoMood.Panicked, "wpn_nuke"),
            new TestCalloutSpec(WsoMood.Panicked, "bda_nuke_detonate"),
            new TestCalloutSpec(WsoMood.Panicked, "sys_engine_fire"),
            new TestCalloutSpec(WsoMood.Panicked, "sys_canopy_gone"),
            new TestCalloutSpec(WsoMood.Panicked, "warn_pull_up"),
            new TestCalloutSpec(WsoMood.Panicked, "warn_eject"),
            new TestCalloutSpec(WsoMood.Panicked, "hit_react"),
            new TestCalloutSpec(WsoMood.Wounded, "hit_react"),
            new TestCalloutSpec(WsoMood.Wounded, "wounded_pain"),
            new TestCalloutSpec(WsoMood.Wounded, "wso_check_pilot"),
            new TestCalloutSpec(WsoMood.Wounded, "sys_engine_out"),
            new TestCalloutSpec(WsoMood.Wounded, "sys_both_engines_out"),
            new TestCalloutSpec(WsoMood.Wounded, "sam_launch", "clock_04", "alt_low"),
            new TestCalloutSpec(WsoMood.Wounded, "evade_defend"),
            new TestCalloutSpec(WsoMood.Wounded, "wso_bailout_wounded"),
            new TestCalloutSpec(WsoMood.Wounded, "warn_eject"),
            new TestCalloutSpec(WsoMood.Wounded, "flow_rtb"),
            new TestCalloutSpec(WsoMood.Wounded, "flow_touchdown"),
            new TestCalloutSpec(WsoMood.Wounded, "wounded_breathe"),
        };

        private Aircraft aircraft;
        private F4PhantomFlightBehaviour flightBehaviour;
        private F4CockpitDamageController damageCtrl;
        private F4DragChuteController dragChuteCtrl;
        private MissileWarning missileWarning;
        private WeaponManager weaponManager;

        private AudioSource radioSource;
        private AudioHighPassFilter hpFilter;
        private AudioLowPassFilter lpFilter;
        private AudioDistortionFilter distFilter;
        private AudioClip currentTxClip;

        private sealed class TrackedPlayerMissile
        {
            public float FiredAt;
            public Unit LastKnownTarget;
            public Vector3 LastKnownWorldPos;
            public float BlastYield;
        }

        private sealed class RecentMissileDetonation
        {
            public float DetonatedAt;
            public Vector3 WorldPos;
            public Unit RelativeUnit;
            public Unit TargetUnit;
            public float BlastRadius;
            public bool Armed;
            public bool HitArmor;
            public bool HitTerrain;
        }

        private static readonly FieldInfo MissileTargetField = AccessTools.Field(typeof(Missile), "target");
        private static readonly FieldInfo TurbojetOperableField = AccessTools.Field(typeof(Turbojet), "operable");
        private static readonly FieldInfo TurbojetConditionField = AccessTools.Field(typeof(Turbojet), "condition");
        private static readonly FieldInfo FuelTankOnFireField = AccessTools.Field(typeof(FuelTank), "onFire");
        private static readonly FieldInfo PilotHitPointsField = AccessTools.Field(typeof(Pilot), "hitPoints");
        private static readonly FieldInfo CmStationsField = AccessTools.Field(typeof(CountermeasureManager), "countermeasureStations");
        private static readonly Type CmStationType = AccessTools.Inner(typeof(CountermeasureManager), "CountermeasureStation");
        private static readonly FieldInfo CmStationCountermeasuresField = CmStationType != null ? AccessTools.Field(CmStationType, "countermeasures") : null;
        private static readonly FieldInfo CmStationAmmoField = CmStationType != null ? AccessTools.Field(CmStationType, "ammo") : null;
        private static readonly FieldInfo CmStationMaxAmmoField = CmStationType != null ? AccessTools.Field(CmStationType, "maxAmmo") : null;
        private static readonly FieldInfo LandingGearCompressionField = AccessTools.Field(typeof(LandingGear), "compressionDistance");
        private Turbojet[] cachedTurbojets;
        private FuelTank[] cachedFuelTanks;
        private Countermeasure[] cachedExpendableCms;
        private int cachedExpendableCmPeakMax;
        private LandingGear[] cachedLandingGears;

        private readonly List<QueuedCallout> pendingQueue = new List<QueuedCallout>(4);
        private readonly List<Unit> scratchNewBandits = new List<Unit>(8);
        private readonly List<Missile> scratchExpiredMissiles = new List<Missile>(4);
        private readonly Dictionary<string, float> eventCooldowns = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Missile, float> trackedMissiles = new Dictionary<Missile, float>();
        private readonly Dictionary<Missile, TrackedPlayerMissile> activePlayerMissiles = new Dictionary<Missile, TrackedPlayerMissile>();
        private readonly List<RecentMissileDetonation> recentDetonations = new List<RecentMissileDetonation>(8);
        private readonly HashSet<PersistentID> announcedTargets = new HashSet<PersistentID>();
        private readonly HashSet<PersistentID> alertedMidDefendMissiles = new HashSet<PersistentID>();
        private readonly HashSet<PersistentID> alertedCountermeasureMissiles = new HashSet<PersistentID>();
        private readonly HashSet<PersistentID> alertedBreakMissiles = new HashSet<PersistentID>();

        private int[] prevStationAmmo = Array.Empty<int>();
        private WeaponInfo[] prevStationInfos = Array.Empty<WeaponInfo>();
        private float[] prevStationLastFired = Array.Empty<float>();
        private bool wasInitializedLocal;
        private bool hasEjected;
        private bool playedStartup;
        private bool playedGearUp;
        private bool playedScopeHot;
        private bool playedBingo;
        private bool playedWinchester;
        private bool playedGunsDry;
        private bool playedRtb;
        private bool wasSupersonic;
        private bool wasMach2;
        private bool prevChuteDeployed;
        private bool prevWasStalled;
        private bool prevFuelStarved;
        private int prevDeadEngineCount;
        private int announcedDeadEngineCount;
        private int liveTotalEngines;
        private bool announcedEngineFire;
        private bool pendingEngineFireCallout;
        private bool hadExpendableCm;
        private int prevExpendableCmAmmo = -1;
        private int lastExpendableCmAmmo = -1;
        private bool playedCmEmpty;
        private bool pendingCmEmptyCallout;
        private float lastCarrierTrapTime = -100f;
        private float sinkBucketCurr;
        private float sinkBucketPrev;
        private float sinkBucketRotateTime = -100f;
        private bool prevWheelsOnGround = true;
        private float groundedLowSpeedTimer;
        private float lastTouchdownHandledTime = -100f;
        private float lastHardLandingImpactTime = -100f;
        private bool pendingTouchdownCheck;
        private float pendingTouchdownAt;
        private float pendingTouchdownSinkRate;
        private bool pendingTouchdownForcedHard;
        private bool prevRadarOffline;
        private bool announcedRadarOffline;
        private bool pendingRadarOfflineCallout;
        private bool prevCanopyLost;
        private bool announcedCanopyLost;
        private bool pendingCanopyLostCallout;
        private bool pendingPilotCheckCallout;
        private float pendingPilotCheckDeadline;
        private float prevFrontPilotHp = -1f;
        private bool prevWounded;
        private bool hitPeakPanicked;
        private bool hadOffensiveOrdnance;
        private bool awaitingMissCheck;
        private bool salvoHadHit;
        private float lastMissTriggerEligibleAt;
        private float lastPlayerHitTime = -100f;
        private float lastBdaHitSpokenTime = -100f;
        private bool pendingHitCallout;
        private float pendingHitCalloutAt;
        private bool pendingHitDisabledGraceUsed;
        private Unit pendingHitUnit;
        private bool wasAirborne;
        private float airborneTime;
        private float spawnTime;
        private float overGDuration;
        private float lowLevelTimer;
        private float lastRadarScanCheck;
        private float lastSpikeTime = -100f;
        private float lastLockSpikeTime = -100f;
        private float lastHitTime = -100f;
        private float lastHeavyHitTime = -100f;
        private float lastDamageVoiceTime = -100f;
        private bool pendingHitActive;
        private float pendingHitFlushTime;
        private float pendingHitMaxDamage;
        private bool pendingHitEngineFire;
        private bool pendingHitBecameWounded;
        private bool pendingHitWoundedNow;
        private bool pendingHitPilot;
        private bool pendingHitFrontPilot;
        private bool pendingHitFrontPilotDirect;
        private float lastWeaponFiredTime = -100f;
        private float lastPlayerKillTime = -100f;
        private float lastThreatClearedTime = -100f;
        private float currentStress01;
        private bool currentWounded;
        private string currentStressReason = "READY";
        private int prevKnownMissileCount;
        private int testCycleIndex;

        private WsoPriority currentPlayingPriority = WsoPriority.Ambient;
        private float currentPlayingEndTime = -1f;
        private string currentPlayingEventKey = string.Empty;
        private string currentSubtitle = string.Empty;
        private WsoMood currentSubtitleMood = WsoMood.Calm;
        private bool currentSubtitleSystemNotice;
        private float subtitleHideTime = -1f;
        private bool wsoBailoutPending;
        private bool wsoIndependentlyEjected;
        private bool wsoKilled;
        private Texture2D subtitleBgTex;
        private Texture2D uiWhiteTex;
        private GUIStyle subtitleBgStyle;
        private GUIStyle subtitleTextStyle;
        private GUIStyle meterLabelStyle;
        private GUIStyle meterRightStyle;

        public static bool IsLocalWsoSpeaking =>
            activeLocalController != null &&
            activeLocalController.radioSource != null &&
            activeLocalController.radioSource.isPlaying &&
            Time.time < activeLocalController.currentPlayingEndTime;

        public static bool HasRecentLocalMissileActivity =>
            activeLocalController != null &&
            (activeLocalController.activePlayerMissiles.Count > 0 ||
             activeLocalController.recentDetonations.Count > 0 ||
             activeLocalController.awaitingMissCheck);

        public static void NotifyLocalPlayerKill(PersistentUnit killedUnit)
        {
            if (activeLocalController == null) return;
            activeLocalController.HandlePlayerKill(killedUnit);
        }

        public static void NotifyMissileDetonated(Missile missile, Unit relativeUnit, bool useUnit, Vector3 pos, bool armed, bool hitArmor, bool hitTerrain)
        {
            if (activeLocalController == null || missile == null) return;
            activeLocalController.HandleMissileDetonated(missile, relativeUnit, useUnit, pos, armed, hitArmor, hitTerrain);
        }

        public static void NotifyUnitRecordDamage(Unit damagedUnit, PersistentID dealerID, float damageAmount)
        {
            if (activeLocalController == null || damagedUnit == null || damageAmount <= 0.05f) return;
            activeLocalController.HandleUnitRecordDamage(damagedUnit, dealerID, damageAmount);
        }

        public static void NotifyClientUnitDamaged(Unit damagedUnit, float totalDamage)
        {
            if (activeLocalController == null || damagedUnit == null || totalDamage <= 0.05f) return;
            activeLocalController.HandleClientUnitDamaged(damagedUnit, totalDamage);
        }

        public static void NotifyCarrierCatShot()
        {
            if (activeLocalController == null) return;
            activeLocalController.HandleCarrierCatShot();
        }

        public static void NotifyTailhookDeployed()
        {
            if (activeLocalController == null) return;
            activeLocalController.HandleTailhookDeployed();
        }

        public static void NotifyCarrierTrap()
        {
            if (activeLocalController == null) return;
            activeLocalController.HandleCarrierTrap();
        }

        public static void NotifyWingUnfold()
        {
            if (activeLocalController == null) return;
            activeLocalController.HandleWingUnfold();
        }

        public static void NotifyCassetteMusicStarted()
        {
            if (activeLocalController == null) return;
            activeLocalController.HandleCassetteMusicStarted();
        }

        public static void NotifyNuclearDetonation(Vector3 worldPos)
        {
            if (activeLocalController == null) return;
            activeLocalController.HandleNuclearDetonation(worldPos);
        }

        private static bool IsDamageReactionEvent(string eventKey)
        {
            return string.Equals(eventKey, "wounded_pain", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(eventKey, "hit_react", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(eventKey, "sys_engine_fire", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(eventKey, "sys_engine_out", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(eventKey, "sys_both_engines_out", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(eventKey, "wso_check_pilot", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsDamageVoiceProtected()
        {
            return radioSource != null &&
                   radioSource.isPlaying &&
                   Time.time < currentPlayingEndTime &&
                   IsDamageReactionEvent(currentPlayingEventKey);
        }

        public bool IsWsoAliveAndOnboard => IsWsoOnboard() && !wsoBailoutPending;
        public bool IsWsoWoundedPublic => currentWounded || IsWsoWounded();
        public bool IsWsoKIA => wsoKilled;
        public bool IsWsoEjected => wsoIndependentlyEjected;
        public bool IsWsoBailingOut => wsoBailoutPending;
        public float CurrentStress01 => currentStress01;
        public WsoMood CurrentMoodPublic => MoodFromStress(currentStress01, currentWounded || IsWsoWounded());
        public bool IsStressMeterVisible => IsLocalPlayerActive() && !GameplayUI.GameIsPaused &&
                                            (Plugin.EnableWsoStressMeter == null || Plugin.EnableWsoStressMeter.Value);

        public void TriggerTacticalCallout(string voiceTag, string customCaption, float cooldown, string eventKey, bool interrupt = false, bool isSystemNotice = false, bool forceCaption = false)
        {
            if (aircraft == null || aircraft.disabled) return;
            if (!isSystemNotice && (!IsWsoOnboard() || wsoBailoutPending)) return;

            WsoMood mood = CurrentMoodPublic;
            string effectiveKey = !string.IsNullOrEmpty(eventKey) ? eventKey : voiceTag;
            bool onCooldown = !isSystemNotice && !string.IsNullOrEmpty(effectiveKey) &&
                              eventCooldowns.TryGetValue(effectiveKey, out float nextAllowed) &&
                              Time.time < nextAllowed;

            if (onCooldown && !forceCaption)
                return;

            bool voiceEnabled = Plugin.EnableWsoVoice == null || Plugin.EnableWsoVoice.Value;
            bool voiceDispatched = false;

            if (!onCooldown && !isSystemNotice && voiceEnabled && !string.IsNullOrEmpty(voiceTag) && WsoVoiceLibrary.HasAnyClips && radioSource != null)
            {
                if (!IsDamageVoiceProtected())
                {
                    if (interrupt)
                    {
                        PlayNow(new[] { voiceTag }, mood, WsoPriority.Critical, effectiveKey, cooldown);
                    }
                    else
                    {
                        EnqueueCallout(new[] { voiceTag }, mood, WsoPriority.High, effectiveKey, cooldown, 2.2f);
                    }
                    voiceDispatched = true;
                }
            }

            if (!onCooldown && !isSystemNotice && cooldown > 0f && !string.IsNullOrEmpty(effectiveKey))
            {
                if (!eventCooldowns.TryGetValue(effectiveKey, out float existingNext) || existingNext < Time.time + cooldown)
                    eventCooldowns[effectiveKey] = Time.time + cooldown;
            }

            // Show customCaption for system notices, explicit hotkey feedback, or when voice audio is off/unavailable.
            // When voice audio was dispatched without forceCaption, PlayNow() already displays the synced voice subtitle.
            if (!string.IsNullOrEmpty(customCaption) && (isSystemNotice || forceCaption || !voiceDispatched))
            {
                ShowTransientCaption(customCaption, mood, 3.2f, isSystemNotice: isSystemNotice);
            }
        }

        public static Rect ComputeStressMeterRect()
        {
            const float width = 232f;
            const float height = 44f;

            WsoStressAnchor anchor = Plugin.WsoStressMeterPosition != null ? Plugin.WsoStressMeterPosition.Value : WsoStressAnchor.MidLeft;
            float x;
            float y;
            switch (anchor)
            {
                case WsoStressAnchor.TopLeft:
                    x = 18f;
                    y = 148f;
                    break;
                case WsoStressAnchor.TopRight:
                    x = Screen.width - width - 18f;
                    y = Screen.height * 0.44f;
                    break;
                case WsoStressAnchor.BottomCenter:
                    x = (Screen.width - width) * 0.5f;
                    y = Screen.height * 0.885f;
                    break;
                default:
                    x = 18f;
                    y = Screen.height * 0.56f;
                    break;
            }
            return new Rect(x, y, width, height);
        }

        private bool IsWsoOnboard()
        {
            if (wsoIndependentlyEjected || wsoKilled) return false;
            if (flightBehaviour != null && flightBehaviour.IsWsoAbsent) return false;
            if (aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 1 && aircraft.pilots[1] != null)
            {
                if (aircraft.pilots[1].dead || aircraft.pilots[1].ejected) return false;
            }
            return true;
        }

        public void NotifyWsoBailoutStarted(bool manualOrder, bool isGroundExit)
        {
            if (!IsLocalPlayerActive() || wsoIndependentlyEjected || wsoKilled) return;
            wsoBailoutPending = true;
            pendingHitActive = false;
            pendingPilotCheckCallout = false;
            pendingQueue.Clear();

            WsoMood mood = isGroundExit
                ? WsoMood.Calm
                : (IsWsoWounded() ? WsoMood.Wounded : WsoMood.Panicked);

            currentStress01 = isGroundExit ? 0.15f : 1.0f;
            currentWounded = IsWsoWounded();
            currentStressReason = isGroundExit ? "EXITING" : "EJECTING";

            string customCaption = isGroundExit
                ? "Copy, popping rear canopy — stepping out!"
                : (manualOrder
                    ? "Copy! Punching out — see you on the ground!"
                    : (currentWounded
                        ? "I'm hit too bad — I'm bailing out! Good luck!"
                        : "She's going down — I'm punching out! Good luck!"));

            string tag = isGroundExit
                ? "ack"
                : ((currentWounded && WsoVoiceLibrary.HasTagInAnyMood("wso_bailout_wounded"))
                    ? "wso_bailout_wounded"
                    : "warn_eject");
            if (WsoVoiceLibrary.HasAnyClips && radioSource != null)
            {
                PlayNow(new[] { tag }, mood, WsoPriority.Critical, "wso_bailout", 0f);
            }
            ShowTransientCaption(customCaption, mood, 4.2f, isSystemNotice: false);
        }

        public void NotifyWsoEjectedCompleted()
        {
            wsoBailoutPending = false;
            wsoIndependentlyEjected = true;
            pendingHitActive = false;
            pendingQueue.Clear();
            StopActiveVoice();
            currentStress01 = 0f;
            currentStressReason = "NO LINK";
            ShowTransientCaption("— WSO INTERCOM DISCONNECTED (FLYING SOLO) —", WsoMood.Calm, 4.2f, isSystemNotice: true);
        }

        private bool IsCockpitOrForwardPart(UnitPart hitPart)
        {
            if (hitPart == null) return false;
            if (aircraft != null && hitPart == aircraft.cockpit) return true;
            string n = hitPart.name;
            if (string.IsNullOrEmpty(n)) return false;
            return n.IndexOf("cockpit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("canopy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("nose", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("fuselage_fwd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("fuselagefwd", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private bool IsFrontPilotAlive()
        {
            return aircraft != null &&
                   (aircraft.pilots == null || aircraft.pilots.Length == 0 ||
                    aircraft.pilots[0] == null || !aircraft.pilots[0].dead);
        }

        private float ReadFrontPilotHp()
        {
            if (aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0 || aircraft.pilots[0] == null)
                return -1f;
            if (PilotHitPointsField == null) return -1f;
            try { return (float)PilotHitPointsField.GetValue(aircraft.pilots[0]); }
            catch { return -1f; }
        }

        private void ArmPilotCheckCallout()
        {
            if (!IsFrontPilotAlive() || IsEventOnCooldown("wso_check_pilot")) return;
            if (!WsoVoiceLibrary.HasTagInAnyMood("wso_check_pilot")) return;
            pendingPilotCheckCallout = true;
            pendingPilotCheckDeadline = Time.time + 12.0f;
        }

        public void NotifyDamageHit(UnitPart hitPart, float totalDamage, float fireDamage, bool isPilotHit = false, bool isFrontPilotHit = false, float impactDamage = 0f)
        {
            if (!IsLocalPlayerActive() || !IsWsoOnboard() || wsoBailoutPending) return;
            if (Time.time - spawnTime < 2f || totalDamage <= 1.2f) return;

            // Pure ground/runway wheel-slam impact while landing -> route to hard-landing callout instead of combat "We're hit!"
            bool isPureImpact = impactDamage > 0.5f && (totalDamage - impactDamage) <= 0.5f && fireDamage <= 0.1f && !isPilotHit;
            if (isPureImpact && wasAirborne && airborneTime >= 3.0f && aircraft != null && aircraft.gearDeployed && aircraft.radarAlt < 6.5f)
            {
                lastHardLandingImpactTime = Time.time;
                if (Time.time - lastCarrierTrapTime >= 3.5f && !IsWsoWounded())
                {
                    TriggerTouchdownEvaluation(forceHard: true);
                    return;
                }
            }

            lastHitTime = Time.time;
            bool woundedNow = IsWsoWounded();
            bool becameWoundedNow = woundedNow && !prevWounded;
            if (woundedNow)
            {
                prevWounded = true;
                currentWounded = true;
                currentStress01 = Mathf.Max(currentStress01, 0.86f);
            }

            bool frontPilotAlive = IsFrontPilotAlive();
            bool nearCockpitPart = IsCockpitOrForwardPart(hitPart);
            bool cockpitHeavyCheck = frontPilotAlive &&
                                     (isFrontPilotHit ||
                                      (nearCockpitPart && (totalDamage >= 8.0f || (woundedNow && totalDamage >= 4.0f))));

            bool isEngineFire = fireDamage >= 0.45f ||
                (hitPart != null && hitPart.name != null &&
                 (hitPart.name.IndexOf("engine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                  hitPart.name.IndexOf("turbojet", StringComparison.OrdinalIgnoreCase) >= 0) &&
                 (fireDamage > 0.25f || totalDamage >= 16f));

            if (isEngineFire || totalDamage >= 18f)
                lastHeavyHitTime = Time.time;

            if (!becameWoundedNow && !isEngineFire && !isPilotHit && !cockpitHeavyCheck && totalDamage < 4.5f)
                return;

            // Never cut off an already-playing hit/wounded reaction mid-sentence.
            if (IsDamageVoiceProtected())
            {
                if (becameWoundedNow && !string.Equals(currentPlayingEventKey, "wounded_pain", StringComparison.OrdinalIgnoreCase))
                {
                    EnqueueCallout(new[] { "wounded_pain" }, WsoMood.Wounded, WsoPriority.Critical, "wounded_pain", 10f, 4.5f);
                }
                if (cockpitHeavyCheck && !string.Equals(currentPlayingEventKey, "wso_check_pilot", StringComparison.OrdinalIgnoreCase))
                {
                    // Use resilient deferred latch so multi-hit shrapnel bursts cannot wipe it via pendingQueue.Clear().
                    ArmPilotCheckCallout();
                }
                return;
            }

            if (!pendingHitActive && !becameWoundedNow && !cockpitHeavyCheck && (Time.time - lastDamageVoiceTime < 6.0f))
                return;

            if (!pendingHitActive)
            {
                // Immediately cut off any non-hit callout on impact, then aggregate same-blast parts for 55ms.
                if (radioSource != null && radioSource.isPlaying && !IsDamageReactionEvent(currentPlayingEventKey))
                {
                    StopActiveVoice();
                }
                pendingQueue.Clear();
                pendingHitActive = true;
                pendingHitFlushTime = Time.time + 0.055f;
                pendingHitMaxDamage = 0f;
                pendingHitEngineFire = false;
                pendingHitBecameWounded = false;
                pendingHitWoundedNow = false;
                pendingHitPilot = false;
                pendingHitFrontPilot = false;
                pendingHitFrontPilotDirect = false;
            }

            pendingHitMaxDamage = Mathf.Max(pendingHitMaxDamage, totalDamage);
            pendingHitEngineFire |= isEngineFire;
            pendingHitBecameWounded |= becameWoundedNow;
            pendingHitWoundedNow |= woundedNow;
            pendingHitPilot |= isPilotHit;
            pendingHitFrontPilot |= cockpitHeavyCheck;
            pendingHitFrontPilotDirect |= (frontPilotAlive && isFrontPilotHit);
        }

        private void FlushPendingHitReaction()
        {
            if (!pendingHitActive || Time.time < pendingHitFlushTime) return;
            pendingHitActive = false;

            if (IsDamageVoiceProtected()) return;

            bool woundedNow = pendingHitWoundedNow || IsWsoWounded();
            string tag;
            WsoMood mood;
            string eventKey;
            float cooldown;
            bool deferPilotCheckAfter = false;

            // Priority on hit:
            // 1) Direct front-pilot hit when WSO wasn't separately wounded -> immediate pilot check-up!
            // 2) Newly wounded WSO -> wounded_pain first, then resilient deferred wso_check_pilot right after
            // 3) Heavy cockpit/nose hit -> wso_check_pilot directly if off cooldown
            // 4) Subsequent wounded pilot hit -> wounded_pain
            // 5) Engine fire -> sys_engine_fire
            // 6) General airframe hit -> hit_react
            if (pendingHitFrontPilotDirect && !pendingHitBecameWounded &&
                !IsEventOnCooldown("wso_check_pilot") && WsoVoiceLibrary.HasTagInAnyMood("wso_check_pilot"))
            {
                tag = "wso_check_pilot";
                mood = woundedNow ? WsoMood.Wounded : ComputeCurrentMood();
                eventKey = "wso_check_pilot";
                cooldown = 18f;
                pendingPilotCheckCallout = false;
            }
            else if (pendingHitBecameWounded)
            {
                tag = "wounded_pain";
                mood = WsoMood.Wounded;
                eventKey = "wounded_pain";
                cooldown = 10f;
                deferPilotCheckAfter = pendingHitFrontPilot;
            }
            else if (pendingHitFrontPilot && !IsEventOnCooldown("wso_check_pilot") && WsoVoiceLibrary.HasTagInAnyMood("wso_check_pilot"))
            {
                tag = "wso_check_pilot";
                mood = woundedNow ? WsoMood.Wounded : ComputeCurrentMood();
                eventKey = "wso_check_pilot";
                cooldown = 18f;
                pendingPilotCheckCallout = false;
            }
            else if (pendingHitPilot && woundedNow)
            {
                tag = "wounded_pain";
                mood = WsoMood.Wounded;
                eventKey = "wounded_pain";
                cooldown = 10f;
                deferPilotCheckAfter = pendingHitFrontPilot;
            }
            else if (pendingHitEngineFire && !IsEventOnCooldown("sys_engine_fire"))
            {
                tag = "sys_engine_fire";
                mood = woundedNow ? WsoMood.Wounded : WsoMood.Panicked;
                eventKey = "sys_engine_fire";
                cooldown = 14f;
                announcedEngineFire = true;
                pendingEngineFireCallout = false;
            }
            else
            {
                tag = "hit_react";
                mood = woundedNow ? WsoMood.Wounded : ComputeCurrentMood();
                eventKey = "hit_react";
                cooldown = 6.0f;
            }

            pendingQueue.Clear();
            PlayNow(new[] { tag }, mood, WsoPriority.Critical, eventKey, cooldown);

            if (deferPilotCheckAfter)
            {
                ArmPilotCheckCallout();
            }
        }

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            flightBehaviour = GetComponent<F4PhantomFlightBehaviour>();
            damageCtrl = GetComponent<F4CockpitDamageController>();
            dragChuteCtrl = GetComponent<F4DragChuteController>();
        }

        private void Start()
        {
            if (aircraft == null) aircraft = GetComponent<Aircraft>();
            spawnTime = Time.time;
            TryInitializeLocalAudio();
        }

        private void OnDestroy()
        {
            if (activeLocalController == this)
                activeLocalController = null;

            UnhookAircraftEvents();
            if (currentTxClip != null)
            {
                Destroy(currentTxClip);
                currentTxClip = null;
            }
            if (subtitleBgTex != null)
            {
                Destroy(subtitleBgTex);
                subtitleBgTex = null;
            }
            if (uiWhiteTex != null)
            {
                Destroy(uiWhiteTex);
                uiWhiteTex = null;
            }
        }

        private bool IsLocalPlayerActive()
        {
            if (aircraft == null || aircraft.disabled || hasEjected) return false;
            if (Plugin.EnableWsoVoice != null && !Plugin.EnableWsoVoice.Value) return false;
            if (GameManager.gameState == GameState.Encyclopedia || GameManager.gameState == GameState.Editor) return false;
            if (GameManager.GetLocalAircraft(out Aircraft localAc))
                return localAc == aircraft;
            return CombatHUD.i != null && CombatHUD.i.aircraft == aircraft;
        }

        private void TryInitializeLocalAudio()
        {
            if (wasInitializedLocal || !IsLocalPlayerActive()) return;

            wasInitializedLocal = true;
            activeLocalController = this;
            WsoVoiceLibrary.EnsureLoaded();

            var radioGo = new GameObject("F4_WSO_Radio");
            radioGo.transform.SetParent(transform, false);
            radioSource = radioGo.AddComponent<AudioSource>();
            radioSource.spatialBlend = 0f;
            radioSource.playOnAwake = false;
            radioSource.loop = false;
            radioSource.priority = 32;
            try
            {
                if (SoundManager.i != null && SoundManager.i.InterfaceMixer != null)
                    radioSource.outputAudioMixerGroup = SoundManager.i.InterfaceMixer;
            }
            catch { }

            hpFilter = radioGo.AddComponent<AudioHighPassFilter>();
            hpFilter.cutoffFrequency = 360f;
            hpFilter.highpassResonanceQ = 1.15f;

            lpFilter = radioGo.AddComponent<AudioLowPassFilter>();
            lpFilter.cutoffFrequency = 3200f;
            lpFilter.lowpassResonanceQ = 1.25f;

            distFilter = radioGo.AddComponent<AudioDistortionFilter>();
            distFilter.distortionLevel = 0.16f;

            SyncAudioSettings();
            HookAircraftEvents();
            SnapshotWeaponStations();
        }

        private void HookAircraftEvents()
        {
            if (aircraft == null) return;
            aircraft.onRadarWarning += HandleRadarWarning;
            aircraft.onSetGear += HandleSetGear;
            aircraft.OnTouchdown += HandleTouchdown;
            aircraft.onEject += HandleEjected;
            aircraft.OnRearmUnit += HandleRearmed;
            aircraft.onRegisterMissile += HandlePlayerMissileRegistered;
            aircraft.onDeregisterMissile += HandlePlayerMissileDeregistered;

            missileWarning = aircraft.GetMissileWarningSystem() ?? aircraft.GetComponent<MissileWarning>();
            if (missileWarning != null)
            {
                missileWarning.onMissileWarning += HandleOnMissileWarning;
                missileWarning.offMissileWarning += HandleOffMissileWarning;
            }

            if (aircraft.radar != null)
            {
                aircraft.radar.onDetectTarget += HandleRadarDetectTarget;
                aircraft.radar.onDisabled += HandleRadarDisabled;
            }

            weaponManager = aircraft.weaponManager;
            if (weaponManager != null)
            {
                weaponManager.OnWeaponsLoaded += SnapshotWeaponStations;
            }
        }

        private void UnhookAircraftEvents()
        {
            if (aircraft != null)
            {
                aircraft.onRadarWarning -= HandleRadarWarning;
                aircraft.onSetGear -= HandleSetGear;
                aircraft.OnTouchdown -= HandleTouchdown;
                aircraft.onEject -= HandleEjected;
                aircraft.OnRearmUnit -= HandleRearmed;
                aircraft.onRegisterMissile -= HandlePlayerMissileRegistered;
                aircraft.onDeregisterMissile -= HandlePlayerMissileDeregistered;
            }
            if (missileWarning != null)
            {
                missileWarning.onMissileWarning -= HandleOnMissileWarning;
                missileWarning.offMissileWarning -= HandleOffMissileWarning;
            }
            if (aircraft != null && aircraft.radar != null)
            {
                aircraft.radar.onDetectTarget -= HandleRadarDetectTarget;
                aircraft.radar.onDisabled -= HandleRadarDisabled;
            }
            if (weaponManager != null)
            {
                weaponManager.OnWeaponsLoaded -= SnapshotWeaponStations;
            }
        }

        private void Update()
        {
            if (!wasInitializedLocal)
            {
                TryInitializeLocalAudio();
                if (!wasInitializedLocal) return;
            }

            if (!IsLocalPlayerActive())
            {
                if (radioSource != null && radioSource.isPlaying)
                    radioSource.Stop();
                return;
            }

            activeLocalController = this;
            if (GameplayUI.GameIsPaused) return;

            SyncAudioSettings();
            HandleDebugHotkeys();

            if (!wsoIndependentlyEjected && !wsoKilled &&
                aircraft.pilots != null && aircraft.pilots.Length > 1 && aircraft.pilots[1] != null &&
                aircraft.pilots[1].dead)
            {
                wsoKilled = true;
                wsoBailoutPending = false;
                pendingHitActive = false;
                pendingQueue.Clear();
                StopActiveVoice();
                currentStress01 = 0f;
                currentStressReason = "NO PULSE";
                ShowTransientCaption("— WSO UNRESPONSIVE (BACKSEAT KIA) —", WsoMood.Wounded, 4.2f, isSystemNotice: true);
            }

            if (!IsWsoOnboard())
            {
                if (radioSource != null && radioSource.isPlaying)
                    StopActiveVoice();
                return;
            }

            if (wsoBailoutPending)
            {
                return;
            }

            float dt = Time.deltaTime;
            float elapsed = Time.time - spawnTime;
            bool wheelsOnGround = AreAnyWheelsCompressed();

            if (!wheelsOnGround && aircraft.radarAlt > 3.5f && aircraft.speed > 28f)
            {
                wasAirborne = true;
                airborneTime += dt;
                groundedLowSpeedTimer = 0f;
            }
            else if (wheelsOnGround && aircraft.speed < 15f)
            {
                // Allow subsequent takeoffs & touch-and-go circuits to cleanly re-arm touchdown detection
                groundedLowSpeedTimer += dt;
                if (groundedLowSpeedTimer > 3.5f)
                {
                    wasAirborne = false;
                    airborneTime = 0f;
                }
            }
            else
            {
                groundedLowSpeedTimer = 0f;
            }

            // Rolling 2-bucket peak pre-touchdown sink rate (0.50-1.00s memory) so flaring / oleo compression never wipes peak descent speed
            if (wasAirborne && !wheelsOnGround && aircraft.rb != null && aircraft.radarAlt > 0.1f && aircraft.radarAlt < 35f)
            {
                if (Time.time - sinkBucketRotateTime >= 0.50f)
                {
                    sinkBucketPrev = sinkBucketCurr;
                    sinkBucketCurr = 0f;
                    sinkBucketRotateTime = Time.time;
                }
                float curSink = Mathf.Max(0f, -aircraft.rb.linearVelocity.y);
                if (curSink > sinkBucketCurr) sinkBucketCurr = curSink;
            }

            // Direct wheel-contact rising edge catches hard landings & bounces immediately before oleos bleed off sink rate
            if (!prevWheelsOnGround && wheelsOnGround && wasAirborne && airborneTime >= 3.0f && aircraft.gearDeployed)
            {
                TriggerTouchdownEvaluation(forceHard: false);
            }
            prevWheelsOnGround = wheelsOnGround;

            // Resolve deferred touchdown callout (deferred briefly when tailhook is deployed so carrier_trap wins cleanly)
            if (pendingTouchdownCheck && Time.time >= pendingTouchdownAt)
            {
                pendingTouchdownCheck = false;
                if (Time.time - lastCarrierTrapTime >= 3.5f && (aircraft.radarAlt < 6.5f || pendingTouchdownForcedHard))
                {
                    EmitTouchdownCallout(pendingTouchdownSinkRate, pendingTouchdownForcedHard);
                }
            }

            if (elapsed > 2.2f)
            {
                UpdateSortieFlow(elapsed);
                UpdateWeaponUsage();
                UpdateMissTracking();
                UpdateThreatTracking();
                UpdateTargetAwareness();
                UpdateFlightAndDamageStates(dt);
            }

            UpdateStressMeter(dt);
            FlushPendingHitReaction();
            UpdateDeferredDamageCallouts();
            PumpQueue();
        }

        private void HandleDebugHotkeys()
        {
            if (Plugin.WsoReloadKey != null &&
                Plugin.WsoReloadKey.Value != KeyCode.None &&
                Input.GetKeyDown(Plugin.WsoReloadKey.Value))
            {
                WsoVoiceLibrary.Reload();
                ShowTransientCaption($"Reloaded WSO clips: {WsoVoiceLibrary.GetMoodSummary()}", ComputeCurrentMood(), 3.5f);
            }

            if (Plugin.WsoTestKey != null &&
                Plugin.WsoTestKey.Value != KeyCode.None &&
                Input.GetKeyDown(Plugin.WsoTestKey.Value))
            {
                if (!IsWsoOnboard())
                {
                    ShowTransientCaption("WSO seat is empty — intercom offline", WsoMood.Calm, 2.5f, isSystemNotice: true);
                    return;
                }
                if (!WsoVoiceLibrary.HasAnyClips)
                {
                    ShowTransientCaption("No WSO voice clips loaded (check F:\\f4 voice line or F4_WSO_Voices)", WsoMood.Calm, 3.0f);
                    return;
                }
                TestCalloutSpec spec = WsoTestCycle[testCycleIndex % WsoTestCycle.Length];
                testCycleIndex++;
                PlayNow(spec.Tags, spec.Mood, WsoPriority.Normal, "test_cycle", 0f);
            }
        }

        private void SyncAudioSettings()
        {
            if (radioSource == null) return;
            float vol = Plugin.WsoVoiceVolume != null ? Mathf.Clamp(Plugin.WsoVoiceVolume.Value, 0f, 1.5f) : 0.95f;
            radioSource.volume = vol;

            bool filterOn = Plugin.WsoRadioFilter == null || Plugin.WsoRadioFilter.Value;
            if (hpFilter != null) hpFilter.enabled = filterOn;
            if (lpFilter != null) lpFilter.enabled = filterOn;
            if (distFilter != null) distFilter.enabled = filterOn;
        }

        private void UpdateSortieFlow(float elapsed)
        {
            if (!playedStartup && elapsed >= 2.4f)
            {
                playedStartup = true;
                Enqueue("flow_startup", WsoPriority.Ambient, 30f, "flow_startup", 6f);
            }

            if (!playedGearUp && elapsed >= 4.0f &&
                aircraft.radarAlt > 12f &&
                (aircraft.gearState == LandingGear.GearState.Retracting || aircraft.gearState == LandingGear.GearState.LockedRetracted))
            {
                playedGearUp = true;
                Enqueue("flow_gear_up", WsoPriority.Ambient, 20f, "flow_gear_up", 6f);
            }

            if (!playedScopeHot &&
                (playedGearUp || elapsed >= 8f) &&
                aircraft.radar != null &&
                aircraft.radar.activated &&
                (damageCtrl == null || !damageCtrl.IsRadarOffline))
            {
                playedScopeHot = true;
                Enqueue("flow_scope_hot", WsoPriority.Ambient, 20f, "flow_scope_hot", 8f);
            }

            if (wasAirborne)
            {
                float altMeters = Mathf.Max(0f, aircraft.transform.position.GlobalY());
                float tempK = Mathf.Max(216.65f, 288.15f - 0.0065f * altMeters);
                float speedOfSound = 20.05f * Mathf.Sqrt(tempK);
                float mach = Mathf.Max(0f, aircraft.speed) / Mathf.Max(250f, speedOfSound);
                if (!wasSupersonic && mach >= 1.02f)
                {
                    wasSupersonic = true;
                    Enqueue("flow_mach1", WsoPriority.Ambient, 45f, "flow_mach1", 5f);
                }
                else if (wasSupersonic && mach < 0.94f)
                {
                    wasSupersonic = false;
                }

                if (!wasMach2 && mach >= 2.00f)
                {
                    wasMach2 = true;
                    Enqueue("flow_mach2", WsoPriority.Ambient, 60f, "flow_mach2", 5f);
                }
                else if (wasMach2 && mach < 1.82f)
                {
                    wasMach2 = false;
                }
            }

            if (elapsed > 3.0f)
            {
                if (dragChuteCtrl == null) dragChuteCtrl = GetComponent<F4DragChuteController>();
                bool chuteNow = dragChuteCtrl != null && dragChuteCtrl.IsDeployed;
                if (chuteNow && !prevChuteDeployed)
                {
                    Enqueue("flow_chute", WsoPriority.Normal, 20f, "flow_chute", 5f);
                }
                prevChuteDeployed = chuteNow;
            }
        }

        private void UpdateWeaponUsage()
        {
            var stations = aircraft.weaponStations;
            if (stations == null) return;
            if (prevStationAmmo.Length != stations.Count ||
                prevStationInfos.Length != stations.Count ||
                prevStationLastFired.Length != stations.Count)
            {
                SnapshotWeaponStations();
                return;
            }

            bool anyOffensiveLeft = false;
            bool hadGunAmmo = false;
            int prevGunAmmoTotal = 0;
            int curGunAmmoTotal = 0;
            bool firedGunRecently = false;
            float nowSinceLoad = Time.timeSinceLevelLoad;

            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation ws = stations[i];
                if (ws == null) continue;

                WeaponInfo info = ws.WeaponInfo;
                int curAmmo = ws.Ammo;
                int prevAmmo = prevStationAmmo[i];
                float curLastFired = ws.LastFiredTime;
                float prevLastFired = prevStationLastFired[i];

                // Loadout / station weapon swap on the same slot index is not weapon firing.
                if (prevStationInfos[i] != info)
                {
                    prevStationInfos[i] = info;
                    prevStationAmmo[i] = curAmmo;
                    prevStationLastFired[i] = curLastFired;
                    continue;
                }

                bool actuallyFired = curLastFired > 0.01f &&
                    (curLastFired > prevLastFired + 0.0001f || (nowSinceLoad - curLastFired) < 0.25f);

                bool isOffensive = info != null && !info.gun && !info.cargo && !info.troops && !info.sling && !info.jammer;
                if (isOffensive)
                {
                    if (ws.FullAmmo > 0) hadOffensiveOrdnance = true;
                    if (curAmmo > 0) anyOffensiveLeft = true;
                }
                else if (info != null && info.gun && ws.FullAmmo > 0)
                {
                    hadGunAmmo = true;
                    prevGunAmmoTotal += prevAmmo;
                    curGunAmmoTotal += curAmmo;
                    if (actuallyFired) firedGunRecently = true;
                }

                if (curAmmo < prevAmmo)
                {
                    prevStationAmmo[i] = curAmmo;
                    prevStationLastFired[i] = curLastFired;

                    if (actuallyFired)
                    {
                        string tag = ClassifyWeaponTag(info);
                        if (!string.IsNullOrEmpty(tag))
                        {
                            WsoPriority prio = tag == "wpn_nuke" ? WsoPriority.High : WsoPriority.Normal;
                            float cd = (tag == "wpn_guns" || tag == "wpn_rockets") ? 8f : (tag == "wpn_nuke" ? 6f : 3.0f);
                            float ttl = tag == "wpn_nuke" ? 4.0f : 3.0f;
                            Enqueue(tag, prio, cd, tag, ttl);
                        }
                        lastWeaponFiredTime = Time.time;
                    }
                }
                else if (curAmmo > prevAmmo || curLastFired > prevLastFired + 0.0001f)
                {
                    prevStationAmmo[i] = curAmmo;
                    prevStationLastFired[i] = curLastFired;
                }
            }

            if (!playedGunsDry && firedGunRecently && hadGunAmmo && prevGunAmmoTotal > 0 && curGunAmmoTotal == 0 && Time.time - spawnTime > 6f)
            {
                playedGunsDry = true;
                Enqueue("bda_guns_dry", WsoPriority.High, 30f, "bda_guns_dry", 5f);
            }

            if (!playedWinchester && hadOffensiveOrdnance && !anyOffensiveLeft && Time.time - spawnTime > 6f)
            {
                playedWinchester = true;
                Enqueue("bda_winchester", WsoPriority.Normal, 30f, "bda_winchester", 6f);
            }
        }

        private void SnapshotWeaponStations()
        {
            var stations = aircraft?.weaponStations;
            if (stations == null)
            {
                prevStationAmmo = Array.Empty<int>();
                prevStationInfos = Array.Empty<WeaponInfo>();
                prevStationLastFired = Array.Empty<float>();
                return;
            }

            prevStationAmmo = new int[stations.Count];
            prevStationInfos = new WeaponInfo[stations.Count];
            prevStationLastFired = new float[stations.Count];
            for (int i = 0; i < stations.Count; i++)
            {
                var ws = stations[i];
                prevStationAmmo[i] = ws != null ? ws.Ammo : 0;
                prevStationInfos[i] = ws != null ? ws.WeaponInfo : null;
                prevStationLastFired[i] = ws != null ? ws.LastFiredTime : 0f;
            }
        }

        private string ClassifyWeaponTag(WeaponInfo info)
        {
            if (info == null) return null;
            if (info.nuclear) return "wpn_nuke";

            string label = ((info.weaponName ?? "") + " " + (info.shortName ?? "") + " " + info.name).ToLowerInvariant();
            if (label.Contains("lynchpin") || label.Contains("agr-18") ||
                label.Contains("kingpin") || label.Contains("agr-24") ||
                label.Contains("rocket") || label.Contains("ffar") ||
                label.Contains("mighty mouse") || label.Contains("hydra") ||
                label.Contains("zuni") || label.Contains("crv7") ||
                label.Contains("s-5") || label.Contains("s-8") ||
                label.Contains("s-13") || label.Contains("s-24"))
            {
                return "wpn_rockets";
            }

            if (info.gun) return "wpn_guns";
            if (info.bomb || info.glideBomb) return "wpn_pickle";
            if (!info.missile) return null;

            if (label.Contains("arad") || label.Contains("shrike") || label.Contains("anti-rad") || label.Contains("arm"))
                return "wpn_magnum";
            if (label.Contains("mmr") || label.Contains("irm") || label.Contains("sidewinder") || label.Contains("aim-9") || label.Contains("aam-1"))
                return "wpn_fox2";
            if (label.Contains("scimitar") || label.Contains("scythe") || label.Contains("sparrow") || label.Contains("aam-2") || label.Contains("aam-4") || label.Contains("aam") || info.overHorizon)
                return "wpn_fox1";
            if (label.Contains("agm") || label.Contains("ashm") || label.Contains("tusko") || label.Contains("maverick") || label.Contains("bullpup"))
                return "wpn_rifle";
            return null;
        }

        private static Unit ReadMissileTarget(Missile m)
        {
            if (m == null) return null;
            try
            {
                if (MissileTargetField != null)
                {
                    Unit u = MissileTargetField.GetValue(m) as Unit;
                    if (u != null) return u;
                }
            }
            catch { }
            try
            {
                if (m.targetID.IsValid && UnitRegistry.TryGetUnit(m.targetID, out Unit regUnit) && regUnit != null)
                    return regUnit;
            }
            catch { }
            return null;
        }

        private bool IsHostileTargetUnit(Unit unit)
        {
            if (unit == null || aircraft == null || unit == aircraft) return false;
            if (unit is Missile) return false;
            if (aircraft.NetworkHQ != null && unit.NetworkHQ != null && unit.NetworkHQ == aircraft.NetworkHQ)
                return false;
            return true;
        }

        private bool IsOwnedByLocalPlayer(Missile m)
        {
            if (m == null || aircraft == null) return false;
            if (activePlayerMissiles.ContainsKey(m)) return true;
            if (m.owner == aircraft) return true;
            if (m.ownerID.IsValid && aircraft.persistentID.IsValid && m.ownerID == aircraft.persistentID) return true;
            return false;
        }

        private bool IsUnitMatchedByRecentDetonation(Unit unit, float maxAgeSec, float extraMargin)
        {
            if (unit == null || recentDetonations.Count == 0) return false;
            Vector3 uPos = unit.transform.position;
            float uRad = Mathf.Max(0f, unit.maxRadius);
            for (int i = recentDetonations.Count - 1; i >= 0; i--)
            {
                var det = recentDetonations[i];
                if (Time.time - det.DetonatedAt > maxAgeSec) continue;
                if (det.RelativeUnit == unit || det.TargetUnit == unit) return true;
                float reach = Mathf.Max(22f, det.BlastRadius) + uRad + extraMargin;
                if ((uPos - det.WorldPos).sqrMagnitude <= reach * reach)
                    return true;
            }
            return false;
        }

        private bool IsUnitMatchedByPlayerMissile(Unit unit)
        {
            if (unit == null) return false;
            if (IsUnitMatchedByRecentDetonation(unit, 1.8f, 35f)) return true;

            Vector3 uPos = unit.transform.position;
            foreach (var kv in activePlayerMissiles)
            {
                Missile ms = kv.Key;
                TrackedPlayerMissile info = kv.Value;
                if (info != null && info.LastKnownTarget == unit) return true;
                if (ms != null)
                {
                    if (ReadMissileTarget(ms) == unit) return true;
                    float nearRange = Mathf.Max(160f, unit.maxRadius + 90f);
                    if ((ms.transform.position - uPos).sqrMagnitude <= nearRange * nearRange)
                        return true;
                }
                else if (info != null)
                {
                    float nearRange = Mathf.Max(120f, unit.maxRadius + 60f);
                    if ((info.LastKnownWorldPos - uPos).sqrMagnitude <= nearRange * nearRange)
                        return true;
                }
            }

            // Fallback when a missile deregistered right before delayed/splash damage was credited
            if (awaitingMissCheck && Time.time <= lastMissTriggerEligibleAt + 0.5f)
                return true;

            return false;
        }

        private void RecordMissileHit(Unit hitUnit)
        {
            if (!IsLocalPlayerActive()) return;
            lastPlayerHitTime = Time.time;
            salvoHadHit = true;
            awaitingMissCheck = false;

            // Don't queue "Direct hit" if the kill banner already fired for this impact
            if (Time.time - lastPlayerKillTime <= 1.2f) return;

            if (!pendingHitCallout)
            {
                pendingHitCallout = true;
                pendingHitCalloutAt = Time.time + 0.55f;
                pendingHitDisabledGraceUsed = false;
                pendingHitUnit = hitUnit;
            }
            else if (pendingHitUnit == null && hitUnit != null)
            {
                pendingHitUnit = hitUnit;
            }
        }

        private void HandleMissileDetonated(Missile missile, Unit relativeUnit, bool useUnit, Vector3 pos, bool armed, bool hitArmor, bool hitTerrain)
        {
            if (!IsLocalPlayerActive()) return;

            Vector3 worldPos;
            if (useUnit && relativeUnit != null)
            {
                worldPos = relativeUnit.transform.TransformPoint(pos);
            }
            else
            {
                worldPos = (Datum.origin != null ? Datum.origin.position : Vector3.zero) + pos;
            }

            // Detect ANY armed nuclear weapon detonation within visual range (ours, allied, or enemy)
            if (armed)
            {
                bool isNuclearDetonation = false;
                try
                {
                    WeaponInfo wi = missile.GetWeaponInfo();
                    if (wi != null && wi.nuclear) isNuclearDetonation = true;
                }
                catch { }
                if (isNuclearDetonation)
                {
                    HandleNuclearDetonation(worldPos);
                }
            }

            if (!IsOwnedByLocalPlayer(missile)) return;

            Unit targetUnit = ReadMissileTarget(missile);
            if (activePlayerMissiles.TryGetValue(missile, out TrackedPlayerMissile tracked) && tracked != null)
            {
                if (targetUnit == null) targetUnit = tracked.LastKnownTarget;
            }

            float yield = 0f;
            try { yield = missile.GetYield(); } catch { }
            if (yield <= 0f && tracked != null) yield = tracked.BlastYield;
            float blastRadius = Mathf.Pow(Mathf.Max(1f, yield), 0.3333f) * 20f;

            recentDetonations.Add(new RecentMissileDetonation
            {
                DetonatedAt = Time.time,
                WorldPos = worldPos,
                RelativeUnit = relativeUnit,
                TargetUnit = targetUnit,
                BlastRadius = blastRadius,
                Armed = armed,
                HitArmor = hitArmor,
                HitTerrain = hitTerrain
            });

            if (!armed) return;

            // Friendly-fire direct impact detection (works on MP clients as well as SP/Host)
            if (hitArmor && !hitTerrain && relativeUnit != null && relativeUnit != aircraft &&
                !(relativeUnit is Missile) && aircraft.NetworkHQ != null && relativeUnit.NetworkHQ == aircraft.NetworkHQ)
            {
                Enqueue("warn_friendly_fire", WsoPriority.Critical, 10f, "warn_friendly_fire", 3.5f);
                return;
            }

            // 1. Direct armor/airframe impact on a unit (guaranteed hit on both SP and MP clients)
            if (hitArmor && !hitTerrain)
            {
                Unit hitCandidate = relativeUnit ?? targetUnit;
                if (hitCandidate == null || IsHostileTargetUnit(hitCandidate))
                {
                    RecordMissileHit(hitCandidate);
                    return;
                }
            }

            // 2. Airburst proximity-fuse detonation right on a hostile unit
            if (!hitTerrain && useUnit && relativeUnit != null && IsHostileTargetUnit(relativeUnit))
            {
                float closeProxRadius = relativeUnit.maxRadius + Mathf.Clamp(blastRadius * 0.35f, 6f, 18f);
                if (pos.magnitude <= closeProxRadius)
                {
                    RecordMissileHit(relativeUnit);
                }
            }
        }

        private void HandleUnitRecordDamage(Unit damagedUnit, PersistentID dealerID, float damageAmount)
        {
            if (!IsLocalPlayerActive() || aircraft == null || damagedUnit == null) return;
            if (!dealerID.IsValid || !aircraft.persistentID.IsValid || dealerID != aircraft.persistentID) return;

            if (damagedUnit != aircraft && !(damagedUnit is Missile) &&
                aircraft.NetworkHQ != null && damagedUnit.NetworkHQ == aircraft.NetworkHQ &&
                damageAmount >= 1.5f)
            {
                Enqueue("warn_friendly_fire", WsoPriority.Critical, 10f, "warn_friendly_fire", 3.5f);
                return;
            }

            if (!IsHostileTargetUnit(damagedUnit)) return;
            if (!IsUnitMatchedByPlayerMissile(damagedUnit)) return;

            RecordMissileHit(damagedUnit);
        }

        private void HandleClientUnitDamaged(Unit damagedUnit, float totalDamage)
        {
            if (!IsLocalPlayerActive() || aircraft == null || damagedUnit == null) return;
            if (!IsHostileTargetUnit(damagedUnit)) return;
            if (!IsUnitMatchedByRecentDetonation(damagedUnit, 1.25f, 25f)) return;

            RecordMissileHit(damagedUnit);
        }

        private void UpdateMissTracking()
        {
            // 1. Prune expired recent detonations
            for (int i = recentDetonations.Count - 1; i >= 0; i--)
            {
                if (Time.time - recentDetonations[i].DetonatedAt > 2.5f)
                    recentDetonations.RemoveAt(i);
            }

            // 2. Refresh live target & world position of in-flight player missiles and clean up destroyed entries
            if (activePlayerMissiles.Count > 0)
            {
                scratchExpiredMissiles.Clear();
                foreach (var kv in activePlayerMissiles)
                {
                    Missile ms = kv.Key;
                    TrackedPlayerMissile info = kv.Value;
                    if (ms == null || ms.disabled)
                    {
                        scratchExpiredMissiles.Add(ms);
                        continue;
                    }
                    if (info != null)
                    {
                        Unit liveTarget = ReadMissileTarget(ms);
                        if (liveTarget != null) info.LastKnownTarget = liveTarget;
                        info.LastKnownWorldPos = ms.transform.position;
                    }
                }
                for (int i = 0; i < scratchExpiredMissiles.Count; i++)
                {
                    if (activePlayerMissiles.Remove(scratchExpiredMissiles[i]) && activePlayerMissiles.Count == 0)
                        lastMissTriggerEligibleAt = Mathf.Max(lastMissTriggerEligibleAt, Time.time + 0.95f);
                }
                scratchExpiredMissiles.Clear();
            }

            // 3. Emit non-lethal "Direct hit" BDA if a missile hit a target and it survived past the kill-check window
            if (pendingHitCallout && Time.time >= pendingHitCalloutAt)
            {
                if (pendingHitUnit != null && pendingHitUnit.disabled && !pendingHitDisabledGraceUsed)
                {
                    pendingHitDisabledGraceUsed = true;
                    pendingHitCalloutAt = Time.time + 0.35f;
                }
                else
                {
                    pendingHitCallout = false;
                    pendingHitUnit = null;
                    pendingHitDisabledGraceUsed = false;

                    if (Time.time - lastPlayerKillTime > 1.5f)
                    {
                        lastBdaHitSpokenTime = Time.time;
                        currentStress01 = Mathf.Max(0f, currentStress01 - 0.06f);
                        Enqueue("bda_hit", WsoPriority.Normal, 5.5f, "bda_hit", 4.5f);
                    }
                }
            }

            // 4. Only call "No joy, missed" if the entire salvo finished with ZERO hits and ZERO kills
            if (!awaitingMissCheck || activePlayerMissiles.Count > 0) return;
            if (Time.time < lastMissTriggerEligibleAt) return;

            awaitingMissCheck = false;
            if (!salvoHadHit &&
                !pendingHitCallout &&
                Time.time - lastPlayerKillTime > 3.0f &&
                Time.time - lastPlayerHitTime > 3.0f &&
                (missileWarning == null || missileWarning.knownMissiles.Count == 0))
            {
                Enqueue("bda_miss", WsoPriority.Normal, 24f, "bda_miss", 4.5f);
            }
        }

        private void UpdateThreatTracking()
        {
            if (missileWarning == null)
                missileWarning = aircraft.GetMissileWarningSystem() ?? aircraft.GetComponent<MissileWarning>();
            if (missileWarning == null) return;

            var known = missileWarning.knownMissiles;
            int count = known != null ? known.Count : 0;

            if (count >= 2 && prevKnownMissileCount < 2)
            {
                Enqueue("multi_launch", WsoPriority.Critical, 7f, "multi_launch", 2.5f);
            }
            prevKnownMissileCount = count;

            if (known != null)
            {
                for (int i = 0; i < known.Count; i++)
                {
                    Missile ms = known[i];
                    if (ms == null || ms.disabled) continue;

                    if (!trackedMissiles.ContainsKey(ms))
                    {
                        trackedMissiles[ms] = Time.time;
                        CallMissileLaunch(ms);
                    }
                    else
                    {
                        float dist = Vector3.Distance(ms.transform.position, aircraft.transform.position);
                        float age = Time.time - trackedMissiles[ms];
                        if (dist < 4400f && dist > 2400f && age > 2.2f && alertedMidDefendMissiles.Add(ms.persistentID))
                        {
                            Enqueue("evade_defend", WsoPriority.High, 10f, "evade_defend", 2.5f);
                        }
                        if (dist < 2400f && alertedCountermeasureMissiles.Add(ms.persistentID))
                        {
                            bool cmQueued = TryEnqueueCountermeasure(ms);
                            if (!cmQueued && dist < 2100f && alertedBreakMissiles.Add(ms.persistentID))
                                EnqueueBreakEvade(ms);
                        }
                        if (dist < 1450f && alertedBreakMissiles.Add(ms.persistentID))
                        {
                            EnqueueBreakEvade(ms);
                        }
                    }
                }
            }

            if (trackedMissiles.Count > 0)
            {
                var toRemove = new List<Missile>();
                foreach (var kv in trackedMissiles)
                {
                    if (kv.Key == null || kv.Key.disabled || (known != null && !known.Contains(kv.Key)))
                        toRemove.Add(kv.Key);
                }
                foreach (Missile gone in toRemove)
                {
                    trackedMissiles.Remove(gone);
                    if (gone != null)
                    {
                        alertedMidDefendMissiles.Remove(gone.persistentID);
                        alertedCountermeasureMissiles.Remove(gone.persistentID);
                        alertedBreakMissiles.Remove(gone.persistentID);
                    }
                }
                if (trackedMissiles.Count == 0 && Time.time - lastHitTime > 3.5f && Time.time - lastThreatClearedTime > 8f)
                {
                    lastThreatClearedTime = Time.time;
                    Enqueue("threat_clear", WsoPriority.Normal, 8f, "threat_clear", 4f);
                }
            }
        }

        private void CallMissileLaunch(Missile ms)
        {
            bool isSam = true;
            if (UnitRegistry.TryGetUnit(ms.ownerID, out Unit shooter) && shooter is Aircraft)
                isSam = false;

            string prefix = isSam ? "sam_launch" : "missile_launch";
            string clockTag = ComputeClockTag(ms.transform.position);
            string altTag = ComputeAltitudeOrProximityTag(ms.transform.position, closeRangeMeters: 2500f);

            EnqueueCallout(new[] { prefix, clockTag, altTag }, ComputeCurrentMood(), WsoPriority.Critical, "msl_" + ms.persistentID.Id, 4f, 3.0f);
        }

        private bool TryEnqueueCountermeasure(Missile ms)
        {
            if (ms == null) return false;
            string seeker = string.Empty;
            try { seeker = ms.GetSeekerType(); } catch { }

            bool isIr = string.Equals(seeker, "IR", StringComparison.OrdinalIgnoreCase);
            bool isRadar = string.Equals(seeker, "ARH", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(seeker, "SARH", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(seeker, "ARAD", StringComparison.OrdinalIgnoreCase);

            // Fallback only if GetSeekerType() returned empty
            if (!isIr && !isRadar)
            {
                isIr = ms.seekerMode == Missile.SeekerMode.passive;
                isRadar = ms.seekerMode == Missile.SeekerMode.activeLock || ms.seekerMode == Missile.SeekerMode.activeSearch;
            }

            if (isIr)
            {
                if (hadExpendableCm && lastExpendableCmAmmo == 0 && WsoVoiceLibrary.HasTagInAnyMood("warn_cm_empty"))
                {
                    if (!IsEventOnCooldown("warn_cm_empty"))
                    {
                        Enqueue("warn_cm_empty", WsoPriority.Critical, 20f, "warn_cm_empty", 3.0f);
                    }
                    return false;
                }
                if (IsEventOnCooldown("evade_cm") || IsEventOnCooldown("wso_auto_flare")) return false;
                if (WsoVoiceLibrary.HasTagInAnyMood("evade_flare"))
                {
                    Enqueue("evade_flare", WsoPriority.Critical, 8f, "evade_cm", 2.5f);
                    return true;
                }
            }
            if (isRadar)
            {
                if (IsEventOnCooldown("evade_cm") || IsEventOnCooldown("wso_auto_ecm")) return false;
                if (WsoVoiceLibrary.HasTagInAnyMood("evade_chaff"))
                {
                    Enqueue("evade_chaff", WsoPriority.Critical, 8f, "evade_cm", 2.5f);
                    return true;
                }
            }
            return false;
        }

        private void EnqueueBreakEvade(Missile ms)
        {
            Vector3 rel = aircraft.transform.InverseTransformPoint(ms.transform.position);
            string breakTag = rel.x >= 0f ? "evade_break_right" : "evade_break_left";
            Enqueue(breakTag, WsoPriority.Critical, 6.5f, "evade_break", 2.5f);
        }

        private bool TryGetFactionKnownLocalPosition(Unit enemy, out Vector3 knownLocalPos)
        {
            knownLocalPos = Vector3.zero;
            if (enemy == null || aircraft == null || aircraft.NetworkHQ == null)
                return false;

            if (!aircraft.NetworkHQ.TryGetKnownPosition(enemy, out GlobalPosition knownPos))
                return false;

            knownLocalPos = knownPos.ToLocalPosition();
            return true;
        }

        private void UpdateTargetAwareness()
        {
            if (Time.time - lastRadarScanCheck < 1.5f) return;
            lastRadarScanCheck = Time.time;

            scratchNewBandits.Clear();

            if (aircraft.weaponManager != null)
            {
                var targets = aircraft.weaponManager.GetTargetList();
                if (targets != null)
                {
                    for (int i = 0; i < targets.Count; i++)
                    {
                        Unit u = targets[i];
                        if (u == null || u.disabled) continue;
                        if (aircraft.NetworkHQ != null && u.NetworkHQ == aircraft.NetworkHQ) continue;
                        if (!TryGetFactionKnownLocalPosition(u, out _)) continue;
                        if (!announcedTargets.Add(u.persistentID)) continue;

                        if (u is Aircraft)
                            scratchNewBandits.Add(u);
                        else
                            AnnounceContact(u, allowSixWarning: false);
                    }
                }
            }

            if (aircraft.NetworkHQ != null)
            {
                foreach (var kv in aircraft.NetworkHQ.trackingDatabase)
                {
                    if (announcedTargets.Contains(kv.Key)) continue;
                    TrackingInfo info = kv.Value;
                    if (info == null || !info.TryGetUnit(out Unit enemy) || enemy == null || enemy.disabled) continue;
                    if (enemy.NetworkHQ == null || enemy.NetworkHQ == aircraft.NetworkHQ) continue;
                    if (!TryGetFactionKnownLocalPosition(enemy, out Vector3 knownPos)) continue;

                    float dist = Vector3.Distance(knownPos, aircraft.transform.position);
                    if (enemy is Aircraft && dist < 13000f)
                    {
                        announcedTargets.Add(kv.Key);
                        scratchNewBandits.Add(enemy);
                    }
                    else if (!(enemy is Aircraft) && dist < 8500f && IsAirDefenseUnit(enemy))
                    {
                        announcedTargets.Add(kv.Key);
                        AnnounceContact(enemy, allowSixWarning: false);
                    }
                }
            }

            if (scratchNewBandits.Count == 1)
            {
                AnnounceContact(scratchNewBandits[0], allowSixWarning: true);
            }
            else if (scratchNewBandits.Count >= 2)
            {
                Unit rearThreat = null;
                for (int i = 0; i < scratchNewBandits.Count; i++)
                {
                    Unit b = scratchNewBandits[i];
                    if (!TryGetFactionKnownLocalPosition(b, out Vector3 knownPos)) continue;
                    float dist = Vector3.Distance(knownPos, aircraft.transform.position);
                    string clockTag = ComputeClockTag(knownPos);
                    if (dist < 4200f && (clockTag == "clock_05" || clockTag == "clock_06" || clockTag == "clock_07"))
                    {
                        rearThreat = b;
                        break;
                    }
                }

                if (rearThreat != null)
                    AnnounceContact(rearThreat, allowSixWarning: true);
                else
                    EnqueueCallout(new[] { "contact_bandit_multi" }, ComputeCurrentMood(), WsoPriority.Normal, "contact_air", 12f, 4.0f);
            }
        }

        private void AnnounceContact(Unit enemy, bool allowSixWarning)
        {
            if (enemy == null || enemy.disabled) return;
            if (!TryGetFactionKnownLocalPosition(enemy, out Vector3 knownPos)) return;
            float dist = Vector3.Distance(knownPos, aircraft.transform.position);

            if (enemy is Aircraft)
            {
                string clockTag = ComputeClockTag(knownPos);
                if (allowSixWarning && dist < 4200f && (clockTag == "clock_05" || clockTag == "clock_06" || clockTag == "clock_07"))
                {
                    EnqueueCallout(new[] { "six_warning", clockTag }, ComputeCurrentMood(), WsoPriority.High, "six_warn", 10f, 3.0f);
                    return;
                }

                string altTag = ComputeAltitudeOrProximityTag(knownPos, closeRangeMeters: 3000f);
                EnqueueCallout(new[] { "contact_bandit", clockTag, altTag }, ComputeCurrentMood(), WsoPriority.Normal, "contact_air", 12f, 4.0f);
                return;
            }

            if (IsAirDefenseUnit(enemy))
            {
                string clockTag = ComputeClockTag(knownPos);
                EnqueueCallout(new[] { "contact_sam", clockTag }, ComputeCurrentMood(), WsoPriority.Normal, "contact_sam", 16f, 4.0f);
            }
        }

        private static bool IsAirDefenseUnit(Unit u)
        {
            if (u == null) return false;
            if (u.radar != null) return true;
            string name = (u.unitName ?? u.definition?.unitName ?? u.definition?.jsonKey ?? string.Empty).ToLowerInvariant();
            return IsAirDefenseName(name);
        }

        private static bool IsAirDefenseUnit(PersistentUnit pu)
        {
            if (pu == null) return false;
            if (pu.unit != null && IsAirDefenseUnit(pu.unit)) return true;
            string name = ((pu.definition?.unitName ?? "") + " " + (pu.definition?.jsonKey ?? "") + " " + (pu.definition?.code ?? "")).ToLowerInvariant();
            return IsAirDefenseName(name);
        }

        private static bool IsAirDefenseName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.Contains("sam") || name.Contains("aaa") || name.Contains("spaa") ||
                   name.Contains("boltstrike") || name.Contains("stratolance") || name.Contains("anvil") ||
                   name.Contains("linebreaker") || name.Contains("shorad") || name.Contains("radar") ||
                   name.Contains("hlr");
        }

        private bool TryReadExpendableCountermeasureAmmo(out int curAmmo, out int maxAmmo)
        {
            curAmmo = 0;
            maxAmmo = 0;
            if (aircraft == null) return false;

            // 1. Primary: read live Countermeasure components directly (!chargeable -> FlareEjector / expendables).
            //    This avoids two vanilla CountermeasureStation quirks:
            //    (a) CountermeasureStation constructor leaves station.maxAmmo == 0 at spawn when only 1 dispenser exists;
            //    (b) FlareEjector.EjectFlare() decrements cm.ammo asynchronously one FixedUpdate after station.CountAmmo().
            if (cachedExpendableCms == null || cachedExpendableCms.Length == 0)
            {
                var allCms = aircraft.GetComponentsInChildren<Countermeasure>(true);
                if (allCms != null && allCms.Length > 0)
                {
                    var expendables = new List<Countermeasure>(allCms.Length);
                    for (int i = 0; i < allCms.Length; i++)
                    {
                        Countermeasure cm = allCms[i];
                        if (cm != null && !cm.chargeable)
                            expendables.Add(cm);
                    }
                    cachedExpendableCms = expendables.ToArray();
                }
            }

            if (cachedExpendableCms != null && cachedExpendableCms.Length > 0)
            {
                bool foundAny = false;
                for (int i = 0; i < cachedExpendableCms.Length; i++)
                {
                    Countermeasure cm = cachedExpendableCms[i];
                    if (cm == null) continue;
                    foundAny = true;
                    int liveAmmo = Mathf.Max(0, cm.ammo);
                    int liveMax = liveAmmo;
                    if (cm is FlareEjector fe)
                    {
                        int feMax = fe.GetMaxAmmo();
                        if (feMax > liveMax) liveMax = feMax;
                    }
                    curAmmo += liveAmmo;
                    maxAmmo += liveMax;
                }
                if (foundAny)
                {
                    if (maxAmmo > cachedExpendableCmPeakMax) cachedExpendableCmPeakMax = maxAmmo;
                    if (cachedExpendableCmPeakMax > maxAmmo) maxAmmo = cachedExpendableCmPeakMax;
                    if (maxAmmo > 0) return true;
                }
            }

            // 2. Fallback: inspect CountermeasureManager.countermeasureStations directly (including inner countermeasures list)
            if (aircraft.countermeasureManager != null && CmStationsField != null)
            {
                try
                {
                    if (CmStationsField.GetValue(aircraft.countermeasureManager) is System.Collections.IList stations)
                    {
                        bool foundExpendable = false;
                        for (int i = 0; i < stations.Count; i++)
                        {
                            object st = stations[i];
                            if (st == null) continue;

                            if (CmStationCountermeasuresField != null &&
                                CmStationCountermeasuresField.GetValue(st) is System.Collections.IList cmList &&
                                cmList.Count > 0)
                            {
                                for (int j = 0; j < cmList.Count; j++)
                                {
                                    if (cmList[j] is Countermeasure cm && cm != null && !cm.chargeable)
                                    {
                                        foundExpendable = true;
                                        int liveAmmo = Mathf.Max(0, cm.ammo);
                                        int liveMax = (cm is FlareEjector fe && fe.GetMaxAmmo() > 0) ? fe.GetMaxAmmo() : liveAmmo;
                                        curAmmo += liveAmmo;
                                        maxAmmo += Mathf.Max(liveMax, liveAmmo);
                                    }
                                }
                                continue;
                            }

                            if (CmStationAmmoField != null && CmStationMaxAmmoField != null)
                            {
                                int stAmmo = Mathf.Max(0, (int)CmStationAmmoField.GetValue(st));
                                int stMax = Mathf.Max((int)CmStationMaxAmmoField.GetValue(st), stAmmo);
                                if (stMax <= 0) continue;
                                foundExpendable = true;
                                maxAmmo += stMax;
                                curAmmo += stAmmo;
                            }
                        }
                        if (foundExpendable)
                        {
                            if (maxAmmo > cachedExpendableCmPeakMax) cachedExpendableCmPeakMax = maxAmmo;
                            if (cachedExpendableCmPeakMax > maxAmmo) maxAmmo = cachedExpendableCmPeakMax;
                            if (maxAmmo > 0) return true;
                        }
                    }
                }
                catch { }
            }

            return false;
        }

        private void UpdateEngineOutAndCountermeasureStates()
        {
            // 1. Expendable countermeasure depletion (flares/chaff dry)
            if (TryReadExpendableCountermeasureAmmo(out int cmCur, out int cmMax) && cmMax > 0)
            {
                if (cmCur > 0)
                {
                    hadExpendableCm = true;
                    playedCmEmpty = false;
                    pendingCmEmptyCallout = false;
                }
                if (hadExpendableCm && prevExpendableCmAmmo > 0 && cmCur == 0 && !playedCmEmpty && Time.time - spawnTime > 5f)
                {
                    pendingCmEmptyCallout = true;
                }
                prevExpendableCmAmmo = cmCur;
                lastExpendableCmAmmo = cmCur;
            }

            // 2. Active fuel-tank / turbojet fire monitoring (supplements single-hit fireDamage detection)
            if (Time.time - spawnTime > 4.0f)
            {
                if (cachedTurbojets == null || cachedTurbojets.Length == 0)
                    cachedTurbojets = aircraft.GetComponentsInChildren<Turbojet>(true);
                if (cachedFuelTanks == null || cachedFuelTanks.Length == 0)
                    cachedFuelTanks = aircraft.GetComponentsInChildren<FuelTank>(true);

                bool anyFireNow = false;
                if (cachedTurbojets != null)
                {
                    for (int i = 0; i < cachedTurbojets.Length; i++)
                    {
                        if (cachedTurbojets[i] != null && cachedTurbojets[i].engineFire)
                        {
                            anyFireNow = true;
                            break;
                        }
                    }
                }
                if (!anyFireNow && cachedFuelTanks != null && FuelTankOnFireField != null)
                {
                    for (int i = 0; i < cachedFuelTanks.Length; i++)
                    {
                        FuelTank ft = cachedFuelTanks[i];
                        if (ft == null) continue;
                        try
                        {
                            if ((bool)FuelTankOnFireField.GetValue(ft))
                            {
                                anyFireNow = true;
                                break;
                            }
                        }
                        catch { }
                    }
                }

                if (anyFireNow && !announcedEngineFire)
                {
                    pendingEngineFireCallout = true;
                }
                else if (!anyFireNow)
                {
                    announcedEngineFire = false;
                    pendingEngineFireCallout = false;
                }
            }

            // 3. Single / Dual J79 engine loss (strictly ignores negative-G starvation & recoverable compressor stalls)
            if (Time.time - spawnTime <= 4.0f || !wasAirborne || aircraft.fuelLevel <= 0.02f)
                return;
            if (flightBehaviour != null && flightBehaviour.IsFuelStarved)
                return;

            if (cachedTurbojets == null || cachedTurbojets.Length == 0)
            {
                cachedTurbojets = aircraft.GetComponentsInChildren<Turbojet>(true);
            }
            if (cachedTurbojets == null || cachedTurbojets.Length == 0) return;

            int totalEngines = 0;
            int deadEngines = 0;
            for (int i = 0; i < cachedTurbojets.Length; i++)
            {
                Turbojet tj = cachedTurbojets[i];
                if (tj == null) continue;
                totalEngines++;

                bool operable = true;
                float condition = 1f;
                try
                {
                    if (TurbojetOperableField != null) operable = (bool)TurbojetOperableField.GetValue(tj);
                    if (TurbojetConditionField != null) condition = (float)TurbojetConditionField.GetValue(tj);
                }
                catch { }

                bool stallTemporary = false;
                if (flightBehaviour != null && condition > 0.01f)
                {
                    if (i == 0 && (flightBehaviour.IsCompressorStalledL || flightBehaviour.IsCompressorFlamedOutL))
                        stallTemporary = true;
                    else if (i == 1 && (flightBehaviour.IsCompressorStalledR || flightBehaviour.IsCompressorFlamedOutR))
                        stallTemporary = true;
                }

                if (!stallTemporary && (!operable || condition <= 0.01f))
                {
                    deadEngines++;
                }
            }

            liveTotalEngines = totalEngines;
            prevDeadEngineCount = deadEngines;
            if (deadEngines < announcedDeadEngineCount)
                announcedDeadEngineCount = deadEngines;
        }

        private void UpdateDeferredDamageCallouts()
        {
            if (pendingHitActive || IsDamageVoiceProtected()) return;

            bool radioBusy = radioSource != null && radioSource.isPlaying && Time.time < currentPlayingEndTime;
            bool canPlayCritical = !radioBusy || currentPlayingPriority < WsoPriority.Critical;

            if (canPlayCritical)
            {
                // 1. Countermeasures dry (flares empty)
                if (pendingCmEmptyCallout && !playedCmEmpty)
                {
                    playedCmEmpty = true;
                    pendingCmEmptyCallout = false;
                    if (!IsEventOnCooldown("warn_cm_empty"))
                    {
                        PlayNow(new[] { "warn_cm_empty" }, ComputeCurrentMood(), WsoPriority.Critical, "warn_cm_empty", 25f);
                        return;
                    }
                }

                // 2. Dual / Single J79 engine failure (deferred cleanly past initial hit reaction instead of dropped)
                if (prevDeadEngineCount > announcedDeadEngineCount)
                {
                    if (liveTotalEngines >= 2 && prevDeadEngineCount >= liveTotalEngines)
                    {
                        announcedDeadEngineCount = prevDeadEngineCount;
                        PlayNow(new[] { "sys_both_engines_out" }, ComputeCurrentMood(), WsoPriority.Critical, "sys_both_engines_out", 25f);
                        return;
                    }
                    if (prevDeadEngineCount >= 1 && announcedDeadEngineCount == 0)
                    {
                        announcedDeadEngineCount = prevDeadEngineCount;
                        PlayNow(new[] { "sys_engine_out" }, ComputeCurrentMood(), WsoPriority.Critical, "sys_engine_out", 22f);
                        return;
                    }
                }

                // 3. Engine / Fuel fire
                if (pendingEngineFireCallout && !announcedEngineFire)
                {
                    pendingEngineFireCallout = false;
                    announcedEngineFire = true;
                    if (!IsEventOnCooldown("sys_engine_fire"))
                    {
                        WsoMood fireMood = IsWsoWounded() ? WsoMood.Wounded : WsoMood.Panicked;
                        PlayNow(new[] { "sys_engine_fire" }, fireMood, WsoPriority.Critical, "sys_engine_fire", 14f);
                        return;
                    }
                }

                // 4. Pilot check-up ("Pilot! You okay up there?!")
                if (pendingPilotCheckCallout)
                {
                    if (Time.time > pendingPilotCheckDeadline || !IsFrontPilotAlive())
                    {
                        pendingPilotCheckCallout = false;
                    }
                    else if (!IsEventOnCooldown("wso_check_pilot") && WsoVoiceLibrary.HasTagInAnyMood("wso_check_pilot"))
                    {
                        pendingPilotCheckCallout = false;
                        WsoMood checkMood = IsWsoWounded() ? WsoMood.Wounded : ComputeCurrentMood();
                        PlayNow(new[] { "wso_check_pilot" }, checkMood, WsoPriority.Critical, "wso_check_pilot", 18f);
                        return;
                    }
                }
            }

            if (radioBusy) return;

            // 5. Shattered canopy (fires cleanly right after hit reaction finishes instead of being lost to suppressPostHitChatter)
            if (pendingCanopyLostCallout && !announcedCanopyLost)
            {
                pendingCanopyLostCallout = false;
                announcedCanopyLost = true;
                PlayNow(new[] { "sys_canopy_gone" }, ComputeCurrentMood(), WsoPriority.High, "sys_canopy_gone", 30f);
                return;
            }

            // 6. Radar / Avionics offline (same — guaranteed to announce right after hit reaction finishes)
            if (pendingRadarOfflineCallout && !announcedRadarOffline)
            {
                pendingRadarOfflineCallout = false;
                announcedRadarOffline = true;
                PlayNow(new[] { "sys_avionics_out" }, ComputeCurrentMood(), WsoPriority.High, "sys_avionics_out", 30f);
            }
        }

        private void UpdateFlightAndDamageStates(float dt)
        {
            if (!playedBingo && wasAirborne && aircraft.fuelLevel > 0.01f && aircraft.fuelLevel < 0.22f)
            {
                playedBingo = true;
                Enqueue("warn_bingo", WsoPriority.High, 60f, "warn_bingo", 6f);
            }

            if (!playedRtb && wasAirborne && (playedBingo || playedWinchester || currentWounded) && aircraft.speed > 60f)
            {
                var hq = aircraft.NetworkHQ;
                Airbase home = hq != null ? hq.GetNearestAirbase(aircraft.transform.position) : null;
                if (home != null && Vector3.Distance(home.transform.position, aircraft.transform.position) < 9000f &&
                    Vector3.Dot(aircraft.transform.forward, (home.transform.position - aircraft.transform.position).normalized) > 0.65f)
                {
                    playedRtb = true;
                    Enqueue("flow_rtb", WsoPriority.Ambient, 45f, "flow_rtb", 6f);
                }
            }

            bool suppressPostHitChatter = pendingHitActive || IsDamageVoiceProtected() || (Time.time - lastDamageVoiceTime < 4.5f);

            // Track front pilot HP drops (catches blast/shrapnel/G-force injury even if Pilot.ApplyDamage wasn't the primary hit)
            float curFrontPilotHp = ReadFrontPilotHp();
            if (curFrontPilotHp >= 0f)
            {
                if (prevFrontPilotHp > 0f && (prevFrontPilotHp - curFrontPilotHp) >= 2.5f && IsFrontPilotAlive() && Time.time - spawnTime > 2.5f)
                {
                    ArmPilotCheckCallout();
                }
                prevFrontPilotHp = curFrontPilotHp;
            }

            bool stalledNow = flightBehaviour != null && (flightBehaviour.IsCompressorStalledL || flightBehaviour.IsCompressorStalledR);
            if (stalledNow)
            {
                if (!prevWasStalled && !pendingHitActive && !IsDamageVoiceProtected())
                {
                    prevWasStalled = true;
                    Enqueue("sys_comp_stall", WsoPriority.High, 15f, "sys_comp_stall", 3.0f);
                }
            }
            else
            {
                prevWasStalled = false;
            }

            bool fuelStarvedNow = flightBehaviour != null && flightBehaviour.IsFuelStarved;
            if (fuelStarvedNow)
            {
                if (!prevFuelStarved && wasAirborne && aircraft.fuelLevel > 0.03f && !pendingHitActive && !IsDamageVoiceProtected())
                {
                    prevFuelStarved = true;
                    Enqueue("warn_fuel_starved", WsoPriority.High, 14f, "warn_fuel_starved", 3.0f);
                }
            }
            else
            {
                prevFuelStarved = false;
            }

            UpdateEngineOutAndCountermeasureStates();

            bool woundedNow = IsWsoWounded();
            if (woundedNow && !prevWounded)
            {
                currentWounded = true;
                currentStress01 = Mathf.Max(currentStress01, 0.86f);
                if (!pendingHitActive && !IsDamageVoiceProtected())
                    EnqueueCallout(new[] { "wounded_pain" }, WsoMood.Wounded, WsoPriority.Critical, "wounded_pain", 10f, 3.5f, forceInterrupt: true);
            }
            else if (woundedNow && !suppressPostHitChatter && (missileWarning == null || missileWarning.knownMissiles.Count == 0))
            {
                if (WsoVoiceLibrary.HasTagInAnyMood("wounded_breathe"))
                    Enqueue("wounded_breathe", WsoPriority.Ambient, 22f, "wounded_breathe", 3.0f);
            }
            prevWounded = woundedNow;

            bool radarOffline = damageCtrl != null && damageCtrl.IsRadarOffline;
            if (radarOffline && !prevRadarOffline && !announcedRadarOffline)
                pendingRadarOfflineCallout = true;
            else if (!radarOffline)
            {
                announcedRadarOffline = false;
                pendingRadarOfflineCallout = false;
            }
            prevRadarOffline = radarOffline;

            bool canopyLost = damageCtrl != null && damageCtrl.CockpitDamage01 >= 0.55f;
            if (canopyLost && !prevCanopyLost && !announcedCanopyLost)
                pendingCanopyLostCallout = true;
            else if (!canopyLost && damageCtrl != null && damageCtrl.CockpitDamage01 < 0.30f)
            {
                announcedCanopyLost = false;
                pendingCanopyLostCallout = false;
            }
            prevCanopyLost = canopyLost;

            if (aircraft.gForce > 7.8f)
            {
                overGDuration += dt;
                if (overGDuration > 0.9f && !suppressPostHitChatter)
                    Enqueue("warn_over_g", WsoPriority.High, 16f, "warn_over_g", 2.5f);
            }
            else
            {
                overGDuration = 0f;
            }

            float sinkRate = aircraft.rb != null ? -aircraft.rb.linearVelocity.y : 0f;
            bool gearDown = aircraft.gearState == LandingGear.GearState.LockedExtended || aircraft.gearState == LandingGear.GearState.Extending;
            if (wasAirborne && !gearDown && !pendingHitActive && !IsDamageVoiceProtected() &&
                aircraft.radarAlt > 5f && aircraft.radarAlt < 90f && sinkRate > 28f && aircraft.speed > 75f)
            {
                Enqueue("warn_pull_up", WsoPriority.Critical, 8f, "warn_pull_up", 2.0f);
            }

            if (wasAirborne && !gearDown && !currentWounded && !suppressPostHitChatter &&
                aircraft.radarAlt > 6f && aircraft.radarAlt < 60f &&
                aircraft.speed > 215f && sinkRate < 18f && trackedMissiles.Count == 0)
            {
                lowLevelTimer += dt;
                if (lowLevelTimer >= 2.2f)
                {
                    lowLevelTimer = 0f;
                    Enqueue("flow_low_level", WsoPriority.Ambient, 55f, "flow_low_level", 4.0f);
                }
            }
            else
            {
                lowLevelTimer = 0f;
            }

            float detachedRatio = aircraft.partDamageTracker != null ? aircraft.partDamageTracker.GetDetachedRatio() : 0f;
            if (wasAirborne && !pendingHitActive && !IsDamageVoiceProtected() &&
                (detachedRatio > 0.42f || (woundedNow && detachedRatio > 0.28f)))
            {
                Enqueue("warn_eject", WsoPriority.Critical, 18f, "warn_eject", 3.0f);
            }
        }

        private void HandleRadarWarning(Aircraft.OnRadarWarning source)
        {
            if (!IsLocalPlayerActive() || source.emitter == null) return;
            if (aircraft.NetworkHQ != null && source.emitter.NetworkHQ == aircraft.NetworkHQ) return;

            lastSpikeTime = Time.time;
            if (source.isTarget) lastLockSpikeTime = Time.time;
            if (Time.time - spawnTime < 3f) return;

            string clockTag = ComputeClockTag(source.emitter.transform.position);
            if (source.isTarget)
            {
                EnqueueCallout(new[] { "spike", clockTag }, ComputeCurrentMood(), WsoPriority.High, "spike_lock", 11f, 3.0f);
            }
            else if (ComputeCurrentMood() <= WsoMood.Tense)
            {
                EnqueueCallout(new[] { "spike", clockTag }, ComputeCurrentMood(), WsoPriority.Normal, "spike_search", 26f, 3.5f);
            }
        }

        private void HandleOnMissileWarning(MissileWarning.OnMissileWarning e)
        {
            if (!IsLocalPlayerActive() || e.missile == null) return;
            if (!trackedMissiles.ContainsKey(e.missile))
            {
                trackedMissiles[e.missile] = Time.time;
                CallMissileLaunch(e.missile);
            }
        }

        private void HandleOffMissileWarning(MissileWarning.OffMissileWarning e)
        {
            if (e.missile != null)
            {
                trackedMissiles.Remove(e.missile);
                alertedMidDefendMissiles.Remove(e.missile.persistentID);
                alertedCountermeasureMissiles.Remove(e.missile.persistentID);
                alertedBreakMissiles.Remove(e.missile.persistentID);
            }
        }

        private void HandleRadarDetectTarget(Unit target)
        {
            if (!IsLocalPlayerActive() || target == null || target.disabled) return;
            if (aircraft.NetworkHQ != null && target.NetworkHQ == aircraft.NetworkHQ) return;
            if (!TryGetFactionKnownLocalPosition(target, out Vector3 knownPos)) return;

            float dist = Vector3.Distance(knownPos, aircraft.transform.position);
            if (dist > 18000f) return;

            if (announcedTargets.Add(target.persistentID))
                AnnounceContact(target, allowSixWarning: true);
        }

        private void HandleRadarDisabled(TargetDetector _)
        {
            if (!IsLocalPlayerActive()) return;
            if (!announcedRadarOffline)
                pendingRadarOfflineCallout = true;
        }

        private void HandleSetGear(Aircraft.OnSetGear e)
        {
            if (!IsLocalPlayerActive()) return;
            if (!playedGearUp && airborneTime > 0.5f &&
                (e.gearState == LandingGear.GearState.Retracting || e.gearState == LandingGear.GearState.LockedRetracted))
            {
                playedGearUp = true;
                Enqueue("flow_gear_up", WsoPriority.Ambient, 20f, "flow_gear_up", 5.0f);
            }
        }

        private bool AreAnyWheelsCompressed()
        {
            if (aircraft == null) return false;
            if (cachedLandingGears == null || cachedLandingGears.Length == 0)
            {
                cachedLandingGears = aircraft.GetComponentsInChildren<LandingGear>(true);
            }
            if (cachedLandingGears == null || cachedLandingGears.Length == 0 || LandingGearCompressionField == null)
                return false;

            for (int i = 0; i < cachedLandingGears.Length; i++)
            {
                LandingGear lg = cachedLandingGears[i];
                if (lg == null) continue;
                try
                {
                    float comp = (float)LandingGearCompressionField.GetValue(lg);
                    if (comp > 0.008f) return true;
                }
                catch { }
            }
            return false;
        }

        private float GetPeakPreTouchdownSinkRate()
        {
            float liveSink = (aircraft != null && aircraft.rb != null) ? Mathf.Max(0f, -aircraft.rb.linearVelocity.y) : 0f;
            float bucketMax = (Time.time - sinkBucketRotateTime <= 1.25f)
                ? Mathf.Max(sinkBucketCurr, sinkBucketPrev)
                : 0f;
            return Mathf.Max(liveSink, bucketMax);
        }

        private void HandleTouchdown()
        {
            TriggerTouchdownEvaluation(forceHard: false);
        }

        private void TriggerTouchdownEvaluation(bool forceHard)
        {
            if (!IsLocalPlayerActive() || !wasAirborne || airborneTime < 3.0f) return;
            if (Time.time - lastCarrierTrapTime < 3.5f) return;

            float sink = GetPeakPreTouchdownSinkRate();
            bool impactHard = forceHard ||
                              (Time.time - lastHardLandingImpactTime < 0.75f) ||
                              (aircraft != null && aircraft.gForce >= 2.15f);

            // Allow a hard impact detected a fraction of a second after initial contact to upgrade a pending/deferred check
            if (pendingTouchdownCheck)
            {
                pendingTouchdownSinkRate = Mathf.Max(pendingTouchdownSinkRate, sink);
                pendingTouchdownForcedHard |= impactHard;
                return;
            }

            if (Time.time - lastTouchdownHandledTime < 3.5f)
            {
                // If normal touchdown fired a split-second before hard-landing gear impact damage arrived, upgrade it cleanly
                if (impactHard && !string.Equals(currentPlayingEventKey, "flow_hard_landing", StringComparison.OrdinalIgnoreCase) &&
                    WsoVoiceLibrary.HasTagInAnyMood("flow_hard_landing"))
                {
                    EnqueueCallout(new[] { "flow_hard_landing" }, ComputeCurrentMood(), WsoPriority.High, "flow_hard_landing", 12f, 5.0f, forceInterrupt: true);
                }
                return;
            }
            lastTouchdownHandledTime = Time.time;

            // If tailhook is down (carrier approach), wait 0.45s so wire arrestment plays carrier_trap instead of generic touchdown
            if (flightBehaviour != null && flightBehaviour.IsTailhookDeployed)
            {
                pendingTouchdownCheck = true;
                pendingTouchdownAt = Time.time + 0.45f;
                pendingTouchdownSinkRate = sink;
                pendingTouchdownForcedHard = impactHard;
                return;
            }

            EmitTouchdownCallout(sink, impactHard);
        }

        private void EmitTouchdownCallout(float sinkRateMps, bool forcedHard)
        {
            if ((forcedHard || sinkRateMps >= 3.4f) && WsoVoiceLibrary.HasTagInAnyMood("flow_hard_landing"))
            {
                Enqueue("flow_hard_landing", WsoPriority.High, 12f, "flow_hard_landing", 6.0f);
            }
            else
            {
                Enqueue("flow_touchdown", WsoPriority.Normal, 14f, "flow_touchdown", 8.0f);
            }
        }

        private void HandleCarrierCatShot()
        {
            if (!IsLocalPlayerActive() || !IsWsoOnboard() || wsoBailoutPending) return;
            Enqueue("carrier_cat_shot", WsoPriority.High, 20f, "carrier_cat_shot", 3.5f);
        }

        private void HandleTailhookDeployed()
        {
            if (!IsLocalPlayerActive() || !IsWsoOnboard() || wsoBailoutPending) return;
            if (Time.time - spawnTime < 2.5f) return;
            Enqueue("carrier_hook_down", WsoPriority.Normal, 20f, "carrier_hook_down", 5.0f);
        }

        private void HandleCarrierTrap()
        {
            if (!IsLocalPlayerActive() || !IsWsoOnboard() || wsoBailoutPending) return;
            lastCarrierTrapTime = Time.time;
            pendingTouchdownCheck = false;
            Enqueue("carrier_trap", WsoPriority.High, 20f, "carrier_trap", 5.0f);
        }

        private void HandleWingUnfold()
        {
            if (!IsLocalPlayerActive() || !IsWsoOnboard() || wsoBailoutPending) return;
            Enqueue("flow_wing_unfold", WsoPriority.Ambient, 20f, "flow_wing_unfold", 5.0f);
        }

        private void HandleCassetteMusicStarted()
        {
            if (!IsLocalPlayerActive() || !IsWsoOnboard() || wsoBailoutPending) return;
            if (currentWounded || currentStress01 >= 0.45f || trackedMissiles.Count > 0) return;
            Enqueue("flow_music_on", WsoPriority.Ambient, 120f, "flow_music_on", 6.0f);
        }

        private void HandleNuclearDetonation(Vector3 worldPos)
        {
            if (!IsLocalPlayerActive() || !IsWsoOnboard() || wsoBailoutPending || aircraft == null) return;
            if ((worldPos - aircraft.transform.position).sqrMagnitude > 45000f * 45000f) return;
            currentStress01 = Mathf.Max(currentStress01, 0.80f);
            WsoMood mood = currentWounded ? WsoMood.Wounded : WsoMood.Panicked;
            EnqueueCallout(new[] { "bda_nuke_detonate" }, mood, WsoPriority.Critical, "bda_nuke_detonate", 18f, 4.5f);
        }

        private void HandleEjected()
        {
            hasEjected = true;
            pendingHitActive = false;
            pendingPilotCheckCallout = false;
            pendingCmEmptyCallout = false;
            pendingCanopyLostCallout = false;
            pendingRadarOfflineCallout = false;
            pendingEngineFireCallout = false;
            pendingQueue.Clear();
            StopActiveVoice();
        }

        private void HandleRearmed()
        {
            SnapshotWeaponStations();
            playedWinchester = false;
            playedGunsDry = false;
            playedBingo = false;
            playedRtb = false;
            wasMach2 = false;
            prevFuelStarved = false;
            prevDeadEngineCount = 0;
            announcedDeadEngineCount = 0;
            announcedEngineFire = false;
            pendingEngineFireCallout = false;
            cachedExpendableCms = null;
            cachedExpendableCmPeakMax = 0;
            hadExpendableCm = false;
            prevExpendableCmAmmo = -1;
            lastExpendableCmAmmo = -1;
            playedCmEmpty = false;
            pendingCmEmptyCallout = false;
            pendingTouchdownCheck = false;
            prevRadarOffline = false;
            announcedRadarOffline = false;
            pendingRadarOfflineCallout = false;
            prevCanopyLost = false;
            announcedCanopyLost = false;
            pendingCanopyLostCallout = false;
            pendingPilotCheckCallout = false;
            prevFrontPilotHp = ReadFrontPilotHp();
            prevWounded = false;
            hitPeakPanicked = false;
            pendingHitActive = false;
            lastHitTime = -100f;
            lastHeavyHitTime = -100f;
            lastDamageVoiceTime = -100f;
            lastSpikeTime = -100f;
            lastLockSpikeTime = -100f;
            eventCooldowns.Remove("wounded_pain");
            eventCooldowns.Remove("hit_react");
            eventCooldowns.Remove("wso_check_pilot");
            eventCooldowns.Remove("warn_cm_empty");
            eventCooldowns.Remove("sys_engine_out");
            eventCooldowns.Remove("sys_both_engines_out");
            eventCooldowns.Remove("sys_engine_fire");
            eventCooldowns.Remove("sys_canopy_gone");
            eventCooldowns.Remove("sys_avionics_out");
            Enqueue("ack", WsoPriority.Ambient, 8f, "rearm_ack", 4.0f);
        }

        private void HandlePlayerMissileRegistered(Missile m)
        {
            if (m == null) return;
            if (activePlayerMissiles.Count == 0 && !awaitingMissCheck)
            {
                salvoHadHit = false;
            }
            float yield = 0f;
            try { yield = m.GetYield(); } catch { }
            activePlayerMissiles[m] = new TrackedPlayerMissile
            {
                FiredAt = Time.time,
                LastKnownTarget = ReadMissileTarget(m),
                LastKnownWorldPos = m.transform.position,
                BlastYield = yield
            };
            awaitingMissCheck = true;
        }

        private void HandlePlayerMissileDeregistered(Missile m)
        {
            if (m == null) return;
            if (activePlayerMissiles.Remove(m) && activePlayerMissiles.Count == 0)
                lastMissTriggerEligibleAt = Mathf.Max(lastMissTriggerEligibleAt, Time.time + 0.95f);
        }

        private void HandlePlayerKill(PersistentUnit killedUnit)
        {
            if (!IsLocalPlayerActive() || killedUnit == null) return;
            lastPlayerKillTime = Time.time;
            salvoHadHit = true;
            awaitingMissCheck = false;
            pendingHitCallout = false;
            pendingHitUnit = null;
            pendingHitDisabledGraceUsed = false;
            currentStress01 = Mathf.Max(0f, currentStress01 - 0.14f);

            bool isAirKill = killedUnit.unit is Aircraft || killedUnit.definition is AircraftDefinition;
            bool isSamKill = !isAirKill && IsAirDefenseUnit(killedUnit);
            if (!isAirKill && !isSamKill && (Time.time - lastBdaHitSpokenTime) < 3.5f)
                return;

            string tag = isAirKill
                ? "bda_splash"
                : (isSamKill && WsoVoiceLibrary.HasTagInAnyMood("bda_sam_killed") ? "bda_sam_killed" : "bda_hit");
            Enqueue(tag, WsoPriority.Normal, 6.0f, "bda_kill", 5.0f);
        }

        private static WsoMood MoodFromStress(float stress01, bool isWounded)
        {
            if (isWounded) return WsoMood.Wounded;
            if (stress01 >= 0.70f) return WsoMood.Panicked;
            if (stress01 >= 0.35f) return WsoMood.Tense;
            return WsoMood.Calm;
        }

        private void UpdateStressMeter(float dt)
        {
            EvaluateStressState(out float instantTarget, out string reason, out bool isWounded);
            currentWounded = isWounded;

            if (dt > 0f)
            {
                if (instantTarget > currentStress01)
                {
                    float riseRate = Mathf.Max(0.45f, (instantTarget - currentStress01) * 6.5f);
                    currentStress01 = Mathf.MoveTowards(currentStress01, instantTarget, riseRate * dt);
                }
                else
                {
                    float decayRate = currentStress01 > 0.70f ? 0.065f : 0.095f;
                    currentStress01 = Mathf.MoveTowards(currentStress01, instantTarget, decayRate * dt);
                }
            }

            if (instantTarget >= currentStress01 - 0.04f || instantTarget >= 0.35f)
            {
                currentStressReason = reason;
            }
            else if (currentStress01 >= 0.35f)
            {
                currentStressReason = "RECOVER";
            }
            else
            {
                currentStressReason = reason;
            }

            if (isWounded)
            {
                hitPeakPanicked = false;
            }
            else if (currentStress01 >= 0.70f)
            {
                hitPeakPanicked = true;
            }
            else if (hitPeakPanicked && currentStress01 <= 0.24f && wasAirborne)
            {
                hitPeakPanicked = false;
                EnqueueCallout(new[] { "mood_recover" }, WsoMood.Calm, WsoPriority.Ambient, "mood_recover", 45f, 5.0f);
            }
        }

        private bool IsWsoWounded()
        {
            return damageCtrl != null &&
                   (damageCtrl.HasCockpitBlood ||
                    damageCtrl.BloodSeverity01 > 0.025f ||
                    damageCtrl.CockpitDamage01 >= 0.68f);
        }

        private void EvaluateStressState(out float instantTarget01, out string primaryReason, out bool isWounded)
        {
            isWounded = IsWsoWounded();

            int incomingCount = 0;
            float nearestMissileDist = float.MaxValue;
            Vector3 myPos = aircraft.transform.position;

            foreach (var kv in trackedMissiles)
            {
                Missile ms = kv.Key;
                if (ms == null || ms.disabled) continue;
                incomingCount++;
                float d = Vector3.Distance(ms.transform.position, myPos);
                if (d < nearestMissileDist) nearestMissileDist = d;
            }

            var known = missileWarning != null ? missileWarning.knownMissiles : null;
            if (known != null)
            {
                for (int i = 0; i < known.Count; i++)
                {
                    Missile ms = known[i];
                    if (ms == null || ms.disabled || trackedMissiles.ContainsKey(ms)) continue;
                    incomingCount++;
                    float d = Vector3.Distance(ms.transform.position, myPos);
                    if (d < nearestMissileDist) nearestMissileDist = d;
                }
            }

            float peak = wasAirborne ? 0.04f : 0f;
            string reason = wasAirborne ? "CRUISE" : "READY";
            void Consider(float value, string label)
            {
                if (value > peak)
                {
                    peak = value;
                    reason = label;
                }
            }

            if (playedBingo) Consider(0.22f, "BINGO");

            float detachedRatio = aircraft.partDamageTracker != null ? aircraft.partDamageTracker.GetDetachedRatio() : 0f;
            if (detachedRatio > 0.02f)
                Consider(Mathf.Clamp01(0.18f + detachedRatio * 1.45f), "DAMAGE");
            if (prevCanopyLost) Consider(0.58f, "CANOPY");

            if (Time.time - lastWeaponFiredTime < 6f) Consider(0.38f, "WEAPONS");
            if (Time.time - lastSpikeTime < 8f) Consider(0.38f, "SPIKE");
            if (Time.time - lastLockSpikeTime < 8f) Consider(0.54f, "LOCK");

            if (aircraft.gForce > 7.8f)
            {
                Consider(Mathf.Clamp(0.74f + (aircraft.gForce - 7.8f) * 0.06f, 0.74f, 0.92f), $"{aircraft.gForce:0.0}G");
            }
            else if (aircraft.gForce > 4.5f)
            {
                Consider(Mathf.Lerp(0.10f, 0.58f, Mathf.InverseLerp(4.5f, 7.8f, aircraft.gForce)), "HIGH-G");
            }

            float sinkRate = aircraft.rb != null ? -aircraft.rb.linearVelocity.y : 0f;
            bool gearDown = aircraft.gearState == LandingGear.GearState.LockedExtended || aircraft.gearState == LandingGear.GearState.Extending;
            if (wasAirborne && !gearDown && aircraft.radarAlt > 5f && aircraft.radarAlt < 90f && sinkRate > 28f && aircraft.speed > 75f)
                Consider(0.78f, "TERRAIN");

            if (Time.time - lastHitTime < 15f) Consider(0.50f, "HIT");
            float sinceHeavyHit = Time.time - lastHeavyHitTime;
            if (sinceHeavyHit < 8f) Consider(0.84f, "HEAVY HIT");
            else if (sinceHeavyHit < 22f) Consider(0.52f, "SHAKEN");

            bool stalled = flightBehaviour != null && (flightBehaviour.IsCompressorStalledL || flightBehaviour.IsCompressorStalledR);
            if (stalled) Consider(0.80f, "STALL");

            if (incomingCount >= 2)
            {
                float proxBoost = Mathf.Clamp01(1f - nearestMissileDist / 8000f) * 0.12f;
                Consider(Mathf.Clamp(0.88f + proxBoost, 0.88f, 1f), $"MSL x{incomingCount}");
            }
            else if (incomingCount == 1)
            {
                string km = $"{nearestMissileDist * 0.001f:0.0}km";
                if (nearestMissileDist <= 5500f)
                    Consider(Mathf.Lerp(0.96f, 0.72f, Mathf.InverseLerp(1000f, 5500f, nearestMissileDist)), $"MSL {km}");
                else
                    Consider(Mathf.Lerp(0.66f, 0.46f, Mathf.InverseLerp(5500f, 14000f, nearestMissileDist)), $"MSL {km}");
            }

            if (isWounded)
            {
                float blood = damageCtrl != null ? damageCtrl.BloodSeverity01 : 0f;
                Consider(Mathf.Clamp(0.86f + blood * 0.14f, 0.86f, 1f), "INJURED");
            }

            instantTarget01 = Mathf.Clamp01(peak);
            primaryReason = reason;
        }

        private WsoMood ComputeCurrentMood()
        {
            EvaluateStressState(out float instantTarget, out _, out bool isWounded);
            return MoodFromStress(Mathf.Max(currentStress01, instantTarget), isWounded);
        }

        private bool IsEventOnCooldown(string eventKey)
        {
            return !string.IsNullOrEmpty(eventKey) &&
                   eventCooldowns.TryGetValue(eventKey, out float readyAt) &&
                   Time.time < readyAt;
        }

        private string ComputeClockTag(Vector3 targetWorldPos)
        {
            Vector3 toTarget = targetWorldPos - aircraft.transform.position;
            Vector3 horizFwd = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
            if (horizFwd.sqrMagnitude < 0.01f) horizFwd = aircraft.transform.forward;
            horizFwd.Normalize();

            Vector3 horizTarget = Vector3.ProjectOnPlane(toTarget, Vector3.up);
            if (horizTarget.sqrMagnitude < 0.01f) return "clock_12";

            float angleDeg = Vector3.SignedAngle(horizFwd, horizTarget, Vector3.up);
            float deg360 = (angleDeg + 360f) % 360f;
            int clock = Mathf.RoundToInt(deg360 / 30f);
            if (clock <= 0 || clock > 12) clock = 12;
            return $"clock_{clock:00}";
        }

        private string ComputeAltitudeOrProximityTag(Vector3 targetWorldPos, float closeRangeMeters)
        {
            float dist = Vector3.Distance(targetWorldPos, aircraft.transform.position);
            if (dist < closeRangeMeters) return "alt_close";

            float deltaY = targetWorldPos.y - aircraft.transform.position.y;
            if (deltaY > 280f) return "alt_high";
            if (deltaY < -280f) return "alt_low";
            return "alt_level";
        }

        private void Enqueue(string tag, WsoPriority priority, float cooldown, string eventKey, float ttl)
        {
            EnqueueCallout(new[] { tag }, ComputeCurrentMood(), priority, eventKey, cooldown, ttl);
        }

        private void EnqueueCallout(string[] tags, WsoMood mood, WsoPriority priority, string eventKey, float cooldown, float ttl, bool forceInterrupt = false)
        {
            if (tags == null || tags.Length == 0) return;
            if (!IsWsoOnboard() || wsoBailoutPending) return;
            if (!forceInterrupt && pendingHitActive) return;

            float now = Time.time;
            if (!forceInterrupt && cooldown > 0f && IsEventOnCooldown(eventKey))
                return;

            if (!WsoVoiceLibrary.HasAnyClips) return;

            bool isPlaying = radioSource != null && radioSource.isPlaying && now < currentPlayingEndTime;
            if (forceInterrupt)
            {
                pendingQueue.Clear();
                PlayNow(tags, mood, priority, eventKey, cooldown);
                return;
            }

            if (isPlaying && IsDamageReactionEvent(currentPlayingEventKey) && !IsDamageReactionEvent(eventKey))
            {
                return;
            }

            if (isPlaying && priority > currentPlayingPriority)
            {
                PlayNow(tags, mood, priority, eventKey, cooldown);
                return;
            }

            if (isPlaying || pendingQueue.Count > 0)
            {
                // Avoid stacking duplicate pending events
                for (int i = 0; i < pendingQueue.Count; i++)
                {
                    if (string.Equals(pendingQueue[i].EventKey, eventKey, StringComparison.OrdinalIgnoreCase))
                        return;
                }

                if (pendingQueue.Count >= 2)
                {
                    int lowestIdx = 0;
                    for (int i = 1; i < pendingQueue.Count; i++)
                    {
                        if (pendingQueue[i].Priority < pendingQueue[lowestIdx].Priority)
                            lowestIdx = i;
                    }
                    if (priority <= pendingQueue[lowestIdx].Priority) return;
                    pendingQueue.RemoveAt(lowestIdx);
                }

                pendingQueue.Add(new QueuedCallout
                {
                    Tags = tags,
                    Mood = mood,
                    Priority = priority,
                    ExpiresAt = now + ttl,
                    EventKey = eventKey,
                    Cooldown = cooldown
                });
                return;
            }

            PlayNow(tags, mood, priority, eventKey, cooldown);
        }

        private void PumpQueue()
        {
            if (pendingQueue.Count == 0) return;
            float now = Time.time;

            if (radioSource != null && radioSource.isPlaying && now < currentPlayingEndTime)
                return;

            pendingQueue.RemoveAll(q => now > q.ExpiresAt);
            if (pendingQueue.Count == 0) return;

            int bestIdx = 0;
            for (int i = 1; i < pendingQueue.Count; i++)
            {
                if (pendingQueue[i].Priority > pendingQueue[bestIdx].Priority)
                    bestIdx = i;
            }

            QueuedCallout next = pendingQueue[bestIdx];
            pendingQueue.RemoveAt(bestIdx);
            PlayNow(next.Tags, next.Mood, next.Priority, next.EventKey, next.Cooldown);
        }

        private void StopActiveVoice()
        {
            if (radioSource != null)
            {
                radioSource.Stop();
                radioSource.clip = null;
            }
            if (currentTxClip != null)
            {
                Destroy(currentTxClip);
                currentTxClip = null;
            }
            currentPlayingEndTime = -1f;
            currentPlayingPriority = WsoPriority.Ambient;
            currentPlayingEventKey = string.Empty;
        }

        private void PlayNow(string[] tags, WsoMood mood, WsoPriority priority, string eventKey, float cooldown)
        {
            if (radioSource == null) return;
            bool radioClicks = Plugin.WsoRadioFilter == null || Plugin.WsoRadioFilter.Value;

            if (!WsoVoiceLibrary.TryBuildTransmission(mood, tags, radioClicks, out AudioClip clip, out string subtitle, out WsoMood effectiveMood))
                return;

            StopActiveVoice();

            currentTxClip = clip;
            currentPlayingPriority = priority;
            currentPlayingEventKey = eventKey ?? string.Empty;
            currentPlayingEndTime = Time.time + clip.length + 0.06f;
            if (IsDamageReactionEvent(currentPlayingEventKey))
                lastDamageVoiceTime = Time.time;

            if (cooldown > 0f)
                eventCooldowns[eventKey] = Time.time + cooldown;

            radioSource.clip = clip;
            radioSource.Play();
            ShowTransientCaption(subtitle, effectiveMood, clip.length + 1.35f);
        }

        private void ShowTransientCaption(string text, WsoMood mood, float duration, bool isSystemNotice = false)
        {
            currentSubtitle = text;
            currentSubtitleMood = mood;
            currentSubtitleSystemNotice = isSystemNotice;
            subtitleHideTime = Time.time + duration;
        }

        private static (string hex, Color color) GetMoodVisuals(WsoMood mood)
        {
            return mood switch
            {
                WsoMood.Wounded => ("#FF5A5A", new Color(1.00f, 0.35f, 0.35f, 1f)),
                WsoMood.Panicked => ("#FFA53B", new Color(1.00f, 0.65f, 0.23f, 1f)),
                WsoMood.Tense => ("#FFE066", new Color(1.00f, 0.88f, 0.40f, 1f)),
                _ => ("#7CFFA8", new Color(0.49f, 1.00f, 0.66f, 1f))
            };
        }

        private void EnsureGuiAssets()
        {
            if (uiWhiteTex == null)
            {
                uiWhiteTex = new Texture2D(1, 1);
                uiWhiteTex.SetPixel(0, 0, Color.white);
                uiWhiteTex.Apply();
            }

            if (subtitleBgStyle == null)
            {
                if (subtitleBgTex == null)
                {
                    subtitleBgTex = new Texture2D(1, 1);
                    subtitleBgTex.SetPixel(0, 0, new Color(0.05f, 0.08f, 0.06f, 0.72f));
                    subtitleBgTex.Apply();
                }

                subtitleBgStyle = new GUIStyle(GUI.skin.box)
                {
                    padding = new RectOffset(14, 14, 6, 6),
                    alignment = TextAnchor.MiddleCenter
                };
                subtitleBgStyle.normal.background = subtitleBgTex;

                subtitleTextStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    richText = true
                };

                meterLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft,
                    richText = true,
                    padding = new RectOffset(0, 0, 0, 0)
                };

                meterRightStyle = new GUIStyle(meterLabelStyle)
                {
                    alignment = TextAnchor.MiddleRight
                };
            }
        }

        private void DrawRectFilled(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, uiWhiteTex);
        }

        private void OnGUI()
        {
            if (!IsLocalPlayerActive() || GameplayUI.GameIsPaused) return;
            EnsureGuiAssets();

            bool camActive = Plugin.IsExternal35mmCameraActive();
            bool showSubtitles = (Plugin.WsoSubtitles == null || Plugin.WsoSubtitles.Value) &&
                                 !camActive &&
                                 !string.IsNullOrEmpty(currentSubtitle) &&
                                 Time.time <= subtitleHideTime;
            bool showMeter = (Plugin.EnableWsoStressMeter == null || Plugin.EnableWsoStressMeter.Value) &&
                             !camActive;

            if (!showSubtitles && !showMeter) return;

            Color prevColor = GUI.color;
            try
            {
                if (showSubtitles) DrawSubtitles();
                if (showMeter) DrawStressMeter();
            }
            finally
            {
                GUI.color = prevColor;
            }
        }

        private void DrawSubtitles()
        {
            string line;
            if (currentSubtitleSystemNotice)
            {
                string col = wsoKilled ? "#FF7070" : "#B8C4BC";
                line = $"<color={col}>{currentSubtitle}</color>";
            }
            else
            {
                var (moodHex, _) = GetMoodVisuals(currentSubtitleMood);
                string tag = wsoBailoutPending ? "BAILING OUT" : currentSubtitleMood.ToString().ToUpperInvariant();
                line = $"<color={moodHex}>[WSO • {tag}]</color> <color=#F2F5F2>{currentSubtitle}</color>";
            }
            var content = new GUIContent(line);
            Vector2 size = subtitleTextStyle.CalcSize(content);
            float w = Mathf.Clamp(size.x + 28f, 220f, Screen.width * 0.75f);
            float h = size.y + 12f;
            var rect = new Rect((Screen.width - w) * 0.5f, Screen.height * 0.82f, w, h);

            GUI.color = Color.white;
            GUI.Box(rect, GUIContent.none, subtitleBgStyle);
            GUI.Label(rect, content, subtitleTextStyle);
        }

        private void DrawStressMeter()
        {
            const float width = 232f;
            const float height = 44f;

            WsoStressAnchor anchor = Plugin.WsoStressMeterPosition != null ? Plugin.WsoStressMeterPosition.Value : WsoStressAnchor.MidLeft;
            float x;
            float y;
            switch (anchor)
            {
                case WsoStressAnchor.TopLeft:
                    x = 18f;
                    y = 148f;
                    break;
                case WsoStressAnchor.TopRight:
                    x = Screen.width - width - 18f;
                    y = Screen.height * 0.44f;
                    break;
                case WsoStressAnchor.BottomCenter:
                    x = (Screen.width - width) * 0.5f;
                    y = Screen.height * 0.885f;
                    break;
                default:
                    x = 18f;
                    y = Screen.height * 0.56f;
                    break;
            }

            if (wsoIndependentlyEjected || wsoKilled)
            {
                string statusHex = wsoKilled ? "#FF5A5A" : "#FFB454";
                string statusWord = wsoKilled ? "KIA" : "EJECTED";
                string rightText = wsoKilled
                    ? "<color=#FF7878>NO PULSE</color>"
                    : "<color=#B8C4BC>SOLO</color> <color=#8A9990>• NO LINK</color>";
                Color borderCol = wsoKilled
                    ? new Color(0.85f, 0.25f, 0.25f, 0.55f)
                    : new Color(0.68f, 0.74f, 0.70f, 0.42f);

                DrawRectFilled(new Rect(x, y, width, height), new Color(0.04f, 0.05f, 0.05f, 0.76f));
                DrawRectFilled(new Rect(x, y, width, 1f), borderCol);
                DrawRectFilled(new Rect(x, y + height - 1f, width, 1f), borderCol);
                DrawRectFilled(new Rect(x, y, 1f, height), borderCol);
                DrawRectFilled(new Rect(x + width - 1f, y, 1f, height), borderCol);

                GUI.color = Color.white;
                GUI.Label(
                    new Rect(x + 9f, y + 4f, width - 18f, 18f),
                    $"<color=#8E9B92>WSO</color>  <color={statusHex}>{statusWord}</color>",
                    meterLabelStyle);
                GUI.Label(
                    new Rect(x + 9f, y + 4f, width - 18f, 18f),
                    rightText,
                    meterRightStyle);

                float tX = x + 9f;
                float tY = y + 26f;
                float tW = width - 18f;
                const float tH = 10f;
                DrawRectFilled(new Rect(tX, tY, tW, tH), new Color(0.07f, 0.09f, 0.08f, 0.90f));
                // Subtle dashed flatline across offline track
                Color dashCol = wsoKilled
                    ? new Color(0.75f, 0.22f, 0.22f, 0.45f)
                    : new Color(0.55f, 0.62f, 0.58f, 0.32f);
                for (float dx = 4f; dx < tW - 8f; dx += 14f)
                {
                    DrawRectFilled(new Rect(tX + dx, tY + 4f, 8f, 2f), dashCol);
                }
                return;
            }

            WsoMood mood = MoodFromStress(currentStress01, currentWounded);
            var (moodHex, moodColor) = GetMoodVisuals(mood);
            if (wsoBailoutPending)
            {
                moodHex = "#FF6B3B";
                moodColor = new Color(1.00f, 0.42f, 0.23f, 1f);
            }
            int pct = Mathf.Clamp(Mathf.RoundToInt(currentStress01 * 100f), 0, 100);

            float pulse = (wsoBailoutPending || mood == WsoMood.Wounded || mood == WsoMood.Panicked)
                ? 0.55f + 0.35f * Mathf.Sin(Time.time * (wsoBailoutPending ? 12f : (mood == WsoMood.Wounded ? 8f : 5f)))
                : 0.45f;

            // Dark translucent panel + thin mood-tinted border
            DrawRectFilled(new Rect(x, y, width, height), new Color(0.04f, 0.07f, 0.05f, 0.78f));
            var borderColor = new Color(moodColor.r, moodColor.g, moodColor.b, pulse);
            DrawRectFilled(new Rect(x, y, width, 1f), borderColor);
            DrawRectFilled(new Rect(x, y + height - 1f, width, 1f), borderColor);
            DrawRectFilled(new Rect(x, y, 1f, height), borderColor);
            DrawRectFilled(new Rect(x + width - 1f, y, 1f, height), borderColor);

            // Header row: WSO MOOD on left, % + stressor tag on right
            string moodLabel = wsoBailoutPending ? "BAILING OUT" : mood.ToString().ToUpperInvariant();
            GUI.color = Color.white;
            GUI.Label(
                new Rect(x + 9f, y + 4f, width - 18f, 18f),
                $"<color=#B4C6B8>WSO</color>  <color={moodHex}>{moodLabel}</color>",
                meterLabelStyle);
            GUI.Label(
                new Rect(x + 9f, y + 4f, width - 18f, 18f),
                $"<color=#EBF2EC>{pct}%</color> <color=#9CB2A1>• {currentStressReason}</color>",
                meterRightStyle);

            // Track + fill + threshold ticks (35% Tense, 70% Panicked)
            float trackX = x + 9f;
            float trackY = y + 26f;
            float trackW = width - 18f;
            const float trackH = 10f;
            DrawRectFilled(new Rect(trackX, trackY, trackW, trackH), new Color(0.09f, 0.14f, 0.11f, 0.92f));

            float fillW = trackW * Mathf.Clamp01(currentStress01);
            if (fillW > 1f)
            {
                DrawRectFilled(new Rect(trackX, trackY, fillW, trackH), new Color(moodColor.r, moodColor.g, moodColor.b, 0.92f));
                DrawRectFilled(new Rect(trackX + fillW - 2f, trackY, 2f, trackH), new Color(1f, 1f, 1f, 0.65f));
            }

            var tickColor = new Color(0.90f, 0.95f, 0.90f, 0.42f);
            DrawRectFilled(new Rect(trackX + trackW * 0.35f, trackY - 1f, 1f, trackH + 2f), tickColor);
            DrawRectFilled(new Rect(trackX + trackW * 0.70f, trackY - 1f, 1f, trackH + 2f), tickColor);
        }
    }

    [HarmonyPatch(typeof(KillDisplay), nameof(KillDisplay.DisplayKill))]
    public static class F4KillDisplay_WsoPatch
    {
        [HarmonyPostfix]
        public static void Postfix(PersistentUnit killedUnit, FactionHQ.RewardType actionType)
        {
            try
            {
                if (actionType != FactionHQ.RewardType.Kill || killedUnit == null) return;
                F4KillMarkSystem.RecordLocalPlayerKill(killedUnit);
                F4WsoVoiceController.NotifyLocalPlayerKill(killedUnit);
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.RecordDamage))]
    public static class F4UnitRecordDamage_WsoPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Unit __instance, PersistentID lastDamagedBy, float damageAmount)
        {
            try
            {
                if (__instance == null || damageAmount <= 0.05f) return;
                F4WsoVoiceController.NotifyUnitRecordDamage(__instance, lastDamagedBy, damageAmount);
            }
            catch { }
        }
    }

    [HarmonyPatch]
    public static class F4MissileDetonate_WsoPatch
    {
        [HarmonyTargetMethod]
        public static MethodBase TargetMethod()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (MethodInfo m in typeof(Missile).GetMethods(flags))
            {
                if (!m.Name.StartsWith("UserCode_RpcDetonate", StringComparison.Ordinal)) continue;
                var ps = m.GetParameters();
                if (ps.Length == 7 &&
                    ps[0].ParameterType == typeof(Unit) &&
                    ps[1].ParameterType == typeof(bool) &&
                    ps[2].ParameterType == typeof(Vector3) &&
                    ps[3].ParameterType == typeof(bool) &&
                    ps[4].ParameterType == typeof(bool) &&
                    ps[5].ParameterType == typeof(bool))
                {
                    return m;
                }
            }
            return AccessTools.Method(typeof(Missile), "RpcDetonate", new[]
            {
                typeof(Unit), typeof(bool), typeof(Vector3), typeof(bool), typeof(bool), typeof(bool), typeof(Vector3)
            });
        }

        [HarmonyPrefix]
        public static void Prefix(Missile __instance, Unit __0, bool __1, Vector3 __2, bool __3, bool __4, bool __5)
        {
            try
            {
                if (__instance == null) return;
                F4WsoVoiceController.NotifyMissileDetonated(__instance, __0, __1, __2, __3, __4, __5);
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Shockwave), "Start")]
    public static class F4ShockwaveStart_WsoPatch
    {
        private static readonly FieldInfo YieldKilotonsField = AccessTools.Field(typeof(Shockwave), "yieldKilotons");

        [HarmonyPostfix]
        public static void Postfix(Shockwave __instance)
        {
            try
            {
                if (__instance == null || YieldKilotonsField == null) return;
                float yieldKt = (float)YieldKilotonsField.GetValue(__instance);
                if (yieldKt >= 0.5f)
                {
                    F4WsoVoiceController.NotifyNuclearDetonation(__instance.transform.position);
                }
            }
            catch { }
        }
    }

    // =========================================================================
    // BUILT-IN COCKPIT 1970s CASSETTE DECK & CUSTOM TAPE MUSIC PLAYER
    // =========================================================================

    public static class F4CassetteMusicLibrary
    {
        public sealed class TrackEntry
        {
            public string Title;
            public string FilePath;
            public string ArtPath;
            public int BuiltInIndex;
            public bool IsBuiltIn;
            public Texture2D CachedArtTex;
            public Texture2D CachedLabelTex;
        }

        private static readonly List<TrackEntry> Tracks = new List<TrackEntry>();
        private static readonly string[] ArtExtensions = { ".png", ".jpg", ".jpeg" };
        private static readonly string[] FolderArtCandidates =
        {
            "cover.png", "cover.jpg", "cover.jpeg",
            "folder.png", "folder.jpg", "folder.jpeg",
            "album.png", "album.jpg", "album.jpeg",
            "art.png", "art.jpg", "art.jpeg"
        };
        private static AudioClip mechanicalClickClip;
        private static AudioClip breakSfxClip;
        private static AudioClip brokenClickClip;
        private static bool loaded;
        private static int externalTrackCount;

        public static int ReloadVersion { get; private set; }

        public static int Count
        {
            get
            {
                EnsureLoaded();
                return Tracks.Count;
            }
        }

        public static int ExternalCount
        {
            get
            {
                EnsureLoaded();
                return externalTrackCount;
            }
        }

        public static string DefaultMusicDirectory
        {
            get
            {
                string pluginDir = Plugin.GetModRootDirectory();
                if (string.IsNullOrEmpty(pluginDir)) pluginDir = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(pluginDir ?? "", "F4Music");
            }
        }

        public static void EnsureLoaded()
        {
            if (loaded) return;
            Reload();
        }

        public static void Reload()
        {
            for (int i = 0; i < Tracks.Count; i++)
            {
                if (Tracks[i].CachedArtTex != null) UnityEngine.Object.Destroy(Tracks[i].CachedArtTex);
                if (Tracks[i].CachedLabelTex != null) UnityEngine.Object.Destroy(Tracks[i].CachedLabelTex);
            }
            Tracks.Clear();
            externalTrackCount = 0;

            try
            {
                string defaultDir = DefaultMusicDirectory;
                if (!string.IsNullOrEmpty(defaultDir) && !Directory.Exists(defaultDir))
                    Directory.CreateDirectory(defaultDir);
            }
            catch { }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in GetCandidateMusicFolders())
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;

                string[] files;
                try
                {
                    files = Directory.GetFiles(dir)
                        .Where(f =>
                            f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                }
                catch
                {
                    continue;
                }

                for (int i = 0; i < files.Length; i++)
                {
                    string path = files[i];
                    string full;
                    try { full = Path.GetFullPath(path); }
                    catch { full = path; }

                    if (!seen.Add(full)) continue;
                    string title = Path.GetFileNameWithoutExtension(path);
                    Tracks.Add(new TrackEntry
                    {
                        Title = string.IsNullOrWhiteSpace(title) ? $"Track {Tracks.Count + 1}" : title.Trim(),
                        FilePath = path,
                        ArtPath = FindSidecarArtPath(path),
                        BuiltInIndex = -1,
                        IsBuiltIn = false
                    });
                    externalTrackCount++;
                }
            }

            if (Tracks.Count == 0)
            {
                Tracks.Add(new TrackEntry
                {
                    Title = "Side A - Phantom Rider '72 (Built-in C-90)",
                    BuiltInIndex = 0,
                    IsBuiltIn = true
                });
                Tracks.Add(new TrackEntry
                {
                    Title = "Side B - Yankee Station Sunset (Built-in C-90)",
                    BuiltInIndex = 1,
                    IsBuiltIn = true
                });
            }

            loaded = true;
            ReloadVersion++;
            Plugin.Log?.LogInfo(
                $"[F4 Cassette] Indexed {Tracks.Count} tape track(s) (external={externalTrackCount}, dir='{DefaultMusicDirectory}').");
        }

        private static string FindSidecarArtPath(string audioPath)
        {
            if (string.IsNullOrEmpty(audioPath)) return null;
            try
            {
                string dir = Path.GetDirectoryName(audioPath);
                string stem = Path.GetFileNameWithoutExtension(audioPath);
                if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem)) return null;
                for (int i = 0; i < ArtExtensions.Length; i++)
                {
                    string candidate = Path.Combine(dir, stem + ArtExtensions[i]);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch { }
            return null;
        }

        private static IEnumerable<string> GetCandidateMusicFolders()
        {
            string custom = Plugin.CassetteMusicFolder?.Value?.Trim();
            if (!string.IsNullOrEmpty(custom))
                yield return custom;

            string defDir = DefaultMusicDirectory;
            if (!string.IsNullOrEmpty(defDir))
                yield return defDir;
        }

        public static TrackEntry GetTrack(int index)
        {
            EnsureLoaded();
            if (Tracks.Count == 0) return null;
            int idx = ((index % Tracks.Count) + Tracks.Count) % Tracks.Count;
            return Tracks[idx];
        }

        public static AudioClip GetMechanicalClickClip()
        {
            if (mechanicalClickClip != null) return mechanicalClickClip;

            const int rate = 22050;
            int len = Mathf.RoundToInt(rate * 0.055f);
            float[] data = new float[len];
            var rng = new System.Random(197211);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)rate;
                float env1 = Mathf.Exp(-t * 170f);
                float env2 = t > 0.012f ? Mathf.Exp(-(t - 0.012f) * 230f) : 0f;
                float thunk = Mathf.Sin(2f * Mathf.PI * 195f * t) * 0.40f * env1;
                float latch = Mathf.Sin(2f * Mathf.PI * 1450f * t) * 0.24f * env2;
                float snap = ((float)rng.NextDouble() * 2f - 1f) * 0.22f * (env1 + env2 * 0.8f);
                data[i] = Mathf.Clamp((thunk + latch + snap) * 0.85f, -1f, 1f);
            }

            mechanicalClickClip = AudioClip.Create("F4_Cassette_KeyClick", len, 1, rate, false);
            mechanicalClickClip.SetData(data, 0);
            return mechanicalClickClip;
        }

        public static AudioClip GetBreakSfxClip()
        {
            if (breakSfxClip != null) return breakSfxClip;

            const int rate = 22050;
            int len = Mathf.RoundToInt(rate * 0.68f);
            float[] data = new float[len];
            var rng = new System.Random(197299);
            float motorPhase = 0f;

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)rate;
                float u = t / 0.68f;

                // Sharp plastic case crack & ejection latch snap
                float crackEnv = Mathf.Exp(-t * 95f);
                float noise = (float)rng.NextDouble() * 2f - 1f;
                float crack = noise * 0.72f * crackEnv + Mathf.Sin(2f * Mathf.PI * 160f * t) * 0.45f * Mathf.Exp(-t * 55f);

                // Electrical short-circuit bzzt-pop bursts
                float arcGate = (t > 0.015f && t < 0.24f) ? Mathf.Exp(-(t - 0.015f) * 14f) : 0f;
                float arcChatter = (Mathf.Sin(t * 190f) > 0.1f) ? 1f : 0.15f;
                float zap = (Mathf.Sin(2f * Mathf.PI * 120f * t) * 0.35f + noise * 0.55f) * arcGate * arcChatter;

                // Dying capstan motor whine + chewed tape flutter stopping dead around 0.62s
                float whineFreq = Mathf.Lerp(880f, 85f, Mathf.Pow(u, 0.58f));
                motorPhase += 2f * Mathf.PI * whineFreq / rate;
                float motorEnv = (t < 0.62f) ? Mathf.Clamp01(1f - u * 0.9f) * (0.55f + 0.45f * Mathf.Sin(t * 42f)) : 0f;
                float motor = (Mathf.Sin(motorPhase) * 0.22f + Mathf.Sin(motorPhase * 2.03f) * 0.10f) * motorEnv;

                // Final dead clunk as cassette door jams open
                float clunkEnv = (t > 0.28f) ? Mathf.Exp(-(t - 0.28f) * 48f) : 0f;
                float clunk = Mathf.Sin(2f * Mathf.PI * 115f * t) * 0.28f * clunkEnv;

                data[i] = Mathf.Clamp((crack + zap + motor + clunk) * 0.92f, -1f, 1f);
            }

            breakSfxClip = AudioClip.Create("F4_Cassette_DeckBreak", len, 1, rate, false);
            breakSfxClip.SetData(data, 0);
            return breakSfxClip;
        }

        public static AudioClip GetBrokenClickClip()
        {
            if (brokenClickClip != null) return brokenClickClip;

            const int rate = 22050;
            int len = Mathf.RoundToInt(rate * 0.045f);
            float[] data = new float[len];
            var rng = new System.Random(197255);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)rate;
                float env = Mathf.Exp(-t * 140f);
                float rattle = (((float)rng.NextDouble() * 2f - 1f) * 0.40f + Mathf.Sin(2f * Mathf.PI * 110f * t) * 0.22f) * env;
                data[i] = Mathf.Clamp(rattle, -1f, 1f);
            }

            brokenClickClip = AudioClip.Create("F4_Cassette_BrokenClick", len, 1, rate, false);
            brokenClickClip.SetData(data, 0);
            return brokenClickClip;
        }

        public static AudioClip BuildBuiltInTapeTrack(int presetIndex, string title)
        {
            const int rate = 22050;
            const float durationSec = 24.0f;
            int frames = Mathf.RoundToInt(rate * durationSec);
            float[] samples = new float[frames * 2];
            var rng = new System.Random(presetIndex == 0 ? 197201 : 197302);

            float[] rootMidiA = { 45f, 45f, 48f, 50f, 45f, 43f, 41f, 43f }; // A2 minor driving groove
            float[] leadMidiA = { 69f, 72f, 74f, 76f, 79f, 76f, 74f, 72f };
            float[] rootMidiB = { 45f, 50f, 41f, 40f, 45f, 50f, 43f, 40f }; // Am7 -> D9 -> Fmaj7 -> E7 sunset
            float[] leadMidiB = { 72f, 76f, 74f, 71f, 69f, 72f, 74f, 76f };

            float[] roots = presetIndex == 0 ? rootMidiA : rootMidiB;
            float[] leads = presetIndex == 0 ? leadMidiA : leadMidiB;
            float tempoBpm = presetIndex == 0 ? 120f : 92f;
            float beatSec = 60f / tempoBpm;

            float MidiToHz(float m) => 440f * Mathf.Pow(2f, (m - 69f) / 12f);

            float lpNoiseL = 0f, lpNoiseR = 0f;
            for (int f = 0; f < frames; f++)
            {
                float t = f / (float)rate;
                // Gentle analog capstan wow & flutter
                float flutter = 1f + 0.0014f * Mathf.Sin(2f * Mathf.PI * 0.55f * t) + 0.0005f * Mathf.Sin(2f * Mathf.PI * 5.2f * t);
                float barF = (t / (beatSec * 2f));
                int barIdx = Mathf.FloorToInt(barF) % roots.Length;
                float barFrac = barF - Mathf.Floor(barF);

                float beatF = t / beatSec;
                int beatIdx = Mathf.FloorToInt(beatF);
                float beatFrac = beatF - beatIdx;

                // Warm analog bass
                float bassHz = MidiToHz(roots[barIdx]) * flutter;
                float bassEnv = Mathf.Exp(-beatFrac * (presetIndex == 0 ? 4.2f : 2.6f));
                float bassWave = Mathf.Sin(2f * Mathf.PI * bassHz * t) * 0.75f
                               + Mathf.Sin(4f * Mathf.PI * bassHz * t) * 0.18f;
                float bass = bassWave * bassEnv * 0.34f;

                // Warm 1970s electric organ / Rhodes chord pad
                float c0Hz = MidiToHz(roots[barIdx] + 12f) * flutter;
                float c1Hz = MidiToHz(roots[barIdx] + 15f) * flutter;
                float c2Hz = MidiToHz(roots[barIdx] + 19f) * flutter;
                float padEnv = Mathf.Clamp01(Mathf.Sin(barFrac * Mathf.PI) * 1.4f + 0.35f);
                float pad = (Mathf.Sin(2f * Mathf.PI * c0Hz * t)
                           + Mathf.Sin(2f * Mathf.PI * c1Hz * t) * 0.78f
                           + Mathf.Sin(2f * Mathf.PI * c2Hz * t) * 0.72f) * 0.105f * padEnv;

                // Crisp retro lead guitar / electric piano melody
                int leadStep = (beatIdx + (presetIndex == 0 ? 0 : 2)) % leads.Length;
                float leadSub = presetIndex == 0 ? ((beatFrac * 2f) % 1f) : beatFrac;
                float leadHz = MidiToHz(leads[leadStep]) * flutter;
                float leadEnv = Mathf.Exp(-leadSub * (presetIndex == 0 ? 5.5f : 3.2f));
                float vib = 1f + 0.0035f * Mathf.Sin(2f * Mathf.PI * 5.8f * t);
                float leadTone = (float)Math.Tanh((Mathf.Sin(2f * Mathf.PI * leadHz * vib * t) + 0.32f * Mathf.Sin(4f * Mathf.PI * leadHz * vib * t)) * 1.3f);
                float lead = leadTone * leadEnv * 0.19f;

                // Soft analog brush / hi-hat rhythm
                float subBeat = (beatF * 2f) % 1f;
                float hatEnv = Mathf.Exp(-subBeat * 42f);
                float white = (float)rng.NextDouble() * 2f - 1f;
                float hat = white * hatEnv * (presetIndex == 0 ? 0.065f : 0.035f);

                // Warm cassette hiss floor
                lpNoiseL = Mathf.Lerp(lpNoiseL, ((float)rng.NextDouble() * 2f - 1f), 0.18f);
                lpNoiseR = Mathf.Lerp(lpNoiseR, ((float)rng.NextDouble() * 2f - 1f), 0.18f);

                float edgeFade = 1f;
                if (f < 882) edgeFade = f / 882f;
                else if (f > frames - 882) edgeFade = (frames - f) / 882f;

                float mixL = (bass + pad + lead * 1.05f + hat * 0.85f + lpNoiseL * 0.006f) * edgeFade;
                float mixR = (bass + pad * 0.94f + lead * 0.90f + hat * 1.05f + lpNoiseR * 0.006f) * edgeFade;

                samples[f * 2]     = Mathf.Clamp(mixL, -0.92f, 0.92f);
                samples[f * 2 + 1] = Mathf.Clamp(mixR, -0.92f, 0.92f);
            }

            var clip = AudioClip.Create(title, frames, 2, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static string FormatVectorTitle(string raw, int maxChars)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "TAPE TRACK";
            string s = raw.Trim().Replace('_', ' ');
            var chars = new char[Math.Min(s.Length, maxChars)];
            int len = 0;
            for (int i = 0; i < s.Length && len < maxChars; i++)
            {
                char ch = char.ToUpperInvariant(s[i]);
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') ||
                    ch == ' ' || ch == '+' || ch == '-' || ch == '.' || ch == '/' || ch == '^')
                {
                    chars[len++] = ch;
                }
                else if (ch == ':' || ch == '\'' || ch == '&')
                {
                    chars[len++] = ' ';
                }
            }
            string res = new string(chars, 0, len).Trim();
            return string.IsNullOrEmpty(res) ? "TAPE TRACK" : res;
        }

        private static void FillPixelRect(Color[] px, int w, int h, int x0, int y0, int x1, int y1, Color col)
        {
            x0 = Mathf.Clamp(x0, 0, w - 1); x1 = Mathf.Clamp(x1, 0, w - 1);
            y0 = Mathf.Clamp(y0, 0, h - 1); y1 = Mathf.Clamp(y1, 0, h - 1);
            for (int y = y0; y <= y1; y++)
            {
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                    px[row + x] = col;
            }
        }

        internal static void DrawPixelSegment(
            Color[] px, float[] heightOpt, int w, int h,
            float x0, float y0, float x1, float y1,
            float halfT, Color ink, float hDelta = 0f)
        {
            int minX = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(x0, x1) - halfT - 1.5f));
            int maxX = Mathf.Min(w - 2, Mathf.CeilToInt(Mathf.Max(x0, x1) + halfT + 1.5f));
            int minY = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(y0, y1) - halfT - 1.5f));
            int maxY = Mathf.Min(h - 2, Mathf.CeilToInt(Mathf.Max(y0, y1) + halfT + 1.5f));
            float dx = x1 - x0, dy = y1 - y0;
            float lenSq = dx * dx + dy * dy;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float t = lenSq > 1e-4f ? Mathf.Clamp01(((x - x0) * dx + (y - y0) * dy) / lenSq) : 0f;
                    float cx = x0 + t * dx, cy = y0 + t * dy;
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    float a = Mathf.Clamp01(1f - (d - halfT) / 1.1f);
                    if (a > 0f)
                    {
                        int idx = y * w + x;
                        px[idx] = Color.Lerp(px[idx], ink, a * ink.a);
                        if (heightOpt != null && hDelta != 0f)
                            heightOpt[idx] = Mathf.Clamp01(heightOpt[idx] + hDelta * a);
                    }
                }
            }
        }

        private static bool TryDecodeImageBytes(byte[] bytes, out Color32[] pixels, out int width, out int height)
        {
            pixels = null;
            width = 0;
            height = 0;
            if (bytes == null || bytes.Length < 16) return false;

            var tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                bool ok = tmp.LoadImage(bytes, false) && tmp.width > 1 && tmp.height > 1;
                if (ok)
                {
                    width = tmp.width;
                    height = tmp.height;
                    pixels = tmp.GetPixels32();
                    return true;
                }
            }
            catch { }
            finally
            {
                UnityEngine.Object.Destroy(tmp);
            }
            return false;
        }

        private static byte[] ExtractImageSliceFromSpan(byte[] buf, int start, int length)
        {
            int end = Math.Min(buf.Length, start + length);
            for (int i = start; i + 8 < end; i++)
            {
                // PNG magic: 89 50 4E 47 0D 0A 1A 0A
                if (buf[i] == 0x89 && buf[i + 1] == 0x50 && buf[i + 2] == 0x4E && buf[i + 3] == 0x47 &&
                    buf[i + 4] == 0x0D && buf[i + 5] == 0x0A && buf[i + 6] == 0x1A && buf[i + 7] == 0x0A)
                {
                    int imgEnd = end;
                    for (int j = i + 8; j + 8 <= end; j++)
                    {
                        if (buf[j] == 0x49 && buf[j + 1] == 0x45 && buf[j + 2] == 0x4E && buf[j + 3] == 0x44 &&
                            buf[j + 4] == 0xAE && buf[j + 5] == 0x42 && buf[j + 6] == 0x60 && buf[j + 7] == 0x82)
                        {
                            imgEnd = j + 8;
                            break;
                        }
                    }
                    int sliceLen = imgEnd - i;
                    if (sliceLen > 32)
                    {
                        byte[] res = new byte[sliceLen];
                        Buffer.BlockCopy(buf, i, res, 0, sliceLen);
                        return res;
                    }
                }

                // JPEG magic: FF D8 FF
                if (buf[i] == 0xFF && buf[i + 1] == 0xD8 && buf[i + 2] == 0xFF)
                {
                    int imgEnd = end;
                    for (int j = end - 2; j > i + 4; j--)
                    {
                        if (buf[j] == 0xFF && buf[j + 1] == 0xD9)
                        {
                            imgEnd = j + 2;
                            break;
                        }
                    }
                    int sliceLen = imgEnd - i;
                    if (sliceLen > 32)
                    {
                        byte[] res = new byte[sliceLen];
                        Buffer.BlockCopy(buf, i, res, 0, sliceLen);
                        return res;
                    }
                }
            }
            return null;
        }

        private static byte[] TryExtractEmbeddedArtBytes(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
                return null;

            if (filePath.EndsWith(".flac", StringComparison.OrdinalIgnoreCase))
                return TryExtractFlacArtBytes(filePath);

            if (filePath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        return TryExtractId3ArtBytes(fs, out _);
                }
                catch
                {
                    return null;
                }
            }

            return null;
        }

        private static byte[] TryExtractId3ArtBytes(FileStream fs, out long tagEndOffset)
        {
            tagEndOffset = 0;
            if (fs == null || fs.Length < 32) return null;

            long origPos = fs.Position;
            byte[] hdr = new byte[10];
            if (fs.Read(hdr, 0, 10) != 10 ||
                hdr[0] != (byte)'I' || hdr[1] != (byte)'D' || hdr[2] != (byte)'3')
            {
                fs.Seek(origPos, SeekOrigin.Begin);
                return null;
            }

            int verMajor = hdr[3];
            int tagSize = ((hdr[6] & 0x7F) << 21) | ((hdr[7] & 0x7F) << 14) | ((hdr[8] & 0x7F) << 7) | (hdr[9] & 0x7F);
            tagEndOffset = Math.Min(fs.Length, origPos + 10L + Math.Max(0, tagSize));
            if (tagSize <= 10) return null;

            int readLen = (int)Math.Min(10L + tagSize, 10L * 1024L * 1024L);
            if (readLen <= 10) return null;

            byte[] buf = new byte[readLen];
            Buffer.BlockCopy(hdr, 0, buf, 0, 10);
            int got = fs.Read(buf, 10, readLen - 10);
            int totalLen = 10 + Math.Max(0, got);

            int pos = 10;
            if (verMajor >= 3 && (hdr[5] & 0x40) != 0 && pos + 4 <= totalLen)
            {
                int extSize = verMajor >= 4
                    ? ((buf[pos] & 0x7F) << 21) | ((buf[pos + 1] & 0x7F) << 14) | ((buf[pos + 2] & 0x7F) << 7) | (buf[pos + 3] & 0x7F)
                    : (buf[pos] << 24) | (buf[pos + 1] << 16) | (buf[pos + 2] << 8) | buf[pos + 3];
                if (extSize > 0 && pos + extSize < totalLen)
                    pos += (verMajor == 3 ? extSize + 4 : extSize);
            }

            int hdrLen = verMajor == 2 ? 6 : 10;
            while (pos + hdrLen < totalLen)
            {
                if (buf[pos] == 0) break;
                bool isPic = verMajor == 2
                    ? (buf[pos] == 'P' && buf[pos + 1] == 'I' && buf[pos + 2] == 'C')
                    : (buf[pos] == 'A' && buf[pos + 1] == 'P' && buf[pos + 2] == 'I' && buf[pos + 3] == 'C');

                int frameSize;
                if (verMajor == 2)
                    frameSize = (buf[pos + 3] << 16) | (buf[pos + 4] << 8) | buf[pos + 5];
                else if (verMajor >= 4)
                    frameSize = ((buf[pos + 4] & 0x7F) << 21) | ((buf[pos + 5] & 0x7F) << 14) | ((buf[pos + 6] & 0x7F) << 7) | (buf[pos + 7] & 0x7F);
                else
                    frameSize = (buf[pos + 4] << 24) | (buf[pos + 5] << 16) | (buf[pos + 6] << 8) | buf[pos + 7];

                if (frameSize <= 0 || frameSize > totalLen - (pos + hdrLen))
                    break;

                int dataStart = pos + hdrLen;
                if (isPic)
                {
                    byte[] img = ExtractImageSliceFromSpan(buf, dataStart, frameSize);
                    if (img != null) return img;
                }
                pos = dataStart + frameSize;
            }

            // Fallback scan inside ID3v2 header bytes if frames had non-standard padding/flags
            return ExtractImageSliceFromSpan(buf, 10, totalLen - 10);
        }

        private static int ReadBigEndianInt32(byte[] buf, int offset)
        {
            return (buf[offset] << 24) | (buf[offset + 1] << 16) | (buf[offset + 2] << 8) | buf[offset + 3];
        }

        internal static byte[] TryExtractFlacArtBytes(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return null;

            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length < 12) return null;

                    byte[] id3Art = TryExtractId3ArtBytes(fs, out long tagEndOffset);
                    fs.Seek(tagEndOffset, SeekOrigin.Begin);

                    byte[] marker = new byte[4];
                    if (fs.Read(marker, 0, 4) != 4 ||
                        marker[0] != (byte)'f' || marker[1] != (byte)'L' || marker[2] != (byte)'a' || marker[3] != (byte)'C')
                    {
                        return id3Art;
                    }

                    byte[] firstValidPic = null;
                    byte[] blkHdr = new byte[4];
                    while (fs.Read(blkHdr, 0, 4) == 4)
                    {
                        bool isLast = (blkHdr[0] & 0x80) != 0;
                        int blockType = blkHdr[0] & 0x7F;
                        int blockLen = (blkHdr[1] << 16) | (blkHdr[2] << 8) | blkHdr[3];
                        if (blockType == 127 || blockLen < 0) break;

                        if (blockType == 6 && blockLen > 32 && blockLen <= 12 * 1024 * 1024)
                        {
                            byte[] picBuf = new byte[blockLen];
                            int readTotal = 0;
                            while (readTotal < blockLen)
                            {
                                int n = fs.Read(picBuf, readTotal, blockLen - readTotal);
                                if (n <= 0) break;
                                readTotal += n;
                            }

                            if (readTotal >= 32)
                            {
                                int picType = ReadBigEndianInt32(picBuf, 0);
                                byte[] imgBytes = null;

                                int pos = 4;
                                if (pos + 4 <= readTotal)
                                {
                                    int mimeLen = ReadBigEndianInt32(picBuf, pos);
                                    pos += 4;
                                    if (mimeLen >= 0 && pos <= readTotal - mimeLen)
                                    {
                                        bool isUriRef = mimeLen == 3 &&
                                            picBuf[pos] == (byte)'-' && picBuf[pos + 1] == (byte)'-' && picBuf[pos + 2] == (byte)'>';
                                        pos += mimeLen;
                                        if (!isUriRef && pos + 4 <= readTotal)
                                        {
                                            int descLen = ReadBigEndianInt32(picBuf, pos);
                                            pos += 4;
                                            if (descLen >= 0 && pos <= readTotal - descLen - 20)
                                            {
                                                pos += descLen + 16; // skip width, height, depth, colors
                                                int dataLen = ReadBigEndianInt32(picBuf, pos);
                                                pos += 4;
                                                if (dataLen > 16 && pos + dataLen <= readTotal)
                                                {
                                                    imgBytes = new byte[dataLen];
                                                    Buffer.BlockCopy(picBuf, pos, imgBytes, 0, dataLen);
                                                }
                                            }
                                        }
                                    }
                                }

                                if (imgBytes == null)
                                    imgBytes = ExtractImageSliceFromSpan(picBuf, 0, readTotal);

                                if (imgBytes != null)
                                {
                                    // Prefer Front Cover (type 3); otherwise keep first valid artwork block
                                    if (picType == 3) return imgBytes;
                                    if (firstValidPic == null) firstValidPic = imgBytes;
                                }
                            }
                        }
                        else
                        {
                            if (fs.Position + blockLen > fs.Length) break;
                            fs.Seek(blockLen, SeekOrigin.Current);
                        }

                        if (isLast) break;
                    }

                    return firstValidPic ?? id3Art;
                }
            }
            catch
            {
                return null;
            }
        }

        private static string ResolveConfiguredOrFolderArtPath()
        {
            try
            {
                string raw = Plugin.CassetteCustomArtPath?.Value?.Trim().Trim('"', '\'');
                if (!string.IsNullOrEmpty(raw))
                {
                    if (File.Exists(raw)) return raw;
                    if (!Path.IsPathRooted(raw))
                    {
                        foreach (string dir in GetCandidateMusicFolders())
                        {
                            if (string.IsNullOrEmpty(dir)) continue;
                            string inMusic = Path.Combine(dir, raw);
                            if (File.Exists(inMusic)) return inMusic;
                        }
                        string pluginDir = Plugin.GetModRootDirectory();
                        if (!string.IsNullOrEmpty(pluginDir))
                        {
                            string inPlugin = Path.Combine(pluginDir, raw);
                            if (File.Exists(inPlugin)) return inPlugin;
                        }
                    }
                }

                foreach (string dir in GetCandidateMusicFolders())
                {
                    if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                    for (int i = 0; i < FolderArtCandidates.Length; i++)
                    {
                        string candidate = Path.Combine(dir, FolderArtCandidates[i]);
                        if (File.Exists(candidate)) return candidate;
                    }
                }
            }
            catch { }
            return null;
        }

        private static bool TryLoadArtPixels(TrackEntry entry, out Color32[] pixels, out int width, out int height)
        {
            pixels = null;
            width = 0;
            height = 0;

            try
            {
                if (entry != null && !string.IsNullOrEmpty(entry.ArtPath) && File.Exists(entry.ArtPath))
                {
                    if (TryDecodeImageBytes(File.ReadAllBytes(entry.ArtPath), out pixels, out width, out height))
                        return true;
                }

                if (entry != null && !entry.IsBuiltIn && !string.IsNullOrEmpty(entry.FilePath))
                {
                    byte[] emb = TryExtractEmbeddedArtBytes(entry.FilePath);
                    if (emb != null && TryDecodeImageBytes(emb, out pixels, out width, out height))
                        return true;
                }

                string globalArt = ResolveConfiguredOrFolderArtPath();
                if (!string.IsNullOrEmpty(globalArt) && File.Exists(globalArt))
                {
                    if (TryDecodeImageBytes(File.ReadAllBytes(globalArt), out pixels, out width, out height))
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static Texture2D GetOrCreateTrackArtTexture(TrackEntry entry, int trackIdx)
        {
            if (entry != null && entry.CachedArtTex != null)
                return entry.CachedArtTex;

            if (TryLoadArtPixels(entry, out Color32[] srcPx, out int sw, out int sh))
            {
                const int S = 512;
                Color[] px = new Color[S * S];
                int side = Math.Min(sw, sh);
                float offX = (sw - side) * 0.5f;
                float offY = (sh - side) * 0.5f;

                for (int y = 0; y < S; y++)
                {
                    float sy = offY + (y / (float)(S - 1)) * (side - 1);
                    int y0 = Mathf.Clamp(Mathf.FloorToInt(sy), 0, sh - 1);
                    int y1 = Mathf.Clamp(y0 + 1, 0, sh - 1);
                    float fy = sy - y0;

                    for (int x = 0; x < S; x++)
                    {
                        float sx = offX + (x / (float)(S - 1)) * (side - 1);
                        int x0 = Mathf.Clamp(Mathf.FloorToInt(sx), 0, sw - 1);
                        int x1 = Mathf.Clamp(x0 + 1, 0, sw - 1);
                        float fx = sx - x0;

                        Color c00 = srcPx[y0 * sw + x0];
                        Color c10 = srcPx[y0 * sw + x1];
                        Color c01 = srcPx[y1 * sw + x0];
                        Color c11 = srcPx[y1 * sw + x1];
                        Color c = Color.Lerp(Color.Lerp(c00, c10, fx), Color.Lerp(c01, c11, fx), fy);

                        // Thin dark edge bevel only — keep full custom artwork unobstructed
                        if (x < 3 || x >= S - 3 || y < 3 || y >= S - 3)
                            c = Color.Lerp(c, new Color(0.08f, 0.08f, 0.09f, 1f), 0.72f);

                        c.a = 1f;
                        px[y * S + x] = c;
                    }
                }

                var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
                {
                    name = $"F4E_Cockpit_CassetteArt_{trackIdx}",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 8
                };
                tex.SetPixels(px);
                tex.Apply(true, false);
                if (entry != null) entry.CachedArtTex = tex;
                return tex;
            }

            Texture2D proc = BuildProceduralAlbumArtTexture(entry, trackIdx);
            if (entry != null) entry.CachedArtTex = proc;
            return proc;
        }

        private static Texture2D BuildProceduralAlbumArtTexture(TrackEntry entry, int trackIdx)
        {
            const int S = 256;
            Color[] px = new Color[S * S];

            int hash = Math.Abs((entry?.Title ?? "F4").GetHashCode()) + trackIdx * 17;
            int theme = (entry != null && entry.IsBuiltIn) ? (entry.BuiltInIndex & 3) : (hash % 4);

            Color[] skyTops =
            {
                new Color(0.18f, 0.07f, 0.14f, 1f),
                new Color(0.05f, 0.11f, 0.24f, 1f),
                new Color(0.09f, 0.16f, 0.11f, 1f),
                new Color(0.06f, 0.17f, 0.22f, 1f)
            };
            Color[] skyBots =
            {
                new Color(0.86f, 0.34f, 0.12f, 1f),
                new Color(0.24f, 0.44f, 0.66f, 1f),
                new Color(0.74f, 0.50f, 0.16f, 1f),
                new Color(0.68f, 0.20f, 0.42f, 1f)
            };
            Color[] accents =
            {
                new Color(0.98f, 0.72f, 0.24f, 1f),
                new Color(0.95f, 0.78f, 0.30f, 1f),
                new Color(0.88f, 0.76f, 0.32f, 1f),
                new Color(0.32f, 0.88f, 0.82f, 1f)
            };

            Color skyTop = skyTops[theme];
            Color skyBot = skyBots[theme];
            Color accent = accents[theme];
            Color cream = new Color(0.91f, 0.87f, 0.77f, 1f);
            Color charcoal = new Color(0.08f, 0.09f, 0.10f, 1f);

            const float vinylCx = 194f, vinylCy = 186f, vinylR = 46f;
            const float sunCx = 112f, sunCy = 128f, sunR = 48f;

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    if (x < 7 || x >= S - 7 || y < 7 || y >= S - 7)
                    {
                        px[y * S + x] = cream;
                        continue;
                    }
                    if (x < 10 || x >= S - 10 || y < 10 || y >= S - 10)
                    {
                        px[y * S + x] = charcoal;
                        continue;
                    }
                    if (y < 48)
                    {
                        px[y * S + x] = charcoal;
                        continue;
                    }

                    uint hs = (uint)(x * 374761393 + y * 668265263);
                    hs = (hs ^ (hs >> 13)) * 1274126177u;
                    float grain = ((hs & 255u) / 255f - 0.5f) * 0.03f;

                    float skyF = Mathf.InverseLerp(88f, 246f, y);
                    Color c;
                    if (y >= 88)
                    {
                        c = Color.Lerp(skyBot, skyTop, skyF);
                        // Retro sun disc with horizontal scanline cutouts
                        float sd = Vector2.Distance(new Vector2(x, y), new Vector2(sunCx, sunCy));
                        if (sd < sunR && (y > 128 || (y % 9 >= 3)))
                        {
                            Color sunCol = Color.Lerp(accent, new Color(0.99f, 0.92f, 0.65f, 1f), Mathf.InverseLerp(92f, 165f, y));
                            c = Color.Lerp(c, sunCol, Mathf.Clamp01((sunR - sd) * 0.45f));
                        }
                    }
                    else
                    {
                        // Ocean / tarmac perspective grid horizon
                        float groundF = Mathf.InverseLerp(48f, 88f, y);
                        c = Color.Lerp(new Color(0.05f, 0.06f, 0.09f, 1f), skyBot * 0.42f, groundF);
                        bool gridH = ((y - 48) % Math.Max(4, (y - 44) / 3)) == 0;
                        float perspX = (x - 128f) / Mathf.Lerp(2.4f, 0.45f, groundF);
                        bool gridV = Mathf.Abs(Mathf.Repeat(perspX + 12f, 24f) - 12f) < 1.1f;
                        if (gridH || gridV)
                            c = Color.Lerp(c, accent * 0.72f, 0.45f);
                    }

                    // Peeking 45 RPM vinyl record disc in upper-right corner
                    float vd = Vector2.Distance(new Vector2(x, y), new Vector2(vinylCx, vinylCy));
                    if (vd < vinylR)
                    {
                        float rimAlpha = Mathf.Clamp01((vinylR - vd) * 0.8f);
                        float sheen = 0.06f + 0.05f * Mathf.Sin(vd * 1.15f) + 0.08f * Mathf.Pow(Mathf.Abs(Mathf.Cos(Mathf.Atan2(y - vinylCy, x - vinylCx) + 0.8f)), 6f);
                        Color discCol = new Color(sheen, sheen, sheen * 1.05f, 1f);
                        if (vd < 17f) discCol = accent * 0.90f;
                        if (vd < 15.5f && vd >= 13.5f) discCol = charcoal;
                        if (vd < 4.5f) discCol = cream;
                        c = Color.Lerp(c, discCol, rimAlpha);
                    }

                    c.r = Mathf.Clamp01(c.r + grain);
                    c.g = Mathf.Clamp01(c.g + grain);
                    c.b = Mathf.Clamp01(c.b + grain);
                    c.a = 1f;
                    px[y * S + x] = c;
                }
            }

            // Twin contrail streaks & F-4E Phantom climbing silhouette across the sun
            DrawPixelSegment(px, null, S, S, 24f, 94f, 128f, 146f, 1.3f, new Color(cream.r, cream.g, cream.b, 0.75f));
            DrawPixelSegment(px, null, S, S, 28f, 89f, 132f, 141f, 1.3f, new Color(cream.r, cream.g, cream.b, 0.75f));
            DrawPixelSegment(px, null, S, S, 114f, 138f, 168f, 166f, 2.8f, charcoal); // fuselage
            DrawPixelSegment(px, null, S, S, 132f, 147f, 122f, 170f, 2.2f, charcoal); // upper swept wing
            DrawPixelSegment(px, null, S, S, 136f, 149f, 154f, 132f, 2.2f, charcoal); // lower swept wing
            DrawPixelSegment(px, null, S, S, 118f, 140f, 108f, 158f, 1.8f, charcoal); // F-4 tail fin

            // Bottom sleeve header divider & crisp 1970s label typography
            FillPixelRect(px, S, S, 10, 47, S - 11, 49, accent);
            string sideTxt = ((trackIdx % 2) == 0 ? "SIDE A" : "SIDE B") + $"  STEREO  TC72-{(trackIdx + 1):00}";
            F4Loader.DrawVectorText(sideTxt, 16f, 33f, 5.8f, 8.5f, 7.6f,
                (a, b, c, d) => DrawPixelSegment(px, null, S, S, a, b, c, d, 0.85f, accent));

            string title = FormatVectorTitle(entry?.Title, 17);
            F4Loader.DrawVectorText(title, 16f, 15f, 7.8f, 12f, 10.2f,
                (a, b, c, d) => DrawPixelSegment(px, null, S, S, a, b, c, d, 1.0f, cream));

            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = $"F4E_Cockpit_CassetteArt_{trackIdx}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
            tex.SetPixels(px);
            tex.Apply(true, false);
            return tex;
        }

        public static Texture2D GetOrCreateTrackTapeLabelTexture(TrackEntry entry, int trackIdx)
        {
            if (entry != null && entry.CachedLabelTex != null)
                return entry.CachedLabelTex;

            const int W = 256, H = 128;
            Color[] px = new Color[W * H];

            int theme = (entry != null && entry.IsBuiltIn)
                ? (entry.BuiltInIndex & 3)
                : (Math.Abs((entry?.Title ?? "T").GetHashCode()) + trackIdx) % 4;
            Color[] stripes =
            {
                new Color(0.84f, 0.30f, 0.08f, 1f),
                new Color(0.14f, 0.38f, 0.62f, 1f),
                new Color(0.42f, 0.48f, 0.14f, 1f),
                new Color(0.68f, 0.16f, 0.36f, 1f)
            };
            Color stripeCol = stripes[theme];
            Color paper = new Color(0.93f, 0.89f, 0.78f, 1f);
            Color ink = new Color(0.12f, 0.12f, 0.14f, 1f);

            FillPixelRect(px, W, H, 0, 0, W - 1, H - 1, new Color(0.16f, 0.16f, 0.17f, 1f));
            FillPixelRect(px, W, H, 5, 5, W - 6, H - 6, paper);

            // Retro 1970s dual cassette stripe & index lines
            FillPixelRect(px, W, H, 5, 22, W - 6, 38, stripeCol);
            FillPixelRect(px, W, H, 5, 16, W - 6, 20, new Color(0.92f, 0.72f, 0.22f, 1f));
            FillPixelRect(px, W, H, 10, 56, 178, 57, new Color(0.68f, 0.65f, 0.56f, 1f));
            FillPixelRect(px, W, H, 10, 76, 178, 77, new Color(0.68f, 0.65f, 0.56f, 1f));
            FillPixelRect(px, W, H, 10, 96, 178, 97, new Color(0.68f, 0.65f, 0.56f, 1f));

            // Left Side A/B stamp box
            FillPixelRect(px, W, H, 10, 82, 38, 114, ink);
            F4Loader.DrawVectorText((trackIdx % 2) == 0 ? "A" : "B", 18f, 89f, 12f, 18f, 14f,
                (a, b, c, d) => DrawPixelSegment(px, null, W, H, a, b, c, d, 1.3f, paper));

            // Mini album-cover badge sampled onto the right side of the cassette sticker
            Texture2D artTex = GetOrCreateTrackArtTexture(entry, trackIdx);
            if (artTex != null)
            {
                Color[] artPx = artTex.GetPixels();
                int aw = artTex.width, ah = artTex.height;
                const int bx0 = 186, by0 = 46, bSize = 70;
                FillPixelRect(px, W, H, bx0 - 2, by0 - 2, bx0 + bSize + 1, by0 + bSize + 1, ink);
                for (int y = 0; y < bSize; y++)
                {
                    int sy = Mathf.Clamp(Mathf.FloorToInt((y / (float)(bSize - 1)) * (ah - 1)), 0, ah - 1);
                    for (int x = 0; x < bSize; x++)
                    {
                        int sx = Mathf.Clamp(Mathf.FloorToInt((x / (float)(bSize - 1)) * (aw - 1)), 0, aw - 1);
                        px[(by0 + y) * W + (bx0 + x)] = artPx[sy * aw + sx];
                    }
                }
            }

            string shortTitle = FormatVectorTitle(entry?.Title, 14);
            F4Loader.DrawVectorText(shortTitle, 44f, 92f, 7.2f, 11f, 9.2f,
                (a, b, c, d) => DrawPixelSegment(px, null, W, H, a, b, c, d, 0.95f, ink));
            F4Loader.DrawVectorText("C-90 CRO2", 12f, 6f, 5.5f, 8.5f, 7.2f,
                (a, b, c, d) => DrawPixelSegment(px, null, W, H, a, b, c, d, 0.8f, ink));
            F4Loader.DrawVectorText($"TRK {trackIdx + 1:00}", 186f, 6f, 5.5f, 8.5f, 7.2f,
                (a, b, c, d) => DrawPixelSegment(px, null, W, H, a, b, c, d, 0.8f, ink));

            var labelTex = new Texture2D(W, H, TextureFormat.RGBA32, true, false)
            {
                name = $"F4E_Cockpit_CassetteLabel_{trackIdx}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
            labelTex.SetPixels(px);
            labelTex.Apply(true, false);
            if (entry != null) entry.CachedLabelTex = labelTex;
            return labelTex;
        }
    }

    public static class F4CassettePlayerSystem
    {
        private static Texture2D CassetteFaceTex;
        private static Texture2D CassetteFaceNrm;
        private static Material CassetteFaceMat;
        private static Material CassetteTapeOxideMat;

        private static Texture2D CreateCassetteFaceTexture(out Texture2D normalOut)
        {
            if (CassetteFaceTex != null && CassetteFaceNrm != null)
            {
                normalOut = CassetteFaceNrm;
                return CassetteFaceTex;
            }

            const int W = 512, H = 256;
            Color[] px = new Color[W * H];
            float[] height = new float[W * H];

            void FillRectH(int x0, int y0, int x1, int y1, Color col, float hVal)
            {
                x0 = Mathf.Clamp(x0, 0, W - 1); x1 = Mathf.Clamp(x1, 0, W - 1);
                y0 = Mathf.Clamp(y0, 0, H - 1); y1 = Mathf.Clamp(y1, 0, H - 1);
                for (int y = y0; y <= y1; y++)
                {
                    int r = y * W;
                    for (int x = x0; x <= x1; x++)
                    {
                        px[r + x] = col;
                        height[r + x] = hVal;
                    }
                }
            }

            // 1. Sleek Walkman dark titanium-anodized metal base across upper brow (v=0.56..1.00 -> y=143..255)
            //    and matte charcoal deck metal across lower key strip & right control column (y=0..136)
            for (int y = 0; y < H; y++)
            {
                bool upperStrip = y >= 143;
                for (int x = 0; x < W; x++)
                {
                    uint hs = (uint)(x * 374761393 + y * 668265263);
                    hs = (hs ^ (hs >> 13)) * 1274126177u;
                    float grain = ((hs & 255u) / 255f - 0.5f);
                    float brush = Mathf.Sin(x * 0.30f) * 0.008f + grain * 0.015f;
                    int idx = y * W + x;

                    if (upperStrip)
                    {
                        float b = 0.25f + brush;
                        px[idx] = new Color(b * 0.96f, b * 0.99f, b * 1.06f, 1f);
                        height[idx] = 0.62f + grain * 0.04f;
                    }
                    else
                    {
                        float b = 0.11f + grain * 0.012f;
                        px[idx] = new Color(b * 0.96f, b * 0.99f, b * 1.04f, 1f);
                        height[idx] = 0.38f + grain * 0.03f;
                    }
                }
            }

            Color inkSilver = new Color(0.84f, 0.86f, 0.88f, 1f);
            Color inkDark   = new Color(0.08f, 0.09f, 0.10f, 1f);
            Color inkAmber  = new Color(0.92f, 0.56f, 0.16f, 1f);
            Color inkRed    = new Color(0.86f, 0.22f, 0.16f, 1f);

            // 2. Top Walkman Header Strip (y=143..255 maps x=-0.036..+0.036):
            //    x=-0.035..-0.006 (px 7..213): Model badge "WALKMAN TC-72"
            FillRectH(8, 200, 208, 246, new Color(0.09f, 0.10f, 0.12f, 1f), 0.50f);
            F4Loader.DrawVectorText("WALKMAN", 16f, 211f, 12f, 24f, 16f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, height, W, H, a, b, c, d, 1.2f, inkSilver, -0.02f));
            F4Loader.DrawVectorText("TC-72 STEREO", 16f, 156f, 9f, 20f, 12.8f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, height, W, H, a, b, c, d, 1.05f, inkAmber, -0.04f));

            // 3-digit mechanical tape counter window (x=-0.004..+0.007 -> px 227..306)
            FillRectH(222, 152, 306, 224, new Color(0.05f, 0.05f, 0.06f, 1f), 0.25f);
            for (int d = 0; d < 3; d++)
            {
                int wx = 228 + d * 24;
                FillRectH(wx, 162, wx + 20, 214, new Color(0.13f, 0.14f, 0.16f, 1f), 0.30f);
            }
            F4Loader.DrawVectorText("042", 231f, 171f, 13f, 34f, 24f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H, a, b, c, d, 1.35f, inkSilver));
            F4Loader.DrawVectorText("TAPE", 232f, 232f, 6.5f, 11f, 9f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, height, W, H, a, b, c, d, 0.85f, inkSilver, -0.03f));

            // Small PL / PK labels below indicator LEDs (px 316..370)
            F4Loader.DrawVectorText("PL", 316f, 154f, 6f, 12f, 8.2f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H, a, b, c, d, 0.9f, inkSilver));
            F4Loader.DrawVectorText("PK", 346f, 154f, 6f, 12f, 8.2f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H, a, b, c, d, 0.9f, inkRed));

            // Warm Backlit Analog VU Meter Card (x=+0.017..+0.035 -> px 377..505, center x=437, pivot y=155)
            FillRectH(374, 146, 506, 250, new Color(0.12f, 0.12f, 0.13f, 1f), 0.32f);
            FillRectH(379, 150, 501, 246, new Color(0.92f, 0.75f, 0.42f, 1f), 0.24f);
            float pivX = 437f, pivY = 154f, arcR = 72f;
            for (int ti = 0; ti <= 10; ti++)
            {
                float frac = ti / 10f;
                float deg = Mathf.Lerp(-40f, 36f, frac);
                float rad = (90f - deg) * Mathf.Deg2Rad;
                Color tickCol = frac >= 0.70f ? new Color(0.80f, 0.12f, 0.08f, 1f) : inkDark;
                float r0 = (ti % 2 == 0) ? arcR - 12f : arcR - 7f;
                F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H,
                    pivX + Mathf.Cos(rad) * r0, pivY + Mathf.Sin(rad) * r0,
                    pivX + Mathf.Cos(rad) * (arcR + 2f), pivY + Mathf.Sin(rad) * (arcR + 2f), 1.2f, tickCol);
                if (ti < 10)
                {
                    float nextDeg = Mathf.Lerp(-40f, 36f, (ti + 1) / 10f);
                    float nextRad = (90f - nextDeg) * Mathf.Deg2Rad;
                    F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H,
                        pivX + Mathf.Cos(rad) * arcR, pivY + Mathf.Sin(rad) * arcR,
                        pivX + Mathf.Cos(nextRad) * arcR, pivY + Mathf.Sin(nextRad) * arcR, 1.4f, tickCol);
                }
            }
            F4Loader.DrawVectorText("VU", 425f, 166f, 8.5f, 13f, 11f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H, a, b, c, d, 1.0f, inkDark));

            // 3. Lower Key-Legend Strip (y=0..61, x=0..369 -> centered over keys -0.029..-0.016..-0.003..+0.010..+0.023)
            FillRectH(0, 56, 369, 61, new Color(0.24f, 0.26f, 0.29f, 1f), 0.45f);
            string[] keyWords = { "REC", "REW", "PLAY", "FF", "STOP" };
            float[] keyTxtX = { 21f, 94f, 161f, 245f, 306f };
            for (int ki = 0; ki < keyWords.Length; ki++)
            {
                Color c = ki == 0 ? inkRed : inkSilver;
                F4Loader.DrawVectorText(keyWords[ki], keyTxtX[ki], 16f, 9f, 24f, 12f,
                    (a, b, c2, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, height, W, H, a, b, c2, d, 1.05f, c, -0.04f));
            }

            // 4. Right Control Fascia Legends (x=379..511, y=0..133 -> VOL / EQ / ICS aligned to -0.0020 / -0.0105 / -0.0190)
            FillRectH(379, 0, 511, 133, new Color(0.14f, 0.15f, 0.18f, 1f), 0.40f);
            F4Loader.DrawVectorText("VOL", 386f, 95f, 6.5f, 14f, 8.5f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H, a, b, c, d, 0.95f, inkSilver));
            F4Loader.DrawVectorText("EQ",  390f, 55f, 6.5f, 14f, 8.5f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H, a, b, c, d, 0.95f, inkSilver));
            F4Loader.DrawVectorText("ICS", 386f, 15f, 6.5f, 14f, 8.5f,
                (a, b, c, d) => F4CassetteMusicLibrary.DrawPixelSegment(px, null, W, H, a, b, c, d, 0.95f, inkAmber));

            var albedoTex = new Texture2D(W, H, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_Cockpit_CassetteFace",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
            albedoTex.SetPixels(px);
            albedoTex.Apply(true, false);

            Color[] nrmPx = new Color[W * H];
            for (int y = 0; y < H; y++)
            {
                int ym = Mathf.Max(0, y - 1), yp = Mathf.Min(H - 1, y + 1);
                for (int x = 0; x < W; x++)
                {
                    int xm = Mathf.Max(0, x - 1), xp = Mathf.Min(W - 1, x + 1);
                    float dhdx = (height[y * W + xp] - height[y * W + xm]) * 2.0f;
                    float dhdy = (height[yp * W + x] - height[ym * W + x]) * 2.0f;
                    Vector3 n = new Vector3(-dhdx, -dhdy, 1f).normalized;
                    nrmPx[y * W + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
            var nrmTex = new Texture2D(W, H, TextureFormat.RGBA32, true, true)
            {
                name = "F4E_Cockpit_CassetteFace_N",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
            nrmTex.SetPixels(nrmPx);
            nrmTex.Apply(true, false);

            CassetteFaceTex = albedoTex;
            CassetteFaceNrm = nrmTex;
            normalOut = nrmTex;
            return albedoTex;
        }

        internal static void BuildCockpitCassetteDeck(Transform cockpitHolder, Aircraft aircraft, int layer)
        {
            if (cockpitHolder == null) return;

            Texture2D texFace = CreateCassetteFaceTexture(out _);
            if (CassetteFaceMat == null)
            {
                // Nuclear Option strips (_NORMALMAP + _EMISSION) from URP/Lit: use compiled (_EMISSION) variant.
                CassetteFaceMat = F4Loader.MakeCockpitMat("F4E_Cockpit_CassetteFaceMat", Color.white, 0.28f, 0.26f, texFace, true, null);
                if (CassetteFaceMat != null && CassetteFaceMat.HasProperty("_EmissionColor"))
                {
                    CassetteFaceMat.EnableKeyword("_EMISSION");
                    CassetteFaceMat.SetColor("_EmissionColor", new Color(0.14f, 0.12f, 0.08f));
                    if (CassetteFaceMat.HasProperty("_EmissionMap"))
                        CassetteFaceMat.SetTexture("_EmissionMap", texFace);
                }
            }

            if (CassetteTapeOxideMat == null)
            {
                CassetteTapeOxideMat = F4Loader.MakeCockpitMat(
                    "F4E_Cockpit_CassetteTapeMat",
                    new Color(0.24f, 0.105f, 0.048f, 1f),
                    0.20f,
                    0.04f);
            }

            var deckRoot = new GameObject("F4E_Cockpit_CassetteDeck") { layer = layer };
            deckRoot.transform.SetParent(cockpitHolder, false);
            deckRoot.transform.localPosition = Vector3.zero;
            deckRoot.transform.localRotation = Quaternion.identity;
            deckRoot.transform.localScale = Vector3.one;

            var visualsGo = new GameObject("F4E_Cockpit_CassetteVisuals") { layer = layer };
            visualsGo.transform.SetParent(deckRoot.transform, false);
            Transform visuals = visualsGo.transform;

            var chassisGo = new GameObject("F4E_Cockpit_CassetteChassis") { layer = layer };
            chassisGo.transform.SetParent(visuals, false);
            Transform chassis = chassisGo.transform;

            // Built cleanly in deck-local coordinates (+X Right, +Y Up, -Z Toward Pilot)
            // so ApplyMountPose() with LookRotation(-forwardToPilot, up) renders zero mirroring!
            var bMount    = new F4Loader.CockpitMeshBuilder();
            var bCase     = new F4Loader.CockpitMeshBuilder();
            var bDark     = new F4Loader.CockpitMeshBuilder();
            var bChrome   = new F4Loader.CockpitMeshBuilder();
            var bGunmetal = new F4Loader.CockpitMeshBuilder();
            var bRubber   = new F4Loader.CockpitMeshBuilder();
            var bGlass    = new F4Loader.CockpitMeshBuilder();
            var bTape     = new F4Loader.CockpitMeshBuilder();
            var bFace     = new F4Loader.CockpitMeshBuilder();

            void LocalBoxOffset(F4Loader.CockpitMeshBuilder dst, Vector3 originOffset, float x0, float x1, float y0, float y1, float zFront0, float zFront1, float chamfer = 0f)
            {
                // zFront > 0 means protruding toward pilot (mapped to local -Z)
                float nz0 = -zFront0, nz1 = -zFront1;
                Vector3 c = new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (nz0 + nz1) * 0.5f) - originOffset;
                Vector3 ax = Vector3.right * (Mathf.Abs(x1 - x0) * 0.5f);
                Vector3 ay = Vector3.up * (Mathf.Abs(y1 - y0) * 0.5f);
                Vector3 az = Vector3.forward * (Mathf.Abs(nz1 - nz0) * 0.5f);
                if (chamfer > 0f) dst.ChamferedBox(c, ax, ay, az, chamfer);
                else dst.Box(c, ax, ay, az);
            }
            void LocalBox(F4Loader.CockpitMeshBuilder dst, float x0, float x1, float y0, float y1, float zFront0, float zFront1, float chamfer = 0f) =>
                LocalBoxOffset(dst, Vector3.zero, x0, x1, y0, y1, zFront0, zFront1, chamfer);
            Vector3 Dpt(float x, float y, float zFront) => new Vector3(x, y, -zFront);

            // -----------------------------------------------------------------
            // 1. WALKMAN TC-72 LOWER CHASSIS (76mm W x 52mm H x 24mm D) + REAR MOUNT
            // -----------------------------------------------------------------
            LocalBox(bCase, -0.0380f, +0.0380f, -0.0360f, +0.0160f, -0.0240f, -0.0055f, 0.09f);
            LocalBox(bCase, -0.0380f, +0.0380f, +0.0050f, +0.0160f, -0.0055f, +0.0002f, 0.08f);
            LocalBox(bCase, -0.0380f, -0.0350f, -0.0230f, +0.0050f, -0.0055f, +0.0004f);
            LocalBox(bCase, +0.0140f, +0.0380f, -0.0268f, +0.0050f, -0.0055f, +0.0002f);
            LocalBox(bDark, -0.0380f, +0.0380f, -0.0360f, -0.0230f, -0.0055f, -0.0028f);
            LocalBox(bCase, -0.0380f, +0.0380f, -0.0360f, -0.0342f, -0.0028f, +0.0018f);

            LocalBox(bChrome, -0.0380f, +0.0380f, +0.0150f, +0.0162f, -0.0010f, +0.0016f);
            LocalBox(bChrome, -0.0380f, -0.0364f, -0.0360f, +0.0160f, -0.0010f, +0.0016f);
            LocalBox(bChrome, +0.0364f, +0.0380f, -0.0360f, +0.0160f, -0.0010f, +0.0016f);
            LocalBox(bChrome, -0.0380f, +0.0142f, +0.0046f, +0.0056f, +0.0000f, +0.0016f);

            for (int r = 0; r < 4; r++)
            {
                float ry = -0.022f + r * 0.0095f;
                LocalBox(bRubber, -0.0388f, -0.0376f, ry - 0.0018f, ry + 0.0018f, -0.020f, -0.008f);
                LocalBox(bRubber, +0.0376f, +0.0388f, ry - 0.0018f, ry + 0.0018f, -0.020f, -0.008f);
            }
            // Rear cradle remains fixed on mount root so knocked player chassis tilts visibly off the bracket
            LocalBox(bMount, -0.022f, +0.022f, -0.020f, +0.002f, -0.0360f, -0.0235f, 0.14f);
            bMount.CylinderBetween(Dpt(0f, -0.009f, -0.025f), Dpt(0f, -0.009f, -0.014f), 0.0042f, 8);
            F4Loader.AddCockpitPiece(visuals, "F4E_Cockpit_CassetteMount", bMount.ToSmoothMesh("F4E_Cockpit_CassetteMount", 40f), F4Loader.F4CockpitGunmetalMat ?? F4Loader.F4CockpitRwrCaseMat ?? F4Loader.F4CockpitBezelMat, layer);

            bChrome.CylinderBetween(Dpt(+0.038f, -0.004f, -0.016f), Dpt(+0.044f, -0.004f, -0.016f), 0.0018f, 8);
            bRubber.CylinderBetween(Dpt(+0.044f, -0.004f, -0.016f), Dpt(+0.048f, -0.016f, -0.026f), 0.0015f, 8);
            bRubber.CylinderBetween(Dpt(+0.048f, -0.016f, -0.026f), Dpt(+0.038f, -0.032f, -0.034f), 0.0015f, 8);

            // -----------------------------------------------------------------
            // 2. UPPER TIER (y=+0.018..+0.062): DEDICATED 1:1 ALBUM ART SLEEVE
            // -----------------------------------------------------------------
            LocalBox(bGunmetal, -0.018f, -0.012f, +0.013f, +0.024f, -0.014f, -0.004f, 0.14f);
            LocalBox(bGunmetal, +0.012f, +0.018f, +0.013f, +0.024f, -0.014f, -0.004f, 0.14f);

            LocalBox(bDark, -0.0222f, +0.0222f, +0.0178f, +0.0622f, -0.0075f, +0.0005f, 0.08f);
            LocalBox(bGunmetal, -0.0220f, +0.0220f, +0.0600f, +0.0618f, +0.0002f, +0.0020f, 0.15f);
            LocalBox(bGunmetal, -0.0220f, +0.0220f, +0.0182f, +0.0200f, +0.0002f, +0.0020f, 0.15f);
            LocalBox(bGunmetal, -0.0220f, -0.0200f, +0.0182f, +0.0618f, +0.0002f, +0.0020f, 0.15f);
            LocalBox(bGunmetal, +0.0200f, +0.0220f, +0.0182f, +0.0618f, +0.0002f, +0.0020f, 0.15f);

            var bArt = new F4Loader.CockpitMeshBuilder();
            bArt.Quad(
                Dpt(-0.0200f, +0.0200f, +0.0008f), Dpt(+0.0200f, +0.0200f, +0.0008f),
                Dpt(+0.0200f, +0.0600f, +0.0008f), Dpt(-0.0200f, +0.0600f, +0.0008f),
                -Vector3.forward, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);

            Texture2D initArtTex = F4CassetteMusicLibrary.GetOrCreateTrackArtTexture(F4CassetteMusicLibrary.GetTrack(0), 0);
            Material artMat = F4Loader.MakeCockpitMat("F4E_Cockpit_CassetteArtMat", new Color(0.86f, 0.86f, 0.86f, 1f), 0.08f, 0.0f, initArtTex, true);
            if (artMat != null && artMat.HasProperty("_EmissionColor"))
            {
                artMat.EnableKeyword("_EMISSION");
                artMat.SetColor("_EmissionColor", new Color(0.11f, 0.11f, 0.11f));
                if (artMat.HasProperty("_EmissionMap") && initArtTex != null)
                    artMat.SetTexture("_EmissionMap", initArtTex);
            }
            var artMr = F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteArtQuad", bArt.ToMesh("F4E_Cockpit_CassetteArtMesh"), artMat, layer);
            if (artMr != null)
            {
                artMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                artMr.receiveShadows = true;
            }

            bGlass.Quad(
                Dpt(-0.0200f, +0.0200f, +0.0014f), Dpt(+0.0200f, +0.0200f, +0.0014f),
                Dpt(+0.0200f, +0.0600f, +0.0014f), Dpt(-0.0200f, +0.0600f, +0.0014f),
                -Vector3.forward, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
            bGlass.Quad(
                Dpt(+0.0170f, +0.0055f, +0.0014f), Dpt(+0.0355f, +0.0055f, +0.0014f),
                Dpt(+0.0355f, +0.0150f, +0.0014f), Dpt(+0.0170f, +0.0150f, +0.0014f),
                -Vector3.forward, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);

            // -----------------------------------------------------------------
            // 3. WALKMAN FACEPLATE STRIPS (BROW + KEY SYMBOLS + KNOB LABELS)
            // -----------------------------------------------------------------
            bFace.Quad(
                Dpt(-0.0360f, +0.0052f, +0.0005f), Dpt(+0.0360f, +0.0052f, +0.0005f),
                Dpt(+0.0360f, +0.0152f, +0.0005f), Dpt(-0.0360f, +0.0152f, +0.0005f),
                -Vector3.forward, new Vector2(0f, 0.56f), new Vector2(1f, 0.56f), new Vector2(1f, 1f), new Vector2(0f, 1f));
            bFace.Quad(
                Dpt(-0.0360f, -0.0268f, +0.0008f), Dpt(+0.0300f, -0.0268f, +0.0008f),
                Dpt(+0.0300f, -0.0232f, +0.0008f), Dpt(-0.0360f, -0.0232f, +0.0008f),
                -Vector3.forward, new Vector2(0f, 0f), new Vector2(0.72f, 0f), new Vector2(0.72f, 0.24f), new Vector2(0f, 0.24f));
            bFace.Quad(
                Dpt(+0.0160f, -0.0235f, +0.0005f), Dpt(+0.0360f, -0.0235f, +0.0005f),
                Dpt(+0.0360f, +0.0048f, +0.0005f), Dpt(+0.0160f, +0.0048f, +0.0005f),
                -Vector3.forward, new Vector2(0.74f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0.52f), new Vector2(0.74f, 0.52f));

            var faceMr = F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteFace", bFace.ToMesh("F4E_Cockpit_CassetteFace"), CassetteFaceMat, layer);

            // -----------------------------------------------------------------
            // 4. RECESSED 3D CASSETTE BAY, CASSETTE SHELL & HOLLOW-RING REELS
            // -----------------------------------------------------------------
            LocalBox(bGunmetal, -0.0345f, +0.0135f, -0.0225f, +0.0045f, -0.0054f, -0.0048f);
            LocalBox(bChrome, -0.0145f, -0.0085f, -0.0218f, -0.0196f, -0.0048f, -0.0010f);
            bChrome.CylinderBetween(Dpt(-0.0045f, -0.0205f, -0.0048f), Dpt(-0.0045f, -0.0205f, -0.0006f), 0.00065f, 8);
            bRubber.CylinderBetween(Dpt(-0.0015f, -0.0207f, -0.0048f), Dpt(-0.0015f, -0.0207f, -0.0010f), 0.0016f, 12);
            bChrome.CylinderBetween(Dpt(-0.0285f, -0.0205f, -0.0048f), Dpt(-0.0285f, -0.0205f, -0.0010f), 0.0012f, 10);
            bChrome.CylinderBetween(Dpt(+0.0075f, -0.0205f, -0.0048f), Dpt(+0.0075f, -0.0205f, -0.0010f), 0.0012f, 10);
            bTape.CylinderBetween(Dpt(-0.0285f, -0.0205f, -0.0030f), Dpt(+0.0075f, -0.0205f, -0.0030f), 0.0005f, 6);

            LocalBox(bDark, -0.0330f, +0.0120f, -0.0050f, +0.0040f, -0.0038f, -0.0004f, 0.12f);
            LocalBox(bDark, -0.0330f, +0.0120f, -0.0210f, -0.0160f, -0.0038f, -0.0004f, 0.12f);
            LocalBox(bDark, -0.0330f, -0.0275f, -0.0160f, -0.0050f, -0.0038f, -0.0004f);
            LocalBox(bDark, +0.0065f, +0.0120f, -0.0160f, -0.0050f, -0.0038f, -0.0004f);
            LocalBox(bDark, -0.0255f, +0.0045f, -0.0210f, -0.0172f, -0.0038f, +0.0002f, 0.14f);

            var bTapeLabel = new F4Loader.CockpitMeshBuilder();
            bTapeLabel.Quad(
                Dpt(-0.0312f, -0.0046f, -0.0001f), Dpt(+0.0102f, -0.0046f, -0.0001f),
                Dpt(+0.0102f, +0.0032f, -0.0001f), Dpt(-0.0312f, +0.0032f, -0.0001f),
                -Vector3.forward, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
            Material defaultLabelMat = F4Loader.MakeCockpitMat(
                "F4E_Cockpit_CassetteTapeLabelMat",
                new Color(0.92f, 0.92f, 0.92f, 1f), 0.18f, 0.02f,
                F4CassetteMusicLibrary.GetOrCreateTrackTapeLabelTexture(F4CassetteMusicLibrary.GetTrack(0), 0));
            var tapeLabelMr = F4Loader.AddCockpitPiece(
                chassis, "F4E_Cockpit_CassetteTapeLabel",
                bTapeLabel.ToMesh("F4E_Cockpit_CassetteTapeLabelMesh"),
                defaultLabelMat, layer);

            Transform BuildTapePancake(string pName, float lx, float ly)
            {
                var pGo = new GameObject(pName) { layer = layer };
                pGo.transform.SetParent(chassis, false);
                pGo.transform.localPosition = Dpt(lx, ly, -0.0022f);
                pGo.transform.localRotation = Quaternion.identity;
                var pB = new F4Loader.CockpitMeshBuilder();
                pB.Cylinder(Vector3.zero, 0.0078f, 0.0014f, 2, 24);
                var mr = F4Loader.AddCockpitPiece(pGo.transform, pName + "_Mesh", pB.ToSmoothMesh(pName + "_Mesh", 40f), CassetteTapeOxideMat, layer);
                if (mr != null) mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return pGo.transform;
            }
            Transform tapePancakeL = BuildTapePancake("F4E_Cockpit_Cassette_TapeL", -0.0215f, -0.0105f);
            Transform tapePancakeR = BuildTapePancake("F4E_Cockpit_Cassette_TapeR", +0.0005f, -0.0105f);

            Transform BuildHollowTapeReel(string reelName, float lx, float ly)
            {
                var reelGo = new GameObject(reelName) { layer = layer };
                reelGo.transform.SetParent(chassis, false);
                reelGo.transform.localPosition = Dpt(lx, ly, -0.0011f);
                reelGo.transform.localRotation = Quaternion.identity;

                var hubB = new F4Loader.CockpitMeshBuilder();
                const int ringSeg = 16;
                const float rIn = 0.0020f, rOut = 0.0036f, hZ = 0.00045f;
                for (int si = 0; si < ringSeg; si++)
                {
                    float a0 = 2f * Mathf.PI * si / ringSeg;
                    float a1 = 2f * Mathf.PI * (si + 1) / ringSeg;
                    Vector3 d0 = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0f);
                    Vector3 d1 = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0f);
                    Vector3 nR = (d0 + d1) * 0.5f;

                    Vector3 fI0 = d0 * rIn - Vector3.forward * hZ, fI1 = d1 * rIn - Vector3.forward * hZ;
                    Vector3 fO0 = d0 * rOut - Vector3.forward * hZ, fO1 = d1 * rOut - Vector3.forward * hZ;
                    Vector3 bI0 = d0 * rIn + Vector3.forward * hZ, bI1 = d1 * rIn + Vector3.forward * hZ;
                    Vector3 bO0 = d0 * rOut + Vector3.forward * hZ, bO1 = d1 * rOut + Vector3.forward * hZ;

                    hubB.Quad(fI0, fO0, fO1, fI1, -Vector3.forward);
                    hubB.Quad(bO0, bI0, bI1, bO1, Vector3.forward);
                    hubB.Quad(bO0, bO1, fO1, fO0, nR);
                    hubB.Quad(fI0, fI1, bI1, bI0, -nR);
                }
                for (int sp = 0; sp < 6; sp++)
                {
                    float a = (sp / 6f) * Mathf.PI * 2f;
                    Vector3 sDir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    hubB.CylinderBetween(sDir * 0.0014f, sDir * (rIn + 0.0002f), 0.00042f, 6);
                }
                F4Loader.AddCockpitPiece(reelGo.transform, reelName + "_Hub", hubB.ToSmoothMesh(reelName + "_HubMesh", 35f), F4Loader.F4CockpitWhiteMat ?? F4Loader.F4CockpitButtonMat, layer);

                var tabB = new F4Loader.CockpitMeshBuilder();
                tabB.Box(new Vector3(0f, +0.0028f, -0.0005f), new Vector3(0.00055f, 0f, 0f), new Vector3(0f, 0.00085f, 0f), new Vector3(0f, 0f, 0.00025f));
                tabB.Box(new Vector3(0f, -0.0028f, -0.0005f), new Vector3(0.00055f, 0f, 0f), new Vector3(0f, 0.00085f, 0f), new Vector3(0f, 0f, 0.00025f));
                F4Loader.AddCockpitPiece(reelGo.transform, reelName + "_Mark", tabB.ToMesh(reelName + "_MarkMesh"), F4Loader.F4CockpitRedMat, layer);

                bDark.CylinderBetween(Dpt(lx, ly, -0.0046f), Dpt(lx, ly, -0.0004f), 0.0013f, 10);
                return reelGo.transform;
            }
            Transform reelL = BuildHollowTapeReel("F4E_Cockpit_Cassette_ReelL", -0.0215f, -0.0105f);
            Transform reelR = BuildHollowTapeReel("F4E_Cockpit_Cassette_ReelR", +0.0005f, -0.0105f);

            // Hinged cassette bay window door (pops ajar/open on hit/break)
            Vector3 doorOrigin = Dpt(-0.0105f, -0.0221f, +0.0011f);
            var doorPivotGo = new GameObject("F4E_Cockpit_CassetteDoorPivot") { layer = layer };
            doorPivotGo.transform.SetParent(chassis, false);
            doorPivotGo.transform.localPosition = doorOrigin;
            doorPivotGo.transform.localRotation = Quaternion.identity;

            var bDoorFrame = new F4Loader.CockpitMeshBuilder();
            var bDoorGlass = new F4Loader.CockpitMeshBuilder();
            LocalBoxOffset(bDoorFrame, doorOrigin, -0.0346f, +0.0136f, +0.0038f, +0.0048f, +0.0004f, +0.0018f);
            LocalBoxOffset(bDoorFrame, doorOrigin, -0.0346f, +0.0136f, -0.0226f, -0.0216f, +0.0004f, +0.0018f);
            LocalBoxOffset(bDoorFrame, doorOrigin, -0.0346f, -0.0334f, -0.0226f, +0.0048f, +0.0004f, +0.0018f);
            LocalBoxOffset(bDoorFrame, doorOrigin, +0.0124f, +0.0136f, -0.0226f, +0.0048f, +0.0004f, +0.0018f);
            bDoorGlass.Quad(
                Dpt(-0.0334f, -0.0216f, +0.0014f) - doorOrigin, Dpt(+0.0124f, -0.0216f, +0.0014f) - doorOrigin,
                Dpt(+0.0124f, +0.0038f, +0.0014f) - doorOrigin, Dpt(-0.0334f, +0.0038f, +0.0014f) - doorOrigin,
                -Vector3.forward, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);

            F4Loader.AddCockpitPiece(doorPivotGo.transform, "F4E_Cockpit_CassetteDoorFrame", bDoorFrame.ToSmoothMesh("F4E_Cockpit_CassetteDoorFrame", 40f), F4Loader.F4CockpitGunmetalMat ?? F4Loader.F4CockpitRwrCaseMat ?? F4Loader.F4CockpitBezelMat, layer);
            if (F4Loader.F4CockpitRwrGlassMat != null)
            {
                var doorGlassMr = F4Loader.AddCockpitPiece(doorPivotGo.transform, "F4E_Cockpit_CassetteDoorGlass", bDoorGlass.ToMesh("F4E_Cockpit_CassetteDoorGlass"), F4Loader.F4CockpitRwrGlassMat, layer);
                if (doorGlassMr != null)
                {
                    doorGlassMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    doorGlassMr.receiveShadows = false;
                }
            }

            // -----------------------------------------------------------------
            // 5. LIVE VU NEEDLE, PLAY/PEAK LEDS, SIDE KNOBS & SCULPTED LEVER KEYS
            // -----------------------------------------------------------------
            var vuGo = new GameObject("F4E_Cockpit_Cassette_VuNeedle") { layer = layer };
            vuGo.transform.SetParent(chassis, false);
            vuGo.transform.localPosition = Dpt(+0.0255f, +0.0062f, +0.0011f);
            vuGo.transform.localRotation = Quaternion.identity;
            var vuB = new F4Loader.CockpitMeshBuilder();
            vuB.Box(new Vector3(0f, 0.0030f, 0f), new Vector3(0.00030f, 0f, 0f), new Vector3(0f, 0.0030f, 0f), new Vector3(0f, 0f, 0.00022f));
            var vuMr = F4Loader.AddCockpitPiece(vuGo.transform, "F4E_Cockpit_Cassette_VuNeedleMesh", vuB.ToMesh("F4E_Cockpit_Cassette_VuNeedleMesh"), F4Loader.F4CockpitRedMat, layer);
            if (vuMr != null) vuMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            bChrome.CylinderBetween(Dpt(+0.0102f, +0.0112f, 0.0004f), Dpt(+0.0102f, +0.0112f, 0.0012f), 0.0015f, 10);
            bChrome.CylinderBetween(Dpt(+0.0142f, +0.0112f, 0.0004f), Dpt(+0.0142f, +0.0112f, 0.0012f), 0.0015f, 10);

            var playLampB = new F4Loader.CockpitMeshBuilder();
            playLampB.CylinderBetween(Dpt(+0.0102f, +0.0112f, 0.0006f), Dpt(+0.0102f, +0.0112f, 0.0018f), 0.00105f, 10);
            var playLampMr = F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_Cassette_PlayLamp", playLampB.ToMesh("F4E_Cockpit_Cassette_PlayLampMesh"), F4Loader.F4CockpitAoAGreenOff ?? F4Loader.F4CockpitGreenMat, layer);
            if (playLampMr != null) { playLampMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; playLampMr.receiveShadows = false; }

            var peakLampB = new F4Loader.CockpitMeshBuilder();
            peakLampB.CylinderBetween(Dpt(+0.0142f, +0.0112f, 0.0006f), Dpt(+0.0142f, +0.0112f, 0.0018f), 0.00105f, 10);
            var peakLampMr = F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_Cassette_PeakLamp", peakLampB.ToMesh("F4E_Cockpit_Cassette_PeakLampMesh"), F4Loader.F4CockpitAoARedOff ?? F4Loader.F4CockpitRedMat, layer);
            if (peakLampMr != null) { peakLampMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; peakLampMr.receiveShadows = false; }

            Transform BuildRotaryKnob(string knobName, float lx, float ly, float radius)
            {
                var kGo = new GameObject(knobName) { layer = layer };
                kGo.transform.SetParent(chassis, false);
                kGo.transform.localPosition = Dpt(lx, ly, +0.0006f);
                kGo.transform.localRotation = Quaternion.identity;

                var bodyB = new F4Loader.CockpitMeshBuilder();
                bodyB.LatheBetween(
                    Vector3.zero, new Vector3(0f, 0f, -0.0052f),
                    new[] { 0f, 0.22f, 0.85f, 1f },
                    new[] { radius * 1.04f, radius, radius * 0.94f, radius * 0.78f }, 16);
                F4Loader.AddCockpitPiece(kGo.transform, knobName + "_Body", bodyB.ToSmoothMesh(knobName + "_BodyMesh", 35f), F4Loader.F4CockpitBezelMat, layer);

                var capB = new F4Loader.CockpitMeshBuilder();
                capB.CylinderBetween(new Vector3(0f, 0f, -0.0046f), new Vector3(0f, 0f, -0.0055f), radius * 0.72f, 16);
                F4Loader.AddCockpitPiece(kGo.transform, knobName + "_Cap", capB.ToSmoothMesh(knobName + "_CapMesh", 35f), F4Loader.F4CockpitRingMat, layer);

                var markB = new F4Loader.CockpitMeshBuilder();
                markB.Box(new Vector3(0f, radius * 0.44f, -0.0056f), new Vector3(0.00045f, 0f, 0f), new Vector3(0f, radius * 0.34f, 0f), new Vector3(0f, 0f, 0.00025f));
                F4Loader.AddCockpitPiece(kGo.transform, knobName + "_Ptr", markB.ToMesh(knobName + "_PtrMesh"), F4Loader.F4CockpitWhiteMat ?? F4Loader.F4CockpitButtonMat, layer);
                return kGo.transform;
            }
            Transform volKnob  = BuildRotaryKnob("F4E_Cockpit_Cassette_VolKnob",  +0.0295f, -0.0020f, 0.0033f);
            Transform toneKnob = BuildRotaryKnob("F4E_Cockpit_Cassette_ToneKnob", +0.0295f, -0.0105f, 0.0031f);

            bChrome.CylinderBetween(Dpt(+0.0295f, -0.0190f, 0.0004f), Dpt(+0.0295f, -0.0190f, 0.0016f), 0.0018f, 6);
            var duckGo = new GameObject("F4E_Cockpit_Cassette_DuckSwitch") { layer = layer };
            duckGo.transform.SetParent(chassis, false);
            duckGo.transform.localPosition = Dpt(+0.0295f, -0.0190f, +0.0014f);
            duckGo.transform.localRotation = Quaternion.identity;
            var swB = new F4Loader.CockpitMeshBuilder();
            swB.LatheBetween(Vector3.zero, new Vector3(0f, 0f, -0.0056f),
                new[] { 0f, 0.65f, 0.90f, 1f },
                new[] { 0.00075f, 0.00105f, 0.00115f, 0.0005f }, 10);
            F4Loader.AddCockpitPiece(duckGo.transform, "F4E_Cockpit_Cassette_DuckBat", swB.ToSmoothMesh("F4E_Cockpit_Cassette_DuckBatMesh", 35f), F4Loader.F4CockpitRingMat, layer);

            // 5 Sculpted 3D Metallic/Dark Transport Keys along bottom edge
            float[] finX = { -0.0355f, -0.0225f, -0.0095f, +0.0035f, +0.0165f, +0.0295f };
            for (int fi = 0; fi < finX.Length; fi++)
                LocalBox(bGunmetal, finX[fi] - 0.0004f, finX[fi] + 0.0004f, -0.0342f, -0.0268f, -0.0028f, +0.0022f);

            Transform BuildPianoKey(string keyName, float lx, Material accentMat)
            {
                var kGo = new GameObject(keyName) { layer = layer };
                kGo.transform.SetParent(chassis, false);
                kGo.transform.localPosition = Dpt(lx, -0.0282f, -0.0022f);
                kGo.transform.localRotation = Quaternion.identity;

                var kB = new F4Loader.CockpitMeshBuilder();
                kB.ChamferedBox(new Vector3(0f, -0.0018f, -0.0035f), new Vector3(0.0052f, 0f, 0f), new Vector3(0f, 0.0024f, 0f), new Vector3(0f, 0f, 0.0035f), 0.16f);
                F4Loader.AddCockpitPiece(kGo.transform, keyName + "_Cap", kB.ToSmoothMesh(keyName + "_CapMesh", 32f), F4Loader.F4CockpitBezelMat, layer);

                var tB = new F4Loader.CockpitMeshBuilder();
                tB.Box(new Vector3(0f, 0.0006f, -0.0042f), new Vector3(0.0044f, 0f, 0f), new Vector3(0f, 0.0004f, 0f), new Vector3(0f, 0f, 0.0025f));
                F4Loader.AddCockpitPiece(kGo.transform, keyName + "_Plate", tB.ToMesh(keyName + "_PlateMesh"), F4Loader.F4CockpitRingMat, layer);

                if (accentMat != null)
                {
                    var aB = new F4Loader.CockpitMeshBuilder();
                    aB.Box(new Vector3(0f, -0.0014f, -0.0071f), new Vector3(0.0040f, 0f, 0f), new Vector3(0f, 0.0005f, 0f), new Vector3(0f, 0f, 0.0004f));
                    F4Loader.AddCockpitPiece(kGo.transform, keyName + "_Trim", aB.ToMesh(keyName + "_TrimMesh"), accentMat, layer);
                }
                return kGo.transform;
            }

            BuildPianoKey("F4E_Cockpit_Cassette_Key_Rec",  -0.0290f, F4Loader.F4CockpitRedMat);
            Transform keyRew  = BuildPianoKey("F4E_Cockpit_Cassette_Key_Rew",  -0.0160f, F4Loader.F4CockpitRingMat);
            Transform keyPlay = BuildPianoKey("F4E_Cockpit_Cassette_Key_Play", -0.0030f, F4Loader.F4CockpitGreenMat);
            Transform keyFf   = BuildPianoKey("F4E_Cockpit_Cassette_Key_Ff",   +0.0100f, F4Loader.F4CockpitRingMat);
            Transform keyStop = BuildPianoKey("F4E_Cockpit_Cassette_Key_Stop", +0.0230f, F4Loader.F4CockpitRingMat);

            // Flush final Walkman + Sleeve meshes
            F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteCase", bCase.ToSmoothMesh("F4E_Cockpit_CassetteCase", 42f), F4Loader.F4CockpitRwrCaseMat ?? F4Loader.F4CockpitBezelMat, layer);
            F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteShell", bDark.ToSmoothMesh("F4E_Cockpit_CassetteShell", 38f), F4Loader.F4CockpitBezelMat, layer);
            F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteChrome", bChrome.ToSmoothMesh("F4E_Cockpit_CassetteChrome", 38f), F4Loader.F4CockpitRingMat, layer);
            F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteCradle", bGunmetal.ToSmoothMesh("F4E_Cockpit_CassetteCradle", 40f), F4Loader.F4CockpitGunmetalMat ?? F4Loader.F4CockpitRwrCaseMat ?? F4Loader.F4CockpitBezelMat, layer);
            F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteRubber", bRubber.ToSmoothMesh("F4E_Cockpit_CassetteRubber", 38f), F4Loader.F4CockpitRubberMat ?? F4Loader.F4CockpitBezelMat, layer);
            F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteTapePath", bTape.ToMesh("F4E_Cockpit_CassetteTapePath"), CassetteTapeOxideMat, layer);

            if (F4Loader.F4CockpitRwrGlassMat != null)
            {
                var glassMr = F4Loader.AddCockpitPiece(chassis, "F4E_Cockpit_CassetteGlass", bGlass.ToMesh("F4E_Cockpit_CassetteGlass"), F4Loader.F4CockpitRwrGlassMat, layer);
                if (glassMr != null)
                {
                    glassMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    glassMr.receiveShadows = false;
                }
            }

            // -----------------------------------------------------------------
            // 6. COMBAT-DAMAGE & BROKEN WALKMAN VISUALS (HIDDEN UNTIL HIT)
            // -----------------------------------------------------------------
            void AddCrackSegment(F4Loader.CockpitMeshBuilder darkB, F4Loader.CockpitMeshBuilder glintB, Vector3 p0, Vector3 p1, float radius)
            {
                darkB.CylinderBetween(p0, p1, radius, 5);
                if (glintB != null)
                {
                    Vector3 glintOff = new Vector3(0.00038f, 0.00026f, -0.00020f);
                    glintB.CylinderBetween(p0 + glintOff, p1 + glintOff, radius * 0.50f, 4);
                }
            }

            void AddCrackBurst(F4Loader.CockpitMeshBuilder darkB, F4Loader.CockpitMeshBuilder glintB, Vector3 impactPt, Vector2[] rayEndOffsets)
            {
                for (int ri = 0; ri < rayEndOffsets.Length; ri++)
                {
                    Vector2 off = rayEndOffsets[ri];
                    Vector3 mid = impactPt + new Vector3(off.x * 0.48f - off.y * 0.08f, off.y * 0.48f + off.x * 0.08f, 0f);
                    Vector3 end = impactPt + new Vector3(off.x, off.y, 0f);
                    AddCrackSegment(darkB, glintB, impactPt, mid, 0.00026f);
                    AddCrackSegment(darkB, glintB, mid, end, 0.00018f);
                }
            }

            void DisableShadows(MeshRenderer mr)
            {
                if (mr == null) return;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // Door window spiderweb fractures (moves cleanly ahead of door glass at zFront +0.0020f)
            var doorCrackGo = new GameObject("F4E_Cockpit_CassetteDoorCracks") { layer = layer };
            doorCrackGo.transform.SetParent(doorPivotGo.transform, false);
            var bDoorCrackDark  = new F4Loader.CockpitMeshBuilder();
            var bDoorCrackGlint = new F4Loader.CockpitMeshBuilder();
            AddCrackBurst(
                bDoorCrackDark, bDoorCrackGlint,
                Dpt(-0.015f, -0.009f, +0.0020f) - doorOrigin,
                new[]
                {
                    new Vector2(-0.016f, +0.010f), new Vector2(+0.002f, +0.011f),
                    new Vector2(+0.023f, +0.009f), new Vector2(+0.024f, -0.008f),
                    new Vector2(-0.008f, -0.011f), new Vector2(-0.017f, -0.006f)
                });
            DisableShadows(F4Loader.AddCockpitPiece(doorCrackGo.transform, "F4E_CassetteDoorCrackDark",  bDoorCrackDark.ToMesh("F4E_CassetteDoorCrackDark"),  F4Loader.F4CockpitBezelMat, layer));
            DisableShadows(F4Loader.AddCockpitPiece(doorCrackGo.transform, "F4E_CassetteDoorCrackGlint", bDoorCrackGlint.ToMesh("F4E_CassetteDoorCrackGlint"), F4Loader.F4CockpitWhiteMat ?? F4Loader.F4CockpitRingMat, layer));
            doorCrackGo.SetActive(false);

            // Chassis glass cracks (Album sleeve + VU glass), scorch scar & torn wires
            var brokenOverlayGo = new GameObject("F4E_Cockpit_CassetteBrokenOverlay") { layer = layer };
            brokenOverlayGo.transform.SetParent(chassis, false);
            var bBrokenDark  = new F4Loader.CockpitMeshBuilder();
            var bBrokenGlint = new F4Loader.CockpitMeshBuilder();
            var bBrokenWire  = new F4Loader.CockpitMeshBuilder();
            AddCrackBurst(
                bBrokenDark, bBrokenGlint,
                Dpt(+0.006f, +0.042f, +0.0021f),
                new[]
                {
                    new Vector2(-0.023f, +0.015f), new Vector2(+0.012f, +0.016f),
                    new Vector2(+0.013f, -0.012f), new Vector2(-0.018f, -0.019f),
                    new Vector2(-0.024f, -0.003f), new Vector2(+0.004f, -0.020f)
                });
            AddCrackBurst(
                bBrokenDark, bBrokenGlint,
                Dpt(+0.028f, +0.011f, +0.0021f),
                new[]
                {
                    new Vector2(-0.010f, +0.0035f), new Vector2(-0.009f, -0.005f),
                    new Vector2(+0.006f, -0.0045f), new Vector2(+0.006f, +0.003f)
                });
            // Corner impact scorch & torn wires hanging smoothly from underside of chassis
            bBrokenDark.ChamferedBox(Dpt(+0.016f, +0.056f, +0.0021f), new Vector3(0.0045f, 0f, 0f), new Vector3(0f, 0.0038f, 0f), new Vector3(0f, 0f, 0.0003f), 0.25f);
            bBrokenDark.CylinderBetween(Dpt(+0.019f, -0.0365f, -0.003f), Dpt(+0.024f, -0.050f, +0.002f), 0.00075f, 6);
            bBrokenDark.CylinderBetween(Dpt(+0.024f, -0.050f, +0.002f), Dpt(+0.016f, -0.062f, +0.000f), 0.00062f, 6);
            bBrokenWire.CylinderBetween(Dpt(+0.015f, -0.0365f, -0.001f), Dpt(+0.011f, -0.052f, +0.004f), 0.00060f, 6);
            bBrokenWire.CylinderBetween(Dpt(+0.011f, -0.052f, +0.004f), Dpt(+0.019f, -0.064f, +0.001f), 0.00050f, 6);

            DisableShadows(F4Loader.AddCockpitPiece(brokenOverlayGo.transform, "F4E_CassetteBrokenDark",  bBrokenDark.ToMesh("F4E_CassetteBrokenDark"),  F4Loader.F4CockpitBezelMat, layer));
            DisableShadows(F4Loader.AddCockpitPiece(brokenOverlayGo.transform, "F4E_CassetteBrokenGlint", bBrokenGlint.ToMesh("F4E_CassetteBrokenGlint"), F4Loader.F4CockpitWhiteMat ?? F4Loader.F4CockpitRingMat, layer));
            DisableShadows(F4Loader.AddCockpitPiece(brokenOverlayGo.transform, "F4E_CassetteBrokenWire",  bBrokenWire.ToMesh("F4E_CassetteBrokenWire"),  F4Loader.F4CockpitRedMat, layer));
            brokenOverlayGo.SetActive(false);

            // Extruded closed-thickness magnetic oxide tape loops (zero coplanar quads, clear of open door & piano keys)
            var brokenTapeSpillGo = new GameObject("F4E_Cockpit_CassetteBrokenTape") { layer = layer };
            brokenTapeSpillGo.transform.SetParent(chassis, false);
            var bTapeSpill = new F4Loader.CockpitMeshBuilder();
            void AddExtrudedTapeLoop(Vector3[] ctrlPts, float twistPerStepDeg)
            {
                if (ctrlPts == null || ctrlPts.Length < 2) return;
                // Subdivide Catmull-Rom spline for smooth continuous tape curves without kinks
                var pts = new List<Vector3>(ctrlPts.Length * 4);
                const int sub = 4;
                for (int i = 0; i < ctrlPts.Length - 1; i++)
                {
                    Vector3 p0 = ctrlPts[Mathf.Max(0, i - 1)];
                    Vector3 p1 = ctrlPts[i];
                    Vector3 p2 = ctrlPts[i + 1];
                    Vector3 p3 = ctrlPts[Mathf.Min(ctrlPts.Length - 1, i + 2)];
                    for (int s = 0; s < sub; s++)
                    {
                        float t = s / (float)sub;
                        float t2 = t * t, t3 = t2 * t;
                        Vector3 pos = 0.5f * (
                            (2f * p1) +
                            (-p0 + p2) * t +
                            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                            (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
                        pts.Add(pos);
                    }
                }
                pts.Add(ctrlPts[ctrlPts.Length - 1]);

                int count = pts.Count;
                var sides = new Vector3[count];
                var norms = new Vector3[count];

                // Parallel-transport frame along curve so the ribbon bends smoothly with zero sudden twisting/flipping
                Vector3 prevTan = (pts[1] - pts[0]).normalized;
                Vector3 seedSide = Vector3.right;
                sides[0] = (seedSide - Vector3.Dot(seedSide, prevTan) * prevTan).normalized;
                if (sides[0].sqrMagnitude < 1e-4f) sides[0] = Vector3.forward;
                norms[0] = Vector3.Cross(prevTan, sides[0]).normalized;

                for (int k = 1; k < count; k++)
                {
                    Vector3 tan = (k < count - 1)
                        ? (pts[k + 1] - pts[k - 1]).normalized
                        : (pts[k] - pts[k - 1]).normalized;
                    if (tan.sqrMagnitude < 1e-6f) tan = prevTan;
                    Quaternion stepRot = Quaternion.FromToRotation(prevTan, tan);
                    Quaternion twistRot = Quaternion.AngleAxis(twistPerStepDeg / sub, tan);
                    Vector3 nextSide = (twistRot * (stepRot * sides[k - 1]));
                    nextSide = (nextSide - Vector3.Dot(nextSide, tan) * tan).normalized;
                    sides[k] = nextSide.sqrMagnitude > 1e-4f ? nextSide : sides[k - 1];
                    norms[k] = Vector3.Cross(tan, sides[k]).normalized;
                    prevTan = tan;
                }

                const float halfW = 0.00130f;
                const float halfT = 0.00024f; // 0.48mm solid ribbon thickness eliminates all coplanar Z-fighting
                void RingCorners(int k, out Vector3 fl, out Vector3 fr, out Vector3 br, out Vector3 bl)
                {
                    Vector3 c = pts[k], s = sides[k] * halfW, n = norms[k] * halfT;
                    fl = c - s + n;
                    fr = c + s + n;
                    br = c + s - n;
                    bl = c - s - n;
                }

                RingCorners(0, out Vector3 pFl, out Vector3 pFr, out Vector3 pBr, out Vector3 pBl);
                bTapeSpill.Quad(pBl, pBr, pFr, pFl, -(pts[1] - pts[0]).normalized);

                for (int k = 1; k < count; k++)
                {
                    RingCorners(k, out Vector3 cFl, out Vector3 cFr, out Vector3 cBr, out Vector3 cBl);
                    Vector3 avgN = (norms[k - 1] + norms[k]).normalized;
                    Vector3 avgS = (sides[k - 1] + sides[k]).normalized;
                    bTapeSpill.Quad(pFl, pFr, cFr, cFl,  avgN);
                    bTapeSpill.Quad(pBr, pBl, cBl, cBr, -avgN);
                    bTapeSpill.Quad(pFr, pBr, cBr, cFr,  avgS);
                    bTapeSpill.Quad(pBl, pFl, cFl, cBl, -avgS);
                    pFl = cFl; pFr = cFr; pBr = cBr; pBl = cBl;
                }

                bTapeSpill.Quad(pFl, pFr, pBr, pBl, (pts[count - 1] - pts[count - 2]).normalized);
            }

            // Route ribbons smoothly over the open cassette bay lip (+0.019m) well clear of tilted glass (+0.017m) and keys (+0.0095m)
            Vector3[] loopPtsA =
            {
                Dpt(-0.022f, -0.007f, +0.001f),
                Dpt(-0.022f, -0.003f, +0.0185f),
                Dpt(-0.025f, -0.021f, +0.0220f),
                Dpt(-0.028f, -0.043f, +0.0195f),
                Dpt(-0.019f, -0.052f, +0.0160f),
                Dpt(-0.014f, -0.036f, +0.0190f),
                Dpt(-0.013f, -0.019f, +0.0185f)
            };
            Vector3[] loopPtsB =
            {
                Dpt(-0.001f, -0.006f, +0.001f),
                Dpt(+0.002f, -0.002f, +0.0185f),
                Dpt(+0.006f, -0.024f, +0.0215f),
                Dpt(+0.008f, -0.046f, +0.0180f),
                Dpt(-0.001f, -0.056f, +0.0145f),
                Dpt(-0.006f, -0.044f, +0.0135f)
            };
            AddExtrudedTapeLoop(loopPtsA, 14f);
            AddExtrudedTapeLoop(loopPtsB, -18f);

            var spillMr = F4Loader.AddCockpitPiece(brokenTapeSpillGo.transform, "F4E_CassetteBrokenTapeMesh", bTapeSpill.ToMesh("F4E_CassetteBrokenTapeMesh"), CassetteTapeOxideMat, layer);
            DisableShadows(spillMr);
            brokenTapeSpillGo.SetActive(false);

            // Momentary electrical short-circuit spark cluster (flashes when player snaps)
            var sparkFlashGo = new GameObject("F4E_Cockpit_CassetteSparks") { layer = layer };
            sparkFlashGo.transform.SetParent(chassis, false);
            sparkFlashGo.transform.localPosition = Dpt(+0.022f, -0.001f, +0.003f);
            var bSparks = new F4Loader.CockpitMeshBuilder();
            Vector3[] sparkRays =
            {
                new Vector3(-0.016f, +0.014f, -0.006f), new Vector3(+0.014f, +0.018f, -0.005f),
                new Vector3(+0.019f, -0.006f, -0.007f), new Vector3(+0.008f, -0.020f, -0.004f),
                new Vector3(-0.014f, -0.016f, -0.006f), new Vector3(-0.021f, +0.002f, -0.005f),
                new Vector3(+0.002f, +0.008f, -0.014f)
            };
            for (int si = 0; si < sparkRays.Length; si++)
                bSparks.CylinderBetween(Vector3.zero, sparkRays[si], 0.00055f, 5);
            var sparkMr = F4Loader.AddCockpitPiece(sparkFlashGo.transform, "F4E_CassetteSparkMesh", bSparks.ToMesh("F4E_CassetteSparkMesh"), F4Loader.F4CockpitAoAYellowLit ?? F4Loader.F4CockpitRedMat, layer);
            if (sparkMr != null) { sparkMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; sparkMr.receiveShadows = false; }
            sparkFlashGo.SetActive(false);

            var ctrl = deckRoot.AddComponent<F4CockpitCassetteController>();
            ctrl.aircraft = aircraft;
            ctrl.deckVisualRoot = visualsGo;
            ctrl.chassisPivot = chassis;
            ctrl.doorPivot = doorPivotGo.transform;
            ctrl.doorCrackRoot = doorCrackGo;
            ctrl.brokenOverlayRoot = brokenOverlayGo;
            ctrl.brokenTapeSpillRoot = brokenTapeSpillGo;
            ctrl.sparkFlashRoot = sparkFlashGo;
            ctrl.faceRenderer = faceMr;
            ctrl.reelLeft = reelL;
            ctrl.reelRight = reelR;
            ctrl.reelTapeL = tapePancakeL;
            ctrl.reelTapeR = tapePancakeR;
            ctrl.reelBaseRot = Quaternion.identity;
            ctrl.vuNeedle = vuGo.transform;
            ctrl.vuBaseRot = Quaternion.identity;
            ctrl.artRenderer = artMr;
            ctrl.tapeLabelRenderer = tapeLabelMr;
            ctrl.playLampRenderer = playLampMr;
            ctrl.peakLampRenderer = peakLampMr;
            ctrl.volKnob = volKnob;
            ctrl.toneKnob = toneKnob;
            ctrl.duckSwitch = duckGo.transform;
            ctrl.controlBaseRot = Quaternion.identity;
            ctrl.keyPlay = keyPlay;
            ctrl.keyRew = keyRew;
            ctrl.keyFf = keyFf;
            ctrl.keyStop = keyStop;
            ctrl.keyBaseRot = Quaternion.identity;
            ctrl.matLampLit = F4Loader.F4CockpitAoAGreenLit ?? F4Loader.F4CockpitGreenMat;
            ctrl.matLampOff = F4Loader.F4CockpitAoAGreenOff ?? F4Loader.F4CockpitBezelMat;
            ctrl.matPeakLit = F4Loader.F4CockpitAoARedLit ?? F4Loader.F4CockpitRedMat;
            ctrl.matPeakOff = F4Loader.F4CockpitAoARedOff ?? F4Loader.F4CockpitBezelMat;
            ctrl.ApplyMountPose(force: true);
        }
    }

    public sealed class F4CockpitCassetteController : MonoBehaviour
    {
        private static readonly Dictionary<int, F4CockpitCassetteController> ActiveByAircraftId = new Dictionary<int, F4CockpitCassetteController>();

        public static F4CockpitCassetteController FindOn(Aircraft ac)
        {
            if (ac == null) return null;
            int id = ac.GetInstanceID();
            if (ActiveByAircraftId.TryGetValue(id, out var cached) && cached != null)
                return cached;
            var found = ac.GetComponentInChildren<F4CockpitCassetteController>(true);
            if (found != null)
                ActiveByAircraftId[id] = found;
            return found;
        }

        public Aircraft aircraft;
        public GameObject deckVisualRoot;
        public Transform chassisPivot;
        public Transform doorPivot;
        public GameObject doorCrackRoot;
        public GameObject brokenOverlayRoot;
        public GameObject brokenTapeSpillRoot;
        public GameObject sparkFlashRoot;
        public Renderer faceRenderer;
        public Transform reelLeft;
        public Transform reelRight;
        public Transform reelTapeL;
        public Transform reelTapeR;
        public Quaternion reelBaseRot = Quaternion.identity;
        public Transform vuNeedle;
        public Quaternion vuBaseRot = Quaternion.identity;
        public Renderer artRenderer;
        public Renderer tapeLabelRenderer;
        public Renderer playLampRenderer;
        public Renderer peakLampRenderer;
        public Transform volKnob;
        public Transform toneKnob;
        public Transform duckSwitch;
        public Quaternion controlBaseRot = Quaternion.identity;
        public Transform keyPlay;
        public Transform keyRew;
        public Transform keyFf;
        public Transform keyStop;
        public Quaternion keyBaseRot = Quaternion.identity;
        public Material matLampLit;
        public Material matLampOff;
        public Material matPeakLit;
        public Material matPeakOff;

        private AudioSource musicSource;
        private AudioSource sfxSource;
        private AudioHighPassFilter hpFilter;
        private AudioLowPassFilter lpFilter;
        private AudioDistortionFilter distFilter;
        private AudioClip currentClip;
        private Material runtimeArtMat;
        private Material runtimeLabelMat;
        private Material runtimeFaceMat;

        private static readonly System.Random s_ShuffleRng = new System.Random();
        private static int s_LastLocalSpawnTrackIdx = -1;

        private readonly float[] vuSamples = new float[256];
        private int trackIndex;
        private int[] playOrder;
        private int playOrderReloadVer = -1;
        private bool hasShuffledForLocalSpawn;
        private int registeredAircraftId;
        private int appliedArtTrackIdx = -1;
        private int appliedArtReloadVer = -1;
        private int appliedMountSpot = -1;
        private bool hasStartedDeck;
        private bool isPlayingState;
        private bool isLoadingAsync;
        private bool pausedByGame;
        private float trackStartTime;
        private float currentTrackLength;
        private float duckFactor = 1f;
        private float reelAngleL;
        private float reelAngleR;
        private float reelImpulse;
        private float reelImpulseDir = 1f;
        private float vuSmoothed;
        private float playKeyAnim;
        private float rewKeyAnim;
        private float ffKeyAnim;
        private float stopKeyAnim;

        // High-G capstan sag & 12V bus brownout warble state
        private F4CockpitDamageController cachedDamageCtrl;
        private F4PhantomFlightBehaviour cachedFlightBehaviour;
        private float highGSag01;
        private float brownoutLevel;
        private float negGFlicker01;
        private float currentPitchFactor = 1.0f;
        private float currentBacklightMult = 1.0f;
        private float lastAppliedBacklightMult = -1.0f;
        private int lastAppliedDamageLookState = -1;

        // Fragile damage / destruction state
        private float spawnTime;
        private float deckIntegrity = 1.0f;
        private bool isDeckDamaged;
        private bool isDeckBroken;
        private bool sawPartDamagedOnHit;
        private float lastHitTime;
        private float nextRepairPollTime;
        private float breakKnockImpulse;
        private float breakSparkTimer;
        private float breakDeathAudioTimer;
        private float breakDeathDuration = 0.48f;
        private Vector3 brokenChassisEuler;
        private Vector3 brokenDoorEuler;
        private float brokenVolOffset;
        private float brokenToneOffset;

        private void Awake()
        {
            spawnTime = Time.time;
            if (aircraft == null)
                aircraft = GetComponentInParent<Aircraft>();
            if (aircraft != null)
            {
                registeredAircraftId = aircraft.GetInstanceID();
                ActiveByAircraftId[registeredAircraftId] = this;
            }
        }

        private void Start()
        {
            if (aircraft == null)
                aircraft = GetComponentInParent<Aircraft>();
            if (aircraft != null && registeredAircraftId == 0)
            {
                registeredAircraftId = aircraft.GetInstanceID();
                ActiveByAircraftId[registeredAircraftId] = this;
            }

            F4CassetteMusicLibrary.EnsureLoaded();
            RebuildPlayOrder(avoidLastLocalFirst: false);
            SetupAudio();
            RefreshTrackArtwork(GetCurrentLibraryTrackIndex());
            ApplyMountPose(force: true);
            ApplyDeckEnabledState();
            UpdateDamageOverlayVisibility();
        }

        private void RebuildPlayOrder(bool avoidLastLocalFirst)
        {
            int count = F4CassetteMusicLibrary.Count;
            playOrderReloadVer = F4CassetteMusicLibrary.ReloadVersion;
            trackIndex = 0;

            if (count <= 0)
            {
                playOrder = Array.Empty<int>();
                return;
            }

            playOrder = new int[count];
            for (int i = 0; i < count; i++)
                playOrder[i] = i;

            bool shuffle = Plugin.CassetteShuffleOnSpawn == null || Plugin.CassetteShuffleOnSpawn.Value;
            if (shuffle && count > 1)
            {
                // Fisher-Yates shuffle for a fresh mixtape order every spawn
                for (int i = count - 1; i > 0; i--)
                {
                    int j = s_ShuffleRng.Next(i + 1);
                    int tmp = playOrder[i];
                    playOrder[i] = playOrder[j];
                    playOrder[j] = tmp;
                }

                // Avoid repeating the exact same opening song back-to-back on player respawn
                if (avoidLastLocalFirst && s_LastLocalSpawnTrackIdx >= 0 && playOrder[0] == s_LastLocalSpawnTrackIdx)
                {
                    int swapIdx = 1 + s_ShuffleRng.Next(count - 1);
                    int tmp = playOrder[0];
                    playOrder[0] = playOrder[swapIdx];
                    playOrder[swapIdx] = tmp;
                }
            }

            if (avoidLastLocalFirst)
            {
                s_LastLocalSpawnTrackIdx = playOrder[0];
                hasShuffledForLocalSpawn = true;
            }
        }

        private int GetCurrentLibraryTrackIndex()
        {
            int count = F4CassetteMusicLibrary.Count;
            if (count <= 0) return 0;

            if (playOrder == null || playOrder.Length != count || playOrderReloadVer != F4CassetteMusicLibrary.ReloadVersion)
            {
                RebuildPlayOrder(avoidLastLocalFirst: hasShuffledForLocalSpawn);
            }

            if (playOrder == null || playOrder.Length == 0) return 0;
            trackIndex = ((trackIndex % playOrder.Length) + playOrder.Length) % playOrder.Length;
            return playOrder[trackIndex];
        }

        internal void ApplyMountPose(bool force = false)
        {
            if (deckVisualRoot == null || deckVisualRoot == gameObject) return;
            CassetteMountSpot spot = Plugin.CassetteMountPosition != null
                ? Plugin.CassetteMountPosition.Value
                : CassetteMountSpot.LeftPanelWing;
            int spotInt = (int)spot;
            if (!force && appliedMountSpot == spotInt) return;
            appliedMountSpot = spotInt;

            Vector3 pos;
            Vector3 forward;
            switch (spot)
            {
                case CassetteMountSpot.RightPanelWing:
                    pos = new Vector3(0.314f, 0.956f, 5.244f);
                    forward = new Vector3(-0.34f, 0.18f, -0.923f).normalized;
                    break;
                case CassetteMountSpot.CenterPedestal:
                    pos = new Vector3(0.042f, 0.724f, 5.158f);
                    forward = new Vector3(-0.06f, 0.52f, -0.852f).normalized;
                    break;
                case CassetteMountSpot.RightGlareShelf:
                    pos = new Vector3(0.318f, 1.092f, 5.252f);
                    forward = new Vector3(-0.32f, 0.22f, -0.921f).normalized;
                    break;
                default: // LeftPanelWing (flush beside left outer panel wing below glare roll, clear of ENG FIRE & Gear lights)
                    pos = new Vector3(-0.312f, 0.954f, 5.242f);
                    forward = new Vector3(0.30f, 0.28f, -0.911f).normalized;
                    break;
            }
            Vector3 right = Vector3.Cross(forward, Vector3.up).normalized;
            Vector3 up = Vector3.Cross(right, forward).normalized;
            deckVisualRoot.transform.localPosition = pos;
            deckVisualRoot.transform.localRotation = Quaternion.LookRotation(-forward, up);
        }

        private void OnDestroy()
        {
            if (registeredAircraftId != 0 &&
                ActiveByAircraftId.TryGetValue(registeredAircraftId, out var existing) &&
                existing == this)
            {
                ActiveByAircraftId.Remove(registeredAircraftId);
            }
            if (currentClip != null)
            {
                Destroy(currentClip);
                currentClip = null;
            }
            if (runtimeArtMat != null)
            {
                Destroy(runtimeArtMat);
                runtimeArtMat = null;
            }
            if (runtimeLabelMat != null)
            {
                Destroy(runtimeLabelMat);
                runtimeLabelMat = null;
            }
            if (runtimeFaceMat != null)
            {
                Destroy(runtimeFaceMat);
                runtimeFaceMat = null;
            }
        }

        private static void SetMaterialTexture(Material mat, Texture2D tex, bool includeEmissionMap)
        {
            if (mat == null || tex == null) return;
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (includeEmissionMap && mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", tex);
        }

        private void RefreshTrackArtwork(int idx)
        {
            int curVer = F4CassetteMusicLibrary.ReloadVersion;
            if (appliedArtTrackIdx == idx && appliedArtReloadVer == curVer)
                return;

            var entry = F4CassetteMusicLibrary.GetTrack(idx);
            appliedArtTrackIdx = idx;
            appliedArtReloadVer = curVer;

            if (artRenderer != null)
            {
                if (runtimeArtMat == null && artRenderer.sharedMaterial != null)
                {
                    runtimeArtMat = new Material(artRenderer.sharedMaterial);
                    artRenderer.sharedMaterial = runtimeArtMat;
                }
                Texture2D artTex = F4CassetteMusicLibrary.GetOrCreateTrackArtTexture(entry, idx);
                SetMaterialTexture(runtimeArtMat ?? artRenderer.sharedMaterial, artTex, includeEmissionMap: true);
            }

            if (tapeLabelRenderer != null)
            {
                if (runtimeLabelMat == null && tapeLabelRenderer.sharedMaterial != null)
                {
                    runtimeLabelMat = new Material(tapeLabelRenderer.sharedMaterial);
                    tapeLabelRenderer.sharedMaterial = runtimeLabelMat;
                }
                Texture2D labelTex = F4CassetteMusicLibrary.GetOrCreateTrackTapeLabelTexture(entry, idx);
                SetMaterialTexture(runtimeLabelMat ?? tapeLabelRenderer.sharedMaterial, labelTex, includeEmissionMap: false);
            }

            ApplyMaterialDamageLook(currentBacklightMult);
        }

        private void EnsureRuntimeFaceMaterial()
        {
            if (faceRenderer != null && runtimeFaceMat == null && faceRenderer.sharedMaterial != null)
            {
                runtimeFaceMat = new Material(faceRenderer.sharedMaterial);
                faceRenderer.sharedMaterial = runtimeFaceMat;
            }
        }

        private void ApplyMaterialDamageLook(float backlightMult = 1.0f)
        {
            float bm = isDeckBroken ? 0f : Mathf.Clamp01(backlightMult);
            int lookState = isDeckBroken ? 2 : (isDeckDamaged ? 1 : 0);

            if (lastAppliedDamageLookState == lookState && Mathf.Abs(lastAppliedBacklightMult - bm) < 0.025f)
                return;

            lastAppliedDamageLookState = lookState;
            lastAppliedBacklightMult = bm;

            if (runtimeArtMat != null)
            {
                Color artTint = isDeckBroken ? new Color(0.42f, 0.39f, 0.37f, 1f) : new Color(0.86f, 0.86f, 0.86f, 1f);
                if (runtimeArtMat.HasProperty("_BaseColor")) runtimeArtMat.SetColor("_BaseColor", artTint);
                if (runtimeArtMat.HasProperty("_Color")) runtimeArtMat.SetColor("_Color", artTint);
                if (runtimeArtMat.HasProperty("_EmissionColor"))
                {
                    Color artEmit = isDeckBroken
                        ? Color.black
                        : (isDeckDamaged ? new Color(0.05f, 0.04f, 0.04f) : new Color(0.11f, 0.11f, 0.11f)) * bm;
                    runtimeArtMat.SetColor("_EmissionColor", artEmit);
                }
            }

            if (isDeckBroken || isDeckDamaged || bm < 0.99f || runtimeFaceMat != null)
            {
                EnsureRuntimeFaceMaterial();
                if (runtimeFaceMat != null)
                {
                    Color faceTint = isDeckBroken ? new Color(0.52f, 0.49f, 0.47f, 1f) : Color.white;
                    if (runtimeFaceMat.HasProperty("_BaseColor")) runtimeFaceMat.SetColor("_BaseColor", faceTint);
                    if (runtimeFaceMat.HasProperty("_Color")) runtimeFaceMat.SetColor("_Color", faceTint);
                    if (runtimeFaceMat.HasProperty("_EmissionColor"))
                    {
                        Color faceEmit = isDeckBroken
                            ? Color.black
                            : (isDeckDamaged ? new Color(0.06f, 0.05f, 0.05f) : new Color(0.14f, 0.14f, 0.14f)) * bm;
                        runtimeFaceMat.SetColor("_EmissionColor", faceEmit);
                    }
                }
            }
        }

        private void UpdateDamageOverlayVisibility()
        {
            bool showCracks = isDeckDamaged || isDeckBroken;
            if (doorCrackRoot != null && doorCrackRoot.activeSelf != showCracks)
                doorCrackRoot.SetActive(showCracks);
            if (brokenOverlayRoot != null && brokenOverlayRoot.activeSelf != showCracks)
                brokenOverlayRoot.SetActive(showCracks);
            if (brokenTapeSpillRoot != null && brokenTapeSpillRoot.activeSelf != isDeckBroken)
                brokenTapeSpillRoot.SetActive(isDeckBroken);
            if (!isDeckBroken && sparkFlashRoot != null && sparkFlashRoot.activeSelf)
                sparkFlashRoot.SetActive(false);

            if (!isDeckBroken && !isDeckDamaged)
            {
                if (chassisPivot != null) chassisPivot.localRotation = Quaternion.identity;
                if (doorPivot != null) doorPivot.localRotation = Quaternion.identity;
            }
        }

        private static bool IsCockpitOrFrontPart(Aircraft ac, UnitPart hitPart, bool isPilotHit)
        {
            if (isPilotHit) return true;
            if (ac != null && hitPart == ac.cockpit) return true;
            if (hitPart == null || string.IsNullOrEmpty(hitPart.name)) return false;
            string n = hitPart.name;
            return n.IndexOf("cockpit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("nose", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("canopy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("intake", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("chin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   n.IndexOf("forward", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private bool AnyAircraftPartDamaged()
        {
            if (aircraft == null || aircraft.partLookup == null) return false;
            for (int i = 0; i < aircraft.partLookup.Count; i++)
            {
                var p = aircraft.partLookup[i];
                if (p != null && (p.hitPoints < 99.5f || p.IsDetached()))
                    return true;
            }
            return false;
        }

        private static bool CanCassetteBreakOnDamage => Plugin.CassetteBreakOnDamage == null || Plugin.CassetteBreakOnDamage.Value;

        public void NotifyDamageHit(UnitPart hitPart, float totalDamage, float weaponDamage, float impactDamage, bool isPilotHit = false, bool spawnImmune = false)
        {
            if (isDeckBroken || aircraft == null || aircraft.disabled) return;
            if (spawnImmune || Time.time - spawnTime < 0.9f) return;
            if (Plugin.EnableCassettePlayer != null && !Plugin.EnableCassettePlayer.Value) return;
            if (!CanCassetteBreakOnDamage) return;

            bool nearCockpit = IsCockpitOrFrontPart(aircraft, hitPart, isPilotHit);
            float loss = 0f;

            // Any combat/weapon hit breaks the plastic 1970s Walkman very easily
            if (weaponDamage >= 0.25f)
            {
                if (nearCockpit || weaponDamage >= 0.70f)
                    loss = 1.25f;
                else
                    loss = 0.65f;
            }
            else if (impactDamage >= 4.5f)
            {
                // Ignore gentle runway bounces; hard slams/crashes snap the mount cleanly
                loss = (impactDamage >= 6.5f || nearCockpit) ? 1.25f : 0.65f;
            }

            if (loss <= 0f) return;

            lastHitTime = Time.time;
            if (AnyAircraftPartDamaged() || (hitPart != null && hitPart.hitPoints < 99.5f))
                sawPartDamagedOnHit = true;

            deckIntegrity = Mathf.Clamp01(deckIntegrity - loss);
            if (deckIntegrity <= 0.01f)
            {
                BreakDeck(playHudAndSfx: true);
            }
            else if (!isDeckDamaged)
            {
                EnterDamagedCrackState();
            }
        }

        private void EnterDamagedCrackState()
        {
            isDeckDamaged = true;
            breakKnockImpulse = Mathf.Max(breakKnockImpulse, 0.55f);
            brokenChassisEuler = new Vector3(4.5f, -3.5f, UnityEngine.Random.value < 0.5f ? -5.0f : 5.0f);
            brokenDoorEuler = new Vector3(-9.5f, 2.5f, -3.0f);
            UpdateDamageOverlayVisibility();
            ApplyMaterialDamageLook(currentBacklightMult);

            if (IsLocalPlayerActive())
            {
                if (sfxSource != null)
                {
                    AudioClip click = F4CassetteMusicLibrary.GetBrokenClickClip();
                    if (click != null) sfxSource.PlayOneShot(click, 0.95f);
                }
                ReportDeckHud("Cassette Player Damaged!");
            }
        }

        private void BreakDeck(bool playHudAndSfx)
        {
            bool wasAlreadyBroken = isDeckBroken;
            isDeckDamaged = true;
            isDeckBroken = true;
            deckIntegrity = 0f;
            isLoadingAsync = false;
            StopAllCoroutines();

            if (!wasAlreadyBroken)
            {
                float tiltSide = UnityEngine.Random.value < 0.5f ? -1f : 1f;
                brokenChassisEuler = new Vector3(
                    UnityEngine.Random.Range(11f, 18f),
                    UnityEngine.Random.Range(-13f, -6f),
                    tiltSide * UnityEngine.Random.Range(9f, 16f));
                brokenDoorEuler = new Vector3(
                    UnityEngine.Random.Range(-42f, -30f),
                    UnityEngine.Random.Range(3f, 9f),
                    UnityEngine.Random.Range(-10f, -4f));
                brokenVolOffset = UnityEngine.Random.Range(-48f, 48f);
                brokenToneOffset = UnityEngine.Random.Range(-32f, 32f);
                breakKnockImpulse = 1.0f;
                breakSparkTimer = 0.28f;
            }

            bool wasPlaying = isPlayingState;
            isPlayingState = false;

            UpdateDamageOverlayVisibility();
            ApplyMaterialDamageLook(currentBacklightMult);
            UpdateMechanicalVisuals(0.016f);

            if (playHudAndSfx && !wasAlreadyBroken && IsLocalPlayerActive())
            {
                if (wasPlaying && musicSource != null && musicSource.isPlaying)
                {
                    breakDeathAudioTimer = breakDeathDuration;
                }
                else if (musicSource != null && musicSource.isPlaying)
                {
                    musicSource.Stop();
                }

                if (sfxSource != null)
                {
                    AudioClip breakClip = F4CassetteMusicLibrary.GetBreakSfxClip();
                    if (breakClip != null) sfxSource.PlayOneShot(breakClip, wasPlaying ? 1.0f : 0.78f);
                }

                ReportDeckHud("Cassette Player Destroyed!");
            }
            else if (musicSource != null && musicSource.isPlaying)
            {
                musicSource.Stop();
            }
        }

        public void TriggerShowcaseBroken()
        {
            if (!CanCassetteBreakOnDamage) return;
            if (aircraft == null || isDeckBroken) return;
            sawPartDamagedOnHit = false;
            BreakDeck(playHudAndSfx: true);
        }

        public void RepairDeck()
        {
            deckIntegrity = 1.0f;
            isDeckDamaged = false;
            isDeckBroken = false;
            sawPartDamagedOnHit = false;
            breakKnockImpulse = 0f;
            breakSparkTimer = 0f;
            breakDeathAudioTimer = 0f;
            highGSag01 = 0f;
            brownoutLevel = 0f;
            negGFlicker01 = 0f;
            currentPitchFactor = 1.0f;
            currentBacklightMult = 1.0f;
            lastAppliedDamageLookState = -1;
            brokenChassisEuler = Vector3.zero;
            brokenDoorEuler = Vector3.zero;
            brokenVolOffset = 0f;
            brokenToneOffset = 0f;

            if (musicSource != null)
            {
                musicSource.pitch = 1.0f;
            }

            UpdateDamageOverlayVisibility();
            ApplyMaterialDamageLook(1.0f);
            UpdateMechanicalVisuals(0.016f);
        }

        private void SetupAudio()
        {
            if (musicSource != null) return;

            var audioGo = new GameObject("F4_Cassette_Audio");
            audioGo.transform.SetParent(transform, false);

            musicSource = audioGo.AddComponent<AudioSource>();
            musicSource.spatialBlend = 0f;
            musicSource.playOnAwake = false;
            musicSource.loop = false;
            musicSource.priority = 64;
            try
            {
                if (SoundManager.i != null && SoundManager.i.InterfaceMixer != null)
                    musicSource.outputAudioMixerGroup = SoundManager.i.InterfaceMixer;
            }
            catch { }

            sfxSource = audioGo.AddComponent<AudioSource>();
            sfxSource.spatialBlend = 0f;
            sfxSource.playOnAwake = false;
            sfxSource.loop = false;
            sfxSource.priority = 48;
            try
            {
                if (SoundManager.i != null && SoundManager.i.InterfaceMixer != null)
                    sfxSource.outputAudioMixerGroup = SoundManager.i.InterfaceMixer;
            }
            catch { }

            hpFilter = audioGo.AddComponent<AudioHighPassFilter>();
            hpFilter.cutoffFrequency = 220f;
            hpFilter.highpassResonanceQ = 1.05f;

            lpFilter = audioGo.AddComponent<AudioLowPassFilter>();
            lpFilter.cutoffFrequency = 4600f;
            lpFilter.lowpassResonanceQ = 1.1f;

            distFilter = audioGo.AddComponent<AudioDistortionFilter>();
            distFilter.distortionLevel = 0.08f;

            SyncAudioSettings(Time.unscaledDeltaTime);
        }

        private bool IsLocalPlayerActive()
        {
            if (aircraft == null || aircraft.disabled) return false;
            if (GameManager.gameState == GameState.Encyclopedia || GameManager.gameState == GameState.Editor) return false;
            if (GameManager.GetLocalAircraft(out Aircraft localAc))
                return localAc == aircraft;
            return CombatHUD.i != null && CombatHUD.i.aircraft == aircraft;
        }

        private bool ApplyDeckEnabledState()
        {
            bool enabled = Plugin.EnableCassettePlayer == null || Plugin.EnableCassettePlayer.Value;
            if (deckVisualRoot != null && deckVisualRoot != gameObject && deckVisualRoot.activeSelf != enabled)
            {
                deckVisualRoot.SetActive(enabled);
            }
            else if (deckVisualRoot == gameObject)
            {
                var mrList = GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < mrList.Length; i++)
                {
                    if (mrList[i] != null && mrList[i].enabled != enabled && mrList[i].name != "F4E_Cassette_VuNeedleMesh")
                    {
                        mrList[i].enabled = enabled;
                    }
                }
            }

            if (!enabled)
            {
                isPlayingState = false;
                if (musicSource != null && musicSource.isPlaying)
                    musicSource.Stop();
            }
            return enabled;
        }

        private void StepBreakDeathAudio(float dt)
        {
            if (breakDeathAudioTimer <= 0f || musicSource == null) return;
            breakDeathAudioTimer = Mathf.Max(0f, breakDeathAudioTimer - dt);
            float frac = Mathf.Clamp01(breakDeathAudioTimer / Mathf.Max(0.05f, breakDeathDuration));
            if (breakDeathAudioTimer <= 0f)
            {
                if (musicSource.isPlaying) musicSource.Stop();
                musicSource.pitch = 1.0f;
                musicSource.volume = 0f;
            }
            else
            {
                float warble = 0.08f * Mathf.Sin(Time.unscaledTime * 38f);
                musicSource.pitch = Mathf.Clamp(Mathf.Lerp(0.16f, 1.0f, frac * frac) + warble, 0.12f, 1.15f);
                if (lpFilter != null) { lpFilter.enabled = true; lpFilter.cutoffFrequency = Mathf.Lerp(780f, 3200f, frac); }
                if (distFilter != null) { distFilter.enabled = true; distFilter.distortionLevel = 0.82f; }
                float baseVol = Plugin.CassetteVolume != null ? Mathf.Clamp(Plugin.CassetteVolume.Value, 0f, 1.5f) : 0.75f;
                musicSource.volume = baseVol * duckFactor * frac;
            }
        }

        private void CheckAirbaseRepair()
        {
            if ((!isDeckDamaged && !isDeckBroken) || !sawPartDamagedOnHit) return;
            if (Time.time - lastHitTime < 2.0f || Time.time < nextRepairPollTime) return;
            nextRepairPollTime = Time.time + 0.4f;

            var dmgCtrl = aircraft != null ? aircraft.GetComponent<F4CockpitDamageController>() : null;
            if (dmgCtrl != null && dmgCtrl.PreviewMode > 0) return;
            if (!AnyAircraftPartDamaged())
                RepairDeck();
        }

        private void ResolveFlightAndDamageControllers()
        {
            if (aircraft == null) return;
            if (cachedDamageCtrl == null) cachedDamageCtrl = aircraft.GetComponent<F4CockpitDamageController>();
            if (cachedFlightBehaviour == null) cachedFlightBehaviour = aircraft.GetComponent<F4PhantomFlightBehaviour>();
        }

        private void UpdateCapstanAndBrownoutState(float dt)
        {
            ResolveFlightAndDamageControllers();

            if (isDeckBroken)
            {
                highGSag01 = 0f;
                brownoutLevel = 0f;
                negGFlicker01 = 0f;
                currentPitchFactor = 0f;
                currentBacklightMult = 0f;
                ApplyMaterialDamageLook(0f);
                return;
            }

            // 1. High-G capstan flywheel drag & negative-G belt slip
            float gNow = aircraft != null ? aircraft.gForce : 1.0f;
            float absG = Mathf.Abs(gNow);
            float targetGSag = Mathf.InverseLerp(4.8f, 9.2f, absG);
            highGSag01 = Mathf.MoveTowards(highGSag01, targetGSag, dt * (targetGSag > highGSag01 ? 3.8f : 6.5f));

            float targetNegG = gNow < -0.35f ? Mathf.InverseLerp(-0.35f, -2.5f, gNow) : 0f;
            negGFlicker01 = Mathf.MoveTowards(negGFlicker01, targetNegG, dt * (targetNegG > negGFlicker01 ? 8.0f : 4.5f));

            // 2. 12V cockpit electrical bus brownout (combat shock, avionics wear, J79 compressor stall / fuel starvation)
            float hitBrownout = (CanCassetteBreakOnDamage && cachedDamageCtrl != null) ? Mathf.Clamp01(cachedDamageCtrl.HitBrownout01) : 0f;
            float avDmg = (CanCassetteBreakOnDamage && cachedDamageCtrl != null) ? Mathf.Clamp01(cachedDamageCtrl.AvionicsDamage01) : 0f;
            float chronicFlicker = avDmg > 0.28f
                ? Mathf.Clamp01((avDmg - 0.28f) * 0.65f) * Mathf.Clamp01(0.35f + 0.65f * Mathf.Sin(Time.time * 7.3f) * Mathf.Cos(Time.time * 19.1f))
                : 0f;

            float engBusDip = 0f;
            if (cachedFlightBehaviour != null)
            {
                if (cachedFlightBehaviour.IsFuelStarved)
                    engBusDip = 0.72f;
                else if (cachedFlightBehaviour.IsCompressorStalledL && cachedFlightBehaviour.IsCompressorStalledR)
                    engBusDip = 0.85f;
                else if (cachedFlightBehaviour.IsCompressorStalledL || cachedFlightBehaviour.IsCompressorStalledR)
                    engBusDip = 0.45f;
            }

            float extremeGLoss = absG > 8.2f ? Mathf.InverseLerp(8.2f, 10.5f, absG) * 0.35f : 0f;
            float targetBrownout = Mathf.Clamp01(Mathf.Max(Mathf.Max(hitBrownout, chronicFlicker), Mathf.Max(engBusDip, Mathf.Max(negGFlicker01 * 0.45f, extremeGLoss))));
            brownoutLevel = Mathf.MoveTowards(brownoutLevel, targetBrownout, dt * (targetBrownout > brownoutLevel ? 18.0f : 2.4f));

            // Combined physical tape speed & voltage warble
            float t = Time.unscaledTime;
            float gDrag = 0.032f * highGSag01;
            float gBeltSlip = (0.009f * Mathf.Sin(t * 9.5f) + 0.004f * Mathf.Cos(t * 23.0f)) * Mathf.Max(highGSag01, negGFlicker01 * 0.7f);
            float dmgWarble = isDeckDamaged ? (0.032f * Mathf.Sin(t * 13.5f) + 0.015f * Mathf.Cos(t * 27.0f)) : 0f;
            float brownoutDrag = 0.12f * brownoutLevel;
            float brownoutStutter = 0.055f * brownoutLevel * Mathf.Sin(t * 29.0f + 0.7f * Mathf.Cos(t * 11.0f));

            float minPitch = (isDeckDamaged || brownoutLevel > 0.05f) ? 0.76f : 0.94f;
            currentPitchFactor = Mathf.Clamp(1.0f - gDrag - brownoutDrag + gBeltSlip + dmgWarble + brownoutStutter, minPitch, 1.06f);

            // Flicker the Walkman backlight slightly under high-G amp sag and heavily during brownouts
            float busRipple = 1.0f - 0.15f * highGSag01;
            if (brownoutLevel > 0.03f)
            {
                float arcWave = 0.5f + 0.5f * Mathf.Sin(t * 52f) * Mathf.Cos(t * 87f);
                busRipple *= Mathf.Lerp(1.0f, arcWave < 0.38f ? 0.05f : 0.72f, brownoutLevel);
            }
            currentBacklightMult = Mathf.Clamp01(busRipple);
            ApplyMaterialDamageLook(currentBacklightMult);
        }

        private void Update()
        {
            if (!ApplyDeckEnabledState()) return;
            if (!IsLocalPlayerActive())
            {
                if (musicSource != null && musicSource.isPlaying)
                    musicSource.Stop();
                return;
            }

            if (GameplayUI.GameIsPaused)
            {
                if (musicSource != null && musicSource.isPlaying && !pausedByGame)
                {
                    musicSource.Pause();
                    pausedByGame = true;
                }
                return;
            }
            if (pausedByGame)
            {
                pausedByGame = false;
                if (musicSource != null && (isPlayingState || breakDeathAudioTimer > 0f) && currentClip != null)
                    musicSource.UnPause();
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (!CanCassetteBreakOnDamage && (isDeckDamaged || isDeckBroken))
            {
                RepairDeck();
            }

            if (!hasShuffledForLocalSpawn)
            {
                RebuildPlayOrder(avoidLastLocalFirst: true);
            }

            CheckAirbaseRepair();
            StepBreakDeathAudio(dt);
            UpdateCapstanAndBrownoutState(dt);
            SyncAudioSettings(dt);
            HandleHotkeys();
            RefreshTrackArtwork(GetCurrentLibraryTrackIndex());
            ApplyMountPose();

            if (!isDeckBroken && breakDeathAudioTimer <= 0f && isPlayingState && !isLoadingAsync && hasStartedDeck && musicSource != null && currentClip != null)
            {
                if (!musicSource.isPlaying && (Time.unscaledTime - trackStartTime) >= Mathf.Max(0.25f, currentTrackLength - 0.15f))
                {
                    AdvanceTrack(+1, manual: false);
                }
            }

            UpdateMechanicalVisuals(dt);
        }

        private void SyncAudioSettings(float dt)
        {
            if (musicSource == null) return;

            if (breakDeathAudioTimer > 0f)
            {
                if (sfxSource != null) sfxSource.volume = 0.90f;
                return;
            }

            bool filterOn = Plugin.CassetteHeadsetFilter != null && Plugin.CassetteHeadsetFilter.Value;
            if (isDeckBroken)
            {
                musicSource.pitch = 1.0f;
                musicSource.volume = 0f;
                if (hpFilter != null) hpFilter.enabled = filterOn;
                if (lpFilter != null) lpFilter.enabled = filterOn;
                if (distFilter != null) distFilter.enabled = filterOn;
                float sfxBase = Plugin.CassetteVolume != null ? Mathf.Clamp(Plugin.CassetteVolume.Value, 0f, 1.5f) : 0.75f;
                if (sfxSource != null) sfxSource.volume = Mathf.Clamp01(Mathf.Max(0.35f, sfxBase * 0.75f));
                return;
            }

            musicSource.pitch = currentPitchFactor;

            float baseHp = 220f;
            float baseLp = filterOn ? 4600f : 11000f;
            float baseDist = filterOn ? 0.08f : 0.02f;

            // High-G belt slip subtly warms top end; damaged deck or brownout chokes bandwidth and adds heavy amp crackle
            float gMuffleLp = Mathf.Lerp(baseLp, Mathf.Min(baseLp, 3300f), highGSag01);
            float dmgLp = isDeckDamaged ? Mathf.Min(gMuffleLp, filterOn ? 2400f : 3400f) : gMuffleLp;
            float targetLp = Mathf.Lerp(dmgLp, 1150f, brownoutLevel);
            float targetDist = Mathf.Max(baseDist, isDeckDamaged ? 0.42f : 0f);
            targetDist = Mathf.Max(targetDist, 0.62f * brownoutLevel + 0.14f * highGSag01);

            bool needFilter = filterOn || isDeckDamaged || brownoutLevel > 0.02f || highGSag01 > 0.12f;
            if (hpFilter != null) { hpFilter.enabled = filterOn || brownoutLevel > 0.02f; hpFilter.cutoffFrequency = Mathf.Lerp(baseHp, 380f, brownoutLevel); }
            if (lpFilter != null) { lpFilter.enabled = needFilter; lpFilter.cutoffFrequency = targetLp; }
            if (distFilter != null) { distFilter.enabled = needFilter; distFilter.distortionLevel = Mathf.Clamp(targetDist, 0f, 0.85f); }

            bool wsoSpeaking = (Plugin.CassetteAutoDuckForWso == null || Plugin.CassetteAutoDuckForWso.Value) &&
                               F4WsoVoiceController.IsLocalWsoSpeaking;
            duckFactor = Mathf.MoveTowards(duckFactor, wsoSpeaking ? 0.20f : 1.0f, dt * (wsoSpeaking ? 7.0f : 2.2f));

            float baseVol = Plugin.CassetteVolume != null ? Mathf.Clamp(Plugin.CassetteVolume.Value, 0f, 1.5f) : 0.75f;
            float brownoutAmpMod = brownoutLevel > 0.02f
                ? Mathf.Clamp01(1.0f - 0.50f * brownoutLevel + 0.16f * brownoutLevel * Mathf.Sin(Time.unscaledTime * 72f))
                : 1.0f;
            musicSource.volume = baseVol * duckFactor * brownoutAmpMod;
            if (sfxSource != null) sfxSource.volume = Mathf.Clamp01(Mathf.Max(0.25f, baseVol * 0.7f));
        }

        private void PlayBrokenKeyFeedback()
        {
            if (sfxSource != null)
            {
                AudioClip click = F4CassetteMusicLibrary.GetBrokenClickClip();
                if (click != null) sfxSource.PlayOneShot(click, 0.85f);
            }
            ReportDeckHud("Cassette Player Broken - Repair at Airbase");
        }

        private void HandleHotkeys()
        {
            KeyCode playKey = Plugin.CassettePlayPauseKey != null ? Plugin.CassettePlayPauseKey.Value : KeyCode.P;
            KeyCode nextKey = Plugin.CassetteNextTrackKey != null ? Plugin.CassetteNextTrackKey.Value : KeyCode.RightBracket;
            KeyCode prevKey = Plugin.CassettePrevTrackKey != null ? Plugin.CassettePrevTrackKey.Value : KeyCode.LeftBracket;

            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool ctrlHeld  = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

            if (playKey != KeyCode.None && Input.GetKeyDown(playKey))
            {
                if (isDeckBroken)
                {
                    if (ctrlHeld) F4CassetteMusicLibrary.Reload();
                    PlayBrokenKeyFeedback();
                    return;
                }
                if (ctrlHeld)
                {
                    F4CassetteMusicLibrary.Reload();
                    RebuildPlayOrder(avoidLastLocalFirst: true);
                    RefreshTrackArtwork(GetCurrentLibraryTrackIndex());
                    PlayMechanicalClick();
                    ReportDeckHud($"Cassette Reloaded: {F4CassetteMusicLibrary.Count} track(s) in F4Music");
                    return;
                }
                if (shiftHeld)
                {
                    AdvanceTrack(+1, manual: true);
                    return;
                }
                TogglePlayPause();
            }

            if (nextKey != KeyCode.None && Input.GetKeyDown(nextKey))
            {
                if (isDeckBroken) { PlayBrokenKeyFeedback(); return; }
                AdvanceTrack(+1, manual: true);
            }
            if (prevKey != KeyCode.None && Input.GetKeyDown(prevKey))
            {
                if (isDeckBroken) { PlayBrokenKeyFeedback(); return; }
                AdvanceTrack(-1, manual: true);
            }
        }

        private void TogglePlayPause()
        {
            PlayMechanicalClick();
            if (!hasStartedDeck || currentClip == null)
            {
                isPlayingState = true;
                StartTrackAtIndex(GetCurrentLibraryTrackIndex());
                F4WsoVoiceController.NotifyCassetteMusicStarted();
                return;
            }

            if (isPlayingState)
            {
                isPlayingState = false;
                stopKeyAnim = 1.0f;
                if (musicSource != null && musicSource.isPlaying)
                    musicSource.Pause();
                var t = F4CassetteMusicLibrary.GetTrack(GetCurrentLibraryTrackIndex());
                ReportDeckHud($"Cassette Paused: {(t != null ? t.Title : "Stopped")}");
            }
            else
            {
                isPlayingState = true;
                if (musicSource != null)
                {
                    if (musicSource.clip == currentClip)
                        musicSource.UnPause();
                    else
                        StartTrackAtIndex(GetCurrentLibraryTrackIndex());
                }
                var t = F4CassetteMusicLibrary.GetTrack(GetCurrentLibraryTrackIndex());
                ReportDeckHud($"Cassette Playing: {(t != null ? t.Title : "Tape")}");
                F4WsoVoiceController.NotifyCassetteMusicStarted();
            }
        }

        private void AdvanceTrack(int delta, bool manual)
        {
            int count = F4CassetteMusicLibrary.Count;
            if (count <= 0) return;

            bool wasPlayingBefore = isPlayingState;
            trackIndex = ((trackIndex + delta) % count + count) % count;
            isPlayingState = true;
            if (manual)
            {
                PlayMechanicalClick();
                if (delta >= 0) ffKeyAnim = 1.0f;
                else rewKeyAnim = 1.0f;
                reelImpulse = 1.0f;
                reelImpulseDir = delta >= 0 ? 1f : -1f;
            }
            StartTrackAtIndex(GetCurrentLibraryTrackIndex());
            if (manual && !wasPlayingBefore)
            {
                F4WsoVoiceController.NotifyCassetteMusicStarted();
            }
        }

        private void StartTrackAtIndex(int idx)
        {
            StopAllCoroutines();
            isLoadingAsync = false;
            hasStartedDeck = true;

            var entry = F4CassetteMusicLibrary.GetTrack(idx);
            RefreshTrackArtwork(idx);
            if (entry == null)
            {
                isPlayingState = false;
                return;
            }

            if (entry.IsBuiltIn)
            {
                AssignAndPlayClip(F4CassetteMusicLibrary.BuildBuiltInTapeTrack(entry.BuiltInIndex, entry.Title), entry);
                return;
            }

            if (entry.FilePath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    byte[] wavBytes = File.ReadAllBytes(entry.FilePath);
                    if (WsoVoiceLibrary.TryParseWavSamples(wavBytes, out float[] interleaved, out int ch, out int sr))
                    {
                        var clip = AudioClip.Create(entry.Title, interleaved.Length / ch, ch, sr, false);
                        clip.SetData(interleaved, 0);
                        AssignAndPlayClip(clip, entry);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[F4 Cassette] WAV load failed for '{entry.FilePath}': {ex.Message}");
                }
                FallbackOnTrackError(entry);
                return;
            }

            if (entry.FilePath.EndsWith(".flac", StringComparison.OrdinalIgnoreCase))
            {
                StartCoroutine(LoadFlacTrackRoutine(entry));
                return;
            }

            StartCoroutine(LoadStreamedTrackRoutine(entry));
        }

        private System.Collections.IEnumerator LoadFlacTrackRoutine(F4CassetteMusicLibrary.TrackEntry entry)
        {
            isLoadingAsync = true;
            float[] samples = null;
            int ch = 0;
            int sr = 0;
            bool ok = false;

            var decodeTask = System.Threading.Tasks.Task.Run(() =>
            {
                ok = F4FlacDecoder.TryDecodeFlacFile(entry.FilePath, out samples, out ch, out sr);
            });

            while (!decodeTask.IsCompleted)
                yield return null;

            isLoadingAsync = false;

            if (decodeTask.IsFaulted || !ok || samples == null || samples.Length == 0 || ch <= 0 || sr <= 0)
            {
                string err = decodeTask.IsFaulted ? decodeTask.Exception?.GetBaseException()?.Message : "Unsupported or invalid FLAC stream";
                Plugin.Log?.LogWarning($"[F4 Cassette] FLAC decode failed for '{entry.Title}': {err}");
                FallbackOnTrackError(entry);
                yield break;
            }

            int frameCount = samples.Length / ch;
            if (frameCount <= 0)
            {
                FallbackOnTrackError(entry);
                yield break;
            }

            var clip = AudioClip.Create(entry.Title, frameCount, ch, sr, false);
            clip.SetData(samples, 0);
            AssignAndPlayClip(clip, entry);
        }

        private System.Collections.IEnumerator LoadStreamedTrackRoutine(F4CassetteMusicLibrary.TrackEntry entry)
        {
            isLoadingAsync = true;
            AudioType aType = entry.FilePath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)
                ? AudioType.MPEG
                : AudioType.OGGVORBIS;

            string uri = new Uri(entry.FilePath).AbsoluteUri;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, aType))
            {
                yield return req.SendWebRequest();
                isLoadingAsync = false;

                if (req.result != UnityWebRequest.Result.Success)
                {
                    Plugin.Log?.LogWarning($"[F4 Cassette] Failed to load '{entry.Title}': {req.error}");
                    FallbackOnTrackError(entry);
                    yield break;
                }

                AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null)
                {
                    FallbackOnTrackError(entry);
                    yield break;
                }

                clip.name = entry.Title;
                AssignAndPlayClip(clip, entry);
            }
        }

        private void AssignAndPlayClip(AudioClip clip, F4CassetteMusicLibrary.TrackEntry entry)
        {
            if (musicSource == null || clip == null) return;

            if (musicSource.isPlaying) musicSource.Stop();
            if (currentClip != null && currentClip != clip)
                Destroy(currentClip);

            currentClip = clip;
            currentTrackLength = clip.length;
            trackStartTime = Time.unscaledTime;

            musicSource.clip = currentClip;
            musicSource.loop = false;
            if (isPlayingState)
            {
                musicSource.Play();
                ReportDeckHud($"Cassette [{trackIndex + 1}/{F4CassetteMusicLibrary.Count}]: {entry.Title}");
            }
        }

        private void FallbackOnTrackError(F4CassetteMusicLibrary.TrackEntry badEntry)
        {
            ReportDeckHud($"Cassette: Skipped unreadable file '{badEntry?.Title}'");
            int count = F4CassetteMusicLibrary.Count;
            if (count > 1)
            {
                trackIndex = (trackIndex + 1) % count;
                StartTrackAtIndex(GetCurrentLibraryTrackIndex());
            }
            else
            {
                isPlayingState = false;
            }
        }

        private void PlayMechanicalClick()
        {
            if (sfxSource == null) return;
            AudioClip click = F4CassetteMusicLibrary.GetMechanicalClickClip();
            if (click != null) sfxSource.PlayOneShot(click, 0.85f);
        }

        private static void ReportDeckHud(string message)
        {
            try { SceneSingleton<AircraftActionsReport>.i?.ReportText(message, 4.0f); }
            catch { }
        }

        private void UpdateMechanicalVisuals(float dt)
        {
            breakKnockImpulse = Mathf.MoveTowards(breakKnockImpulse, 0f, dt * 1.9f);
            if (breakSparkTimer > 0f)
                breakSparkTimer = Mathf.Max(0f, breakSparkTimer - dt);

            bool spinningNow = !isDeckBroken && isPlayingState && musicSource != null && musicSource.isPlaying;
            reelImpulse = Mathf.MoveTowards(reelImpulse, 0f, dt * 3.4f);

            float prog = (currentTrackLength > 0.1f && musicSource != null && hasStartedDeck)
                ? Mathf.Clamp01(musicSource.time / currentTrackLength)
                : 0.35f;
            float sL = Mathf.Lerp(1.0f, 0.52f, prog);
            float sR = Mathf.Lerp(0.52f, 1.0f, prog);

            float reelRate = isDeckBroken
                ? 0f
                : ((spinningNow ? 96f * currentPitchFactor : 0f) + (reelImpulse * 640f * reelImpulseDir));
            reelAngleL = (reelAngleL + (reelRate / sL) * dt) % 360f;
            reelAngleR = (reelAngleR + (reelRate / sR) * dt) % 360f;

            if (CameraStateManager.cameraMode != CameraMode.cockpit)
            {
                if (sparkFlashRoot != null && sparkFlashRoot.activeSelf && breakSparkTimer <= 0f)
                    sparkFlashRoot.SetActive(false);
                return;
            }

            // Knocked crooked chassis + sprung cassette door + spark burst when damaged/broken, reacting to true signed 3D G-forces!
            float vibe = breakKnockImpulse > 0.01f ? breakKnockImpulse * Mathf.Sin(Time.unscaledTime * 48f) * 5.5f : 0f;
            Vector3 feltCassG = Vector3.up;
            if (aircraft != null)
            {
                Vector3 coordG = aircraft.accel;
                float cmag = coordG.magnitude;
                if (cmag > 16f) coordG *= (16f / cmag);
                Vector3 properWorldG = coordG - (Physics.gravity / 9.81f);
                Transform basis = chassisPivot != null && chassisPivot.parent != null ? chassisPivot.parent : aircraft.transform;
                feltCassG = basis.InverseTransformDirection(properWorldG);
            }
            float gVertDelta = Mathf.Clamp(feltCassG.y - 1f, -3.5f, 7.5f);
            float gSag = (isDeckBroken || isDeckDamaged) ? Mathf.Clamp(gVertDelta * (isDeckBroken ? 1.85f : 0.85f), -6.5f, 11f) : 0f;
            float gLat = (isDeckBroken || isDeckDamaged) ? Mathf.Clamp(-feltCassG.x * (isDeckBroken ? 2.4f : 1.0f), -8f, 8f) : 0f;
            float gLong = (isDeckBroken || isDeckDamaged) ? Mathf.Clamp(feltCassG.z * (isDeckBroken ? 1.6f : 0.7f), -6f, 6f) : 0f;
            float rubberFlex = (!isDeckBroken && !isDeckDamaged)
                ? Mathf.Clamp(gVertDelta * 0.22f, -0.8f, 1.4f) + Mathf.Clamp01((feltCassG.magnitude - 4.0f) / 4.0f) * Mathf.Sin(Time.time * 43f) * 0.35f
                : 0f;

            if (chassisPivot != null)
            {
                chassisPivot.localRotation = (isDeckBroken || isDeckDamaged)
                    ? Quaternion.Euler(brokenChassisEuler.x + gSag + gLong + vibe, brokenChassisEuler.y - vibe * 0.6f, brokenChassisEuler.z + gLat + vibe * 0.8f)
                    : Quaternion.Euler(rubberFlex, 0f, Mathf.Clamp(-feltCassG.x * 0.18f, -0.6f, 0.6f));
            }
            if (doorPivot != null)
            {
                doorPivot.localRotation = (isDeckBroken || isDeckDamaged)
                    ? Quaternion.Euler(brokenDoorEuler.x + gSag * 1.15f + gLong * 0.8f + vibe * 0.5f, brokenDoorEuler.y, brokenDoorEuler.z + gLat * 0.45f)
                    : Quaternion.identity;
            }
            if (sparkFlashRoot != null)
            {
                bool showSpark = isDeckBroken && breakSparkTimer > 0f && Mathf.Sin(Time.unscaledTime * 125f) > -0.25f;
                if (sparkFlashRoot.activeSelf != showSpark) sparkFlashRoot.SetActive(showSpark);
                if (showSpark)
                {
                    sparkFlashRoot.transform.localRotation = Quaternion.Euler(0f, 0f, Time.unscaledTime * 1900f);
                    float spScale = 0.7f + 0.6f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 95f));
                    sparkFlashRoot.transform.localScale = Vector3.one * spScale;
                }
            }

            if (reelLeft != null)
                reelLeft.localRotation = reelBaseRot * Quaternion.Euler(0f, 0f, -reelAngleL);
            if (reelRight != null)
                reelRight.localRotation = reelBaseRot * Quaternion.Euler(0f, 0f, -reelAngleR);
            if (reelTapeL != null)
                reelTapeL.localScale = new Vector3(sL, sL, 1f);
            if (reelTapeR != null)
                reelTapeR.localScale = new Vector3(sR, sR, 1f);

            // Sample audio output amplitude for analog VU meter deflection (drops dead hard-left when broken)
            float vuTarget = 0f;
            if (spinningNow && musicSource != null)
            {
                float rms = 0f;
                bool readOk = false;
                try
                {
                    musicSource.GetOutputData(vuSamples, 0);
                    double sumSq = 0.0;
                    for (int i = 0; i < vuSamples.Length; i++)
                        sumSq += vuSamples[i] * vuSamples[i];
                    rms = Mathf.Sqrt((float)(sumSq / vuSamples.Length));
                    readOk = true;
                }
                catch { }

                if (!readOk || rms < 0.0005f)
                {
                    rms = 0.24f + 0.16f * Mathf.Abs(Mathf.Sin(Time.time * 6.2f)) + 0.09f * Mathf.Sin(Time.time * 14.5f);
                }
                vuTarget = Mathf.Clamp01(rms * 2.4f);
            }

            float vuRate = (vuTarget > vuSmoothed) ? 20f : 7.5f;
            float vuPowerScaled = vuTarget * Mathf.Lerp(1.0f, currentBacklightMult, brownoutLevel);
            vuSmoothed = Mathf.MoveTowards(vuSmoothed, isDeckBroken ? -0.15f : vuPowerScaled, dt * vuRate);
            if (vuNeedle != null)
            {
                float vuDeg = isDeckBroken ? -48f : Mathf.Lerp(-40f, 36f, Mathf.Clamp01(vuSmoothed));
                vuNeedle.localRotation = vuBaseRot * Quaternion.Euler(0f, 0f, -vuDeg);
            }

            // PLAY green & PEAK red indicator jewel lamps (flicker during electrical brownouts, dead when broken)
            if (playLampRenderer != null)
            {
                bool playLampOn = !isDeckBroken && isPlayingState && (brownoutLevel <= 0.10f || currentBacklightMult >= 0.42f);
                Material wantLamp = playLampOn ? matLampLit : matLampOff;
                if (wantLamp != null && playLampRenderer.sharedMaterial != wantLamp)
                    playLampRenderer.sharedMaterial = wantLamp;
            }
            if (peakLampRenderer != null)
            {
                Material wantPeak = (!isDeckBroken && spinningNow && vuSmoothed > 0.72f) ? matPeakLit : matPeakOff;
                if (wantPeak != null && peakLampRenderer.sharedMaterial != wantPeak)
                    peakLampRenderer.sharedMaterial = wantPeak;
            }

            // Rotary controls & ICS WSO duck toggle reflecting live BepInEx config
            float baseVol = Plugin.CassetteVolume != null ? Mathf.Clamp(Plugin.CassetteVolume.Value, 0f, 1.5f) : 0.75f;
            float volDeg = Mathf.Lerp(-130f, 130f, Mathf.Clamp01(baseVol / 1.5f)) + (isDeckBroken ? brokenVolOffset : 0f);
            bool filterOn = Plugin.CassetteHeadsetFilter != null && Plugin.CassetteHeadsetFilter.Value;
            float toneDeg = (filterOn ? -42f : 42f) + (isDeckBroken ? brokenToneOffset : 0f);
            bool duckOn = Plugin.CassetteAutoDuckForWso == null || Plugin.CassetteAutoDuckForWso.Value;

            if (volKnob != null)    volKnob.localRotation    = controlBaseRot * Quaternion.Euler(0f, 0f, -volDeg);
            if (toneKnob != null)   toneKnob.localRotation   = controlBaseRot * Quaternion.Euler(0f, 0f, -toneDeg);
            if (duckSwitch != null) duckSwitch.localRotation = controlBaseRot * Quaternion.Euler(duckOn ? 24f : -24f, 0f, 0f);

            // Piano-key mechanical travel (Play key snaps half-jammed crooked when broken)
            playKeyAnim = Mathf.MoveTowards(playKeyAnim, (!isDeckBroken && isPlayingState) ? 1f : 0f, dt * 10f);
            rewKeyAnim  = Mathf.MoveTowards(rewKeyAnim,  0f, dt * 5f);
            ffKeyAnim   = Mathf.MoveTowards(ffKeyAnim,   0f, dt * 5f);
            stopKeyAnim = Mathf.MoveTowards(stopKeyAnim, 0f, dt * 5f);

            if (keyPlay != null) keyPlay.localRotation = keyBaseRot * (isDeckBroken ? Quaternion.Euler(9f, 4f, -8f) : Quaternion.Euler(-playKeyAnim * 13f, 0f, 0f));
            if (keyRew  != null) keyRew.localRotation  = keyBaseRot * Quaternion.Euler(-rewKeyAnim  * 13f, 0f, 0f);
            if (keyFf   != null) keyFf.localRotation   = keyBaseRot * Quaternion.Euler(-ffKeyAnim   * 13f, 0f, 0f);
            if (keyStop != null) keyStop.localRotation = keyBaseRot * Quaternion.Euler(-stopKeyAnim * 13f, 0f, 0f);
        }
    }

    internal static class F4FlacDecoder
    {
        private static readonly byte[] Crc8Table = BuildCrc8Table();

        private static byte[] BuildCrc8Table()
        {
            byte[] t = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                int c = i;
                for (int b = 0; b < 8; b++)
                    c = (c & 0x80) != 0 ? ((c << 1) ^ 0x07) : (c << 1);
                t[i] = (byte)(c & 0xFF);
            }
            return t;
        }

        private static byte ComputeCrc8(byte[] data, int start, int length)
        {
            byte crc = 0;
            int end = start + length;
            for (int i = start; i < end; i++)
                crc = Crc8Table[crc ^ data[i]];
            return crc;
        }

        private struct FlacBitReader
        {
            private readonly byte[] data;
            private readonly int len;
            private int bytePos;
            private ulong bitBuf;
            private int bitsAvail;
            public bool Eof;

            public int CurrentBytePos => bytePos - (bitsAvail >> 3);

            public FlacBitReader(byte[] buf, int startByte)
            {
                data = buf;
                len = buf != null ? buf.Length : 0;
                bytePos = startByte;
                bitBuf = 0UL;
                bitsAvail = 0;
                Eof = bytePos > len;
            }

            private void EnsureBits(int needed)
            {
                while (bitsAvail < needed && bytePos < len)
                {
                    bitBuf = (bitBuf << 8) | data[bytePos++];
                    bitsAvail += 8;
                }
            }

            public uint ReadUInt(int bits)
            {
                return (uint)ReadUInt64(bits);
            }

            public ulong ReadUInt64(int bits)
            {
                if (bits <= 0) return 0UL;
                if (bitsAvail < bits) EnsureBits(bits);
                if (bitsAvail < bits)
                {
                    Eof = true;
                    return 0UL;
                }
                int shift = bitsAvail - bits;
                ulong mask = bits >= 64 ? ~0UL : ((1UL << bits) - 1UL);
                ulong val = (bitBuf >> shift) & mask;
                bitsAvail -= bits;
                return val;
            }

            public long ReadSInt64(int bits)
            {
                if (bits <= 0) return 0L;
                ulong u = ReadUInt64(bits);
                if (bits >= 64) return (long)u;
                ulong signBit = 1UL << (bits - 1);
                if ((u & signBit) != 0UL)
                    return (long)(u | (~0UL << bits));
                return (long)u;
            }

            public int ReadUnaryZeros()
            {
                int q = 0;
                while (true)
                {
                    if (bitsAvail == 0)
                    {
                        EnsureBits(32);
                        if (bitsAvail == 0)
                        {
                            Eof = true;
                            return q;
                        }
                    }
                    if (((bitBuf >> (bitsAvail - 1)) & 1UL) != 0UL)
                    {
                        bitsAvail--;
                        return q;
                    }
                    bitsAvail--;
                    q++;
                    if (q > 1_000_000)
                    {
                        Eof = true;
                        return q;
                    }
                }
            }

            public long ReadRiceResidual(int param)
            {
                int q = ReadUnaryZeros();
                if (Eof) return 0L;
                ulong r = param > 0 ? ReadUInt64(param) : 0UL;
                ulong folded = ((ulong)q << param) | r;
                return (long)(folded >> 1) ^ -(long)(folded & 1UL);
            }

            public void ByteAlign()
            {
                int drop = bitsAvail & 7;
                if (drop > 0) bitsAvail -= drop;
            }
        }

        public static bool TryDecodeFlacFile(string filePath, out float[] interleavedSamples, out int channels, out int sampleRate)
        {
            interleavedSamples = null;
            channels = 0;
            sampleRate = 0;
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return false;

            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                return TryDecodeFlacBytes(bytes, out interleavedSamples, out channels, out sampleRate);
            }
            catch
            {
                return false;
            }
        }

        public static bool TryDecodeFlacBytes(byte[] data, out float[] interleavedSamples, out int channels, out int sampleRate)
        {
            interleavedSamples = null;
            channels = 0;
            sampleRate = 0;
            if (data == null || data.Length < 42) return false;

            int pos = 0;
            // Skip optional prepended ID3v2 tag
            if (data[0] == (byte)'I' && data[1] == (byte)'D' && data[2] == (byte)'3' && data.Length > 10)
            {
                int id3Size = ((data[6] & 0x7F) << 21) | ((data[7] & 0x7F) << 14) | ((data[8] & 0x7F) << 7) | (data[9] & 0x7F);
                pos = 10 + Math.Max(0, id3Size);
                if (pos + 42 > data.Length) return false;
            }

            if (data[pos] != (byte)'f' || data[pos + 1] != (byte)'L' || data[pos + 2] != (byte)'a' || data[pos + 3] != (byte)'C')
                return false;
            pos += 4;

            int streamSampleRate = 0;
            int streamChannels = 0;
            int streamBps = 0;
            long totalSamples = 0;

            bool hasStreamInfo = false;
            while (pos + 4 <= data.Length)
            {
                bool isLast = (data[pos] & 0x80) != 0;
                int blkType = data[pos] & 0x7F;
                int blkLen = (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
                pos += 4;
                if (blkType == 127 || blkLen < 0 || pos + blkLen > data.Length)
                    return false;

                if (blkType == 0 && blkLen >= 34)
                {
                    streamSampleRate = (data[pos + 10] << 12) | (data[pos + 11] << 4) | (data[pos + 12] >> 4);
                    streamChannels = ((data[pos + 12] >> 1) & 0x07) + 1;
                    streamBps = (((data[pos + 12] & 1) << 4) | (data[pos + 13] >> 4)) + 1;
                    totalSamples = (((long)(data[pos + 13] & 0x0F)) << 32)
                                 | ((long)data[pos + 14] << 24)
                                 | ((long)data[pos + 15] << 16)
                                 | ((long)data[pos + 16] << 8)
                                 | data[pos + 17];
                    hasStreamInfo = true;
                }

                pos += blkLen;
                if (isLast) break;
            }

            if (!hasStreamInfo || streamSampleRate <= 0 || streamChannels < 1 || streamChannels > 8 || streamBps < 4 || streamBps > 32)
                return false;

            int outChannels = streamChannels == 1 ? 1 : 2;
            int initCap = 65536;
            if (totalSamples > 0)
            {
                long est = totalSamples * outChannels;
                if (est > 0 && est <= 48_000_000L)
                    initCap = (int)est;
            }
            var outList = new List<float>(initCap);
            long[][] chanBufs = new long[8][];
            for (int c = 0; c < 8; c++) chanBufs[c] = new long[4096];

            int lastValidSampleRate = streamSampleRate;
            while (pos + 4 < data.Length)
            {
                if (data[pos] != 0xFF || (data[pos + 1] & 0xFC) != 0xF8)
                {
                    pos++;
                    continue;
                }

                int tryPos = pos;
                if (TryDecodeFrame(data, ref tryPos, streamSampleRate, streamChannels, streamBps, chanBufs,
                    out int blockSize, out int frameChannels, out int frameBps, out int frameRate))
                {
                    pos = tryPos;
                    lastValidSampleRate = frameRate > 0 ? frameRate : lastValidSampleRate;
                    float invScale = 1.0f / (1L << (frameBps - 1));

                    if (outChannels == 1 || frameChannels == 1)
                    {
                        long[] ch0 = chanBufs[0];
                        for (int i = 0; i < blockSize; i++)
                        {
                            float v = Mathf.Clamp(ch0[i] * invScale, -1f, 1f);
                            outList.Add(v);
                            if (outChannels == 2) outList.Add(v);
                        }
                    }
                    else if (frameChannels == 2)
                    {
                        long[] ch0 = chanBufs[0];
                        long[] ch1 = chanBufs[1];
                        for (int i = 0; i < blockSize; i++)
                        {
                            outList.Add(Mathf.Clamp(ch0[i] * invScale, -1f, 1f));
                            outList.Add(Mathf.Clamp(ch1[i] * invScale, -1f, 1f));
                        }
                    }
                    else
                    {
                        long[] ch0 = chanBufs[0];
                        long[] ch1 = chanBufs[1];
                        long[] chC = chanBufs[2];
                        for (int i = 0; i < blockSize; i++)
                        {
                            float cMix = chC[i] * invScale * 0.55f;
                            outList.Add(Mathf.Clamp(ch0[i] * invScale + cMix, -1f, 1f));
                            outList.Add(Mathf.Clamp(ch1[i] * invScale + cMix, -1f, 1f));
                        }
                    }
                }
                else
                {
                    pos++;
                }
            }

            if (outList.Count == 0) return false;
            interleavedSamples = outList.ToArray();
            channels = outChannels;
            sampleRate = streamSampleRate > 0 ? streamSampleRate : lastValidSampleRate;
            return true;
        }

        private static bool SkipUtf8Number(ref FlacBitReader br)
        {
            uint b0 = br.ReadUInt(8);
            if (br.Eof || b0 == 0xFFu) return false;
            if ((b0 & 0x80u) == 0u) return true;

            int extra = 0;
            uint mask = 0x40u;
            while (mask != 0u && (b0 & mask) != 0u)
            {
                extra++;
                mask >>= 1;
            }
            if (extra <= 0 || extra > 6) return false;

            for (int i = 0; i < extra; i++)
            {
                uint bx = br.ReadUInt(8);
                if (br.Eof || (bx & 0xC0u) != 0x80u) return false;
            }
            return true;
        }

        private static bool TryDecodeFrame(
            byte[] data,
            ref int pos,
            int streamSampleRate,
            int streamChannels,
            int streamBps,
            long[][] chanBufs,
            out int blockSize,
            out int frameChannels,
            out int frameBps,
            out int frameSampleRate)
        {
            blockSize = 0;
            frameChannels = 0;
            frameBps = 0;
            frameSampleRate = streamSampleRate;

            int frameStart = pos;
            var br = new FlacBitReader(data, frameStart);

            uint sync = br.ReadUInt(14);
            uint resSync = br.ReadUInt(1);
            br.ReadUInt(1); // blocking strategy (fixed/variable)
            if (sync != 0x3FFEu || resSync != 0u) return false;

            int blkCode = (int)br.ReadUInt(4);
            int srCode = (int)br.ReadUInt(4);
            int chanAssign = (int)br.ReadUInt(4);
            int bpsCode = (int)br.ReadUInt(3);
            uint resTail = br.ReadUInt(1);
            if (br.Eof || resTail != 0u || blkCode == 0 || srCode == 15 || bpsCode == 3 || chanAssign > 10)
                return false;

            if (!SkipUtf8Number(ref br)) return false;

            if (blkCode == 1) blockSize = 192;
            else if (blkCode >= 2 && blkCode <= 5) blockSize = 576 << (blkCode - 2);
            else if (blkCode == 6) blockSize = (int)br.ReadUInt(8) + 1;
            else if (blkCode == 7) blockSize = (int)br.ReadUInt(16) + 1;
            else blockSize = 256 << (blkCode - 8);

            switch (srCode)
            {
                case 0: frameSampleRate = streamSampleRate; break;
                case 1: frameSampleRate = 88200; break;
                case 2: frameSampleRate = 176400; break;
                case 3: frameSampleRate = 192000; break;
                case 4: frameSampleRate = 8000; break;
                case 5: frameSampleRate = 16000; break;
                case 6: frameSampleRate = 22050; break;
                case 7: frameSampleRate = 24000; break;
                case 8: frameSampleRate = 32000; break;
                case 9: frameSampleRate = 44100; break;
                case 10: frameSampleRate = 48000; break;
                case 11: frameSampleRate = 96000; break;
                case 12: frameSampleRate = (int)br.ReadUInt(8) * 1000; break;
                case 13: frameSampleRate = (int)br.ReadUInt(16); break;
                case 14: frameSampleRate = (int)br.ReadUInt(16) * 10; break;
                default: return false;
            }

            switch (bpsCode)
            {
                case 0: frameBps = streamBps; break;
                case 1: frameBps = 8; break;
                case 2: frameBps = 12; break;
                case 4: frameBps = 16; break;
                case 5: frameBps = 20; break;
                case 6: frameBps = 24; break;
                case 7: frameBps = 32; break;
                default: return false;
            }

            frameChannels = chanAssign <= 7 ? chanAssign + 1 : 2;
            if (frameChannels > 8 || blockSize <= 0 || blockSize > 65536 || frameSampleRate <= 0 || br.Eof)
                return false;

            int headerBytesEnd = br.CurrentBytePos;
            uint expectedCrc8 = br.ReadUInt(8);
            if (br.Eof || headerBytesEnd <= frameStart) return false;
            if (ComputeCrc8(data, frameStart, headerBytesEnd - frameStart) != expectedCrc8)
                return false;

            for (int c = 0; c < frameChannels; c++)
            {
                if (chanBufs[c].Length < blockSize)
                    chanBufs[c] = new long[blockSize];
            }

            for (int c = 0; c < frameChannels; c++)
            {
                int subBps = frameBps;
                if ((chanAssign == 8 && c == 1) || (chanAssign == 9 && c == 0) || (chanAssign == 10 && c == 1))
                    subBps++;

                if (!DecodeSubframe(ref br, chanBufs[c], blockSize, subBps))
                    return false;
            }

            // Undo stereo decorrelation
            if (chanAssign == 8) // Left-Side
            {
                long[] l = chanBufs[0], s = chanBufs[1];
                for (int i = 0; i < blockSize; i++) s[i] = l[i] - s[i];
            }
            else if (chanAssign == 9) // Side-Right
            {
                long[] s = chanBufs[0], r = chanBufs[1];
                for (int i = 0; i < blockSize; i++) s[i] = s[i] + r[i];
            }
            else if (chanAssign == 10) // Mid-Side
            {
                long[] c0 = chanBufs[0], c1 = chanBufs[1];
                for (int i = 0; i < blockSize; i++)
                {
                    long side = c1[i];
                    long mid = (c0[i] << 1) | (side & 1L);
                    c0[i] = (mid + side) >> 1;
                    c1[i] = (mid - side) >> 1;
                }
            }

            br.ByteAlign();
            br.ReadUInt(16); // CRC-16 frame footer
            if (br.Eof) return false;

            pos = br.CurrentBytePos;
            return pos > frameStart;
        }

        private static bool DecodeSubframe(ref FlacBitReader br, long[] samples, int blockSize, int bps)
        {
            uint pad = br.ReadUInt(1);
            if (pad != 0u || br.Eof) return false;

            int subType = (int)br.ReadUInt(6);
            int hasWasted = (int)br.ReadUInt(1);
            int wasted = 0;
            if (hasWasted != 0)
            {
                wasted = br.ReadUnaryZeros() + 1;
                bps -= wasted;
            }
            if (br.Eof || bps < 1 || bps > 56) return false;

            if (subType == 0) // CONSTANT
            {
                long val = br.ReadSInt64(bps);
                if (br.Eof) return false;
                for (int i = 0; i < blockSize; i++) samples[i] = val;
            }
            else if (subType == 1) // VERBATIM
            {
                for (int i = 0; i < blockSize; i++)
                {
                    samples[i] = br.ReadSInt64(bps);
                    if (br.Eof) return false;
                }
            }
            else if (subType >= 8 && subType <= 12) // FIXED predictor (orders 0..4)
            {
                int order = subType & 7;
                if (order > blockSize) return false;
                for (int i = 0; i < order; i++)
                    samples[i] = br.ReadSInt64(bps);

                if (!DecodeResiduals(ref br, samples, order, blockSize)) return false;

                switch (order)
                {
                    case 0:
                        break;
                    case 1:
                        for (int i = 1; i < blockSize; i++) samples[i] += samples[i - 1];
                        break;
                    case 2:
                        for (int i = 2; i < blockSize; i++) samples[i] += 2L * samples[i - 1] - samples[i - 2];
                        break;
                    case 3:
                        for (int i = 3; i < blockSize; i++) samples[i] += 3L * samples[i - 1] - 3L * samples[i - 2] + samples[i - 3];
                        break;
                    case 4:
                        for (int i = 4; i < blockSize; i++) samples[i] += 4L * samples[i - 1] - 6L * samples[i - 2] + 4L * samples[i - 3] - samples[i - 4];
                        break;
                }
            }
            else if (subType >= 32) // LPC predictor (orders 1..32)
            {
                int order = (subType & 0x1F) + 1;
                if (order > blockSize) return false;

                for (int i = 0; i < order; i++)
                    samples[i] = br.ReadSInt64(bps);

                int qlpPrec = (int)br.ReadUInt(4) + 1;
                if (qlpPrec == 16) return false;
                int qlpShift = (int)br.ReadSInt64(5);
                if (qlpShift < 0 || br.Eof) return false;

                long[] coeffs = new long[order];
                for (int j = 0; j < order; j++)
                    coeffs[j] = br.ReadSInt64(qlpPrec);
                if (br.Eof) return false;

                if (!DecodeResiduals(ref br, samples, order, blockSize)) return false;

                for (int i = order; i < blockSize; i++)
                {
                    long sum = 0L;
                    for (int j = 0; j < order; j++)
                        sum += coeffs[j] * samples[i - j - 1];
                    samples[i] += sum >> qlpShift;
                }
            }
            else
            {
                return false;
            }

            if (wasted > 0)
            {
                for (int i = 0; i < blockSize; i++)
                    samples[i] <<= wasted;
            }

            return !br.Eof;
        }

        private static bool DecodeResiduals(ref FlacBitReader br, long[] samples, int predictorOrder, int blockSize)
        {
            int codingMethod = (int)br.ReadUInt(2);
            if (codingMethod > 1) return false;

            int partOrder = (int)br.ReadUInt(4);
            int numParts = 1 << partOrder;
            if (numParts > blockSize || (blockSize % numParts) != 0) return false;

            int partSize = blockSize >> partOrder;
            int paramBits = codingMethod == 0 ? 4 : 5;
            int escapeParam = (1 << paramBits) - 1;

            int sampleIdx = predictorOrder;
            for (int p = 0; p < numParts; p++)
            {
                int count = (p == 0) ? (partSize - predictorOrder) : partSize;
                if (count < 0 || sampleIdx + count > blockSize) return false;

                int riceParam = (int)br.ReadUInt(paramBits);
                if (br.Eof) return false;

                if (riceParam == escapeParam)
                {
                    int rawBits = (int)br.ReadUInt(5);
                    if (br.Eof || rawBits > 56) return false;
                    if (rawBits == 0)
                    {
                        for (int k = 0; k < count; k++) samples[sampleIdx++] = 0L;
                    }
                    else
                    {
                        for (int k = 0; k < count; k++)
                        {
                            samples[sampleIdx++] = br.ReadSInt64(rawBits);
                            if (br.Eof) return false;
                        }
                    }
                }
                else
                {
                    for (int k = 0; k < count; k++)
                    {
                        samples[sampleIdx++] = br.ReadRiceResidual(riceParam);
                        if (br.Eof) return false;
                    }
                }
            }

            return true;
        }
    }
}
