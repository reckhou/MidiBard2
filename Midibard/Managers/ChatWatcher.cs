using System;
using System.Globalization;

using Dalamud.Game.Text;

using MidiBard.Control.CharacterControl;
using MidiBard.Control.MidiControl;
using MidiBard.Control.SongFlow;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Ipc;
using MidiBard.Managers;
using MidiBard.OnlineLibrary;

namespace MidiBard;

/// <summary>
/// Party chat sync for play on multiple devices: sends the "/p &lt;command&gt;" messages and applies the ones
/// received (each client in the party, the sender included, applies them).
/// </summary>
[AutoConstruct]
internal sealed partial class ChatWatcher : IDisposable
{
    private readonly Configuration _config;
    private readonly PlaybackSession _session;
    private readonly SongFlowCoordinator _songFlow;
    private readonly SongPlayer _songPlayer;
    private readonly EnsembleController _ensemble;
    private readonly EnsembleManager _ensembleManager;
    private readonly PlaylistManager _playlistManager;
    private readonly InstrumentSwitcher _instrumentSwitcher;
    private readonly MidiFileConfigManager _midiFileConfigManager;
    private readonly OnlineLibraryService _onlineLibrary;
    private readonly IpcProvider _ipc;
    private readonly IUiNavigator _ui;

    // party chat only; commands are "<command> <args...>", split on whitespace
    private readonly ChatCommandRouter _router = new(DalamudApi.ChatGui, DalamudApi.PluginLog)
    {
        ChannelFilter = type => type == XivChatType.Party,
        TextSelector = message => message.Message.ToString(),
    };

    [AutoPostConstruct]
    private void RegisterCommands()
    {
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

    /// <summary>
    /// Sends "/p &lt;command&gt;" to party chat as typed: every party member with play on multiple devices
    /// on (this client included) runs it. Used by the party command panel in the settings.
    /// </summary>
    internal static void SendPartyCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command) || !DalamudApi.PartyList.IsInParty())
            return;

        Chat.SendMessage($"/p {command.Trim()}");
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
            _config.playOnMultipleDevices = true;
        else if (value == "off")
            _config.playOnMultipleDevices = false;
    }

    // -------------------------

    internal void SendUseChatPlaylistSync(bool isOn)
    {
        if (!_config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2)
        {
            return;
        }

        var str = isOn ? "on" : "off";
        Chat.SendMessage($"/p usechatplaylistsync {str}");
    }

    private void HandleSendUseChatPlaylistSync(string[] args)
    {
        if (!_config.playOnMultipleDevices) return;

        if (args.Length < 1)
            return;

        var value = args[0].ToLower();
        if (value == "on")
            _config.useChatPlaylistSync = true;
        else if (value == "off")
            _config.useChatPlaylistSync = false;
    }

    // -------------------------

    internal void SendSwitchTo(int songIndex)
    {
        if (!_config.playOnMultipleDevices || !DalamudApi.PartyList.IsInParty())
        {
            return;
        }

        Chat.SendMessage($"/p switchto {songIndex + 1}");
    }

    private void HandleSwitchTo(string[] args)
    {
        if (!_config.playOnMultipleDevices || !DalamudApi.PartyList.IsInParty() || args.Length < 1)
            return;

        if (int.TryParse(args[0], out int songIndex))
        {
            _songPlayer.StopLrc();
            _playlistManager.LoadPlayback(songIndex - 1);
            _ui.OpenMainWindow(focus: false);
        }
    }

    // -------------------------

    internal void SendStartEnsemble()
    {
        if (!_config.playOnMultipleDevices)
        {
            return;
        }

        Chat.SendMessage($"/p startensemble");
    }

    private void HandleStartEnsemble(string[] args)
    {
        if (!_config.playOnMultipleDevices || !DalamudApi.PartyList.IsPartyLeader())
            return;

        _ensemble.BeginReadyCheck();
    }

    // -------------------------

    internal void SendStopEnsemble()
    {
        if (!_config.playOnMultipleDevices)
        {
            return;
        }

        Chat.SendMessage($"/p stopensemble");
    }

    private void HandleStopEnsemble(string[] args)
    {
        if (!_config.playOnMultipleDevices || !DalamudApi.PartyList.IsPartyLeader())
            return;

        // StopEnsemble();
        if (_config.playOnMultipleDevices && DalamudApi.PartyList.Length > 1)
        {
            SendClose(_config);
        }
        else if (DalamudApi.PartyList.Length <= 1)
        {
            _songFlow.Close();
            return;
        }
        else
        {
            _ipc.UpdateInstrument(false);
        }
    }

    // -------------------------

    internal void SendPlay()
    {
        if (!_config.playOnMultipleDevices)
        {
            return;
        }

        Chat.SendMessage($"/p play");
    }

    private void HandlePlay(string[] args)
    {
        if (!_config.playOnMultipleDevices)
            return;

        _songFlow.PlayPause();
    }

    // -------------------------

    internal void SendStop()
    {
        if (!_config.playOnMultipleDevices)
        {
            return;
        }

        Chat.SendMessage($"/p stop");
    }

    private void HandleStop(string[] args)
    {
        if (!_config.playOnMultipleDevices)
            return;

        _songFlow.Stop(unequipInstrument: true);
    }

    // -------------------------

    internal void SendRemoveSong(int songIndex)
    {
        if (!_config.playOnMultipleDevices || !_config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || !DalamudApi.PartyList.IsPartyLeader())
        {
            return;
        }

        Chat.SendMessage($"/p playlistremove {songIndex + 1}");
    }

    private void HandleRemoveSong(string[] args)
    {
        if (!_config.playOnMultipleDevices || !_config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || args.Length < 1)
            return;

        if (int.TryParse(args[0], out int songIndex))
        {
            _playlistManager.RemoveSongLocal(songIndex - 1);
        }
    }

    // -------------------------

    internal void SendChangeSongOrder(int songIndex, int targetIndex)
    {
        if (!_config.playOnMultipleDevices || !_config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || !DalamudApi.PartyList.IsPartyLeader())
        {
            return;
        }

        Chat.SendMessage($"/p playlistmove {songIndex + 1} {targetIndex + 1}");
    }

    private void HandleChangeSongOrder(string[] args)
    {
        if (!_config.playOnMultipleDevices || !_config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || args.Length < 2)
            return;

        if (int.TryParse(args[0], out int fromIndex) && int.TryParse(args[1], out int toIndex))
        {
            _playlistManager.MoveSongToIndexLocal(fromIndex - 1, toIndex - 1);
        }
    }

    // -------------------------

    internal void SendChangeSpeed(float speed)
    {
        if (!_config.playOnMultipleDevices || !_config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || !DalamudApi.PartyList.IsPartyLeader())
        {
            return;
        }

        Chat.SendMessage($"/p speed {speed.ToString(CultureInfo.InvariantCulture)}");
    }

    private void HandleChangeSpeed(string[] args)
    {
        if (!_config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2 || args.Length < 1)
            return;

        if (float.TryParse(args[0].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float speed))
        {
            _config.PlaySpeed = Math.Max(0.1f, speed);
        }
    }

    // -------------------------

    internal void SendSetGlobalTranspose(int transpose)
    {
        if (!_config.playOnMultipleDevices || !_config.useChatPlaylistSync || DalamudApi.PartyList.Length < 2 || !DalamudApi.PartyList.IsPartyLeader())
        {
            return;
        }

        Chat.SendMessage($"/p transpose {transpose}");
    }

    private void HandleSetGlobalTranspose(string[] args)
    {
        if (!_config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2 || args.Length < 1)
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
        _songFlow.Close();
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
        _playlistManager.LoadLastPlaylist();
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
        _midiFileConfigManager.LoadDefaultPerformer();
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

        _instrumentSwitcher.SwitchToContinue(instrumentId);
    }

    // -------------------------

    internal void SendDownloadSong(string url)
    {
        if (!DalamudApi.PartyList.IsPartyLeader() || !_config.playOnMultipleDevices || DalamudApi.PartyList.Length < 2)
            return;
        Chat.SendMessage($"/p downloadsong {url}");
    }

    private void HandleDownloadSong(string[] args)
    {
        if (args.Length == 0 || !Uri.TryCreate(args[0], UriKind.Absolute, out var url))
            return;

        // The URL comes from another player's chat message: only accept HTTPS downloads from the known library hosts.
        if (!_onlineLibrary.Endpoints.IsTrustedDownload(url))
        {
            DalamudApi.PluginLog.Warning("Ignored download from untrusted URL: {url}", url);
            return;
        }

        _onlineLibrary.DownloadToPlayback(url);
    }

    // -------------------------

    // Sends /p armsync Name@World so cross-machine party members can arm their heartbeat sync.
    // Uses character name instead of EntityId to avoid exposing internal IDs in party chat.
    internal void SendArmSync()
    {
        if (!_config.UseHeartbeatSync || !DalamudApi.PartyList.IsInParty())
            return;

        var localPlayer = DalamudApi.ObjectTable.LocalPlayer;
        if (localPlayer == null) return;

        var nameWorld = localPlayer.GetPlayerNameWorld() ?? localPlayer.Name.TextValue;

        Chat.SendMessage($"/p armsync \"{nameWorld}\"");
    }

    private void HandleArmSync(string[] args)
    {
        if (!_config.UseHeartbeatSync) return;

        // Resolve the Name@World string to a local EntityId.
        // 0 = accept any performer (fallback when name not found or not provided).
        uint targetEntityId = 0;
        if (args.Length >= 1)
        {
            var nameWorld = args[0];
            targetEntityId = FindEntityIdByNameWorld(nameWorld);
        }

        _ensembleManager.ArmHeartbeatSync(targetEntityId);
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

