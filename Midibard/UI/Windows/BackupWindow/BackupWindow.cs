using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using MidiBard.Ipc;
using MidiBard.Resources;

namespace MidiBard;

internal class BackupWindow : ThemedWindow
{
    private const string RestorePopupId = "##RestoreConfirmPopup";

    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private FileDialogService FileDialogService { get; }

    private readonly MessageBanner _messageDisplay = new();
    private List<BackupInfo> _backups = new();

    // Long-running database operation (create / restore): disables the window meanwhile.
    private volatile bool _busy;
    private volatile string? _progress;

    // Selection + content summaries
    private string? _selectedPath;
    private BackupSummary? _selectedSummary;
    private string? _selectedError;
    private bool _selectedLoading;
    private BackupSummary? _currentSummary;

    // Pending restore (from the list or from an imported file)
    private string _pendingRestorePath = string.Empty;
    private BackupSummary? _pendingRestoreSummary;
    private bool _pendingRestoreIsExternal;
    private volatile bool _openRestorePopup;

    private readonly DatabaseAccessor _database;

    public BackupWindow(Configuration config, IpcProvider ipcProvider, FileDialogService fileDialogService, DatabaseAccessor database) : base($"{Plugin.Name} Backup###BackupWindow")
    {
        _database = database;
        Config = config;
        IpcProvider = ipcProvider;
        FileDialogService = fileDialogService;
        Size = ImGuiHelpers.ScaledVector2(560, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = ImGuiHelpers.ScaledVector2(440, 380),
        };
    }

    public override void OnOpen()
    {
        base.OnOpen();
        ReloadBackups();
        RefreshCurrentSummary();
    }

    public override void Draw()
    {
        _messageDisplay.Draw();

        var progress = _progress;
        if (_busy && progress != null)
            ImGui.TextColored(Style.Colors.Violet, progress);

        using (ImRaii.Disabled(_busy))
        {
            DrawFolderSection();
            ImGuiHelpers.ScaledDummy(0, 2);
            ImGui.Separator();
            ImGuiHelpers.ScaledDummy(0, 2);

            DrawRetentionSection();
            ImGuiHelpers.ScaledDummy(0, 2);
            ImGui.Separator();
            ImGuiHelpers.ScaledDummy(0, 2);

            DrawActions();
            ImGuiHelpers.ScaledDummy(0, 2);

            DrawBackupTable();
            DrawDetails();
        }

        if (_openRestorePopup)
        {
            _openRestorePopup = false;
            ImGui.OpenPopup(RestorePopupId);
        }

        DrawRestoreConfirmPopup();
    }

    //  sections

    private void DrawFolderSection()
    {
        ImGui.Text(Language.backup_folder_label);

        float buttonWidth = Style.Dimensions.ButtonLarge.X * 2 + ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(-buttonWidth - ImGui.GetStyle().ItemSpacing.X);
        var folder = Config.DefaultBackupFolder;
        using (ImRaii.Disabled())
        {
            ImGui.InputText("##BackupFolderPath", ref folder, 512, ImGuiInputTextFlags.ReadOnly);
        }

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Folder, "##BtnPickBackupFolder", Language.backup_pick_folder, size: Style.Dimensions.ButtonLarge))
            _ = PickFolderAsync();

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.FolderOpen, "##BtnOpenBackupFolder", Language.common_action_open_folder, size: Style.Dimensions.ButtonLarge))
            WindowsApi.OpenFolder(Config.DefaultBackupFolder);

        var backupOnInit = Config.BackupOnInit;
        if (ImGui.Checkbox(Language.backup_auto_on_startup + "##BackupOnInit", ref backupOnInit))
        {
            Config.BackupOnInit = backupOnInit;
            IpcProvider.SyncAllSettings();
        }
        ImUi.HelpMarker(Language.backup_auto_on_startup_tooltip);
    }

    private void DrawRetentionSection()
    {
        var cfg = Config;

        ImGui.AlignTextToFramePadding();
        ImGui.Text(Language.backup_max_count_label);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 80);
        var maxCount = cfg.MaxBackupCount;
        if (ImGui.InputInt("##MaxBackupCount", ref maxCount, 1, 1, default, ImGuiInputTextFlags.AutoSelectAll))
        {
            cfg.MaxBackupCount = Math.Max(1, maxCount);
            IpcProvider.SyncAllSettings();
        }

        ImGui.SameLine();
        ImGui.Text(Language.backup_daily_days_label);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 80);
        var days = cfg.BackupDailyRetentionDays;
        if (ImGui.InputInt("##BackupDailyDays", ref days, 1, 1, default, ImGuiInputTextFlags.AutoSelectAll))
        {
            cfg.BackupDailyRetentionDays = Math.Clamp(days, 0, 365);
            IpcProvider.SyncAllSettings();
        }
        ImUi.HelpMarker(Language.backup_retention_tooltip);

        // Cleanup is never applied while typing (lowering the count would delete immediately):
        // show what would be removed and let the user apply it explicitly.
        var pending = BackupRetentionPolicy.SelectForDeletion(
            _backups, cfg.MaxBackupCount, cfg.BackupDailyRetentionDays, DateTime.Now).Count;
        if (pending > 0)
        {
            ImGui.TextColored(Style.Colors.Orange, string.Format(Language.backup_cleanup_pending, pending));
            ImGui.SameLine();
            if (ImGui.SmallButton(Language.backup_cleanup_apply + "##BackupCleanupNow") && ImGui.GetIO().KeyCtrl)
            {
                BackupService.ApplyRetention(cfg.DefaultBackupFolder, cfg.MaxBackupCount, cfg.BackupDailyRetentionDays);
                ReloadBackups();
            }
            ImUi.ToolTip(Language.common_tooltip_confirm);
        }
    }

    private void DrawActions()
    {
        if (ImGui.Button(Language.backup_create + "##CreateBackupBtn"))
            CreateBackup();

        ImGui.SameLine();
        if (ImGui.Button(Language.backup_import + "##ImportBackupBtn"))
            PickImportFile();
        ImUi.ToolTip(Language.backup_import_tooltip);

        ImGui.SameLine(ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - Style.Dimensions.ButtonLarge.X);
        if (ImUi.IconButtonStyled(FontAwesomeIcon.Sync, ImUiTone.Success, "##RefreshBackupList", Language.backup_refresh))
        {
            ReloadBackups();
            RefreshCurrentSummary();
        }
    }

    private void DrawBackupTable()
    {
        ImGui.Text(string.Format(Language.backup_list_title, _backups.Count));

        var detailsHeight = ImGui.GetTextLineHeightWithSpacing() * 4 + ImGui.GetStyle().WindowPadding.Y * 2;
        using var child = ImRaii.Child("##BackupListScrollable", new Vector2(0, -detailsHeight), true);
        if (!child) return;

        if (_backups.Count == 0)
        {
            ImGui.TextDisabled(Language.backup_none);
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingFixedFit;
        using var table = ImRaii.Table("##BackupTable", 4, flags);
        if (!table) return;

        var actionsWidth = (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X) * 3;
        ImGui.TableSetupColumn(Language.backup_col_date, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn(Language.backup_col_type, ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn(Language.backup_col_size, ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed, actionsWidth);
        ImGui.TableHeadersRow();

        foreach (var backup in _backups.ToList())
        {
            ImGui.TableNextRow();
            using var id = ImRaii.PushId(backup.FullName);

            ImGui.TableNextColumn();
            var selected = backup.FullName == _selectedPath;
            var label = $"{backup.CreatedAt:yyyy-MM-dd HH:mm:ss}  ({FormatRelative(backup.CreatedAt)})";
            if (ImGui.Selectable(label + "##sel", selected,
                    ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap))
                SelectBackup(backup.FullName);
            if (ImGui.IsItemHovered())
                ImUi.ToolTip(backup.Name);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(KindLabel(backup.Kind));

            ImGui.TableNextColumn();
            ImGui.TextDisabled(FormatFileSize(backup.Length));

            ImGui.TableNextColumn();
            if (ImUi.IconButton(FontAwesomeIcon.Thumbtack, "##pin",
                    backup.Pinned ? Language.backup_unpin : Language.backup_pin,
                    color: backup.Pinned ? Style.Colors.Yellow : Style.Colors.Gray))
                TogglePin(backup);

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.Undo, "##restore", Language.backup_restore))
                RequestRestore(backup.FullName, external: false);

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, "##delete", Language.common_tooltip_confirm)
                && ImGui.GetIO().KeyCtrl)
                DeleteBackup(backup.FullName);
        }
    }

    private void DrawDetails()
    {
        using var child = ImRaii.Child("##BackupDetails", Vector2.Zero, true);
        if (!child) return;

        ImGui.TextDisabled(Language.backup_current_db + ":");
        ImGui.SameLine();
        ImGui.TextUnformatted(_currentSummary is { } current ? FormatSummary(current, null) : "-");

        if (_selectedPath == null)
        {
            ImGui.TextDisabled(Language.backup_select_hint);
            return;
        }

        ImGui.TextDisabled(Language.backup_selected + ":");
        ImGui.SameLine();
        if (_selectedLoading)
            ImGui.TextDisabled(Language.backup_reading);
        else if (_selectedError != null)
            ImGui.TextColored(Style.Colors.RedVivid, _selectedError);
        else if (_selectedSummary is { } summary)
            ImGui.TextUnformatted(FormatSummary(summary, _currentSummary));

        ImGui.TextDisabled(Path.GetFileName(_selectedPath));
    }

    private void DrawRestoreConfirmPopup()
    {
        ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(400, 0));
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popUp = ImRaii.Popup(RestorePopupId);
        if (!popUp) return;

        ImGui.Text(Language.backup_restore_title);
        ImGui.Separator();
        ImGui.TextColored(Style.Colors.Red, Language.backup_restore_warning);
        ImGui.TextWrapped(_pendingRestoreIsExternal
            ? _pendingRestorePath
            : Path.GetFileName(_pendingRestorePath));
        if (_pendingRestoreSummary is { } summary)
            ImGui.TextUnformatted(FormatSummary(summary, _currentSummary));

        ImGui.Spacing();
        ImGui.TextWrapped(Language.backup_restore_undo_hint);
        ImGui.TextWrapped(Language.backup_restore_clients_hint);
        ImGui.Spacing();

        // A pre-restore snapshot is always taken, so a single click is enough here.
        if (ImGui.Button(Language.backup_restore + "##RestoreConfirmBtn"))
        {
            RestoreBackup(_pendingRestorePath);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button(Language.common_action_cancel + "##RestoreCancelBtn"))
            ImGui.CloseCurrentPopup();
    }

    //  operations

    private void CreateBackup()
    {
        var cfg = Config;
        var dbPath = BackupService.GetDatabasePath(cfg.defaultPlaylistFolder);
        if (!File.Exists(dbPath))
        {
            _messageDisplay.ShowError(Language.backup_msg_db_not_found);
            return;
        }

        RunDatabaseOperation(Language.backup_progress_creating, () =>
        {
            var result = BackupService.CreateBackup(
                dbPath, cfg.DefaultBackupFolder, cfg.MaxBackupCount, cfg.BackupDailyRetentionDays,
                BackupKind.Manual);
            return result.Path != null
                ? (true, string.Format(Language.backup_msg_created, Path.GetFileName(result.Path)))
                : (false, result.SkipReason ?? Language.backup_msg_failed);
        });
    }

    private void RestoreBackup(string backupPath)
    {
        if (!File.Exists(backupPath))
        {
            _messageDisplay.ShowError(Language.backup_msg_file_not_found);
            return;
        }

        var cfg = Config;
        var dbPath = BackupService.GetDatabasePath(cfg.defaultPlaylistFolder);

        RunDatabaseOperation(Language.backup_progress_restoring, () =>
        {
            var preRestore = BackupService.RestoreBackup(
                backupPath, dbPath, cfg.DefaultBackupFolder, cfg.MaxBackupCount, cfg.BackupDailyRetentionDays);
            var name = Path.GetFileName(backupPath);
            return (true, preRestore != null
                ? string.Format(Language.backup_msg_restored, name, Path.GetFileName(preRestore))
                : string.Format(Language.backup_msg_restored_no_snapshot, name));
        });
    }

    /// <summary>
    /// Disconnects every client, runs <paramref name="operation"/> on a worker thread and
    /// reconnects. The backup service itself waits for exclusive file access, so the short
    /// delay only gives clients time to process the disconnect message.
    /// </summary>
    private void RunDatabaseOperation(string progressLabel, Func<(bool Ok, string Message)> operation)
    {
        if (_busy) return;
        _busy = true;
        _progress = Language.backup_progress_disconnecting;

        _ = Task.Run(async () =>
        {
            try
            {
                IpcProvider.BroadcastDisconnectDatabase();
                await Task.Delay(1000);

                _progress = progressLabel;
                var (ok, message) = operation();
                if (ok) _messageDisplay.ShowSuccess(message);
                else _messageDisplay.ShowError(message);
            }
            catch (InvalidDataException ex)
            {
                _messageDisplay.ShowError(ex.Message);
            }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Error(ex, "[Backup] Database operation failed");
                _messageDisplay.ShowError(Language.backup_msg_failed);
            }
            finally
            {
                _progress = Language.backup_progress_reconnecting;
                try { IpcProvider.BroadcastReconnectDatabase(); }
                catch (Exception ex) { DalamudApi.PluginLog.Error(ex, "[Backup] Failed to reconnect database"); }

                ReloadBackups();
                RefreshCurrentSummary();
                _progress = null;
                _busy = false;
            }
        });
    }

    private void RequestRestore(string path, bool external, BackupSummary? summary = null)
    {
        _pendingRestorePath = path;
        _pendingRestoreIsExternal = external;
        _pendingRestoreSummary = summary ?? (path == _selectedPath ? _selectedSummary : null);
        _openRestorePopup = true;
    }

    private void PickImportFile()
    {
        FileDialogService.FileDialogManager.OpenFileDialog(
            Language.backup_dialog_import, ".db",
            (result, paths) =>
            {
                if (!result || paths.Count == 0) return;
                var path = paths[0];

                // Validate before offering the restore, so a wrong file is rejected up front.
                _ = Task.Run(() =>
                {
                    try
                    {
                        var summary = BackupService.ReadSummary(path);
                        RequestRestore(path, external: true, summary);
                    }
                    catch (InvalidDataException ex)
                    {
                        _messageDisplay.ShowError(ex.Message);
                    }
                    catch (Exception ex)
                    {
                        DalamudApi.PluginLog.Error(ex, "[Backup] Failed to read import file");
                        _messageDisplay.ShowError(Language.backup_msg_failed);
                    }
                });
            },
            1, Config.DefaultBackupFolder);
    }

    private async Task PickFolderAsync()
    {
        var tcs = new TaskCompletionSource<string?>();

        FileDialogService.FileDialogManager.OpenFolderDialog(
            Language.backup_dialog_pick_folder,
            (result, path) => tcs.TrySetResult(result && Directory.Exists(path) ? path : null),
            Config.DefaultBackupFolder);

        var selected = await tcs.Task;
        if (selected == null) return;

        var previous = Config.DefaultBackupFolder;
        Config.DefaultBackupFolder = selected;
        IpcProvider.SyncAllSettings();

        // Bring existing backups along, otherwise they silently disappear from the list.
        var moved = await Task.Run(() => BackupService.MoveBackups(previous, selected));
        if (moved > 0)
            _messageDisplay.ShowSuccess(string.Format(Language.backup_msg_moved, moved));

        ReloadBackups();
    }

    private void TogglePin(BackupInfo backup)
    {
        try
        {
            var newPath = BackupService.SetPinned(backup.FullName, !backup.Pinned);
            if (_selectedPath == backup.FullName)
                _selectedPath = newPath;
            ReloadBackups();
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "[Backup] Failed to pin backup");
            _messageDisplay.ShowError(Language.backup_msg_failed);
        }
    }

    private void DeleteBackup(string backupPath)
    {
        try
        {
            if (!File.Exists(backupPath))
            {
                _messageDisplay.ShowError(Language.backup_msg_file_not_found);
                return;
            }

            File.Delete(backupPath);
            DalamudApi.PluginLog.Information($"[Backup] Deleted: {backupPath}");
            if (_selectedPath == backupPath)
                _selectedPath = null;
            ReloadBackups();
            _messageDisplay.ShowSuccess(string.Format(Language.backup_msg_deleted, Path.GetFileName(backupPath)));
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "[Backup] Failed to delete backup");
            _messageDisplay.ShowError(Language.backup_msg_failed);
        }
    }

    private void SelectBackup(string path)
    {
        _selectedPath = path;
        _selectedSummary = null;
        _selectedError = null;
        _selectedLoading = true;

        _ = Task.Run(() =>
        {
            BackupSummary? summary = null;
            string? error = null;
            try { summary = BackupService.ReadSummary(path); }
            catch (InvalidDataException ex) { error = ex.Message; }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Warning(ex, $"[Backup] Failed to read {path}");
                error = Language.backup_msg_failed;
            }

            if (_selectedPath != path) return; // selection changed meanwhile
            _selectedSummary = summary;
            _selectedError = error;
            _selectedLoading = false;
        });
    }

    private void RefreshCurrentSummary()
    {
        _ = Task.Run(() =>
        {
            try { _currentSummary = _database.Current?.ReadSummary(); }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Debug($"[Backup] Could not read current database summary: {ex.Message}");
                _currentSummary = null;
            }
        });
    }

    private void ReloadBackups()
    {
        try { _backups = BackupService.GetBackups(Config.DefaultBackupFolder); }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Warning(ex, "[Backup] Failed to list backups");
            _backups = new();
        }
    }

    //  formatting

    private static string KindLabel(BackupKind kind) => kind switch
    {
        BackupKind.Manual => Language.backup_kind_manual,
        BackupKind.Startup => Language.backup_kind_startup,
        BackupKind.PreRestore => Language.backup_kind_prerestore,
        _ => Language.backup_kind_legacy,
    };

    private static string FormatSummary(BackupSummary summary, BackupSummary? compareTo)
    {
        static string Delta(int value, int? reference)
        {
            if (reference is not { } r || r == value) return string.Empty;
            return value > r ? $" (+{value - r})" : $" (-{r - value})";
        }

        return string.Format(
            Language.backup_summary_format,
            summary.Playlists + Delta(summary.Playlists, compareTo?.Playlists),
            summary.Songs + Delta(summary.Songs, compareTo?.Songs),
            summary.Tags + Delta(summary.Tags, compareTo?.Tags));
    }

    private static string FormatRelative(DateTime time)
    {
        var elapsed = DateTime.Now - time;
        if (elapsed.TotalMinutes < 1) return Language.backup_time_just_now;
        if (elapsed.TotalHours < 1) return string.Format(Language.backup_time_minutes, (int)elapsed.TotalMinutes);
        if (elapsed.TotalDays < 1) return string.Format(Language.backup_time_hours, (int)elapsed.TotalHours);
        return string.Format(Language.backup_time_days, (int)elapsed.TotalDays);
    }

    private static string FormatFileSize(long bytes) =>
        bytes < 1024 * 1024
            ? $"{bytes / 1024.0:F1} KB"
            : $"{bytes / (1024.0 * 1024):F1} MB";
}
