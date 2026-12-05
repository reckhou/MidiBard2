using System;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using MidiBard.Control.MidiControl;
using MidiBard.Control.SongFlow;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Extensions.DryWetMidi;
using MidiBard.Managers;
using MidiBard.Resources;
using MidiBard.Structs;

namespace MidiBard;

public partial class MainWindow : ThemedWindow
{
    private Plugin Plugin { get; }
    private readonly SongImportHelper _importHelper;

    private static readonly Version Version = typeof(MainWindow).Assembly.GetName().Version;

    private readonly DatabaseAccessor _database;
    private readonly TransitionWaits _waits;

    private readonly PlaybackSession _session;
    private readonly EnsembleTiming _timing;

    private readonly PlaylistNavigator _navigator;

    private readonly SongFlowCoordinator _songFlow;


    internal MainWindow(Plugin plugin, DatabaseAccessor database, TransitionWaits waits, PlaybackSession session, EnsembleTiming timing, PlaylistNavigator navigator, SongFlowCoordinator songFlow) : base($"{Plugin.Name} {Version}###MainWindow")
    {
        _database = database;
        _waits = waits;
        Plugin = plugin;
        _songFlow = songFlow;
        _navigator = navigator;
        _session = session;
        _timing = timing;
        _importHelper = new SongImportHelper(plugin, database);
        Size = ImGuiHelpers.ScaledVector2(350, 630);
        SizeCondition = ImGuiCond.FirstUseEver;
        UpdateWindowConfig();
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.None;
        if (!Plugin.Config.AllowMovement)
        {
            Flags |= ImGuiWindowFlags.NoMove;
        }

        if (!Plugin.Config.AllowResize)
        {
            Flags |= ImGuiWindowFlags.NoResize;
        }

        // Flags |= ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize;
        var WindowSizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = ImGuiHelpers.ScaledVector2(350, 100),
            // MaximumSize = ImGuiHelpers.ScaledVector2(350, float.MaxValue)
        };

        SizeConstraints = WindowSizeConstraints;

        var playerName = DalamudApi.PlayerState.CharacterName;
        var playerWorld = DalamudApi.PlayerState.HomeWorld.ValueNullable?.Name.ToString() ?? "";
        var playerInfo = Plugin.Config.hidePlayerInformationFromUi ? "" : $"{playerName}@{playerWorld}";
        var windowName = $"♪ MidiBard 2 v{Plugin.Version} ♪ {playerInfo}###MainWindow";
        this.WindowName = windowName;

        base.PreDraw();
    }

    public override void Draw()
    {
        DrawPlayer();
    }

    private void DrawPlayer()
    {
        var ensembleRunning = AgentPerformanceMetronome.IsEnsembleModeRunning;
        if (Plugin.InputDeviceManager.IsListeningForEvents)
        {
            ImUi.DrawColoredBanner(Language.main_status_listening_midi_device + InputDeviceManager.CurrentInputDevice.DeviceName(), Style.Colors.Violet);
        }

        DrawCurrentPlaylist();
        DrawCurrentPlaying();

        ImGui.Spacing();

        if (!Plugin.Config.miniPlayer)
        {
            SliderProgressBar();
        }
        else
        {
            ProgressBar();
        }

        ImGui.Spacing();

        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGuiHelpers.ScaledVector2(4, 4)))
        {
            DrawButtonPlayPause(ensembleRunning);
            DrawButtonStop();
            DrawButtonFastForward(disabled: ensembleRunning);
            DrawButtonPlayMode();
            DrawButtonShowSettingsWindow();
            DrawButtonShowElements();
            DrawButtonPianoRollVisualization();
            DrawButtonShowEnsembleWindow(disabled: !DalamudApi.PartyList.IsPartyLeader());
        }

        if (!Plugin.Config.miniPlayer)
        {
            ImGui.Separator();
            DrawTrackSelection();
            DrawMusicControlPanel();
            DrawEnsemblePanel();
            if (Plugin.Config.UiShowAdsLinks)
            {
                DrawFooter();
            }
        }
    }

    internal void UpdateWindowConfig()
    {
        RespectCloseHotkey = Plugin.Config.AllowCloseWithEscape;
        TitleBarButtons.Clear();

        TitleBarButtons.Add(new TitleBarButton()
        {
            AvailableClickthrough = false,
            Icon = Plugin.Config.miniPlayer ? FontAwesomeIcon.ExpandAlt : FontAwesomeIcon.CompressAlt,
            ShowTooltip = () => ImUi.ToolTip(Language.main_btn_mini_player),
            Click = _ =>
            {
                Plugin.Config.miniPlayer = !Plugin.Config.miniPlayer;
                this.UpdateWindowConfig();
            }
        });

        if (Plugin.Config.ShowSettingsButton)
        {
            TitleBarButtons.Add(new TitleBarButton()
            {
                AvailableClickthrough = false,
                Icon = FontAwesomeIcon.Cog,
                ShowTooltip = () => ImUi.ToolTip(Language.window_settings),
                Click = _ => Plugin.Windows.Toggle<SettingsWindow>()
            });
        }

        TitleBarButtons.Add(new TitleBarButton()
        {
            AvailableClickthrough = false,
            Icon = FontAwesomeIcon.Heart,
            IconColor = Style.Colors.Red,
            ShowTooltip = () => ImUi.ToolTip("Discord"),
            Click = _ => WindowsApi.OpenUrl("https://discord.gg/ejGt2mXHJM")
        });

#if DEBUG
        TitleBarButtons.Add(new TitleBarButton()
        {
            AvailableClickthrough = false,
            Icon = FontAwesomeIcon.Bug,
            IconColor = Style.Colors.Green,
            // Priority = int.MinValue,
            ShowTooltip = () => ImUi.ToolTip("Debug"),
            Click = _ => Plugin.Windows.Toggle<DebugWindow>()
        });
#endif
    }
}
