using Loadpath.Model;

namespace Loadpath.Joining.Tests.Measuring;

/// <summary>The kinds of building that joining is measured on.</summary>
internal static class Buildings
{
    public static readonly IReadOnlyList<(string Name, Action<Sketch> Draw)> Families =
    [
        ("Regular floors", Regular),
        ("Irregular floors", Irregular),
        ("Braced frames", Braced),
        ("Transfers and mezzanines", Transfers),
        ("Sheds", Shed.Draw),
        ("Truss halls", TrussHall.Draw),
        ("Close neighbours", Neighbours),
    ];

    public static Drawing Draw(Action<Sketch> family, int seed, double sloppiness, bool cutBack = true)
    {
        var sketch = new Sketch(new Random(seed), sloppiness, cutBack);
        family(sketch);
        return sketch.Finish();
    }

    private static void Regular(Sketch sketch)
    {
        Random random = sketch.Random;
        double bayX = random.Between(5, 10), bayY = random.Between(5, 10), storey = random.Between(3, 5);
        StoreyFrame.Draw(sketch, new(
            Lines(random.Next(3, 5), () => bayX), Lines(random.Next(2, 4), () => bayY), Lines(random.Next(2, 5), () => storey))
        {
            Cantilevers = random.Chance(0.4),
        });
    }

    private static void Irregular(Sketch sketch)
    {
        Random random = sketch.Random;
        StoreyFrame.Draw(sketch, AnyPlan(random) with
        {
            Skew = random.Between(-0.4, 0.4),
            Irregular = random.Between(0, 0.8),
            Cantilevers = random.Chance(0.3),
            Bracings = random.Next(3),
            Openings = 0.3,
        });
    }

    private static void Braced(Sketch sketch)
    {
        Random random = sketch.Random;
        StoreyFrame.Draw(sketch,
            AnyPlan(random) with { Bracings = random.Next(3, 7), Skew = random.Chance(0.3) ? random.Between(-0.3, 0.3) : 0 });
    }

    private static void Transfers(Sketch sketch)
    {
        Random random = sketch.Random;
        double[] xs = Lines(random.Next(4, 6), () => random.Between(5, 8));
        StoreyFrame.Draw(sketch,
            new(xs, Lines(random.Next(2, 4), () => random.Between(5, 8)), Lines(random.Next(3, 5), () => random.Between(3.5, 5)))
            {
                Transfer = random.Chance(0.7),
                Mezzanine = random.Chance(0.7),
                Bracings = random.Next(2),
            });
    }

    /// <summary>
    /// Two independent buildings with an expansion joint between them, and other things that pass by without touching.
    /// </summary>
    private static void Neighbours(Sketch sketch)
    {
        Random random = sketch.Random;
        double[] ys = Lines(random.Next(2, 4), () => random.Between(5, 8)),
            levels = Lines(random.Next(2, 4), () => random.Between(3.5, 5));
        double[] xs = Lines(random.Next(2, 4), () => random.Between(5, 9)), xs2 = Lines(2, () => random.Between(5, 9));
        StoreyFrame first = StoreyFrame.Draw(sketch, new(xs, ys, levels) { Cantilevers = random.Chance(0.3) });
        var before = sketch.Members.ToList();

        // Both columns may be turned either way, so the clear joint is at least this wide.
        double joint = random.Between(0.05, 0.15);
        double shift = xs[^1] + first.Overhang + joint + 0.2;
        StoreyFrame.Draw(sketch, new(xs2, ys, levels) { Origin = new(shift, 0, 0) }, "second ");
        foreach (string a in before)
        {
            foreach (string b in sketch.Members.Skip(before.Count))
                sketch.KeepApart(a, b);
        }

        StoreyFrame.Girder[] beams =
            [.. first.Girders.Where(g => g.Key.Level == 1).OrderBy(g => g.Key.Line, StringComparer.Ordinal).Select(g => g.Value)];
        random.Shuffle(beams);
        foreach (StoreyFrame.Girder beam in beams.Take(2))
            PassUnder(sketch, beam);
        foreach (StoreyFrame.Girder beam in beams.Skip(2).Take(2))
            PassBeside(sketch, beam, levels);
        StackOnRoof(sketch, first, levels.Length - 1);
    }

    /// <summary>A pipe rack that crosses close under a beam of the building.</summary>
    private static void PassUnder(Sketch sketch, StoreyFrame.Girder over)
    {
        Random random = sketch.Random;
        IShape shape = Sections.Beam(random, 4), post = new(0.120, 0.120, 0.0065, 0.011);
        Vec3 along = (over.To - over.From).Normalized(), across = along.Cross(Vec3.UnitZ);
        double part = random.Pick(0.16, 0.42, 0.58, 0.84), gap = random.Between(0.03, 0.20);
        Vec3 crossing = over.From + part * (over.To - over.From);
        crossing = crossing with { Z = crossing.Z - over.Shape.Depth / 2 - gap - shape.Depth / 2 };
        Vec3 start = crossing - random.Between(0.7, 1.4) * across, end = crossing + random.Between(0.7, 1.4) * across;
        if (!sketch.HasRoom(start, end, shape.Depth, over.Id)
            || !sketch.HasRoom(start with { Z = 0 }, start, 0.12, over.Id)
            || !sketch.HasRoom(end with { Z = 0 }, end, 0.12, over.Id))
            return;
        string joint = $"rack {sketch.Count} ";
        string rack = sketch.Draw(MemberRole.Beam, shape, start, end, Vec3.UnitZ, -0.06, -0.06, joint + 1, joint + 2);
        sketch.KeepApart(rack, over.Id);
        foreach ((Vec3 top, int side) in new[] { (start, 1), (end, 2) })
        {
            string id = sketch.Draw(
                MemberRole.Column, post, top with { Z = 0 }, top with { Z = top.Z - shape.Depth / 2 }, along, 0,
                    random.Between(0, 0.01), joint + side);
            sketch.StandOnGround(id);
            sketch.KeepApart(id, over.Id);
        }
    }

    /// <summary>A mast on its own foundation that goes up close beside a beam.</summary>
    private static void PassBeside(Sketch sketch, StoreyFrame.Girder beam, double[] levels)
    {
        Random random = sketch.Random;
        IShape shape = new(0.140, 0.140, 0.007, 0.012);
        Vec3 along = (beam.To - beam.From).Normalized(), across = along.Cross(Vec3.UnitZ);
        double part = random.Pick(0.12, 0.42, 0.58, 0.88), gap = random.Between(0.03, 0.15);
        Vec3 at = beam.From + part * (beam.To - beam.From) + (beam.Shape.Width / 2 + gap + 0.07) * across;
        if (!sketch.HasRoom(at with { Z = 0 }, at with { Z = levels[1] + 1.1 }, 0.14, beam.Id))
            return;
        string id = sketch.Draw(MemberRole.Column, shape, at with { Z = 0 }, at with { Z = levels[1] + 1.1 }, across, 0, 0);
        sketch.StandOnGround(id);
        sketch.KeepApart(id, beam.Id);
    }

    /// <summary>A beam on two stubs that stand on roof girders, clear of the roof beams it crosses.</summary>
    private static void StackOnRoof(Sketch sketch, StoreyFrame frame, int top)
    {
        Random random = sketch.Random;
        StoreyFrame.Girder[] roof =
            [.. frame.Girders.Where(g => g.Key.Level == top && g.Key.Line.StartsWith("beam", StringComparison.Ordinal))
            .OrderBy(g => g.Key.Line, StringComparer.Ordinal).Select(g => g.Value)];
        StoreyFrame.Girder near = roof[0], far = roof[^1];
        double part = random.Pick(0.15, 0.22), gap = random.Between(0.05, 0.35);
        if (near == far)
            return;
        IShape shape = Sections.Beam(random, 8), stub = new(0.140, 0.140, 0.007, 0.012);
        double steel = near.From.Z + near.Shape.Depth / 2;
        Vec3 from = (near.From + part * (near.To - near.From)) with { Z = steel + gap + shape.Depth / 2 };
        Vec3 to = (far.From + part * (far.To - far.From)) with { Z = steel + gap + shape.Depth / 2 };
        string beam = sketch.Draw(MemberRole.Beam, shape, from, to, Vec3.UnitZ, -0.07, -0.07, "stack 1", "stack 2");
        foreach (StoreyFrame.Girder crossed in frame.Girders.Where(g => g.Key.Level == top).Select(g => g.Value))
            sketch.KeepApart(beam, crossed.Id);
        foreach ((StoreyFrame.Girder girder, Vec3 at, int end) in new[] { (near, from, 1), (far, to, 2) })
        {
            string foot = $"stack foot {end}";
            sketch.Draw(MemberRole.Column, stub, at with { Z = steel }, at with { Z = steel + gap }, Vec3.UnitX, 0, 0, foot,
                $"stack {end}");
            sketch.Join(foot, girder.Id);
        }
    }

    private static StoreyPlan AnyPlan(Random random) => new(
        Lines(random.Next(3, 5), () => random.Between(4, 10)),
        Lines(random.Next(2, 4), () => random.Between(4, 10)),
        Lines(random.Next(2, 5), () => random.Between(3, 5)));

    private static double[] Lines(int count, Func<double> next)
    {
        var lines = new double[count];
        for (int i = 1; i < count; i++)
            lines[i] = lines[i - 1] + next();
        return lines;
    }
}
