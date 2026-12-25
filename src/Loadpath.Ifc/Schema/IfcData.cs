using System.Globalization;
using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>
/// The records of an IFC file with what is needed to interpret them: units, a place for remarks, a memory for shared parts and
/// a limit on the work that a file may cause.
/// </summary>
internal sealed class IfcData
{
    /// <summary>How deep shapes may be made of other shapes, and units of other units.</summary>
    public const int MaxDepth = 16;

    /// <summary>No honest file holds larger numbers, and calculations with these cannot overflow.</summary>
    private const double Largest = 1e15;

    /// <summary>The smallest thickness or length that is taken seriously, in metres.</summary>
    private const double Smallest = 1e-6;

    private const long WorkPerRecord = 1_000;

    private readonly Dictionary<(string Reader, long Id), Remembered> memory = [];
    private readonly HashSet<(string Reader, long Id)> open = [];
    private readonly HashSet<long> counted = [];
    private long budget;

    public IfcData(StepFile file)
    {
        File = file;
        // Small files can describe endless work, by parts that repeat each other. Honest ones need far less than this.
        budget = 20_000_000 + WorkPerRecord * file.Records.Count;
    }

    public StepFile File { get; }

    /// <summary>Metres in one length unit of the file.</summary>
    public double LengthUnit { get; set; } = 1;

    /// <summary>Radians in one angle unit of the file.</summary>
    public double AngleUnit { get; set; } = 1;

    public Remarks Remarks { get; } = new();

    public void Spend(long work)
    {
        budget -= work;
        if (budget < 0)
        {
            throw new Unreadable(
                "too-complex",
                "the file describes far more geometry than its size justifies; reading of shapes was stopped");
        }
    }

    /// <summary>Counts what one record lists as if each item were a record of its own, as it is in other kinds of shapes.</summary>
    public void Count(StepRecord record, int items)
    {
        if (counted.Add(record.Id))
        {
            budget += WorkPerRecord * items;
        }
    }

    /// <summary>
    /// Reads a shared record once. Its remarks, or its failure, are repeated each time it is used. A record that needs itself
    /// is a failure too.
    /// </summary>
    public T Once<T>(string reader, StepRecord record, Func<StepRecord, T> read)
        where T : class
    {
        (string, long) key = (reader, record.Id);
        if (!memory.TryGetValue(key, out Remembered? known))
        {
            if (open.Count >= MaxDepth)
            {
                throw new Unreadable("nested-too-deeply", $"{Name(record)} is part of too long a chain of shapes made of shapes");
            }

            if (!open.Add(key))
            {
                throw new Unreadable("circular", $"{Name(record)} refers to itself");
            }

            List<Remark> before = [.. Remarks.All];
            Remarks.Clear();
            try
            {
                known = new Remembered(read(record), null, []);
            }
            catch (Unreadable failure)
            {
                known = new Remembered(null, failure, []);
            }

            known = known with { Remarks = [.. Remarks.All] };
            memory[key] = known;
            open.Remove(key);
            Remarks.Clear();
            before.ForEach(Remarks.Add);
        }

        foreach (Remark remark in known.Remarks)
        {
            Remarks.Add(remark);
        }

        return known.Failure is null ? (T)known.Value! : throw new Unreadable(known.Failure.Code, known.Failure.Message);
    }

    /// <summary>The record that a value refers to, or null if there is none.</summary>
    public StepRecord? Follow(StepValue value) => value.Reference is long id ? File.Records.GetValueOrDefault(id) : null;

    /// <summary>The record an attribute refers to, or null if the attribute is not given.</summary>
    public StepRecord? Optional(StepRecord owner, int index) => owner[index].Reference is null ? null : Require(owner, index);

    public StepRecord Require(StepRecord owner, int index)
    {
        return Follow(owner[index])
            ?? throw new Unreadable(
                "missing-part",
                $"attribute {index + 1} of {Name(owner)} is missing, or refers to a record that the file does not have");
    }

    public static double Number(StepRecord owner, int index) => Maybe(owner, index)
        ?? throw new Unreadable("missing-part", $"{Name(owner)} has no number as attribute {index + 1}");

    /// <summary>True or false; the standard always asks for one of them where this is used.</summary>
    public static bool Flag(StepRecord owner, int index) => owner[index].Logical
        ?? throw new Unreadable("missing-part", $"{Name(owner)} says neither true nor false as attribute {index + 1}");

    /// <summary>A number that need not be given.</summary>
    public static double? Maybe(StepRecord owner, int index) => owner[index].Number is double number ? Sane(owner, number) : null;

    /// <summary>The number itself, unless it is out of all proportion.</summary>
    public static double Sane(StepRecord owner, double number) => Math.Abs(number) <= Largest ? number
        : throw new Unreadable("impossible-size", $"{Name(owner)} has a number that is too large to be true");

    /// <summary>A length in metres.</summary>
    public double Length(StepRecord owner, int index) => LengthUnit * Number(owner, index);

    /// <summary>A length in metres that has to be more than nothing.</summary>
    public double Size(StepRecord owner, int index)
    {
        double size = Length(owner, index);
        return size > Smallest
            ? size
            : throw new Unreadable("impossible-size", $"{Name(owner)} has the size {Millimetres(size)} as attribute {index + 1}");
    }

    /// <summary>An IfcCartesianPoint in metres; missing coordinates are zero, as in a flat drawing.</summary>
    public Vec3 Point(StepRecord point) => LengthUnit * Coordinates(point, point[0]);

    public static Vec3 Direction(StepRecord direction)
    {
        Vec3 d = Coordinates(direction, direction[0]);
        return d.Length > 1e-50
            ? d.Normalized()
            : throw new Unreadable("impossible-direction", $"{Name(direction)} has no length");
    }

    public static Vec3 Coordinates(StepRecord owner, StepValue list)
    {
        IReadOnlyList<StepValue> items = list.Items;
        if (items.Count is 0 or > 3 || items.Any(item => item.Number is null))
        {
            throw new Unreadable("missing-part", $"{Name(owner)} does not hold two or three coordinates");
        }

        double At(int index) => index < items.Count ? Sane(owner, items[index].Number!.Value) : 0;
        return new Vec3(At(0), At(1), At(2));
    }

    public static string Name(StepRecord record) => $"#{record.Id} {(record.Type.Length > 0 ? record.Type : "(complex record)")}";

    public static string SquareCentimetres(double area) => (1e4 * area).ToString("0.0", CultureInfo.InvariantCulture) + " cm2";

    public static string Millimetres(double metres) => (1000 * metres).ToString("0.#", CultureInfo.InvariantCulture) + " mm";

    private sealed record Remembered(object? Value, Unreadable? Failure, IReadOnlyList<Remark> Remarks);
}
