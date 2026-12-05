using System;

using Dalamud.Hooking;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin.Services;

using MidiBard.Control.MidiControl;
using MidiBard.Ipc;
using MidiBard.Structs;

namespace MidiBard.Managers;

internal partial class EnsembleManager : IDisposable, IFrameworkTickable
{
    private readonly Configuration _config;
    private readonly IpcProvider _ipc;
    private readonly SongPlayer _songPlayer;
    // Lazy: ChatWatcher depends on this class
    private readonly Lazy<ChatWatcher> _chatWatcher;
    /// <summary>Raised on the framework thread once this client's playback has started for the ensemble.</summary>
    public event Action EnsembleStarted;
    public event Action EnsemblePrepare;

    /// <summary>
    /// Raised on the framework thread when the game ends the ensemble (or this client leaves performance mode)
    /// while <see cref="Configuration.MonitorOnEnsemble"/> is on. The song flow decides what follows.
    /// </summary>
    public event Action EnsembleEnded;
    private delegate long NetworkEnsembleDelegate(IntPtr a1, IntPtr a2);
    private readonly Hook<NetworkEnsembleDelegate> NetworkEnsembleHook;

    private delegate long EnsemblePerformanceDelegate(uint sourceId, IntPtr data);
    private readonly Hook<EnsemblePerformanceDelegate> _ensemblePerformanceHook;

    private long HandleNetworkEnsemble(IntPtr a1, IntPtr a2)
    {
        if (_config.MonitorOnEnsemble)
        {
            if (_config.UseHeartbeatSync && HeartbeatSyncArmed)
            {
                // Party mode + heartbeat sync: each client arms itself when the game packet arrives,
                // then waits for the first performance heartbeat to trigger actual playback.
                // Also broadcast to same-machine non-party clients via IPC.
                ArmHeartbeatSync(0);
                _ipc.ArmHeartbeatSync(0);
            }
            else
            {
                StartEnsemble();
            }
        }

        return NetworkEnsembleHook.Original(a1, a2);
    }

    private readonly PlaybackSession _session;
    private readonly EnsembleTiming _timing;
    private readonly EnsembleController _controller;

    public EnsembleManager(
        Configuration config,
        IpcProvider ipc,
        SongPlayer songPlayer,
        PlaybackSession session,
        EnsembleTiming timing,
        EnsembleController controller,
        Lazy<ChatWatcher> chatWatcher)
    {
        _chatWatcher = chatWatcher;
        _config = config;
        _ipc = ipc;
        _songPlayer = songPlayer;
        _session = session;
        _timing = timing;
        _controller = controller;
        //UpdateMetronomeHook = new Hook<sub_140C87B40>(Offsets.UpdateMetronome, HandleUpdateMetronome);
        //UpdateMetronomeHook.Enable();

        // NetworkEnsembleHook = DalamudApi.GameInteropProvider.HookFromAddress<sub_1410F4EC0>(Offsets.NetworkEnsembleStart, (a1, a2) =>
        // {
        //     if (_config.MonitorOnEnsemble) StartEnsemble();
        //     return NetworkEnsembleHook.Original(a1, a2);
        // });
        // NetworkEnsembleHook.Enable();

        NetworkEnsembleHook = DalamudApi.GameInteropProvider.HookFromAddress<NetworkEnsembleDelegate>(Offsets.NetworkEnsembleStart, HandleNetworkEnsemble);
        NetworkEnsembleHook.Enable();

        _ensemblePerformanceHook = DalamudApi.GameInteropProvider.HookFromAddress<EnsemblePerformanceDelegate>(Offsets.EnsembleReceivedHandler, HandlePerformancePacket);
        _ensemblePerformanceHook.Enable();
    }

    // Tracks whether ensemble was running on the previous frame to detect the running→stopped transition.
    private bool _wasEnsembleModeRunning = false;

    /// <summary>Watches the ensemble once per framework tick while <c>Config.MonitorOnEnsemble</c> is on.</summary>
    public void Tick(IFramework framework)
    {
        if (!_config.MonitorOnEnsemble) return;

        MonitorEnsembleState();

        if (AgentPerformanceMode.IsInPerformanceMode)
        {
            Playlib.ConfirmReceiveReadyCheck();
        }
    }

    // Called each framework update when Config.MonitorOnEnsemble is true.
    // Detects the running→stopped transition and raises EnsembleEnded.
    private void MonitorEnsembleState()
    {
        if (_wasEnsembleModeRunning &&
            (!AgentPerformanceMetronome.IsEnsembleModeRunning || !AgentPerformanceMode.IsInPerformanceMode))
        {
            try
            {
                EnsembleEnded?.Invoke();
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, "error handling the end of the ensemble");
            }
        }
        _wasEnsembleModeRunning = AgentPerformanceMetronome.IsEnsembleModeRunning && AgentPerformanceMode.IsInPerformanceMode;
    }

    //public SyncHelper(out List<(byte[] notes, byte[] tones)> sendNotes, out List<(byte[] notes, byte[] tones)> recvNotes)
    //{
    //    sendNotes = new List<(byte[] notes, byte[] tones)>();
    //    recvNotes = new List<(byte[] notes, byte[] tones)>();
    //}

    //private delegate IntPtr sub_140C87B40(IntPtr agentMetronome, byte beat);
    //   private Hook<sub_140C87B40> UpdateMetronomeHook;

    //private unsafe IntPtr HandleUpdateMetronome(IntPtr agentMetronome, byte currentBeat)
    //{
    //    var original = UpdateMetronomeHook.Original(agentMetronome, currentBeat);
    //    try
    //    {
    //        if (MidiBard.Plugin.Config.MonitorOnEnsemble)
    //        {
    //            var metronome = ((AgentMetronome.AgentMetronomeStruct*)agentMetronome);
    //            var beatsPerBar = metronome->MetronomeBeatsPerBar;
    //            var barElapsed = metronome->MetronomeBeatsElapsed;
    //            var ensembleRunning = metronome->EnsembleModeRunning;
    //               DalamudApi.PluginLog.Verbose($"[Metronome] {barElapsed} {currentBeat}/{beatsPerBar}");

    //               if (barElapsed == -2 && currentBeat == 0 && ensembleRunning != 0)
    //               {
    //                   DalamudApi.PluginLog.Warning($"Prepare: ensemble: {ensembleRunning}");
    //                   StartEnsemble();
    //               }
    //           }
    //    }
    //    catch (Exception e)
    //    {
    //        DalamudApi.PluginLog.Error(e, $"error in {nameof(UpdateMetronomeHook)}");
    //    }

    //    return original;
    //}

    private void StartEnsemble()
    {
        _timing.ReceivedPacketTimes.Clear();
        EnsemblePrepare?.Invoke();

        // if playback is null, cancel ensemble mode.
        if (!_session.IsLoaded)
        {
            if (_config.SyncClients)
            {
                _controller.Stop();
                DalamudApi.ShowNotification("Please load a song before starting ensemble!", NotificationType.Error, 5000);
                _ipc.ErrPlaybackNull(DalamudApi.PlayerState.CharacterName);
            }
        }
        else
        {
            _timing.Start();
            _session.Current.Stop();
            _session.Current.MoveToStart();

            try
            {
                _songPlayer.DoPlay(true);
                DalamudApi.PluginLog.Warning($"Start ensemble: sw: {_timing.Elapsed.TotalMilliseconds}ms");
                EnsembleStarted?.Invoke();
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, "error EnsembleStart");
            }
        }
    }

    public void Dispose()
    {
        NetworkEnsembleHook?.Dispose();
        _ensemblePerformanceHook?.Dispose();
        //UpdateMetronomeHook?.Dispose();
    }
}
