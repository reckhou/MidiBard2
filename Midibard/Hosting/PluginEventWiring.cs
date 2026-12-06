using System.Threading;
using System.Threading.Tasks;

using MidiBard.Control.SongFlow;
using MidiBard.Managers;
using MidiBard.RemoteControl;

namespace MidiBard.Hosting;

/// <summary>
/// Connects service events whose publisher and listener don't know each other:
/// the ensemble start and end (EnsembleManager) and the remote playback events (song requests).
/// Subscribed while the host runs.
/// </summary>
internal sealed class PluginEventWiring(
    EnsembleManager ensembleManager,
    RemotePlaybackLifecycle lifecycle,
    SongRequestService songRequests,
    SongFlowCoordinator songFlow) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        lifecycle.Events.Published += songRequests.OnPlaybackEvent;
        ensembleManager.EnsembleStarted += lifecycle.OnEnsembleStarted;
        ensembleManager.EnsembleEnded += OnEnsembleEnded;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        ensembleManager.EnsembleEnded -= OnEnsembleEnded;
        ensembleManager.EnsembleStarted -= lifecycle.OnEnsembleStarted;
        lifecycle.Events.Published -= songRequests.OnPlaybackEvent;
        return Task.CompletedTask;
    }

    private void OnEnsembleEnded() => _ = songFlow.OnEnsembleEnded();
}
