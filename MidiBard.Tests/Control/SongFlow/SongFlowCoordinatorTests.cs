using System.Diagnostics;

using Dalamud.Plugin.Services;

using Microsoft.Extensions.Time.Testing;

using MidiBard.Control.SongFlow;
using MidiBard.Playlist;
using MidiBard.Tests.Infrastructure;

using Moq;

using PlaylistModel = MidiBard.Playlist.Playlist;

namespace MidiBard.Tests.Control.SongFlow;

public class SongFlowCoordinatorTests
{
    private static readonly Guid PlaybackId = Guid.NewGuid();

    private readonly FakeTimeProvider _time = new();
    private readonly Configuration _config = NewConfiguration();

    private static Configuration NewConfiguration()
    {
        DalamudTestSetup.Initialize();
        return new Configuration
        {
            SecondsBetweenTracks = 3,
            EnsembleIndicatorDelay = 4,
            EnsembleStopDelay = 1,
            PlayMode = (int)PlayMode.ListRepeat,
            StopPlayingWhenEnsembleEnds = true,
            UnequipInstrumentsOnEnsembleEnd = true,
        };
    }

    private readonly TransitionWaits _waits;
    private readonly PlaylistNavigator _navigator = new();
    private readonly FakeHost _host = new();
    private readonly SongFlowCoordinator _flow;
    private readonly List<SongFlowState> _states = [];

    public SongFlowCoordinatorTests()
    {
        _waits = new TransitionWaits(_time);
        _navigator.SetPlaylist(new PlaylistModel
        {
            Name = "Test",
            Songs = Enumerable.Range(1, 3)
                .Select(id => new PlaylistSong { Song = new Song { Id = id, Name = $"Song {id}" } })
                .ToList(),
        });
        _navigator.SelectSong(0);
        _flow = new SongFlowCoordinator(_config, _waits, _navigator, _host, Mock.Of<IPluginLog>());
        _flow.StateChanged += _states.Add;
    }

    // ==================== Solo ====================

    [Fact]
    public async Task Solo_WaitsTheGapThenPlaysTheNextSong()
    {
        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);

        _flow.State.ShouldBe(SongFlowState.SongGap);
        _flow.IsBetweenSongs.ShouldBeTrue();
        _host.SongsFinished.ShouldBe(1);
        _host.SongChanges.ShouldBeEmpty();

        _time.Advance(TimeSpan.FromSeconds(3));
        await finished;

        _host.SongChanges.ShouldBe([(1, true)]);
        _flow.State.ShouldBe(SongFlowState.Idle);
        _states.ShouldBe([SongFlowState.SongGap, SongFlowState.LoadingNext, SongFlowState.Idle]);
        _host.TransitionStepsEnded.ShouldBe(1);
    }

    [Fact]
    public async Task Solo_CancelDuringTheGap_StopsWithoutLoading()
    {
        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);

        _waits.SongGap.Cancel();
        await finished;

        _host.SongChanges.ShouldBeEmpty();
        _flow.State.ShouldBe(SongFlowState.Idle);
        _host.TransitionStepsEnded.ShouldBe(1);
    }

    [Fact]
    public async Task Solo_SkipDuringTheGap_PlaysTheNextSongAtOnce()
    {
        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);

        _waits.SongGap.Skip();
        await finished;

        _host.SongChanges.ShouldBe([(1, true)]);
    }

    [Fact]
    public async Task Solo_RequestQueuedDuringTheGap_PlaysTheRequest()
    {
        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);

        // A request arriving now sees the plugin between songs and leaves it to this flow.
        _flow.IsBetweenSongs.ShouldBeTrue();
        _host.NextRequest = 2;

        _time.Advance(TimeSpan.FromSeconds(3));
        await finished;

        _host.SongChanges.ShouldBe([(2, true)]);
    }

    [Fact]
    public async Task Solo_SingleRepeat_ReplaysTheSong()
    {
        _config.PlayMode = (int)PlayMode.SingleRepeat;
        _config.SecondsBetweenTracks = 0;

        await _flow.OnPlaybackFinished(PlaybackId);

        _host.Replays.ShouldBe(1);
        _host.SongChanges.ShouldBeEmpty();
    }

    [Fact]
    public async Task Finished_ForAPlaybackAlreadyCompleted_IsIgnored()
    {
        _host.CompletePlaybackResult = false;

        await _flow.OnPlaybackFinished(PlaybackId);

        _host.SongsFinished.ShouldBe(0);
        _host.TransitionStepsEnded.ShouldBe(0);
        _states.ShouldBeEmpty();
    }

    [Fact]
    public async Task Solo_InAParty_StillAdvances()
    {
        _host.IsInParty = true;

        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);
        _time.Advance(TimeSpan.FromSeconds(3));
        await finished;

        _host.SongChanges.ShouldBe([(1, true)]);
    }

    [Fact]
    public async Task Solo_SyncedToThePartyLeader_LeavesItToTheLeader()
    {
        _host.IsInParty = true;
        _host.UsesChatPlaylistSync = true;

        await _flow.OnPlaybackFinished(PlaybackId);

        _host.SongsFinished.ShouldBe(0);
        _host.SongChanges.ShouldBeEmpty();
        _flow.State.ShouldBe(SongFlowState.Idle);
        _host.TransitionStepsEnded.ShouldBe(1);
    }

    // ==================== Ensemble ====================

    [Fact]
    public async Task EnsembleLeader_StopsTheEnsembleAfterTheAudioTail_ThenAdvancesWhenItEnds()
    {
        _host.IsEnsembleRunning = true;
        _host.IsInParty = true;
        _host.IsPartyLeader = true;

        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.EnsembleTail.IsWaiting);
        _flow.State.ShouldBe(SongFlowState.EnsembleTail);
        _waits.EnsembleTail.Duration.ShouldBe(TimeSpan.FromSeconds(5));

        _time.Advance(TimeSpan.FromSeconds(5));
        await finished;

        _host.EnsemblesStopped.ShouldBe(1);
        _flow.State.ShouldBe(SongFlowState.EnsembleSongFinished);
        _flow.IsBetweenSongs.ShouldBeTrue();

        // The game ends the ensemble.
        _host.IsEnsembleRunning = false;
        var advance = _flow.OnEnsembleEnded();

        _host.EnsembleStoppedNotifications.ShouldBe(1);
        _host.Pauses.ShouldBe(1);
        _host.Unequips.ShouldBe(1);
        _host.TryCompleteEarlyCalls.ShouldBe(0);

        await WaitUntil(() => _waits.EnsembleGap.IsWaiting);
        _flow.State.ShouldBe(SongFlowState.EnsembleGap);
        _waits.EnsembleGap.Duration.ShouldBe(TimeSpan.FromSeconds(3));

        _time.Advance(TimeSpan.FromSeconds(3));
        await advance;

        _host.EnsembleLoads.ShouldBe([1]);
        _host.ReadyChecks.ShouldBe(1);
        _flow.State.ShouldBe(SongFlowState.Idle);
    }

    [Fact]
    public async Task EnsembleGap_IsAtLeastTheMinimum()
    {
        _config.SecondsBetweenTracks = 0;
        await FinishEnsembleSongAsNonLeaderAsync();
        _host.IsPartyLeader = true;

        var advance = _flow.OnEnsembleEnded();
        await WaitUntil(() => _waits.EnsembleGap.IsWaiting);

        _waits.EnsembleGap.Duration.ShouldBe(SongFlowCoordinator.MinEnsembleGap);
        _time.Advance(SongFlowCoordinator.MinEnsembleGap);
        await advance;
        _host.ReadyChecks.ShouldBe(1);
    }

    [Fact]
    public async Task EnsembleEndedByOthersDuringTheTail_DoesNotStopIt_AndStillAdvances()
    {
        _host.IsEnsembleRunning = true;
        _host.IsInParty = true;
        _host.IsPartyLeader = true;

        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.EnsembleTail.IsWaiting);

        _host.IsEnsembleRunning = false;
        var advance = _flow.OnEnsembleEnded();
        await finished;

        _host.EnsemblesStopped.ShouldBe(0);
        _waits.EnsembleTail.IsWaiting.ShouldBeFalse();
        await WaitUntil(() => _waits.EnsembleGap.IsWaiting);
        _flow.State.ShouldBe(SongFlowState.EnsembleGap);

        _time.Advance(TimeSpan.FromSeconds(3));
        await advance;
        _host.ReadyChecks.ShouldBe(1);
    }

    [Fact]
    public async Task EnsembleMember_FinishedSong_ReturnsToIdleWhenTheEnsembleEnds()
    {
        await FinishEnsembleSongAsNonLeaderAsync();

        _host.EnsemblesStopped.ShouldBe(0);
        _flow.State.ShouldBe(SongFlowState.EnsembleSongFinished);

        await _flow.OnEnsembleEnded();

        _flow.State.ShouldBe(SongFlowState.Idle);
        _host.EnsembleLoads.ShouldBeEmpty();
        _host.ReadyChecks.ShouldBe(0);
    }

    [Fact]
    public async Task EnsembleEndedWithNotesLeft_DoesNotAdvance()
    {
        _host.IsInParty = true;
        _host.IsPartyLeader = true;
        _host.TryCompleteEarlyResult = false;

        await _flow.OnEnsembleEnded();

        _host.TryCompleteEarlyCalls.ShouldBe(1);
        _host.SongsFinished.ShouldBe(0);
        _host.EnsembleStoppedNotifications.ShouldBe(1);
        _flow.State.ShouldBe(SongFlowState.Idle);
        _states.ShouldBeEmpty();
    }

    [Fact]
    public async Task EnsembleEndedInTheSilentTail_FinishesTheSong_AndAdvances()
    {
        _host.IsInParty = true;
        _host.IsPartyLeader = true;
        _host.TryCompleteEarlyResult = true;

        var advance = _flow.OnEnsembleEnded();

        _host.SongsFinished.ShouldBe(1);
        _host.TryCompleteEarlyAudioLag.ShouldBe(TimeSpan.FromSeconds(4));
        await WaitUntil(() => _waits.EnsembleGap.IsWaiting);

        _time.Advance(TimeSpan.FromSeconds(3));
        await advance;
        _host.EnsembleLoads.ShouldBe([1]);
        _host.ReadyChecks.ShouldBe(1);
    }

    [Fact]
    public async Task EnsembleAdvance_PlaysAQueuedRequest()
    {
        await FinishEnsembleSongAsNonLeaderAsync();
        _host.IsPartyLeader = true;
        _host.NextRequest = 2;

        var advance = _flow.OnEnsembleEnded();
        await WaitUntil(() => _waits.EnsembleGap.IsWaiting);
        _time.Advance(TimeSpan.FromSeconds(3));
        await advance;

        _host.EnsembleLoads.ShouldBe([2]);
        _host.ReadyChecks.ShouldBe(1);
    }

    [Fact]
    public async Task EnsembleAdvance_CanceledGap_DoesNotLoad()
    {
        await FinishEnsembleSongAsNonLeaderAsync();
        _host.IsPartyLeader = true;

        var advance = _flow.OnEnsembleEnded();
        await WaitUntil(() => _waits.EnsembleGap.IsWaiting);
        _waits.CancelEnsemble();
        await advance;

        _host.EnsembleLoads.ShouldBeEmpty();
        _host.ReadyChecks.ShouldBe(0);
        _flow.State.ShouldBe(SongFlowState.Idle);
    }

    [Fact]
    public async Task SongOutlivingTheEnsemble_DoesNotStartTheSoloAdvance()
    {
        _host.IsInParty = true;
        _host.IsPlaybackRunning = true;
        await _flow.OnEnsembleEnded();

        await _flow.OnPlaybackFinished(PlaybackId);

        _host.SongChanges.ShouldBeEmpty();
        _flow.State.ShouldBe(SongFlowState.Idle);
    }

    // ==================== User commands ====================

    [Fact]
    public async Task PlayPause_DuringTheGap_SkipsIt()
    {
        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);

        _flow.PlayPause();
        await finished;

        _host.Toggles.ShouldBe(0);
        _host.SongChanges.ShouldBe([(1, true)]);
    }

    [Fact]
    public void PlayPause_OtherwiseToggles()
    {
        _flow.PlayPause();

        _host.Toggles.ShouldBe(1);
    }

    [Fact]
    public async Task Stop_DuringTheGap_CancelsTheNextSongOnly()
    {
        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);

        _flow.Stop();
        await finished;

        _host.Stops.ShouldBe(0);
        _host.SongChanges.ShouldBeEmpty();
        _host.Unequips.ShouldBe(0);
        _host.UnequipBroadcasts.ShouldBe(1);
    }

    [Fact]
    public async Task Stop_DuringTheEnsembleGap_StopsAndCancelsTheAdvance()
    {
        await FinishEnsembleSongAsNonLeaderAsync();
        _host.IsPartyLeader = true;
        var advance = _flow.OnEnsembleEnded();
        await WaitUntil(() => _waits.EnsembleGap.IsWaiting);

        _flow.Stop();
        await advance;

        _host.Stops.ShouldBe(1);
        _host.EnsembleLoads.ShouldBeEmpty();
        _host.ReadyChecks.ShouldBe(0);
        _flow.State.ShouldBe(SongFlowState.Idle);
    }

    [Fact]
    public async Task Play_DuringTheGap_SkipsIt()
    {
        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);

        _flow.Play();
        await finished;

        _host.Plays.ShouldBe(0);
        _host.SongChanges.ShouldBe([(1, true)]);
    }

    [Fact]
    public void Play_And_Pause_OtherwiseGoToThePlayer()
    {
        _flow.Play();
        _flow.Pause();

        _host.Plays.ShouldBe(1);
        _host.Pauses.ShouldBe(1);
    }

    [Fact]
    public void Stop_WithUnequip_UnequipsThisClient()
    {
        _flow.Stop(unequipInstrument: true);

        _host.Stops.ShouldBe(1);
        _host.Unequips.ShouldBe(1);
        _host.UnequipBroadcasts.ShouldBe(1);
    }

    [Fact]
    public async Task Close_DuringTheGap_CancelsItAndStopsEverything()
    {
        var finished = _flow.OnPlaybackFinished(PlaybackId);
        await WaitUntil(() => _waits.SongGap.IsWaiting);

        _flow.Close();
        await finished;

        _host.SongChanges.ShouldBeEmpty();
        _host.Stops.ShouldBe(1);
        _host.Unequips.ShouldBe(1);
        _host.UnequipBroadcasts.ShouldBe(0);
    }

    [Fact]
    public async Task Next_FollowsThePlayModeAndKeepsPlaying()
    {
        _host.IsPlaybackRunning = true;

        await _flow.Next();

        _host.SongChanges.ShouldBe([(1, true)]);
    }

    [Fact]
    public async Task Next_PlaysAPendingRequestFirst()
    {
        _host.NextRequest = 2;

        await _flow.Next();

        _host.SongChanges.ShouldBe([(2, false)]);
    }

    [Fact]
    public async Task Prev_LoadsThePreviousSong()
    {
        _navigator.SelectSong(2);

        await _flow.Prev();

        _host.SongChanges.ShouldBe([(1, false)]);
    }

    [Fact]
    public async Task LoadPlaylistSong_IsRefusedDuringAnEnsembleOrOutOfRange()
    {
        (await _flow.LoadPlaylistSong(5)).ShouldBeFalse();

        _host.IsEnsembleRunning = true;
        (await _flow.LoadPlaylistSong(1)).ShouldBeFalse();

        _host.Loads.ShouldBeEmpty();
        _host.ChatLoads.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadPlaylistSong_GoesThroughPartyChatWhenPlayingOnMultipleDevices(bool chat)
    {
        _host.UsesChatPlaylistSync = chat;

        (await _flow.LoadPlaylistSong(1)).ShouldBeTrue();

        (chat ? _host.ChatLoads : _host.Loads).ShouldBe([1]);
        (chat ? _host.Loads : _host.ChatLoads).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true, true, (int)PlaybackStartMode.Ensemble)]
    [InlineData(false, true, (int)PlaybackStartMode.Solo)]
    [InlineData(false, false, (int)PlaybackStartMode.None)]
    public void StartLoadedPlayback_StartsTheWayThisClientCan(bool canStartEnsemble, bool canPlay, int expectedMode)
    {
        var expected = (PlaybackStartMode)expectedMode;
        _host.StartAvailability = (canStartEnsemble, canPlay);
        var beforeEnsemble = 0;

        _flow.StartLoadedPlayback(() => beforeEnsemble++).ShouldBe(expected);

        beforeEnsemble.ShouldBe(expected == PlaybackStartMode.Ensemble ? 1 : 0);
        _host.ReadyChecks.ShouldBe(expected == PlaybackStartMode.Ensemble ? 1 : 0);
        _host.Plays.ShouldBe(expected == PlaybackStartMode.Solo ? 1 : 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BeginEnsembleReadyCheck_EquipsFirstWhenConfigured(bool updateInstrumentFirst)
    {
        _config.UpdateInstrumentBeforeReadyCheck = updateInstrumentFirst;
        _config.PreReadyCheckDelayMs = 700;

        _flow.BeginEnsembleReadyCheck();

        _host.EquipBroadcasts.ShouldBe(updateInstrumentFirst ? 1 : 0);
        _host.ReadyCheckDelays.ShouldBe([updateInstrumentFirst ? 700 : 0]);
    }

    // ==================== Helpers ====================

    private async Task FinishEnsembleSongAsNonLeaderAsync()
    {
        _host.IsEnsembleRunning = true;
        _host.IsInParty = true;
        _host.IsPartyLeader = false;
        await _flow.OnPlaybackFinished(PlaybackId);
        _host.IsEnsembleRunning = false;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > TimeSpan.FromSeconds(5))
                throw new TimeoutException("The condition was not met.");
            await Task.Delay(1);
        }
    }

    private sealed class FakeHost : ISongFlowHost
    {
        public bool IsEnsembleRunning { get; set; }
        public bool IsInParty { get; set; }
        public bool IsPartyLeader { get; set; }
        public TimeSpan EnsembleElapsed => TimeSpan.Zero;
        public bool SongRequestsOnly { get; set; }
        public int? NextRequest { get; set; }
        public bool CompletePlaybackResult { get; set; } = true;
        public bool TryCompleteEarlyResult { get; set; }
        public TimeSpan? TryCompleteEarlyAudioLag { get; private set; }

        public int TransitionStepsEnded;
        public int TryCompleteEarlyCalls;
        public int SongsFinished;
        public int Replays;
        public int Pauses;
        public int Toggles;
        public int Stops;
        public int Plays;
        public int UnequipBroadcasts;
        public int EquipBroadcasts;
        public bool IsPlaybackRunning { get; set; }
        public bool UsesChatPlaylistSync { get; set; }
        public (bool CanStartEnsemble, bool CanPlay) StartAvailability { get; set; }
        public List<(int Index, bool StartPlaying)> SongChanges { get; } = [];
        public List<int> Loads { get; } = [];
        public List<int> ChatLoads { get; } = [];
        public List<int> ReadyCheckDelays { get; } = [];
        public int EnsemblesStopped;
        public int EnsembleStoppedNotifications;
        public int Unequips;
        public int ReadyChecks;
        public List<int> EnsembleLoads { get; } = [];

        public int? TakeNextSongRequest()
        {
            var request = NextRequest;
            NextRequest = null;
            return request;
        }

        public int NavigationBaseIndex(int currentIndex) => currentIndex;
        public void OnTransitionStepEnded() => Interlocked.Increment(ref TransitionStepsEnded);
        public bool CompletePlayback(Guid playbackId) => CompletePlaybackResult;

        public bool TryCompletePlaybackEarly(TimeSpan audioLag)
        {
            TryCompleteEarlyCalls++;
            TryCompleteEarlyAudioLag = audioLag;
            return TryCompleteEarlyResult;
        }

        public void OnSongFinished() => Interlocked.Increment(ref SongsFinished);
        public void Replay() => Replays++;

        public Task<bool> ChangeSongAsync(int songIndex, bool startPlaying)
        {
            SongChanges.Add((songIndex, startPlaying));
            return Task.FromResult(true);
        }

        public int NextIndex(int songIndex) => songIndex + 1;
        public int PreviousIndex(int songIndex) => songIndex - 1;

        public Task<bool> LoadSongThroughPartyChatAsync(int songIndex)
        {
            ChatLoads.Add(songIndex);
            return Task.FromResult(true);
        }

        public Task<bool> LoadSongAsync(int songIndex)
        {
            Loads.Add(songIndex);
            return Task.FromResult(true);
        }

        public (bool CanStartEnsemble, bool CanPlay) GetStartAvailability() => StartAvailability;
        public void Play() => Plays++;
        public void TogglePlayPause() => Toggles++;
        public void StopPlayback() => Stops++;
        public void BroadcastEquipInstruments() => EquipBroadcasts++;
        public void BroadcastUnequipInstruments() => UnequipBroadcasts++;
        public void BeginReadyCheck(int delayMs) => ReadyCheckDelays.Add(delayMs);

        public Task<bool> LoadSongForEnsembleAsync(int songIndex)
        {
            EnsembleLoads.Add(songIndex);
            return Task.FromResult(true);
        }

        public void Pause() => Pauses++;
        public void StopEnsemble() => EnsemblesStopped++;
        public void OnEnsembleStopped() => EnsembleStoppedNotifications++;
        public void UnequipInstrument() => Unequips++;
        public void EquipInstrumentsAndBeginReadyCheck() => ReadyChecks++;
    }
}
