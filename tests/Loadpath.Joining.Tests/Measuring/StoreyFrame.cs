using Loadpath.Model;

namespace Loadpath.Joining.Tests.Measuring;

internal enum Bracing
{
    Single,
    Cross,
    CrossInHalves,
    V,
    InvertedV,
}

internal enum ColumnPieces
{
    /// <summary>One piece per storey, cut at the top of steel.</summary>
    AtFloors,

    /// <summary>Two storeys per piece, spliced about a metre above a floor.</summary>
    AboveFloors,

    /// <summary>One piece from base to roof.</summary>
    Through,
}

/// <summary>How a storey frame is laid out and how it is drawn.</summary>
internal sealed record StoreyPlan(double[] Xs, double[] Ys, double[] Levels)
{
    public Vec3 Origin { get; init; }

    /// <summary>Sideways shift of the grid per metre of Y.</summary>
    public double Skew { get; init; }

    /// <summary>Largest random shift of a column off the grid.</summary>
    public double Irregular { get; init; }

    public int Bracings { get; init; }

    public bool Cantilevers { get; init; }

    /// <summary>Leaves out one column on the ground floor and carries the one above on a girder.</summary>
    public bool Transfer { get; init; }

    public bool Mezzanine { get; init; }

    /// <summary>Probability that a secondary beam is left out, as around stairs.</summary>
    public double Openings { get; init; }
}

/// <summary>
/// Draws columns on a grid with floors of girders along X, beams along Y and secondary beams between the girders.
/// </summary>
internal sealed class StoreyFrame
{
    private readonly Sketch sketch;
    private readonly Random random;
    private readonly StoreyPlan plan;
    private readonly string name;

    private readonly ColumnPieces pieces;
    private readonly bool flushEdges, copedToWeb, roofRunsOver;
    private readonly double clearance;
    private readonly IShape column, girder, beam, secondary;

    /// <summary>The missing ground-floor column, or -1.</summary>
    private readonly int gapI = -1, gapJ = -1;

    /// <summary>The bay with the mezzanine, or -1. No bracing goes through it.</summary>
    private readonly int mezzanineI = -1;

    private readonly Vec3[,] shifts;
    private readonly bool[,] turned;
    private readonly Dictionary<(string Line, int Level), Girder> girders = [];
    private readonly Dictionary<(int, int), string> groundColumns = [];

    private StoreyFrame(Sketch sketch, StoreyPlan plan, string name)
    {
        (this.sketch, this.plan, this.name, random) = (sketch, plan, name, sketch.Random);
        pieces = random.Pick(ColumnPieces.AtFloors, ColumnPieces.AboveFloors, ColumnPieces.Through);
        flushEdges = random.Chance(0.4);
        copedToWeb = random.Chance(0.6);
        roofRunsOver = random.Chance(0.3);
        clearance = random.Between(0.002, 0.020);

        double spanX = Widest(plan.Xs), spanY = Widest(plan.Ys);
        column = Sections.Column(random);
        Overhang = ColumnHalf;
        girder = Sections.Beam(random, spanX);
        beam = Sections.Beam(random, spanY);
        secondary = Sections.Beam(random, spanY, lighter: 1);
        if (plan.Transfer)
            (gapI, gapJ) = (1, random.Next(plan.Ys.Length));
        if (plan.Mezzanine)
            mezzanineI = random.Next(plan.Transfer ? 2 : 0, plan.Xs.Length - 1);

        shifts = new Vec3[plan.Xs.Length, plan.Ys.Length];
        turned = new bool[plan.Xs.Length, plan.Ys.Length];
        for (int i = 0; i < plan.Xs.Length; i++)
        {
            for (int j = 0; j < plan.Ys.Length; j++)
            {
                shifts[i, j] = plan.Irregular * new Vec3(random.Between(-1, 1), random.Between(-1, 1), 0);
                turned[i, j] = random.Chance(0.5);
            }
        }
    }

    private int Top => plan.Levels.Length - 1;

    /// <summary>
    /// How far the building reaches beyond the axis of its last columns: their faces, or the tips of its cantilevers.
    /// </summary>
    public double Overhang { get; private set; }

    private double ColumnHalf => column.Depth / 2;

    /// <summary>A beam that others can frame into: its working line and its identifier.</summary>
    public sealed record Girder(string Id, IShape Shape, Vec3 From, Vec3 To, string Line);

    public IReadOnlyDictionary<(string Line, int Level), Girder> Girders => girders;

    public static StoreyFrame Draw(Sketch sketch, StoreyPlan plan, string name = "")
    {
        var frame = new StoreyFrame(sketch, plan, name);
        frame.DrawColumns();
        for (int k = 1; k <= frame.Top; k++)
        {
            frame.DrawGirders(k);
            frame.DrawBeams(k);
            frame.DrawSecondaries(k);
        }

        frame.DrawBracings();
        if (plan.Cantilevers)
            frame.DrawCantilevers();
        if (plan.Mezzanine)
            frame.DrawMezzanine();
        return frame;
    }

    public Vec3 At(int i, int j, double z) =>
        plan.Origin + new Vec3(plan.Xs[i] + plan.Skew * plan.Ys[j], plan.Ys[j], z) + shifts[i, j];

    private static double Widest(double[] lines) => lines.Zip(lines.Skip(1), (a, b) => b - a).Max();

    private string Joint(int i, int j, int k) => $"{name}column {i},{j},{k}";

    private static string OnGirder(Girder girder, int level, double part) =>
        FormattableString.Invariant($"{girder.Line},{level},{part:0.000}");

    private void DrawColumns()
    {
        for (int i = 0; i < plan.Xs.Length; i++)
        {
            for (int j = 0; j < plan.Ys.Length; j++)
            {
                int bottom = i == gapI && j == gapJ ? 1 : 0;
                double head = roofRunsOver ? plan.Levels[Top] - girder.Depth - random.Between(0, 0.01)
                    : plan.Levels[Top] - random.Between(0, 0.02);
                double from = plan.Levels[bottom];
                List<string> at = [Joint(i, j, bottom)];
                bool based = bottom == 0;
                for (int k = bottom + 1; k <= Top; k++)
                {
                    at.Add(Joint(i, j, k));
                    bool last = k == Top;
                    bool cutHere = pieces switch
                    {
                        ColumnPieces.AtFloors => true,
                        ColumnPieces.AboveFloors => (k - bottom) % 2 == 0,
                        _ => false,
                    };
                    if (!last && !cutHere)
                        continue;

                    double to = last ? head
                        : plan.Levels[k] + (pieces == ColumnPieces.AboveFloors ? random.Between(0.6, 1.2) : 0);
                    string splice = $"{name}splice {i},{j},{k}";
                    if (!last && pieces == ColumnPieces.AboveFloors)
                        at.Add(splice);
                    string id = sketch.Draw(
                        MemberRole.Column, column, At(i, j, from), At(i, j, to), turned[i, j] ? Vec3.UnitY : Vec3.UnitX, 0, 0,
                            [.. at]);
                    if (based)
                    {
                        sketch.StandOnGround(id);
                        groundColumns.Add((i, j), id);
                    }

                    based = false;
                    from = to + random.Between(0, 0.01);
                    at = [pieces == ColumnPieces.AboveFloors ? splice : Joint(i, j, k)];
                }
            }
        }
    }

    /// <summary>Distance from a column's axis to the face, or the web, that a beam in this direction runs into.</summary>
    private double Face(int i, int j, Vec3 direction)
    {
        Vec3 depth = turned[i, j] ? Vec3.UnitY : Vec3.UnitX, width = turned[i, j] ? Vec3.UnitX : Vec3.UnitY;
        double alongDepth = Math.Abs(direction.Dot(depth)), alongWidth = Math.Abs(direction.Dot(width));
        if (copedToWeb && alongWidth > 0.9)
            return column.Web / 2 + clearance;
        return Math.Min(column.Depth / 2 / Math.Max(alongDepth, 1e-9), column.Width / 2 / Math.Max(alongWidth, 1e-9)) + clearance;
    }

    /// <summary>Moves a beam on the edge of the building until its outer side is flush with the columns'.</summary>
    private Vec3 Eccentricity(bool lowEdge, bool highEdge, Vec3 outward, IShape shape)
    {
        double room = column.Width / 2 - shape.Width / 2;
        return !flushEdges || lowEdge == highEdge ? Vec3.Zero : (highEdge ? 1 : -1) * Math.Max(0, room) * outward;
    }

    private void DrawGirders(int k)
    {
        double z = plan.Levels[k] - girder.Depth / 2;
        bool runsOver = k == Top && roofRunsOver;
        for (int j = 0; j < plan.Ys.Length; j++)
        {
            Vec3 aside = runsOver ? Vec3.Zero : Eccentricity(j == 0, j == plan.Ys.Length - 1, Vec3.UnitY, girder);
            for (int i = 0; i + 1 < plan.Xs.Length; i++)
            {
                bool transfer = k == 1 && j == gapJ && i + 1 == gapI;
                int next = transfer ? i + 2 : i + 1;
                IShape shape = transfer ? new(Math.Max(0.6, girder.Depth), 0.25, 0.015, 0.025) : girder;
                Vec3 from = At(i, j, plan.Levels[k] - shape.Depth / 2) + aside,
                    to = At(next, j, plan.Levels[k] - shape.Depth / 2) + aside;
                Vec3 along = (to - from).Normalized();
                string line = $"{name}girder {i},{j}";
                List<string> at = [Joint(i, j, k), Joint(next, j, k)];
                if (transfer)
                    at.Add(Joint(gapI, gapJ, k));

                // Over the columns a girder ends at the middle of the column, or flush with the outer one.
                double cutFrom = runsOver ? (i == 0 ? -ColumnHalf : clearance / 2) : Face(i, j, along);
                double cutTo = runsOver ? (next == plan.Xs.Length - 1 ? -ColumnHalf : clearance / 2) : Face(next, j, along);
                string id = sketch.Draw(MemberRole.Beam, shape, from, to, Vec3.UnitZ, cutFrom, cutTo, [.. at]);
                girders.Add((line, k), new(id, shape, from, to, line));
                i = next - 1;
            }
        }
    }

    private void DrawBeams(int k)
    {
        for (int i = 0; i < plan.Xs.Length; i++)
        {
            for (int j = 0; j + 1 < plan.Ys.Length; j++)
            {
                bool overTheTop = k == Top && roofRunsOver;
                Vec3 aside = overTheTop ? Vec3.Zero : Eccentricity(i == 0, i == plan.Xs.Length - 1, Vec3.UnitX, beam);
                double z = plan.Levels[k] - beam.Depth / 2;
                Vec3 from = At(i, j, z) + aside, to = At(i, j + 1, z) + aside;
                Vec3 along = (to - from).Normalized();
                string line = $"{name}beam {i},{j}";
                bool gapFrom = k == 1 && i == gapI && j == gapJ, gapTo = k == 1 && i == gapI && j + 1 == gapJ;
                double side = (copedToWeb ? girder.Web : girder.Width) / 2 + clearance;
                string id = sketch.Draw(
                    MemberRole.Beam, beam, from, to, Vec3.UnitZ,
                    overTheTop ? side : gapFrom ? 0.13 + clearance : Face(i, j, along),
                    overTheTop ? side : gapTo ? 0.13 + clearance : Face(i, j + 1, along),
                    Joint(i, j, k), Joint(i, j + 1, k));
                girders.Add((line, k), new(id, beam, from, to, line));
            }
        }
    }

    private void DrawSecondaries(int k)
    {
        int count = random.Next(0, 4);
        for (int j = 0; j + 1 < plan.Ys.Length; j++)
        {
            for (int i = 0; i + 1 < plan.Xs.Length; i++)
            {
                // A transfer girder spans two bays, and thirds of one bay are not thirds of two.
                if (!girders.TryGetValue(($"{name}girder {i},{j}", k), out Girder? near)
                    || !girders.TryGetValue(($"{name}girder {i},{j + 1}", k), out Girder? far)
                    || (near.To - near.From).Length > 1.5 * (far.To - far.From).Length
                    || (far.To - far.From).Length > 1.5 * (near.To - near.From).Length)
                    continue;
                for (int n = 1; n <= count; n++)
                {
                    if (!random.Chance(plan.Openings))
                        Between(near, far, k, (double)n / (count + 1), secondary);
                }
            }
        }
    }

    private string Between(Girder near, Girder far, int level, double part, IShape shape)
    {
        Vec3 start = OnTop(near), end = OnTop(far);
        string nearJoint = OnGirder(near, level, part), farJoint = OnGirder(far, level, part);
        sketch.Join(nearJoint, near.Id);
        sketch.Join(farJoint, far.Id);
        return sketch.Draw(
            MemberRole.Beam, shape, start, end, Vec3.UnitZ, Side(near, end - start), Side(far, end - start), nearJoint, farJoint);

        // Tops of steel line up, not centre lines.
        Vec3 OnTop(Girder girder) =>
            girder.From + part * (girder.To - girder.From) + (girder.Shape.Depth - shape.Depth) / 2 * Vec3.UnitZ;
    }

    private double Side(Girder girder, Vec3 direction)
    {
        double sine = direction.Normalized().Cross((girder.To - girder.From).Normalized()).Length;
        return ((copedToWeb ? girder.Shape.Web : girder.Shape.Width) / 2 + clearance) / sine;
    }

    private void DrawBracings()
    {
        var braced = new HashSet<string>();
        for (int n = 0; n < plan.Bracings; n++)
        {
            bool alongX = random.Chance(0.5);
            int i = random.Next(plan.Xs.Length - (alongX ? 1 : 0)), j = random.Next(plan.Ys.Length - (alongX ? 0 : 1));
            (int i2, int j2) = alongX ? (i + 1, j) : (i, j + 1);
            string line = alongX ? $"{name}girder {i},{j}" : $"{name}beam {i},{j}";
            Bracing kind = random.Pick(Enum.GetValues<Bracing>());
            if (!braced.Add(line) || (i, j) == (gapI, gapJ) || (i2, j2) == (gapI, gapJ) || alongX && i == mezzanineI)
                continue;
            for (int k = 1; k <= Top; k++)
            {
                if (girders.ContainsKey((line, k)))
                    Brace(kind, line, (i, j), (i2, j2), k);
            }
        }
    }

    private void Brace(Bracing kind, string line, (int I, int J) a, (int I, int J) b, int k)
    {
        SectionShape shape = Sections.Brace(random);
        Girder over = girders[(line, k)];
        Girder? under = girders.GetValueOrDefault((line, k - 1));
        if (k > 1 && under is null)
            return;
        double top = over.From.Z - plan.Origin.Z, bottom = (under?.From.Z - plan.Origin.Z) ?? plan.Levels[0];
        double halfOver = over.Shape.Depth / 2, halfUnder = under is null ? 0 : under.Shape.Depth / 2;

        // Gussets sit in the plane of the beam's web.
        Vec3 aside = over.From - At(a.I, a.J, top);
        Vec3 lowA = At(a.I, a.J, bottom) + aside, lowB = At(b.I, b.J, bottom) + aside;
        Vec3 highA = At(a.I, a.J, top) + aside, highB = At(b.I, b.J, top) + aside;
        string jointLowA = Joint(a.I, a.J, k - 1), jointLowB = Joint(b.I, b.J, k - 1), jointHighA = Joint(a.I, a.J, k),
            jointHighB = Joint(b.I, b.J, k);
        Vec3 lowMiddle = (lowA + lowB) / 2, highMiddle = (highA + highB) / 2;
        switch (kind)
        {
            case Bracing.Single:
                Diagonal(lowA, highB, jointLowA, jointHighB);
                break;
            case Bracing.Cross:
                Diagonal(lowA, highB, jointLowA, jointHighB);
                Diagonal(lowB, highA, jointLowB, jointHighA);
                break;
            case Bracing.CrossInHalves:
                string crossing = $"{line} crossing {k}";
                sketch.Join(crossing, Diagonal(lowA, highB, jointLowA, jointHighB));
                Vec3 centre = (lowMiddle + highMiddle) / 2;
                sketch.Draw(MemberRole.Brace, shape, lowB, centre, Vec3.UnitZ, Gusset(lowB, centre, true, halfUnder), Plate(),
                    jointLowB, crossing);
                sketch.Draw(MemberRole.Brace, shape, centre, highA, Vec3.UnitZ, Plate(), Gusset(centre, highA, true, halfOver),
                    crossing, jointHighA);
                break;
            case Bracing.V:
                string low = under is null ? $"{line} foundation" : OnGirder(under, k - 1, 0.5);
                if (under is not null)
                    sketch.Join(low, under.Id);
                foreach ((Vec3 high, string joint) in new[] { (highA, jointHighA), (highB, jointHighB) })
                {
                    string id = sketch.Draw(
                        MemberRole.Brace, shape, lowMiddle, high, Vec3.UnitZ,
                        Gusset(lowMiddle, high, false, halfUnder), Gusset(lowMiddle, high, true, halfOver), low, joint);
                    if (under is null)
                        sketch.StandOnGround(id);
                }

                break;
            case Bracing.InvertedV:
                string apex = OnGirder(over, k, 0.5);
                sketch.Join(apex, over.Id);
                foreach ((Vec3 foot, string joint) in new[] { (lowA, jointLowA), (lowB, jointLowB) })
                {
                    sketch.Draw(
                        MemberRole.Brace, shape, foot, highMiddle, Vec3.UnitZ,
                        Gusset(foot, highMiddle, true, halfUnder), Gusset(foot, highMiddle, false, halfOver), joint, apex);
                }

                break;
        }

        string Diagonal(Vec3 from, Vec3 to, string jointFrom, string jointTo) => sketch.Draw(
            MemberRole.Brace, shape, from, to, Vec3.UnitZ,
            Gusset(from, to, true, halfUnder), Gusset(from, to, true, halfOver), jointFrom, jointTo);

        double Plate() => Sections.Size(shape) / 2 + random.Between(0.03, 0.15);

        // The brace stops a hand or two after it has left the outlines of the column and the beam.
        double Gusset(Vec3 from, Vec3 to, bool atColumn, double halfBeam)
        {
            Vec3 along = (to - from).Normalized();
            double level = Math.Sqrt(1 - along.Z * along.Z);
            double leavesBeam = halfBeam / Math.Abs(along.Z), leavesColumn = atColumn ? ColumnHalf / level : 0;
            return Math.Max(leavesBeam, leavesColumn) + random.Between(0.03, 0.30);
        }
    }

    private void DrawCantilevers()
    {
        int i = plan.Xs.Length - 1;
        double length = random.Between(0.8, 2.0);
        Overhang = length;
        bool trimmed = random.Chance(0.5);
        for (int k = 1; k <= Top; k++)
        {
            Girder? last = null;
            for (int j = 0; j < plan.Ys.Length; j++)
            {
                Vec3 from = At(i, j, plan.Levels[k] - girder.Depth / 2), to = from + length * Vec3.UnitX;
                string line = $"{name}cantilever {j}";
                bool overTheTop = k == Top && roofRunsOver;
                string id = sketch.Draw(
                    MemberRole.Beam, girder, from, to, Vec3.UnitZ,
                    overTheTop ? ColumnHalf + clearance : Face(i, j, Vec3.UnitX), 0, Joint(i, j, k));
                Girder next = new(id, girder, from, to, line);
                if (trimmed && last is not null)
                    Between(last, next, k, 1 - secondary.Width / 2 / length, secondary);
                last = next;
            }
        }
    }

    /// <summary>
    /// A platform halfway up the ground floor, on the building's columns on one side and on its own posts on the other.
    /// </summary>
    private void DrawMezzanine()
    {
        int i = mezzanineI;
        double level = plan.Levels[1] * random.Between(0.45, 0.6),
            reach = random.Between(0.4, 0.6) * (plan.Xs[i + 1] - plan.Xs[i]);
        IShape post = new(0.160, 0.160, 0.008, 0.013), main = Sections.Beam(random, 2 * reach);
        Girder? last = null;
        for (int j = 0; j < Math.Min(2, plan.Ys.Length); j++)
        {
            Vec3 from = At(i, j, level - main.Depth / 2), to = from + reach * Vec3.UnitX;
            string onColumn = $"{name}mezzanine column {j}", onPost = $"{name}mezzanine post {j}";
            sketch.Join(onColumn, groundColumns[(i, j)]);
            string id = sketch.Draw(MemberRole.Beam, main, from, to, Vec3.UnitZ, Face(i, j, Vec3.UnitX), -0.08, onColumn, onPost);
            string postId = sketch.Draw(
                MemberRole.Column, post, to with { Z = plan.Origin.Z + plan.Levels[0] }, to with { Z = to.Z - main.Depth / 2 },
                Vec3.UnitX,
                0, random.Between(0, 0.015), onPost);
            sketch.StandOnGround(postId);
            Girder next = new(id, main, from, to, $"{name}mezzanine {j}");
            if (last is not null)
            {
                foreach (double part in new[] { 0.35, 0.7 })
                    Between(last, next, 0, part, Sections.Beam(random, plan.Ys[1] - plan.Ys[0], lighter: 2));
            }

            last = next;
        }
    }
}
