using System.Diagnostics;
using Loadpath.Joining.Tests.Measuring;
using Loadpath.Model;

namespace Loadpath.Joining.Tests;

/// <summary>Runs when no other test does, or their processor time would be counted too.</summary>
[CollectionDefinition(nameof(SpeedTests), DisableParallelization = true)]
[Collection(nameof(SpeedTests))]
public class SpeedTests(ITestOutputHelper output)
{
    [Fact]
    public void Four_thousand_members_take_no_time_worth_mentioning() => Assert.True(Seconds(bays: 9) < 10);

    /// <summary>Not part of the default run, which is kept short.</summary>
    [Fact(Explicit = true)]
    public void Twenty_thousand_members_take_seconds() => Assert.True(Seconds(bays: 22) < 30);

    /// <summary>Joins twelve storeys on a square grid. Processor time, because other programs may share the machine.</summary>
    private double Seconds(int bays)
    {
        double[] Lines(int count, double apart) => [.. Enumerable.Range(0, count + 1).Select(i => i * apart)];
        var sketch = new Sketch(new Random(12), sloppiness: 0.002);
        StoreyFrame.Draw(sketch, new(Lines(bays, 8), Lines(bays, 7), Lines(12, 4)) { Bracings = 2 * bays });
        Drawing drawing = sketch.Finish();

        TimeSpan before = Environment.CpuUsage.TotalTime;
        var watch = Stopwatch.StartNew();
        JoinedModel model = Joiner.Join(drawing.Model, Make.Options);
        double seconds = (Environment.CpuUsage.TotalTime - before).TotalSeconds;
        double clock = watch.Elapsed.TotalSeconds;
        output.WriteLine(FormattableString.Invariant(
            $"{drawing.Model.Members.Count} members: {seconds:0.0} s of processor time, {clock:0.0} s on the clock"));
        Assert.True(Score.Of(model, drawing.Truth).Connections.F1 > 0.999);
        return seconds;
    }
}
