using MidiBard.Extensions.Dalamud.Party;

namespace MidiBard;

internal partial class MainWindow
{
    private bool _ensemblePanelVisible = true;

    private void DrawEnsemblePanel()
    {
        if (!Config.UiShowEnsemblePanel) return;
        if (!_ensemblePanelVisible) return;
        if (!DalamudApi.PartyList.IsPartyLeader()) return;

        Windows.Get<EnsembleWindow>().DrawEnsemblePannel(useSmallSize: true, instrumentIconSize: 23f);
    }
}
