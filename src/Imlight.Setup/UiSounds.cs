using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Avalonia.Platform;

namespace Imlight.Setup;

internal enum UiSoundCategory {
    NavigationUi,
    StatusOps,
    WizardThemed,
    Typing,
}

internal enum UiSoundAssetStatus {
    Missing,
    Invalid,
    LocalUnverified,
    VerifiedCC0,
}

internal enum UiSoundCue {
    Confirm,
    Complete,
    Attention,
    Toggle,
    Navigate,
    HistoryBack,
    HistoryForward,
    SectionExpand,
    SectionCollapse,
    DialogOpen,
    DialogClose,
    SwitchOn,
    SwitchOff,
    SearchOpen,
    SearchClose,
    OperationStart,
    ServerReady,
    ServerStopped,
    Typing,
    Gear,
    SpellCard,
    TreasureCard,
    Spellbook,
    Inventory,
    QuestLog,
    Furniture,
    Furniture02,
    Furniture03,
    Furniture04,
    Crafting,
    Vendor,
    Badge,
    WorldMap,
    Pet,
    WorkspaceReveal,
    RareItemInspect,
    MapTransition,
}

internal sealed record UiSoundEvent(
    UiSoundCue Cue,
    UiSoundCategory Category,
    double PitchFactor,
    double EffectiveGain,
    UiSoundAssetStatus Status,
    bool Queued);

internal sealed record UiSoundCueInfo(
    UiSoundCue Cue,
    UiSoundCategory Category,
    string DisplayName,
    string FileName,
    int FreesoundId,
    string SourceTitle,
    string Creator,
    string SourceUrl,
    UiSoundAssetStatus Status,
    bool IsLoaded);

internal static class UiSounds {

    private const string SETTINGS_FILE = "ui-sound.json";
    private const string MANIFEST_FILE = "sound-manifest.json";
    private const int MAX_WAV_BYTES = 2 * 1024 * 1024;
    private const double MAX_WAV_DURATION_SECONDS = 4.0;
    private const int MAX_RESAMPLED_BYTES = 3 * 1024 * 1024;

    internal sealed record ManifestEntry(
        string Cue,
        string Category,
        string Filename,
        int FreesoundId,
        string Title,
        string Creator,
        string License,
        string Url,
        string? SourceFilename,
        string? SourceSha256,
        string? Sha256,
        string? Edits,
        bool Bundled);

    private sealed record WavMeta(
        int SampleRate,
        int Channels,
        int BitsPerSample,
        int DataOffset,
        int DataLength,
        double DurationSeconds);

    private sealed record LoadedCue(byte[] Raw, float[] NormalizedSamples, WavMeta Meta, UiSoundAssetStatus Status);

    private sealed record SoundSettings(
        bool Enabled = false,
        double Volume = 0.5,
        bool Muted = false,
        double PitchVariationPercent = 3.0,
        bool NavigationEnabled = true,
        double NavigationVolume = 0.8,
        bool StatusEnabled = true,
        double StatusVolume = 1.0,
        bool ThemedEnabled = true,
        double ThemedVolume = 0.85,
        bool TypingEnabled = false,
        double TypingVolume = 0.35,
        bool TabNavigationEnabled = true,
        double TabNavigationVolume = 0.45);

    private static readonly (UiSoundCue Cue, UiSoundCategory Category, string DisplayName, string FileName)[] s_catalog = [
        (UiSoundCue.Confirm, UiSoundCategory.StatusOps, "Confirm (Saved)", "confirm.wav"),
        (UiSoundCue.Complete, UiSoundCategory.StatusOps, "Install Complete", "complete.wav"),
        (UiSoundCue.Attention, UiSoundCategory.StatusOps, "Attention / Warning", "attention.wav"),
        (UiSoundCue.Toggle, UiSoundCategory.NavigationUi, "Toggle (Soft)", "toggle.wav"),
        (UiSoundCue.Navigate, UiSoundCategory.NavigationUi, "Navigate Page", "navigate.wav"),
        (UiSoundCue.HistoryBack, UiSoundCategory.NavigationUi, "History Back", "history_back.wav"),
        (UiSoundCue.HistoryForward, UiSoundCategory.NavigationUi, "History Forward", "history_forward.wav"),
        (UiSoundCue.SectionExpand, UiSoundCategory.NavigationUi, "Section Expand", "section_expand.wav"),
        (UiSoundCue.SectionCollapse, UiSoundCategory.NavigationUi, "Section Collapse", "section_collapse.wav"),
        (UiSoundCue.DialogOpen, UiSoundCategory.NavigationUi, "Dialog Open", "dialog_open.wav"),
        (UiSoundCue.DialogClose, UiSoundCategory.NavigationUi, "Dialog Close", "dialog_close.wav"),
        (UiSoundCue.SwitchOn, UiSoundCategory.NavigationUi, "Switch On", "switch_on.wav"),
        (UiSoundCue.SwitchOff, UiSoundCategory.NavigationUi, "Switch Off", "switch_off.wav"),
        (UiSoundCue.SearchOpen, UiSoundCategory.NavigationUi, "Search Open", "search_open.wav"),
        (UiSoundCue.SearchClose, UiSoundCategory.NavigationUi, "Search Close", "search_close.wav"),
        (UiSoundCue.OperationStart, UiSoundCategory.StatusOps, "Operation Start", "operation_start.wav"),
        (UiSoundCue.ServerReady, UiSoundCategory.StatusOps, "Server Ready", "server_ready.wav"),
        (UiSoundCue.ServerStopped, UiSoundCategory.StatusOps, "Server Stopped", "server_stopped.wav"),
        (UiSoundCue.Typing, UiSoundCategory.Typing, "Typing Key", "typing.wav"),
        (UiSoundCue.Gear, UiSoundCategory.WizardThemed, "Gear", "gear.wav"),
        (UiSoundCue.SpellCard, UiSoundCategory.WizardThemed, "Spell Card", "spell_card.wav"),
        (UiSoundCue.TreasureCard, UiSoundCategory.WizardThemed, "Treasure Card", "treasure_card.wav"),
        (UiSoundCue.Spellbook, UiSoundCategory.WizardThemed, "Spellbook", "spellbook.wav"),
        (UiSoundCue.Inventory, UiSoundCategory.WizardThemed, "Inventory", "inventory.wav"),
        (UiSoundCue.QuestLog, UiSoundCategory.WizardThemed, "Quest Log", "quest_log.wav"),
        (UiSoundCue.Furniture, UiSoundCategory.WizardThemed, "Furniture (Wood 1)", "furniture.wav"),
        (UiSoundCue.Furniture02, UiSoundCategory.WizardThemed, "Furniture (Wood 2)", "furniture_02.wav"),
        (UiSoundCue.Furniture03, UiSoundCategory.WizardThemed, "Furniture (Wood 3)", "furniture_03.wav"),
        (UiSoundCue.Furniture04, UiSoundCategory.WizardThemed, "Furniture (Wood 4)", "furniture_04.wav"),
        (UiSoundCue.Crafting, UiSoundCategory.WizardThemed, "Crafting", "crafting.wav"),
        (UiSoundCue.Vendor, UiSoundCategory.WizardThemed, "Vendor", "vendor.wav"),
        (UiSoundCue.Badge, UiSoundCategory.WizardThemed, "Badge", "badge.wav"),
        (UiSoundCue.WorldMap, UiSoundCategory.WizardThemed, "World Map", "world_map.wav"),
        (UiSoundCue.Pet, UiSoundCategory.WizardThemed, "Pet", "pet.wav"),
        (UiSoundCue.WorkspaceReveal, UiSoundCategory.NavigationUi, "Workspace Reveal", "workspace_reveal.wav"),
        (UiSoundCue.RareItemInspect, UiSoundCategory.WizardThemed, "Rare Item Inspect", "rare_item_inspect.wav"),
        (UiSoundCue.MapTransition, UiSoundCategory.WizardThemed, "Map Transition (Vibraphone)", "map_transition_vibraphone.wav"),
    ];

    private static readonly UiSoundCue[] s_furnitureVariants = [
        UiSoundCue.Furniture,
        UiSoundCue.Furniture02,
        UiSoundCue.Furniture03,
        UiSoundCue.Furniture04,
    ];

    private static readonly Dictionary<UiSoundCue, (UiSoundCategory Category, string DisplayName, string FileName)> s_catalogMap =
        s_catalog.ToDictionary(x => x.Cue, x => (x.Category, x.DisplayName, x.FileName));

    private static readonly object s_gate = new();
    private static readonly Dictionary<UiSoundCue, LoadedCue> s_cues = [];
    private static readonly Dictionary<UiSoundCue, UiSoundAssetStatus> s_statuses = [];
    private static readonly Dictionary<UiSoundCue, ManifestEntry> s_manifest = [];
    private static readonly Dictionary<UiSoundCue, long> s_lastCueMs = [];
    private static readonly Stopwatch s_clock = Stopwatch.StartNew();
    private static readonly PolyphonicAudioMixer s_mixer = new();
    private static readonly WaveOutAudioSink s_sink = new(s_mixer);

    private static bool s_enabled;
    private static bool s_muted;
    private static double s_volume = 0.5;
    private static double s_pitchVariationPercent = 3.0;
    private static bool s_tabNavigationEnabled = true;
    private static double s_tabNavigationVolume = 0.45;
    private static readonly Dictionary<UiSoundCategory, bool> s_categoryEnabled = new() {
        [UiSoundCategory.NavigationUi] = true,
        [UiSoundCategory.StatusOps] = true,
        [UiSoundCategory.WizardThemed] = true,
        [UiSoundCategory.Typing] = false,
    };
    private static readonly Dictionary<UiSoundCategory, double> s_categoryVolume = new() {
        [UiSoundCategory.NavigationUi] = 0.8,
        [UiSoundCategory.StatusOps] = 1.0,
        [UiSoundCategory.WizardThemed] = 0.85,
        [UiSoundCategory.Typing] = 0.35,
    };

    private static UiSoundCue? s_lastFurnitureVariant;
    private static Random s_pitchRng = Random.Shared;
    private static Random s_variantRng = Random.Shared;

    internal static bool SuppressPlaybackForTests { get; set; }
    internal static bool FeedMixerWhenSuppressedForTests { get; set; }
    internal static Func<long>? ClockMsForTests { get; set; }
    internal static Action<UiSoundEvent>? OnEventForTests { get; set; }
    internal static PolyphonicAudioMixer Mixer => s_mixer;
    internal static WaveOutAudioSink Sink => s_sink;

    internal static bool Enabled { get { lock (s_gate) return s_enabled; } }
    internal static bool Muted { get { lock (s_gate) return s_muted; } }
    internal static double Volume { get { lock (s_gate) return s_volume; } }
    internal static double PitchVariationPercent { get { lock (s_gate) return s_pitchVariationPercent; } }
    internal static bool TabNavigationEnabled { get { lock (s_gate) return s_tabNavigationEnabled; } }
    internal static double TabNavigationVolume { get { lock (s_gate) return s_tabNavigationVolume; } }
    internal static int TotalCueCount => s_catalog.Length;

    internal static bool HasAnyAssets {
        get { lock (s_gate) return s_cues.Count > 0; }
    }

    internal static int LoadedCueCount {
        get { lock (s_gate) return s_cues.Count; }
    }

    internal static int VerifiedCC0Count {
        get { lock (s_gate) return s_cues.Values.Count(c => c.Status == UiSoundAssetStatus.VerifiedCC0); }
    }

    internal static int LocalUnverifiedCount {
        get { lock (s_gate) return s_cues.Values.Count(c => c.Status == UiSoundAssetStatus.LocalUnverified); }
    }

    internal static bool IsCategoryEnabled(UiSoundCategory category) {
        lock (s_gate) return s_categoryEnabled.GetValueOrDefault(category, true);
    }

    internal static double GetCategoryVolume(UiSoundCategory category) {
        lock (s_gate) return s_categoryVolume.GetValueOrDefault(category, 1.0);
    }

    internal static UiSoundAssetStatus GetAssetStatus(UiSoundCue cue) {
        lock (s_gate) return s_statuses.GetValueOrDefault(cue, UiSoundAssetStatus.Missing);
    }

    internal static bool IsCueLoaded(UiSoundCue cue) {
        lock (s_gate) return s_cues.ContainsKey(cue);
    }

    internal static IReadOnlyList<UiSoundCueInfo> GetCatalogInfo() {
        lock (s_gate) {
            var list = new List<UiSoundCueInfo>(s_catalog.Length);
            foreach (var (cue, category, displayName, fileName) in s_catalog) {
                s_manifest.TryGetValue(cue, out var entry);
                var status = s_statuses.GetValueOrDefault(cue, UiSoundAssetStatus.Missing);
                list.Add(new UiSoundCueInfo(
                    cue,
                    category,
                    displayName,
                    fileName,
                    entry?.FreesoundId ?? 0,
                    entry?.Title ?? displayName,
                    entry?.Creator ?? "",
                    entry?.Url ?? "",
                    status,
                    s_cues.ContainsKey(cue)));
            }

            return list;
        }
    }

    internal static void SetRandomForTests(Random? pitchRng, Random? variantRng) {
        lock (s_gate) {
            s_pitchRng = pitchRng ?? Random.Shared;
            s_variantRng = variantRng ?? Random.Shared;
            s_lastFurnitureVariant = null;
        }
    }

    internal static void ResetCooldownsForTests() {
        lock (s_gate) {
            s_lastCueMs.Clear();
            s_mixer.ClearAllImmediate();
            s_mixer.ResetStatsForTests();
        }
    }

    internal static bool HasPendingForTests => s_mixer.HasActiveAudio;

    internal static void Load(string installFolder) {
        lock (s_gate) {
            s_enabled = false;
            s_muted = false;
            s_volume = 0.5;
            s_pitchVariationPercent = 3.0;
            s_tabNavigationEnabled = true;
            s_tabNavigationVolume = 0.45;
            s_categoryEnabled[UiSoundCategory.NavigationUi] = true;
            s_categoryEnabled[UiSoundCategory.StatusOps] = true;
            s_categoryEnabled[UiSoundCategory.WizardThemed] = true;
            s_categoryEnabled[UiSoundCategory.Typing] = false;
            s_categoryVolume[UiSoundCategory.NavigationUi] = 0.8;
            s_categoryVolume[UiSoundCategory.StatusOps] = 1.0;
            s_categoryVolume[UiSoundCategory.WizardThemed] = 0.85;
            s_categoryVolume[UiSoundCategory.Typing] = 0.35;
            s_lastCueMs.Clear();
            s_mixer.ClearAllImmediate();
            s_lastFurnitureVariant = null;

            try {
                var path = Path.Combine(installFolder, SETTINGS_FILE);
                if (File.Exists(path)) {
                    var loaded = JsonSerializer.Deserialize<SoundSettings>(File.ReadAllText(path));
                    if (loaded is not null) {
                        s_enabled = loaded.Enabled;
                        s_muted = loaded.Muted;
                        s_volume = Math.Clamp(loaded.Volume, 0.0, 1.0);
                        s_pitchVariationPercent = Math.Clamp(loaded.PitchVariationPercent, 0.0, 6.0);
                        s_tabNavigationEnabled = loaded.TabNavigationEnabled;
                        s_tabNavigationVolume = Math.Clamp(loaded.TabNavigationVolume, 0.0, 1.0);
                        s_categoryEnabled[UiSoundCategory.NavigationUi] = loaded.NavigationEnabled;
                        s_categoryEnabled[UiSoundCategory.StatusOps] = loaded.StatusEnabled;
                        s_categoryEnabled[UiSoundCategory.WizardThemed] = loaded.ThemedEnabled;
                        s_categoryEnabled[UiSoundCategory.Typing] = loaded.TypingEnabled;
                        s_categoryVolume[UiSoundCategory.NavigationUi] = Math.Clamp(loaded.NavigationVolume, 0.0, 1.0);
                        s_categoryVolume[UiSoundCategory.StatusOps] = Math.Clamp(loaded.StatusVolume, 0.0, 1.0);
                        s_categoryVolume[UiSoundCategory.WizardThemed] = Math.Clamp(loaded.ThemedVolume, 0.0, 1.0);
                        s_categoryVolume[UiSoundCategory.Typing] = Math.Clamp(loaded.TypingVolume, 0.0, 1.0);
                    }
                }
            }
            catch (Exception) {
            }

            LoadAssetsLocked(installFolder);
        }
    }

    internal static void Reload(string installFolder) {
        lock (s_gate) {
            s_sink.FlushImmediate();
            LoadAssetsLocked(installFolder);
        }
    }

    internal static void Shutdown() {
        lock (s_gate) {
            s_lastCueMs.Clear();
        }

        s_sink.FlushImmediate();
    }

    internal static void Save(string installFolder) {
        SoundSettings snapshot;
        lock (s_gate) {
            snapshot = new SoundSettings(
                s_enabled,
                s_volume,
                s_muted,
                s_pitchVariationPercent,
                s_categoryEnabled[UiSoundCategory.NavigationUi],
                s_categoryVolume[UiSoundCategory.NavigationUi],
                s_categoryEnabled[UiSoundCategory.StatusOps],
                s_categoryVolume[UiSoundCategory.StatusOps],
                s_categoryEnabled[UiSoundCategory.WizardThemed],
                s_categoryVolume[UiSoundCategory.WizardThemed],
                s_categoryEnabled[UiSoundCategory.Typing],
                s_categoryVolume[UiSoundCategory.Typing],
                s_tabNavigationEnabled,
                s_tabNavigationVolume);
        }

        try {
            File.WriteAllText(Path.Combine(installFolder, SETTINGS_FILE), JsonSerializer.Serialize(snapshot));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }
    }

    internal static void SetEnabled(bool enabled) {
        lock (s_gate) {
            s_enabled = enabled;
        }

        if (!enabled) {
            s_sink.FlushImmediate();
        }
    }

    internal static void SetMuted(bool muted) {
        lock (s_gate) {
            s_muted = muted;
        }

        if (muted) {
            s_sink.FlushImmediate();
        }
    }

    internal static void SetVolume(double volume) {
        var clamped = Math.Clamp(volume, 0.0, 1.0);
        lock (s_gate) {
            s_volume = clamped;
        }

        if (clamped <= 0.001) {
            s_sink.FlushImmediate();
        }
    }

    internal static void SetPitchVariationPercent(double percent) {
        lock (s_gate) {
            s_pitchVariationPercent = Math.Clamp(percent, 0.0, 6.0);
        }
    }

    internal static void SetTabNavigationEnabled(bool enabled) {
        lock (s_gate) {
            s_tabNavigationEnabled = enabled;
        }
    }

    internal static void SetTabNavigationVolume(double volume) {
        lock (s_gate) {
            s_tabNavigationVolume = Math.Clamp(volume, 0.0, 1.0);
        }
    }

    internal static void SetCategoryEnabled(UiSoundCategory category, bool enabled) {
        lock (s_gate) {
            s_categoryEnabled[category] = enabled;
        }

        if (!enabled) {
            s_mixer.FadeOutCategory(category, 10.0);
        }
    }

    internal static void SetCategoryVolume(UiSoundCategory category, double volume) {
        var clamped = Math.Clamp(volume, 0.0, 1.0);
        lock (s_gate) {
            s_categoryVolume[category] = clamped;
        }

        if (clamped <= 0.001) {
            s_mixer.FadeOutCategory(category, 10.0);
        }
    }

    internal static UiSoundCue? SelectFurnitureVariant() {
        lock (s_gate) {
            return SelectFurnitureVariantLocked();
        }
    }

    private static UiSoundCue? SelectFurnitureVariantLocked() {
        var available = s_furnitureVariants.Where(s_cues.ContainsKey).ToList();
        if (available.Count == 0) {
            return null;
        }

        if (available.Count == 1) {
            s_lastFurnitureVariant = available[0];
            return available[0];
        }

        var pool = s_lastFurnitureVariant is { } last
            ? available.Where(c => c != last).ToList()
            : available;
        if (pool.Count == 0) {
            pool = available;
        }

        var chosen = pool[s_variantRng.Next(pool.Count)];
        s_lastFurnitureVariant = chosen;
        return chosen;
    }

    internal static void PlayFurniture(bool preview = false, bool randomizePitch = true) {
        UiSoundCue? chosen;
        lock (s_gate) {
            chosen = SelectFurnitureVariantLocked();
        }

        if (chosen is { } cue) {
            if (preview) {
                Preview(cue, randomizePitch);
            }
            else {
                Play(cue);
            }
        }
    }

    internal static void Play(UiSoundCue cue) => Enqueue(cue, isPreview: false, allowPitchRandomization: true, gainMultiplier: 1.0);

    internal static void PlayTabNavigation() {
        double tabVol;
        lock (s_gate) {
            if (!s_tabNavigationEnabled || s_tabNavigationVolume <= 0.001) {
                return;
            }

            tabVol = s_tabNavigationVolume;
        }

        Enqueue(UiSoundCue.Navigate, isPreview: false, allowPitchRandomization: true, gainMultiplier: tabVol);
    }

    internal static void Preview(UiSoundCue cue, bool randomizePitch) => Enqueue(cue, isPreview: true, allowPitchRandomization: randomizePitch, gainMultiplier: 1.0);

    private static int PriorityOf(UiSoundCue cue) => cue switch {
        UiSoundCue.Complete or UiSoundCue.Attention or UiSoundCue.ServerReady or UiSoundCue.ServerStopped or UiSoundCue.Confirm => 3,
        UiSoundCue.Typing or UiSoundCue.Navigate or UiSoundCue.Toggle => 1,
        _ => 2,
    };

    private static long SameCueCooldownMs(UiSoundCue cue) => cue switch {
        UiSoundCue.Typing => 70,
        UiSoundCue.Navigate or UiSoundCue.WorkspaceReveal => 160,
        UiSoundCue.SwitchOn or UiSoundCue.SwitchOff or UiSoundCue.Toggle => 45,
        _ => 65,
    };

    private static double SamplePitchFactorLocked(bool allowPitchRandomization) {
        if (!allowPitchRandomization || s_pitchVariationPercent <= 0.001) {
            return 1.0;
        }

        var fraction = Math.Clamp(s_pitchVariationPercent, 0.0, 6.0) / 100.0;
        var offset = (s_pitchRng.NextDouble() * 2.0 - 1.0) * fraction;
        return 1.0 + offset;
    }

    private static void Enqueue(UiSoundCue cue, bool isPreview, bool allowPitchRandomization, double gainMultiplier) {
        UiSoundEvent? telemetry = null;
        var shouldWakeSink = false;
        lock (s_gate) {
            if (!s_catalogMap.TryGetValue(cue, out var meta)) {
                return;
            }

            if (!s_enabled || s_muted || s_volume <= 0.001 || (!SuppressPlaybackForTests && s_sink.IsQuarantined)) {
                return;
            }

            if (!isPreview && !s_categoryEnabled.GetValueOrDefault(meta.Category, true)) {
                return;
            }

            var catVol = isPreview ? Math.Max(0.25, s_categoryVolume.GetValueOrDefault(meta.Category, 1.0)) : s_categoryVolume.GetValueOrDefault(meta.Category, 1.0);
            var effectiveGain = Math.Clamp(s_volume * catVol * gainMultiplier, 0.0, 1.0);
            if (effectiveGain <= 0.001) {
                return;
            }

            if (!s_cues.TryGetValue(cue, out var loaded)) {
                return;
            }

            var priority = isPreview ? 3 : PriorityOf(cue);
            var now = ClockMsForTests is { } clock ? clock() : s_clock.ElapsedMilliseconds;
            if (!isPreview) {
                var cooldown = SameCueCooldownMs(cue);
                if (s_lastCueMs.TryGetValue(cue, out var lastMs) && now - lastMs < cooldown) {
                    return;
                }

                s_lastCueMs[cue] = now;
            }

            var pitchFactor = SamplePitchFactorLocked(allowPitchRandomization);
            var playHardware = !SuppressPlaybackForTests && OperatingSystem.IsWindows();
            var feedMixer = playHardware || FeedMixerWhenSuppressedForTests;
            var accepted = !feedMixer || s_mixer.Trigger(
                cue,
                meta.Category,
                priority,
                loaded.NormalizedSamples,
                loaded.Meta.SampleRate,
                loaded.Meta.Channels,
                effectiveGain,
                pitchFactor);

            if (playHardware && accepted) {
                shouldWakeSink = true;
            }

            telemetry = new UiSoundEvent(cue, meta.Category, pitchFactor, effectiveGain, loaded.Status, accepted && feedMixer);
        }

        if (shouldWakeSink) {
            s_sink.NotifyAudioActive();
        }

        if (telemetry is not null) {
            OnEventForTests?.Invoke(telemetry);
        }
    }

    private static void LoadAssetsLocked(string installFolder) {
        s_cues.Clear();
        s_statuses.Clear();
        s_manifest.Clear();

        var assemblyName = typeof(UiSounds).Assembly.GetName().Name ?? "ImlightManager";
        LoadManifestLocked(assemblyName, installFolder);

        foreach (var (cue, _, _, fileName) in s_catalog) {
            byte[]? raw = null;
            try {
                var diskPath = Path.Combine(installFolder, "Sounds", fileName);
                if (File.Exists(diskPath)) {
                    var info = new FileInfo(diskPath);
                    if (info.Length <= MAX_WAV_BYTES) {
                        raw = File.ReadAllBytes(diskPath);
                    }
                    else {
                        s_statuses[cue] = UiSoundAssetStatus.Invalid;
                        continue;
                    }
                }
                else {
                    var uri = new Uri($"avares://{assemblyName}/Assets/Sounds/{fileName}");
                    if (AssetLoader.Exists(uri)) {
                        using var stream = AssetLoader.Open(uri);
                        using var ms = new MemoryStream();
                        stream.CopyTo(ms);
                        if (ms.Length <= MAX_WAV_BYTES) {
                            raw = ms.ToArray();
                        }
                    }
                }
            }
            catch (Exception) {
                raw = null;
            }

            if (raw is null) {
                s_statuses[cue] = UiSoundAssetStatus.Missing;
                continue;
            }

            if (!TryParsePcm16Wav(raw, out var wavMeta)) {
                s_statuses[cue] = UiSoundAssetStatus.Invalid;
                continue;
            }

            var hash = ComputeSha256Hex(raw);
            var verified = s_manifest.TryGetValue(cue, out var entry)
                && !string.IsNullOrWhiteSpace(entry.Sha256)
                && string.Equals(entry.Sha256, hash, StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.License, "CC0-1.0", StringComparison.OrdinalIgnoreCase);

            var status = verified ? UiSoundAssetStatus.VerifiedCC0 : UiSoundAssetStatus.LocalUnverified;
            s_statuses[cue] = status;
            var normalized = PolyphonicAudioMixer.DecodePcm16Normalized(raw, wavMeta.DataOffset, wavMeta.DataLength, wavMeta.Channels);
            s_cues[cue] = new LoadedCue(raw, normalized, wavMeta, status);
        }
    }

    private static void LoadManifestLocked(string assemblyName, string installFolder) {
        var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        void Merge(string json) {
            var entries = JsonSerializer.Deserialize<List<ManifestEntry>>(json, jsonOptions);
            if (entries is null) {
                return;
            }

            foreach (var entry in entries) {
                if (Enum.TryParse<UiSoundCue>(entry.Cue, ignoreCase: true, out var cue)) {
                    s_manifest[cue] = entry;
                }
            }
        }

        try {
            var uri = new Uri($"avares://{assemblyName}/Assets/Sounds/{MANIFEST_FILE}");
            if (AssetLoader.Exists(uri)) {
                using var stream = AssetLoader.Open(uri);
                using var reader = new StreamReader(stream);
                Merge(reader.ReadToEnd());
            }
        }
        catch (Exception) {
        }

        try {
            var diskManifest = Path.Combine(installFolder, "Sounds", MANIFEST_FILE);
            if (File.Exists(diskManifest)) {
                Merge(File.ReadAllText(diskManifest));
            }
        }
        catch (Exception) {
        }
    }

    internal static string ComputeSha256Hex(byte[] data) {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static bool IsValidPcm16Wav(byte[] wav) => TryParsePcm16Wav(wav, out _);

    private static bool TryParsePcm16Wav(byte[] wav, out WavMeta meta) {
        meta = default!;
        if (wav.Length < 44 || wav.Length > MAX_WAV_BYTES) {
            return false;
        }

        if (wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F'
            || wav[8] != 'W' || wav[9] != 'A' || wav[10] != 'V' || wav[11] != 'E') {
            return false;
        }

        var pos = 12;
        var hasFmt = false;
        var hasData = false;
        var sampleRate = 0;
        var channels = 0;
        var bitsPerSample = 0;
        var dataOffset = 0;
        var dataLength = 0;

        while (pos + 8 <= wav.Length) {
            var chunkSize = BitConverter.ToInt32(wav, pos + 4);
            if (chunkSize < 0 || pos + 8 + chunkSize > wav.Length) {
                return false;
            }

            if (wav[pos] == 'f' && wav[pos + 1] == 'm' && wav[pos + 2] == 't' && wav[pos + 3] == ' ' && chunkSize >= 16) {
                var audioFormat = BitConverter.ToUInt16(wav, pos + 8);
                channels = BitConverter.ToUInt16(wav, pos + 10);
                sampleRate = BitConverter.ToInt32(wav, pos + 12);
                bitsPerSample = BitConverter.ToUInt16(wav, pos + 22);
                hasFmt = audioFormat == 1
                    && bitsPerSample == 16
                    && channels is 1 or 2
                    && sampleRate is >= 8000 and <= 96000;
            }
            else if (wav[pos] == 'd' && wav[pos + 1] == 'a' && wav[pos + 2] == 't' && wav[pos + 3] == 'a' && chunkSize >= 2) {
                dataOffset = pos + 8;
                dataLength = chunkSize;
                hasData = true;
            }

            pos += 8 + chunkSize + (chunkSize & 1);
        }

        if (!hasFmt || !hasData) {
            return false;
        }

        var blockAlign = channels * 2;
        if (dataLength < blockAlign || (dataLength % blockAlign) != 0) {
            return false;
        }

        var frames = dataLength / blockAlign;
        var duration = frames / (double)sampleRate;
        if (duration <= 0 || duration > MAX_WAV_DURATION_SECONDS) {
            return false;
        }

        meta = new WavMeta(sampleRate, channels, bitsPerSample, dataOffset, dataLength, duration);
        return true;
    }

    internal static byte[] ScalePcm16Wav(byte[] wav, double volume) => PreparePcm16Wav(wav, volume, 1.0);

    internal static byte[] PreparePcm16Wav(byte[] wav, double volume, double pitchFactor) {
        if (!TryParsePcm16Wav(wav, out var meta)) {
            return [];
        }

        var gain = Math.Clamp(volume, 0.0, 1.0);
        var rate = Math.Clamp(pitchFactor, 0.85, 1.15);
        var noPitchChange = Math.Abs(rate - 1.0) < 1e-6;

        if (noPitchChange) {
            var copy = (byte[])wav.Clone();
            if (gain >= 0.999) {
                return copy;
            }

            var end = meta.DataOffset + meta.DataLength - 1;
            for (var i = meta.DataOffset; i < end; i += 2) {
                var sample = (short)(copy[i] | (copy[i + 1] << 8));
                var scaled = (short)Math.Clamp((int)Math.Round(sample * gain), short.MinValue, short.MaxValue);
                copy[i] = (byte)(scaled & 0xFF);
                copy[i + 1] = (byte)((scaled >> 8) & 0xFF);
            }

            return copy;
        }

        var channels = meta.Channels;
        var inFrames = meta.DataLength / (channels * 2);
        var outFrames = Math.Max(1, (int)Math.Round(inFrames / rate));
        var outDataBytes = outFrames * channels * 2;
        if (44 + outDataBytes > MAX_RESAMPLED_BYTES) {
            outFrames = (MAX_RESAMPLED_BYTES - 44) / (channels * 2);
            outDataBytes = outFrames * channels * 2;
        }

        var src = new double[inFrames * channels];
        var p = meta.DataOffset;
        for (var i = 0; i < src.Length; i++) {
            var sample = (short)(wav[p] | (wav[p + 1] << 8));
            src[i] = sample / 32768.0;
            p += 2;
        }

        if (rate > 1.0) {
            var cutoff = 0.44 * meta.SampleRate / rate;
            var rc = 1.0 / (2.0 * Math.PI * cutoff);
            var dt = 1.0 / meta.SampleRate;
            var alpha = dt / (rc + dt);
            for (var ch = 0; ch < channels; ch++) {
                var y = src[ch];
                for (var f = 1; f < inFrames; f++) {
                    var idx = f * channels + ch;
                    y += alpha * (src[idx] - y);
                    src[idx] = y;
                }

                y = src[(inFrames - 1) * channels + ch];
                for (var f = inFrames - 2; f >= 0; f--) {
                    var idx = f * channels + ch;
                    y += alpha * (src[idx] - y);
                    src[idx] = y;
                }
            }
        }

        var resampled = new double[outFrames * channels];
        var peak = 0.0;
        for (var f = 0; f < outFrames; f++) {
            var srcPos = f * rate;
            var i1 = (int)Math.Floor(srcPos);
            var t = srcPos - i1;
            var i0 = Math.Max(0, i1 - 1);
            var i1c = Math.Min(inFrames - 1, i1);
            var i2 = Math.Min(inFrames - 1, i1 + 1);
            var i3 = Math.Min(inFrames - 1, i1 + 2);
            var t2 = t * t;
            var t3 = t2 * t;

            for (var ch = 0; ch < channels; ch++) {
                var y0 = src[i0 * channels + ch];
                var y1 = src[i1c * channels + ch];
                var y2 = src[i2 * channels + ch];
                var y3 = src[i3 * channels + ch];
                var v = 0.5 * (
                    (2.0 * y1)
                    + (-y0 + y2) * t
                    + (2.0 * y0 - 5.0 * y1 + 4.0 * y2 - y3) * t2
                    + (-y0 + 3.0 * y1 - 3.0 * y2 + y3) * t3);
                v *= gain;
                var abs = Math.Abs(v);
                if (abs > peak) {
                    peak = abs;
                }

                resampled[f * channels + ch] = v;
            }
        }

        var headroomScale = peak > 0.98 ? 0.98 / peak : 1.0;
        var output = new byte[44 + outDataBytes];
        output[0] = (byte)'R';
        output[1] = (byte)'I';
        output[2] = (byte)'F';
        output[3] = (byte)'F';
        BitConverter.TryWriteBytes(output.AsSpan(4, 4), 36 + outDataBytes);
        output[8] = (byte)'W';
        output[9] = (byte)'A';
        output[10] = (byte)'V';
        output[11] = (byte)'E';
        output[12] = (byte)'f';
        output[13] = (byte)'m';
        output[14] = (byte)'t';
        output[15] = (byte)' ';
        BitConverter.TryWriteBytes(output.AsSpan(16, 4), 16);
        BitConverter.TryWriteBytes(output.AsSpan(20, 2), (ushort)1);
        BitConverter.TryWriteBytes(output.AsSpan(22, 2), (ushort)channels);
        BitConverter.TryWriteBytes(output.AsSpan(24, 4), meta.SampleRate);
        BitConverter.TryWriteBytes(output.AsSpan(28, 4), meta.SampleRate * channels * 2);
        BitConverter.TryWriteBytes(output.AsSpan(32, 2), (ushort)(channels * 2));
        BitConverter.TryWriteBytes(output.AsSpan(34, 2), (ushort)16);
        output[36] = (byte)'d';
        output[37] = (byte)'a';
        output[38] = (byte)'t';
        output[39] = (byte)'a';
        BitConverter.TryWriteBytes(output.AsSpan(40, 4), outDataBytes);

        var outPos = 44;
        for (var i = 0; i < resampled.Length; i++) {
            var sample = (short)Math.Clamp((int)Math.Round(resampled[i] * headroomScale * 32767.0), short.MinValue, short.MaxValue);
            output[outPos++] = (byte)(sample & 0xFF);
            output[outPos++] = (byte)((sample >> 8) & 0xFF);
        }

        return output;
    }

}
