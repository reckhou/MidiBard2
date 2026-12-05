using System;

using Dalamud.Game.Text;

using MidiBard.Control.MidiControl;
using MidiBard.Control.SongFlow;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;

namespace MidiBard;

internal class ChatWatcher : IDisposable
{
    private Plugin Plugin { get; }
    private readonly ChatCommandRouter _router;
    private readonly TransitionWaits _waits;

    private readonly PlaybackSession _session;
    private readonly EnsembleController _ensemble;

    private readonly SongFlowCoordinator _songFlow;


    internal ChatWatcher(Plugin plugin, TransitionWaits waits, PlaybackSession session, EnsembleController ensemble, SongFlowCoordinator songFlow)
    {
        Plugin = plugin;
        _songFlow = songFlow;
        _session = session;
        _ensemble = ensemble;
        _waits = waits;

        // party chat only; commands are "<command> <args...>", split on whitespace
        _router = new ChatCommandRouter(DalamudApi.ChatGui, DalamudApi.PluginLog)
        {
            ChannelFilter = type => type == XivChatType.Party,
            TextSelector = message => message.Message.ToString(),
        };

        Register("pmd", HandlePlayOnMultipleDevices);
        Register("switchto", HandleSwitchTo);
        Register("startensemble", HandleStartEnsemble);
        Register("stopensemble", HandleStopEnsemble);
        Register("usechatplaylistsync", HandleSendUseChatPlaylistSync);
        Register("playlistremove", HandleRemoveSong);
        Register("playlistmove", HandleChangeSongOrder);
        Register("reloadplaylist", HandleReloadPlaylist);
        Register("updatedefaultperformer", HandleUpdateDefaultPerformer);
        Register("updateinstrument", HandleUpdateInstrument);
        Register("close", HandleClose);
        Register("speed", HandleChangeSpeed);
        Register("transpose", HandleSetGlobalTranspose);
        Register("downloadsong", HandleDownloadSong);
        Register("play", HandlePlay);
        Register("stop", HandleStop);
        Register("armsync", HandleArmSync);
    }

    private void Register(string command, Action<string[]> handler) =>
        _router.Register(command, ctx => handler(ctx.Args));

    public void Dispose()
    {
        _router.Dispose();
    }

    internal void SendPlayOnMultipleDevices(bool isOn)
    {
        if (DalamudApi.PartyList.Length < 2)
        {
            return;
        }

        var str = isOn ? "on" : "off";
        Chat.SendMessage($"/p pmd {str}");
    }

    private void HandlePlayOnMultipleDevices(string[] args)
    {
        if (args.Length < 1)
            return;

        var value = args[0].ToLower();
        if (value == "on")
            Plugin.Config.playOnMultipleDevices = true;
        else if (value == "off")
            Plugin.Config.playOnMultipleDevices = false;
    }

    // -------------------------

    internal void SendUseChatPlaylistSync(bool isOn)
    {
        if (!Plugin.Config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2)
        {
            return;
        }

        var str = isOn ? "on" : "off";
        Chat.SendMessage($"/p usechatplaylistsync {str}");
    }

    private void HandleSendUseChatPlaylistSync(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices) return;

        if (args.Length < 1)
            return;

        var value = args[0].ToLower();
        if (value == "on")
            Plugin.Config.useChatPlaylistSync = true;
        else if (value == "off")
            Plugin.Config.useChatPlaylistSync = false;
    }

    // -------------------------

    internal void SendSwitchTo(int songIndex)
    {
        if (!Plugin.Config.playOnMultipleDevices || !DalamudApi.PartyList.IsInParty())
        {
            return;
        }

        Chat.SendMessage($"/p switchto {songIndex + 1}");
    }

    private void HandleSwitchTo(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices || !DalamudApi.PartyList.IsInParty() || args.Length < 1)
            return;

        if (int.TryParse(args[0], out int songIndex))
        {
            Plugin.MidiPlayerControl.StopLrc();
            Plugin.PlaylistManager.LoadPlayback(songIndex - 1);
            Plugin.Windows.Open<MainWindow>(focus: false);
        }
    }

    // -------------------------

    internal void SendStartEnsemble()
    {
        if (!Plugin.Config.playOnMultipleDevices)
        {
            return;
        }

        Chat.SendMessage($"/p startensemble");
    }

    private void HandleStartEnsemble(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices || !DalamudApi.PartyList.IsPartyLeader())
            return;

        _ensemble.BeginReadyCheck();
    }

    // -------------------------

    internal void SendStopEnsemble()
    {
        if (!Plugin.Config.playOnMultipleDevices)
        {
            return;
        }

        Chat.SendMessage($"/p stopensemble");
    }

    private void HandleStopEnsemble(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices || !DalamudApi.PartyList.IsPartyLeader())
            return;

        // StopEnsemble();
        if (Plugin.Config.playOnMultipleDevices && DalamudApi.PartyList.Length > 1)
        {
            SendClose(Plugin.Config);
        }
        else if (DalamudApi.PartyList.Length <= 1)
        {
            Plugin.InstrumentSwitcher.SwitchToContinue(0);
            Plugin.MidiPlayerControl.Stop();
            return;
        }
        else
        {
            Plugin.IpcProvider.UpdateInstrument(false);
        }
    }

    // -------------------------

    internal void SendPlay()
    {
        if (!Plugin.Config.playOnMultipleDevices)
        {
            return;
        }

        Chat.SendMessage($"/p play");
    }

    private void HandlePlay(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices)
            return;

        _songFlow.PlayPause();
    }

    // -------------------------

    internal void SendStop()
    {
        if (!Plugin.Config.playOnMultipleDevices)
        {
            return;
        }

        Chat.SendMessage($"/p stop");
    }

    private void HandleStop(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices)
            return;

        if (_waits.SongGap.IsWaiting)
        {
            _waits.SongGap.Cancel();
        }
        else
        {
            Plugin.MidiPlayerControl.Stop();
            Plugin.InstrumentSwitcher.SwitchToAsync(0);
        }
    }

    // -------------------------

    internal void SendRemoveSong(int songIndex)
    {
        if (!Plugin.Config.playOnMultipleDevices || !Plugin.Config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || !DalamudApi.PartyList.IsPartyLeader())
        {
            return;
        }

        Chat.SendMessage($"/p playlistremove {songIndex + 1}");
    }

    private void HandleRemoveSong(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices || !Plugin.Config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || args.Length < 1)
            return;

        if (int.TryParse(args[0], out int songIndex))
        {
            Plugin.PlaylistManager.RemoveSongLocal(songIndex - 1);
        }
    }

    // -------------------------

    internal void SendChangeSongOrder(int songIndex, int targetIndex)
    {
        if (!Plugin.Config.playOnMultipleDevices || !Plugin.Config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || !DalamudApi.PartyList.IsPartyLeader())
        {
            return;
        }

        Chat.SendMessage($"/p playlistmove {songIndex + 1} {targetIndex + 1}");
    }

    private void HandleChangeSongOrder(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices || !Plugin.Config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || args.Length < 2)
            return;

        if (int.TryParse(args[0], out int fromIndex) && int.TryParse(args[1], out int toIndex))
        {
            Plugin.PlaylistManager.MoveSongToIndexLocal(fromIndex - 1, toIndex - 1);
        }
    }

    // -------------------------

    internal void SendChangeSpeed(float speed)
    {
        if (!Plugin.Config.playOnMultipleDevices || !Plugin.Config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || !DalamudApi.PartyList.IsPartyLeader())
        {
            return;
        }

        Chat.SendMessage($"/p speed {speed}");
    }

    private void HandleChangeSpeed(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2 || args.Length < 1)
            return;

        if (float.TryParse(args[0], out float speed))
        {
            Plugin.Config.PlaySpeed = Math.Max(0.1f, speed);
        }
    }

    // -------------------------

    internal void SendSetGlobalTranspose(int transpose)
    {
        if (!Plugin.Config.playOnMultipleDevices || !Plugin.Config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || !DalamudApi.PartyList.IsPartyLeader())
        {
            return;
        }

        Chat.SendMessage($"/p transpose {transpose}");
    }

    private void HandleSetGlobalTranspose(string[] args)
    {
        if (!Plugin.Config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2 || args.Length < 1)
            return;

        if (int.TryParse(args[0], out int transpose))
        {
            _session.SetTransposeGlobal(transpose);
        }
    }

    // -------------------------

    internal static void SendClose(Configuration config)
    {
        if (!config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2)
        {
            return;
        }

        Chat.SendMessage("/p close");
    }

    private void HandleClose(string[] args)
    {
        Plugin.MidiPlayerControl.Stop();
        Plugin.InstrumentSwitcher.SwitchToAsync(0);
    }

    // -------------------------

    internal void SendReloadPlaylist()
    {
        if (DalamudApi.PartyList.Length < 2)
        {
            return;
        }

        Chat.SendMessage($"/p reloadplaylist");
    }

    private void HandleReloadPlaylist(string[] args)
    {
        Plugin.PlaylistManager.LoadLastPlaylist();
    }

    // -------------------------

    internal void SendUpdateDefaultPerformer()
    {
        if (DalamudApi.PartyList.Length < 2)
        {
            return;
        }

        Chat.SendMessage($"/p updatedefaultperformer");
    }

    private void HandleUpdateDefaultPerformer(string[] args)
    {
        Plugin.MidiFileConfigManager.LoadDefaultPerformer();
    }

    // -------------------------

    internal static void SendUpdateInstrument()
    {
        if (DalamudApi.PartyList.Length < 2)
        {
            return;
        }

        Chat.SendMessage($"/p updateinstrument");
    }

    private void HandleUpdateInstrument(string[] args)
    {
        if (!_session.IsLoaded)
        {
            return;
        }

        _session.Current.SyncTrackStatusWithMidiFileConfig();
        uint instrumentId = _session.Current.GetInstrumentId();

        Plugin.InstrumentSwitcher.SwitchToContinue(instrumentId);
    }

    // -------------------------

    internal void SendDownloadSong(string url)
    {
        if (!DalamudApi.PartyList.IsPartyLeader() || !Plugin.Config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2)
            return;
        Chat.SendMessage($"/p downloadsong {url}");
    }

    private void HandleDownloadSong(string[] args)
    {
        if (args.Length == 0 || !Uri.TryCreate(args[0], UriKind.Absolute, out var url))
            return;

        // The URL comes from another player's chat message: only accept HTTPS downloads from the known library hosts.
        if (!Plugin.OnlineLibrary.Endpoints.IsTrustedDownload(url))
        {
            DalamudApi.PluginLog.Warning("Ignored download from untrusted URL: {url}", url);
            return;
        }

        Plugin.OnlineLibrary.DownloadToPlayback(url);
    }

    // -------------------------

    // Sends /p armsync Name@World so cross-machine party members can arm their heartbeat sync.
    // Uses character name instead of EntityId to avoid exposing internal IDs in party chat.
    internal void SendArmSync()
    {
        if (!Plugin.Config.playOnMultipleDevices || !DalamudApi.PartyList.IsInParty())
            return;

        var localPlayer = DalamudApi.ObjectTable.LocalPlayer;
        if (localPlayer == null) return;

        var nameWorld = localPlayer.GetPlayerNameWorld() ?? localPlayer.Name.TextValue;

        Chat.SendMessage($"/p armsync \"{nameWorld}\"");
    }

    private void HandleArmSync(string[] args)
    {
        if (!Plugin.Config.UseHeartbeatSync) return;

        // Resolve the Name@World string to a local EntityId.
        // 0 = accept any performer (fallback when name not found or not provided).
        uint targetEntityId = 0;
        if (args.Length >= 1)
        {
            var nameWorld = args[0];
            targetEntityId = FindEntityIdByNameWorld(nameWorld);
        }

        Plugin.EnsembleManager.ArmHeartbeatSync(targetEntityId);
    }

    public static uint FindEntityIdByNameWorld(string nameWorld)
    {
        foreach (var actor in DalamudApi.ObjectTable.PlayerObjects)
        {
            var fullName = actor?.GetPlayerNameWorld();
            if (fullName == null) continue;

            if (fullName.StartsWith(nameWorld, StringComparison.InvariantCultureIgnoreCase))
                return actor.EntityId;
        }

        DalamudApi.PluginLog.Warning($"[HeartbeatSync] Could not find EntityId for '{nameWorld}' in ObjectTable");
        return 0;
    }
}

