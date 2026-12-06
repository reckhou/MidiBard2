using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Lumina.Excel.Sheets;

using MidiBard.Control.MidiControl;
using MidiBard.Extensions.Dalamud;
using MidiBard.Util;

namespace MidiBard.Control.CharacterControl;

internal class InstrumentSwitcher
{
    private readonly Configuration _config;
    public bool SwitchingInstrument { get; private set; }
    private readonly Regex midiTrackRegex = new Regex(@"^#(?<ins>.*?)(?<trans>[-|+][0-9]+)?#(?<name>.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly PlaybackSession _session;

    public InstrumentSwitcher(Configuration config, PlaybackSession session)
    {
        _config = config;
        _session = session;
    }

    /// <summary>
    /// Switches the instrument while a song plays: the song is stopped during the switch and resumed after it.
    /// A guitar tone change (on a guitar) or the instrument already equipped needs no stop.
    /// </summary>
    public void SwitchToContinue(uint instrumentId)
    {
        Task.Run(async () =>
        {
            try
            {
                if (!NeedsInstrumentChange(instrumentId))
                {
                    await SwitchToAsync(instrumentId);
                    return;
                }

                // Capture once to avoid a teardown race: the property may return a different
                // (already-disposed) instance between the check and the Stop/Start call.
                var playback = _session.Current;
                var wasRunning = false;
                try
                {
                    wasRunning = playback?.IsRunning == true;
                    if (wasRunning)
                        playback.Stop();
                }
                // disposed by another thread / disconnect timeout
                catch (Exception ex) when (ex is ObjectDisposedException || ex is TimeoutException)
                {
                    // Ignore disposed playback
                }

                await SwitchToAsync(instrumentId);

                // Resume only the song that was playing: another one may have been loaded during the switch.
                if (!wasRunning || !ReferenceEquals(_session.Current, playback))
                    return;

                try
                {
                    playback.Start();
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is TimeoutException)
                {
                    // Ignore disposed playback
                }
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, "Error when switching instrument");
            }
        });
    }

    /// <summary>False when <see cref="SwitchToAsync"/> only changes the guitar tone or has nothing to do.</summary>
    private static bool NeedsInstrumentChange(uint instrumentId)
    {
        if (PerformanceState.PlayingGuitar && GuitarInstruments.IsGuitar(instrumentId))
            return false;

        return PerformanceState.CurrentInstrument != instrumentId;
    }

    public async Task SwitchToAsync(uint instrumentId, int timeOut = 3000)
    {
        if (PerformanceState.PlayingGuitar)
        {
            var instrument = InstrumentHelper.Instruments[instrumentId];
            if (instrument.IsGuitar)
            {
                Playlib.GuitarSwitchTone(instrument.GuitarTone);
                return;
            }
        }

        if (PerformanceState.CurrentInstrument == instrumentId)
            return;

        SwitchingInstrument = true;
        var sw = Stopwatch.StartNew();
        try
        {
            await DoSwitchInstrumentAsync(instrumentId, timeOut);
            DalamudApi.PluginLog.Debug($"instrument switching succeed in {sw.Elapsed.TotalMilliseconds} ms");
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e, $"instrument switching failed in {sw.Elapsed.TotalMilliseconds} ms");
        }
        finally
        {
            SwitchingInstrument = false;
        }
    }

    private async Task DoSwitchInstrumentAsync(uint instrumentId, int timeOut)
    {
        if (PerformanceState.CurrentInstrument != 0)
        {
            PerformActions.DoPerformActionOnTick(0);
            await Coroutine.WaitUntil(() => PerformanceState.CurrentInstrument == 0, timeOut);
        }

        PerformActions.DoPerformActionOnTick(instrumentId);
        await Coroutine.WaitUntil(() => PerformanceState.CurrentInstrument == instrumentId, timeOut);
        await Task.Delay(200);
    }

    public string ParseSongName(string inputString, out uint? instrumentId, out int? transpose)
    {
        var match = midiTrackRegex.Match(inputString);
        if (match.Success)
        {
            var capturedInstrumentString = match.Groups["ins"].Value;
            var capturedTransposeString = match.Groups["trans"].Value;
            var capturedSongName = match.Groups["name"].Value;

            DalamudApi.PluginLog.Debug($"input: \"{inputString}\", instrumentString: {capturedInstrumentString}, transposeString: {capturedTransposeString}");
            transpose = int.TryParse(capturedTransposeString, out var t) ? t : null;
            instrumentId = TryParseInstrumentName(capturedInstrumentString, out var id) ? id : null;
            return !string.IsNullOrEmpty(capturedSongName) ? capturedSongName : inputString;
        }

        instrumentId = null;
        transpose = null;
        return inputString;
    }

    public bool TryParseInstrumentName(string capturedInstrumentString, out uint instrumentId)
    {
        var bmpNameEqual = TrackInfo.GetInstrumentIdByName(capturedInstrumentString, (ushort)_config.DefaultInstrumentId);
        string lookupstr = capturedInstrumentString.ToLower().Trim();

        Perform? sheet = InstrumentHelper.InstrumentSheet.FirstOrDefault(i => i.GetGameProgramName().ContainsIgnoreCase(lookupstr) ||
                                                                      i.GetGameProgramName().StartsWith(lookupstr) ||
                                                                      i.GetGameProgramName().Equals(lookupstr, StringComparison.Ordinal));
        var rowId = bmpNameEqual ?? sheet?.RowId;
        DalamudApi.PluginLog.Debug($"idFromBmpName: {bmpNameEqual}, equal: {sheet?.GetGameProgramName()}, finalId: {rowId}");
        if (rowId is null)
        {
            instrumentId = 0;
            return false;
        }
        else
        {
            instrumentId = rowId.Value;
            return true;
        }
    }

    internal async Task WaitSwitchInstrumentForSong(string songName)
    {
        if (_config.bmpTrackNames)
        {
            _session.Current.ApplyTransposeToTracks();
            _session.Current.UpdateGuitarToneByConfig();
            _session.Current.SyncTrackStatusWithMidiFileConfig();

            uint instrumentId = _session.Current.GetInstrumentId();
            await SwitchToAsync(instrumentId);
            return;
        }

        ParseSongName(songName, out uint? idFromSongName, out var transposeGlobal);

        if (_config.autoTransposeBySongName)
        {
            _config.TransposeGlobal = transposeGlobal != null ? (int)transposeGlobal : 0;
        }

        if (_config.autoSwitchInstrumentBySongName && idFromSongName is uint songNameInstrumentId)
        {
            await SwitchToAsync(songNameInstrumentId);
        }
    }
}
