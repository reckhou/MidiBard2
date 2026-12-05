using MidiBard.Managers;
using MidiBard.Tests.Infrastructure;

namespace MidiBard.Tests.Managers;

public class EnsembleTimingTests
{
    private const int Harp = 1;
    private const int Piano = 2;

    private readonly Configuration _config;
    private readonly EnsembleTiming _timing;

    public EnsembleTimingTests()
    {
        DalamudTestSetup.Initialize();
        _config = new Configuration();
        _timing = new EnsembleTiming(_config);
    }

    [Fact]
    public void Timer_RunsFromStartUntilReset()
    {
        _timing.IsRunning.ShouldBeFalse();

        _timing.Start();
        _timing.IsRunning.ShouldBeTrue();

        _timing.Reset();
        _timing.IsRunning.ShouldBeFalse();
        _timing.Elapsed.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void NoneMode_DoesNotDelay()
    {
        _config.CompensationMode = CompensationModes.None;

        _timing.GetCompensation(Piano, 10).ShouldBe(0);
    }

    [Fact]
    public void ByInstrumentNote_DelaysByTheSlowestAttackMinusTheNotesOwn()
    {
        _config.CompensationMode = CompensationModes.ByInstrumentNote;

        for (var note = 0; note <= 36; note++)
        {
            var delay = _timing.GetCompensation(Piano, note);
            delay.ShouldBeInRange(0, EnsembleTiming.CompensationMax);
        }

        // Non-note events use the instrument's fastest note, so they are never later than its notes.
        var nonNote = _timing.GetCompensation(Piano, -1);
        nonNote.ShouldBe(EnsembleTiming.CompensationMax - EnsembleTiming.CompensationMin[Piano]);
        Enumerable.Range(0, 37).ShouldAllBe(note => _timing.GetCompensation(Piano, note) <= nonNote);
    }

    [Fact]
    public void ByInstrument_UsesTheGlobalOverrides()
    {
        _config.CompensationMode = CompensationModes.ByInstrument;
        var averages = EnsembleTiming.GetCompensationAver();
        var max = averages.Max();

        _timing.GetCompensation(Harp, 0).ShouldBe(max - averages[Harp]);

        _config.InstrumentCompensationOverrides[Harp.ToString()] = max + 50;
        _timing.InvalidateCompensationCache();

        // Harp is now the slowest instrument: it gets no delay, and the others wait for it.
        _timing.GetCompensation(Harp, 0).ShouldBe(0);
        _timing.GetCompensation(Piano, 0).ShouldBe(max + 50 - averages[Piano]);
    }

    [Fact]
    public void PerSongCompensation_ForcesByInstrumentUntilCleared()
    {
        _config.CompensationMode = CompensationModes.None;
        var averages = EnsembleTiming.GetCompensationAver();
        var max = averages.Max();

        _timing.SetPerSongCompensation(new Dictionary<string, int> { [Piano.ToString()] = max + 20 });

        _timing.PerSongCompensationMode.ShouldBe(CompensationModes.ByInstrument);
        _timing.GetCompensation(Piano, 0).ShouldBe(0);
        _timing.GetCompensation(Harp, 0).ShouldBe(max + 20 - averages[Harp]);

        _timing.ClearPerSongCompensation();

        _timing.PerSongCompensation.ShouldBeNull();
        _timing.GetCompensation(Harp, 0).ShouldBe(0);
    }
}
