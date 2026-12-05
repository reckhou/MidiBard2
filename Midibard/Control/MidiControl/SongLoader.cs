using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.CharacterControl;
using MidiBard.Control.MidiControl.PlaybackInstance;
using MidiBard.Control.SongFlow;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;
using MidiBard.RemoteControl;
using MidiBard.Util.Lyrics;

namespace MidiBard.Control.MidiControl;

/// <summary>
/// Loads a MIDI file into the <see cref="PlaybackSession"/>: prepares it, switches the instrument, loads
/// the lyrics and hands its end to the <see cref="SongFlowCoordinator"/>.
/// </summary>
internal sealed class SongLoader
{
    private readonly Configuration _config;
    private readonly DatabaseAccessor _database;
    private readonly PlaybackSession _session;
    private readonly PlaylistNavigator _navigator;
    private readonly SongFlowCoordinator _songFlow;
    private readonly BardPlayDevice _device;
    private readonly InstrumentSwitcher _instrumentSwitcher;
    private readonly LyricsPlayer _lyrics;
    private readonly RemotePlaybackLifecycle _lifecycle;
    // PlaylistManager loads songs through this class
    private readonly Lazy<PlaylistManager> _playlistManager;

    public SongLoader(
        Configuration config,
        DatabaseAccessor database,
        PlaybackSession session,
        PlaylistNavigator navigator,
        SongFlowCoordinator songFlow,
        BardPlayDevice device,
        InstrumentSwitcher instrumentSwitcher,
        LyricsPlayer lyrics,
        RemotePlaybackLifecycle lifecycle,
        Lazy<PlaylistManager> playlistManager)
    {
        _config = config;
        _database = database;
        _session = session;
        _navigator = navigator;
        _songFlow = songFlow;
        _device = device;
        _instrumentSwitcher = instrumentSwitcher;
        _lyrics = lyrics;
        _lifecycle = lifecycle;
        _playlistManager = playlistManager;
    }

    private void OnPlaybackCreated(BardPlayback playback)
    {
        if (_config.showNowPlayingInfo)
        {
            Chat.Print($"Now Playing: {playback.DisplayName}");
        }

        WriteFileInfoToFile();
    }

    private void WriteFileInfoToFile()
    {
        if (!_config.EnableNowPlayingFileOutput) return;

        var songName = _playlistManager.Value.GetPostSongName(_navigator.CurrentSongIndex);
        // var totalDuration = playback.GetDuration<MetricTimeSpan>();
        // var totalDurationFormated = $"{totalDuration.Hours}:{totalDuration.Minutes:00}:{totalDuration.Seconds:00}";
        if (!DalamudApi.PartyList.IsInParty() || DalamudApi.PartyList.IsPartyLeader())
            _ = NowPlayingFileService.WriteAsync(_config.NowPlayingFilePath, songName);
    }

    internal async Task<bool> LoadAsync(string filePath)
    {
        var midiFileService = _database.MidiFileService;
        return await LoadAsync(
            () => midiFileService.LoadMidiFile(filePath),
            filePath,
            Path.GetFileNameWithoutExtension(filePath),
            loadLyrics: true);
    }

    internal async Task<bool> LoadAsync(string filename, Stream stream)
    {
        var midiFileService = _database.MidiFileService;
        return await LoadAsync(
            () => midiFileService.LoadMidiFile(stream),
            filePath: null,
            filename,
            loadLyrics: false);
    }

    /// <param name="readMidiFile">Reads the file; runs off the calling thread. Null when it cannot be read.</param>
    /// <param name="filePath">The file on disk, or null for a stream.</param>
    /// <param name="songName">Name used to pick the instrument and shown to remote control.</param>
    /// <param name="loadLyrics">Loads the lyrics next to <paramref name="filePath"/>.</param>
    private async Task<bool> LoadAsync(Func<MidiFile> readMidiFile, string? filePath, string songName, bool loadLyrics)
    {
        if (!PlaybackControlAvailability.GetPlayerSnapshot().CanPerform)
        {
            DalamudApi.PluginLog.Warning("[SongLoader] Bard job is required for performance playback.");
            return false;
        }

        var midiFile = await Task.Run(readMidiFile);
        if (midiFile == null)
            return false;

        DalamudApi.PluginLog.Debug($"[SongLoader] -> {filePath} START");
        var stopwatch = Stopwatch.StartNew();
        var playback = await _session.LoadAsync(midiFile, filePath);
        DalamudApi.PluginLog.Debug($"[SongLoader] -> {filePath} OK! in {stopwatch.Elapsed.TotalMilliseconds} ms");
        OnPlaybackCreated(playback);

        _device.ResetChannelStates();
        // TODO: refactor sync track config flow should be executed here instead of inside WaitSwitchInstrumentForSong

        try
        {
            await _instrumentSwitcher.WaitSwitchInstrumentForSong(songName);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e.ToString());
        }
        finally
        {
            if (loadLyrics)
                _lyrics.LoadLyrics(filePath);
        }

        var duration = playback.GetDuration<MetricTimeSpan>();
        var snapshot = _lifecycle.OnPlaybackLoaded(
            songName,
            duration == null ? 0 : duration.TotalMicroseconds / 1000);
        var playbackId = snapshot.PlaybackId
            ?? throw new InvalidOperationException("Loaded playback did not receive an automation handle.");
        playback.Finished += (_, _) => _ = _songFlow.OnPlaybackFinished(playbackId);

        return true;
    }
}
