namespace MidiBard;

/// <summary>
/// What the services ask of the UI (slash commands, chat, IPC, performance events, server bar),
/// so they don't depend on the window classes.
/// </summary>
internal interface IUiNavigator
{
    void OpenMainWindow(bool focus = true);
    void CloseMainWindow();
    void ToggleMainWindow();
    void ToggleSettingsWindow();
}

internal sealed class UiNavigator(WindowManager windows) : IUiNavigator
{
    public void OpenMainWindow(bool focus = true) => windows.Open<MainWindow>(focus);
    public void CloseMainWindow() => windows.Close<MainWindow>();
    public void ToggleMainWindow() => windows.Toggle<MainWindow>();
    public void ToggleSettingsWindow() => windows.Toggle<SettingsWindow>();
}
