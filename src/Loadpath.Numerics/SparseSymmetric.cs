namespace Loadpath.Numerics;

/// <summary>A sparse symmetric matrix. Only the lower triangle is stored, by columns, with rows in ascending order.</summary>
public sealed class SparseSymmetric
{
    internal readonly int[] Start;
    internal readonly int[] Row;
    internal readonly double[] Value;

    internal SparseSymmetric(int size, int[] start, int[] row, double[] value)
    {
        Size = size;
        Start = start;
        Row = row;
        Value = value;
    }

    public int Size { get; }

    /// <summary>Stored entries: the diagonal and everything below it.</summary>
    public int Count => Value.Length;

    public double Diagonal(int i) => Value[Start[i]];

    /// <summary>Returns this matrix times x.</summary>
    public double[] Multiply(ReadOnlySpan<double> x)
    {
        double[] y = new double[Size];
        for (int j = 0; j < Size; j++)
        {
            double xj = x[j];
            double sum = Value[Start[j]] * xj;
            for (int p = Start[j] + 1; p < Start[j + 1]; p++)
            {
                int i = Row[p];
                y[i] += Value[p] * xj;
                sum += Value[p] * x[i];
            }
            y[j] += sum;
        }
        return y;
    }

    /// <summary>Returns this + factor * other.</summary>
    public SparseSymmetric Plus(double factor, SparseSymmetric other)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(other.Size, Size);
        SymmetricBuilder sum = new(Size, Count + other.Count);
        Copy(1, this, sum);
        Copy(factor, other, sum);
        return sum.Build();
    }

    private static void Copy(double factor, SparseSymmetric from, SymmetricBuilder to)
    {
        for (int j = 0; j < from.Size; j++)
        {
            for (int p = from.Start[j]; p < from.Start[j + 1]; p++)
            {
                to.Add(from.Row[p], j, factor * from.Value[p]);
            }
        }
    }
}

/// <summary>Collects entries in any order. Entries for the same place are added up.</summary>
public sealed class SymmetricBuilder
{
    private readonly int size;
    private int[] rows;
    private int[] columns;
    private double[] values;
    private int count;

    public SymmetricBuilder(int size, int expected = 1024)
    {
        this.size = size;
        rows = new int[expected + size];
        columns = new int[expected + size];
        values = new double[expected + size];
        for (int i = 0; i < size; i++)
        {
            Add(i, i, 0); // the factorization relies on every diagonal entry being there
        }
    }

    /// <summary>Adds to entry (i, j) and, the matrix being symmetric, to (j, i).</summary>
    public void Add(int i, int j, double value)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)i, (uint)size);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)j, (uint)size);
        if (count == rows.Length)
        {
            Array.Resize(ref rows, 2 * count);
            Array.Resize(ref columns, 2 * count);
            Array.Resize(ref values, 2 * count);
        }
        rows[count] = Math.Max(i, j);
        columns[count] = Math.Min(i, j);
        values[count++] = value;
    }

    public SparseSymmetric Build()
    {
        // Two stable counting sorts, by row and then by column. Stable, so that sums do not depend on anything but the input.
        int[] order = Sort(columns, Sort(rows, null));
        int[] start = new int[size + 1];
        int[] row = new int[count];
        double[] value = new double[count];
        int n = 0;
        int previous = -1;
        foreach (int k in order)
        {
            if (previous >= 0 && rows[k] == rows[previous] && columns[k] == columns[previous])
            {
                value[n - 1] += values[k];
            }
            else
            {
                row[n] = rows[k];
                value[n++] = values[k];
                start[columns[k] + 1] = n;
            }
            previous = k;
        }
        return new SparseSymmetric(size, start, row[..n], value[..n]);
    }

    private int[] Sort(int[] keys, int[]? order)
    {
        int[] next = new int[size + 1];
        for (int k = 0; k < count; k++)
        {
            next[keys[k] + 1]++;
        }
        for (int i = 0; i < size; i++)
        {
            next[i + 1] += next[i];
        }
        int[] sorted = new int[count];
        for (int k = 0; k < count; k++)
        {
            int entry = order is null ? k : order[k];
            sorted[next[keys[entry]]++] = entry;
        }
        return sorted;
    }
}
