using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

using Dalamud.Interface.ImGuiNotification;

using MidiBard.Control.MidiControl;
using MidiBard.Ipc;

using Newtonsoft.Json;

namespace MidiBard.Managers;

[AutoConstruct]
internal partial class MidiFileConfigManager
{
    private readonly Configuration _config;
    private readonly PlaybackSession _playbackSession;
    private readonly IpcProvider _ipcProvider;
    public TrackAssignSource TrackAssignSource = TrackAssignSource.None;
    public DefaultPerformer defaultPerformer { get; set; }
    public string DefaultPerformerFileName = "MidiBardDefaultPerformer.json";
    private readonly JsonSerializerSettings JsonSerializerSettings = new()
    {
        //TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple,
        //TypeNameHandling = TypeNameHandling.Objects
    };

    [AutoPostConstruct]
    private void Initialize()
    {
        LoadDefaultPerformer();
    }

    public void Save(MidiFileConfig config, string path)
    {
        TrackAssignSource = TrackAssignSource.JsonFile;
        var fullName = GetMidiConfigFileInfo(path).FullName;

        // remove 0 elements in AssignedCids added by GetFirstCidInParty before save to file
        foreach (var track in config.Tracks)
        {
            track.AssignedCids = track.AssignedCids.Where(cid => cid > 0).ToList();
        }

        JsonFile.Save(fullName, config, JsonSerializerSettings);
    }

    public FileInfo GetMidiConfigFileInfo(string songPath)
    {
        var configFileInfo = new FileInfo(Path.ChangeExtension(songPath, ".json"));
        return configFileInfo;
    }

    public MidiFileConfig? GetMidiConfigFromFile(string songPath)
    {
        // BML stream midi
        if (songPath == null)
            return null;

        var configFile = GetMidiConfigFileInfo(songPath);
        if (!configFile.Exists) return null;

        JsonFile.TryLoad<MidiFileConfig>(configFile.FullName, out var config, JsonSerializerSettings);
        return config;
    }

    public MidiFileConfig GetMidiConfigFromTrack(IEnumerable<TrackInfo> trackInfos)
    {
        return new MidiFileConfig()
        {
            Tracks = trackInfos.Select(i => new DbTrack
            {
                Index = i.Index,
                Name = i.TrackName,
                Instrument = i.InstrumentIdFromTrackName((ushort)_config.DefaultInstrumentId, _config.ForceDefaultInstrument) ?? 0,
                Transpose = i.TransposeFromTrackName,
            }).ToList(),
            AdaptNotes = _config.AdaptNotesOOR,
            ToneMode = _config.GuitarToneMode,
            Speed = 1,
        };
    }

    public void SetDefaultPerformerFolder(string path)
    {
        _config.defaultPerformerFolder = path;
        LoadDefaultPerformer();
    }

    public void ResetDefaultPerformer()
    {
        DalamudApi.PluginLog.Debug("Reseting Default Performer...");
        defaultPerformer = new DefaultPerformer();

        var folder = EnsureValidFolder(ref _config.defaultPerformerFolder);
        var defaultPerformerFilePath = Path.Combine(folder, DefaultPerformerFileName);

        if (!File.Exists(defaultPerformerFilePath))
        {
            defaultPerformerFilePath = FallbackToDefaultFolder();
        }

        var defaultPerformerFileInfo = new FileInfo(defaultPerformerFilePath);
        JsonFile.Save(defaultPerformerFileInfo.FullName, defaultPerformer);
        DalamudApi.PluginLog.Debug($"{defaultPerformerFileInfo.FullName} Saved");
        DalamudApi.ShowNotification($"Default performer reseted", NotificationType.Info, 5000);
    }

    public DefaultPerformer LoadDefaultPerformer()
    {
        DalamudApi.PluginLog.Debug("Loading Default Performer...");

        var folder = EnsureValidFolder(ref _config.defaultPerformerFolder);
        var path = Path.Combine(folder, DefaultPerformerFileName);

        if (!File.Exists(path))
        {
            DalamudApi.PluginLog.Warning($"Default Performer not found at {path}, creating...");
            if (!SaveDefaultPerformer())
            {
                path = FallbackToDefaultFolder();
            }
        }

        try
        {
            defaultPerformer = JsonFile.Load<DefaultPerformer>(path, JsonSerializerSettings);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error($"Failed to load Default Performer: {e}");
        }

        return defaultPerformer;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.AggressiveInlining)]
    public MidiFileConfig LoadDefaultPerformer(MidiFileConfig midiFileConfig, ref ulong[] Cids)
    {
        DalamudApi.PluginLog.Debug("Loading Default Performer from MidiFileConfig...");
        TrackAssignSource = TrackAssignSource.DefaultPerformer;
        var trackMapping = defaultPerformer?.TrackMappingDict ?? new();
        Cids = new ulong[100];

        foreach (var cid in PartyWatcher.PartyMemberCIDs)
        {
            if (cid > 0 && trackMapping.TryGetValue(cid, out var trackIndices))
            {
                foreach (var trackIdx in trackIndices)
                    Cids[trackIdx] = cid;
            }
        }

        for (int i = 0; i < midiFileConfig.Tracks.Count; i++)
        {
            try
            {
                var track = midiFileConfig.Tracks[i];
                if (MidiFileConfig.GetFirstCidInParty(track, _config.EnsembleMemberConfigs) <= 0 && Cids[i] > 0)
                {
                    if (!track.AssignedCids.Contains(Cids[i]))
                        track.AssignedCids.Insert(0, Cids[i]);
                }
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Warning($"Track {i}: {e.Message}");
            }
        }

        return midiFileConfig;
    }

    public MidiFileConfig BuildMidiConfigFromRules(MidiFileConfig midiFileConfig, ref ulong[] Cids)
    {
        TrackAssignSource = TrackAssignSource.Rules;
        Cids = new ulong[100];

        var config = _config.TrackAssignment;
        var members = _config.EnsembleMemberConfigs;
        var tracks = midiFileConfig.Tracks;

        DalamudApi.PluginLog.Debug(
            $"[TA] BuildMidiConfigFromRules: {tracks.Count} tracks, {members.Count} members, " +
            $"{config.CaptureRules?.Count ?? 0} capture rules, " +
            $"maxPerformers={config.MaxPerformers}, sequential={config.AssignUnmatchedTracksSequentially}");

        var trackSlots = new int[tracks.Count];
        Array.Fill(trackSlots, -1);

        ApplyMemberRules(tracks, members, config, trackSlots);
        ApplyCaptureAndSequentialRules(tracks, members, config, trackSlots);
        ApplyCids(tracks, members, config, trackSlots, Cids);

        DalamudApi.PluginLog.Debug("[TA] BuildMidiConfigFromRules complete.");
        return midiFileConfig;
    }

    // Phase 1: assign tracks to specific members via per-member regex rules.
    private static void ApplyMemberRules(
        List<DbTrack> tracks,
        List<EnsembleMemberConfig> members,
        TrackAssignmentConfig config,
        int[] trackSlots)
    {
        DalamudApi.PluginLog.Debug("[TA] === Phase 1: per-member rules ===");
        for (int ti = 0; ti < tracks.Count; ti++)
            trackSlots[ti] = FindMemberRuleSlot(tracks[ti].Name ?? string.Empty, ti, members, config.MaxPerformers);
    }

    // Returns the index of the first member whose rules match trackName, or -1 if none match.
    private static int FindMemberRuleSlot(string trackName, int ti, List<EnsembleMemberConfig> members, int maxPerformers)
    {
        for (int mi = 0; mi < members.Count && mi < maxPerformers; mi++)
        {
            var member = members[mi];
            if (!member.TrackAssignmentEnabled || member.TrackRules == null) continue;

            foreach (var rule in member.TrackRules)
            {
                if (!rule.Enabled || string.IsNullOrEmpty(rule.Pattern)) continue;

                Regex regex;
                try { regex = new Regex(rule.Pattern, rule.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None); }
                catch (Exception ex)
                {
                    DalamudApi.PluginLog.Debug($"[TA]   Track {ti:00} '{trackName}' - member [{mi}] '{member.Name}' rule '{rule.Pattern}' invalid regex: {ex.Message}");
                    continue;
                }

                if (!regex.IsMatch(trackName)) continue;

                var label = string.IsNullOrWhiteSpace(rule.Label) ? rule.Pattern : rule.Label;
                DalamudApi.PluginLog.Debug($"[TA]   Track {ti:00} '{trackName}' -> member [{mi}] '{member.Name}' via rule '{label}'");
                return mi;
            }
        }

        return -1;
    }

    // Phase 2+3: capture rules and sequential fill share one slot counter so slots
    // are allocated in track order, preventing collisions between the two strategies.
    private static void ApplyCaptureAndSequentialRules(
    List<DbTrack> tracks,
    List<EnsembleMemberConfig> members,
    TrackAssignmentConfig config,
    int[] trackSlots)
    {
        DalamudApi.PluginLog.Debug("[TA] === Phase 2+3: capture rules + sequential fill ===");

        var slotByKey = new Dictionary<(int ruleIdx, string key), int>();
        var closedKeys = new HashSet<(int ruleIdx, string key)>(); // grupos fechados
        int nextSlot = 0;
        int lastMatchedRuleIdx = -1;
        string lastMatchedKey = null;

        for (int ti = 0; ti < tracks.Count; ti++)
        {
            if (trackSlots[ti] >= 0) continue;

            var trackName = tracks[ti].Name ?? string.Empty;

            if (TryMatchCaptureRule(
                    trackName, ti, config.CaptureRules, config.MaxPerformers,
                    config.StopAssignmentAfterMaxPerformers,
                    slotByKey, closedKeys,
                    ref nextSlot,
                    ref lastMatchedRuleIdx, ref lastMatchedKey,
                    out int captureSlot))
            {
                if (captureSlot >= 0) trackSlots[ti] = captureSlot;
            }
            else
            {
                // Track did not match any rules - close the active group
                if (lastMatchedKey != null)
                {
                    var closingKey = (lastMatchedRuleIdx, lastMatchedKey);
                    if (!closedKeys.Contains(closingKey))
                    {
                        DalamudApi.PluginLog.Debug(
                            $"[TA]   Track {ti:00} '{trackName}' - no capture match, " +
                            $"closing group key='{lastMatchedKey}' from rule [{lastMatchedRuleIdx}]");
                        closedKeys.Add(closingKey);
                    }
                    lastMatchedKey = null;
                    lastMatchedRuleIdx = -1;
                }

                if (config.AssignUnmatchedTracksSequentially)
                {
                    if (nextSlot >= config.MaxPerformers || nextSlot >= members.Count)
                    {
                        DalamudApi.PluginLog.Debug(
                            $"[TA]   Track {ti:00} '{trackName}' - sequential skipped: limit reached");
                        continue;
                    }

                    DalamudApi.PluginLog.Debug(
                        $"[TA]   Track {ti:00} '{trackName}' -> sequential slot {nextSlot}");
                    trackSlots[ti] = nextSlot++;
                }
                else
                {
                    DalamudApi.PluginLog.Debug(
                        $"[TA]   Track {ti:00} '{trackName}' - no capture match, sequential disabled");
                }
            }
        }
    }

    // Returns true if any capture rule matched (even if skipped due to MaxPerformers).
    // slotIdx is the allocated slot, or -1 if matched but MaxPerformers was reached.
    private static bool TryMatchCaptureRule(
    string trackName, int ti,
    List<TrackAssignmentRule>? captureRules,
    int maxPerformers,
    bool stopAfterMax,
    Dictionary<(int, string), int> slotByKey,
    HashSet<(int, string)> closedKeys,
    ref int nextSlot,
    ref int lastMatchedRuleIdx,
    ref string lastMatchedKey,
    out int slotIdx)
    {
        slotIdx = -1;
        if (captureRules == null || captureRules.Count == 0) return false;

        for (int ri = 0; ri < captureRules.Count; ri++)
        {
            var rule = captureRules[ri];
            if (!rule.Enabled || string.IsNullOrEmpty(rule.Pattern)) continue;

            Regex regex;
            try { regex = new Regex(rule.Pattern, rule.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None); }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Debug(
                    $"[TA]   Track {ti:00} '{trackName}' - capture rule [{ri}] '{rule.Pattern}' " +
                    $"invalid regex: {ex.Message}");
                continue;
            }

            var m = regex.Match(trackName);
            if (!m.Success) continue;

            var ruleLabel = string.IsNullOrWhiteSpace(rule.Label) ? rule.Pattern : rule.Label;

            // close active group is rule or key changed
            string currentKey = (m.Groups.Count > 1 && m.Groups[1].Success ? m.Groups[1].Value : m.Value)
                                .ToLowerInvariant();

            if (lastMatchedKey != null &&
                (lastMatchedRuleIdx != ri || lastMatchedKey != currentKey))
            {
                var oldKey = (lastMatchedRuleIdx, lastMatchedKey);
                if (!closedKeys.Contains(oldKey))
                {
                    DalamudApi.PluginLog.Debug(
                        $"[TA]   Track {ti:00} '{trackName}' - group key='{lastMatchedKey}' " +
                        $"from rule [{lastMatchedRuleIdx}] closed (new key='{currentKey}')");
                    closedKeys.Add(oldKey);
                }
            }

            lastMatchedRuleIdx = ri;
            lastMatchedKey = currentKey;

            slotIdx = AllocateCaptureSlot(
                trackName, ti, ri, ruleLabel, rule, m,
                maxPerformers, stopAfterMax,
                slotByKey, closedKeys,
                ref nextSlot);

            return true;
        }

        return false;
    }

    // Allocates or reuses a slot for a matched capture rule. Returns -1 if MaxPerformers reached.
    private static int AllocateCaptureSlot(
    string trackName, int ti, int ri, string ruleLabel,
    TrackAssignmentRule rule, Match m,
    int maxPerformers,
    bool stopAfterMax,
    Dictionary<(int, string), int> slotByKey,
    HashSet<(int, string)> closedKeys,
    ref int nextSlot)
    {
        if (rule.Mode == TrackGroupMode.GroupByCapture)
        {
            string captureKey = m.Groups.Count > 1 && m.Groups[1].Success ? m.Groups[1].Value : m.Value;
            var dictKey = (ri, captureKey.ToLowerInvariant());

            if (slotByKey.TryGetValue(dictKey, out int existingSlot))
            {
                // Sequential: dont reuse slot if track not sequential
                if (rule.GroupScope == TrackGroupScope.Sequential && closedKeys.Contains(dictKey))
                {
                    DalamudApi.PluginLog.Debug(
                        $"[TA]   Track {ti:00} '{trackName}' - capture rule [{ri}] '{ruleLabel}' " +
                        $"key='{captureKey}' reuse blocked: group already closed (Sequential)");
                    return -1;
                }

                // Global: match track group in any position
                if (rule.GroupScope == TrackGroupScope.Global
                    && stopAfterMax && nextSlot >= maxPerformers)
                {
                    DalamudApi.PluginLog.Debug(
                        $"[TA]   Track {ti:00} '{trackName}' - capture rule [{ri}] '{ruleLabel}' " +
                        $"key='{captureKey}' reuse blocked (Global+StopAfterMax): MaxPerformers reached");
                    return -1;
                }

                DalamudApi.PluginLog.Debug(
                    $"[TA]   Track {ti:00} '{trackName}' -> capture rule [{ri}] '{ruleLabel}' " +
                    $"key='{captureKey}' -> reusing slot {existingSlot}");
                return existingSlot;
            }

            if (nextSlot >= maxPerformers)
            {
                DalamudApi.PluginLog.Debug(
                    $"[TA]   Track {ti:00} '{trackName}' - capture rule [{ri}] '{ruleLabel}' " +
                    $"key='{captureKey}' skipped: MaxPerformers reached");
                return -1;
            }

            int newSlot = nextSlot++;
            slotByKey[dictKey] = newSlot;
            DalamudApi.PluginLog.Debug(
                $"[TA]   Track {ti:00} '{trackName}' -> capture rule [{ri}] '{ruleLabel}' " +
                $"key='{captureKey}' -> new slot {newSlot}");
            return newSlot;
        }
        else // OneTrackPerPlayer
        {
            if (nextSlot >= maxPerformers)
            {
                DalamudApi.PluginLog.Debug(
                    $"[TA]   Track {ti:00} '{trackName}' - capture rule [{ri}] '{ruleLabel}' " +
                    $"(OneEach) skipped: MaxPerformers reached");
                return -1;
            }

            int newSlot = nextSlot++;
            DalamudApi.PluginLog.Debug(
                $"[TA]   Track {ti:00} '{trackName}' -> capture rule [{ri}] '{ruleLabel}' " +
                $"(OneEach) -> slot {newSlot}");
            return newSlot;
        }
    }

    // CID assignment: maps each track slot to a party member's content ID.
    // When CompactAbsentMembers is enabled, absent members are skipped and slots
    // are remapped sequentially against only the party-present members.
    private static void ApplyCids(
        List<DbTrack> tracks,
        List<EnsembleMemberConfig> members,
        TrackAssignmentConfig config,
        int[] trackSlots,
        ulong[] cids)
    {
        DalamudApi.PluginLog.Debug("[TA] === CID resolution ===");

        // Build effective member list: all members, or only those present in party.
        var effectiveMembers = config.CompactAbsentMembers
            ? members.Where(m => ResolveMemberCid(m) > 0).ToList()
            : members;

        if (config.CompactAbsentMembers)
            DalamudApi.PluginLog.Debug($"[TA]   CompactAbsentMembers: {members.Count} configured -> {effectiveMembers.Count} in party");

        for (int ti = 0; ti < tracks.Count; ti++)
        {
            int slotIdx = trackSlots[ti];
            var trackName = tracks[ti].Name ?? string.Empty;

            if (slotIdx < 0)
            {
                DalamudApi.PluginLog.Debug($"[TA]   Track {ti:00} '{trackName}' - no slot assigned, skipped");
                continue;
            }

            if (slotIdx >= effectiveMembers.Count)
            {
                DalamudApi.PluginLog.Debug($"[TA]   Track {ti:00} '{trackName}' - slot {slotIdx} out of range (effectiveMembers={effectiveMembers.Count}), skipped");
                continue;
            }

            var memberConfig = effectiveMembers[slotIdx];
            ulong cid = ResolveMemberCid(memberConfig);

            if (cid <= 0)
            {
                DalamudApi.PluginLog.Debug($"[TA]   Track {ti:00} '{trackName}' -> slot {slotIdx} '{memberConfig.Name}' - not in party, skipped");
                continue;
            }

            DalamudApi.PluginLog.Debug($"[TA]   Track {ti:00} '{trackName}' -> slot {slotIdx} '{memberConfig.Name}'");
            var track = tracks[ti];
            track.Enabled = true;
            if (!track.AssignedCids.Contains(cid)) track.AssignedCids.Insert(0, cid);
            cids[ti] = cid;
        }
    }

    // Returns the active CID for a member: primary if in party, else first linked member in party, else 0.
    private static ulong ResolveMemberCid(EnsembleMemberConfig member)
    {
        if (PartyWatcher.PartyMemberCIDs.Contains(member.Cid))
            return member.Cid;

        return member.LinkedEnsembleMembers
            .Select(lm => lm.Cid)
            .FirstOrDefault(cid => PartyWatcher.PartyMemberCIDs.Contains(cid));
    }

    private string EnsureValidFolder(ref string folder)
    {
        if (Directory.Exists(folder)) return folder;

        DalamudApi.PluginLog.Warning($"Default Performer folder does not exist. Creating at: {folder}");
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error($"Invalid folder path: {folder}, using fallback. {e.Message}");
            DalamudApi.ShowNotification($"Invalid Default Performer folder. Using default instead.", NotificationType.Error, 5000);
            folder = DalamudApi.PluginInterface.ConfigDirectory.FullName;
        }

        return folder;
    }

    private string FallbackToDefaultFolder()
    {
        var fallbackFolder = DalamudApi.PluginInterface.ConfigDirectory.FullName;
        var fallbackPath = Path.Combine(fallbackFolder, DefaultPerformerFileName);

        DalamudApi.ShowNotification("Failed to save Default Performer, using fallback folder.", NotificationType.Error, 5000);
        SaveDefaultPerformer();

        return fallbackPath;
    }

    public bool SaveDefaultPerformer()
    {
        if (defaultPerformer == null)
        {
            defaultPerformer = new DefaultPerformer();
        }

        try
        {
            var trackMappingFileInfo = GetDefaultPerformerFileInfo();
            var directory = trackMappingFileInfo.Directory;
            if (directory != null && !directory.Exists)
            {
                DalamudApi.PluginLog.Warning($"Directory {directory.FullName} does not exist. Creating...");
                Directory.CreateDirectory(directory.FullName);
            }

            if (trackMappingFileInfo != null)
            {
                JsonFile.Save(trackMappingFileInfo.FullName, defaultPerformer);
                DalamudApi.PluginLog.Warning($"{trackMappingFileInfo.FullName} Saved");
            }
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error($"Failed to save Default Performer: {e}");
            return false;
        }

        return true;
    }

    FileInfo GetDefaultPerformerFileInfo()
    {
        if (string.IsNullOrEmpty(_config.defaultPerformerFolder))
        {
            DalamudApi.PluginLog.Warning("Default Performer folder is not set. Using fallback folder.");
            _config.defaultPerformerFolder = DalamudApi.PluginInterface.ConfigDirectory.FullName;
        }

        return new FileInfo(Path.Combine(_config.defaultPerformerFolder, DefaultPerformerFileName));
    }

    /// <summary>Saves the default performer after an edit in the settings and sends it to the other clients.</summary>
    public void SaveEditedDefaultPerformer()
    {
        if (!SaveDefaultPerformer())
        {
            DalamudApi.ShowNotification("Fail to save the Default Performer!", NotificationType.Error, 5000);
            return;
        }

        if (!_config.playOnMultipleDevices)
            _ipcProvider.UpdateDefaultPerformer(defaultPerformer);
    }

    public void ExportToDefaultPerformer()
    {
        if (_playbackSession.Current?.MidiFileConfig == null)
        {
            DalamudApi.ShowNotification("Please choose a song first!", NotificationType.Error, 5000);
            return;
        }

        var midiFileConfig = _playbackSession.Current?.MidiFileConfig;
        Dictionary<ulong, List<int>> trackDict = new Dictionary<ulong, List<int>>();
        List<ulong> existingCidInConfig = new List<ulong>();
        foreach (var cur in midiFileConfig.Tracks)
        {
            foreach (var curCid in cur.AssignedCids)
            {
                if (!trackDict.TryGetValue(curCid, out List<int> value))
                {
                    value = new List<int>();
                    trackDict.Add(curCid, value);
                }

                value.Add(cur.Index);

                if (!existingCidInConfig.Contains(curCid))
                {
                    existingCidInConfig.Add(curCid);
                }
            }
        }

        foreach (var pair in trackDict)
        {
            if (!defaultPerformer.TrackMappingDict.ContainsKey(pair.Key))
            {
                defaultPerformer.TrackMappingDict.Add(pair.Key, pair.Value);
            }
            else
            {
                defaultPerformer.TrackMappingDict[pair.Key] = pair.Value;
            }
        }

        // scan for those in the party but not in config anymore, remove them from Default Performer
        List<ulong> toRemove = new List<ulong>();
        foreach (var cid in PartyWatcher.PartyMemberCIDs)
        {
            if (!existingCidInConfig.Contains(cid))
            {
                toRemove.Add(cid);
            }
        }

        foreach (var cur in toRemove)
        {
            defaultPerformer.TrackMappingDict.Remove(cur);
        }

        bool succeed = SaveDefaultPerformer();
        if (succeed)
        {
            TrackAssignSource = TrackAssignSource.DefaultPerformer;
            DalamudApi.ShowNotification("Default Performer Exported.", NotificationType.Success, 5000);
            GetMidiConfigFileInfo(_playbackSession.Current.FilePath).Delete();
            if (!_config.playOnMultipleDevices)
            {
                _ipcProvider.UpdateDefaultPerformer(defaultPerformer);
            }
        }
        else
        {
            DalamudApi.ShowNotification("Fail to Export Default Performer!", NotificationType.Error, 5000);
        }
    }
}
