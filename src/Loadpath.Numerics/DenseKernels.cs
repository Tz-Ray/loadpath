using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Loadpath.Numerics;

/// <summary>
/// Partial LDL^T factorization of a dense symmetric matrix stored by columns. Only the lower triangle means anything; the
/// upper one is used as scratch space.
/// </summary>
internal static class DenseKernels
{
    /// <summary>Columns eliminated before the rest of the matrix is updated.</summary>
    private const int Panel = 48;

    /// <summary>Size of the tile that the innermost loop updates: two vectors high, four columns wide.</summary>
    private static readonly int TileRows = 2 * Vector<double>.Count;
    private const int TileColumns = 4;

    /// <summary>
    /// Eliminates the first <paramref name="columns"/> unknowns. Leaves the factor in those columns, with the pivots on the
    /// diagonal, and the updated remainder in the others.
    /// </summary>
    /// <param name="smallest">Pivots must be larger than this in magnitude.</param>
    /// <returns>The column with too small a pivot, or -1.</returns>
    public static int Eliminate(double[] f, int size, int columns, ReadOnlySpan<double> smallest)
    {
        for (int k = 0; k < columns; k += Panel)
        {
            int end = Math.Min(k + Panel, columns);
            for (int j = k; j < end; j++)
            {
                Span<double> column = f.AsSpan(j * size, size);
                double pivot = column[j];
                if (!(Math.Abs(pivot) > smallest[j]))
                {
                    return j;
                }
                double inverse = 1 / pivot;
                for (int next = j + 1; next < end; next++)
                {
                    AddMultiple(-column[next] * inverse, column[next..], f.AsSpan(next * size + next, size - next));
                }
                Scale(inverse, column[(j + 1)..]);
            }
            Update(f, size, k, end);
        }
        return -1;
    }

    /// <summary>y += a x</summary>
    public static void AddMultiple(double a, ReadOnlySpan<double> x, Span<double> y)
    {
        if (a == 0)
        {
            return;
        }
        ref double from = ref MemoryMarshal.GetReference(x);
        ref double to = ref MemoryMarshal.GetReference(y);
        Vector<double> factor = new(a);
        int i = 0;
        for (; i <= x.Length - Vector<double>.Count; i += Vector<double>.Count)
        {
            Vector.FusedMultiplyAdd(factor, Vector.LoadUnsafe(ref from, (nuint)i), Vector.LoadUnsafe(ref to, (nuint)i))
                .StoreUnsafe(ref to, (nuint)i);
        }
        for (; i < x.Length; i++)
        {
            y[i] = Math.FusedMultiplyAdd(a, x[i], y[i]);
        }
    }

    public static double Dot(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        ref double left = ref MemoryMarshal.GetReference(x);
        ref double right = ref MemoryMarshal.GetReference(y);
        Vector<double> sum = Vector<double>.Zero;
        int i = 0;
        for (; i <= x.Length - Vector<double>.Count; i += Vector<double>.Count)
        {
            sum = Vector.FusedMultiplyAdd(Vector.LoadUnsafe(ref left, (nuint)i), Vector.LoadUnsafe(ref right, (nuint)i), sum);
        }
        double total = Vector.Sum(sum);
        for (; i < x.Length; i++)
        {
            total += x[i] * y[i];
        }
        return total;
    }

    private static void Scale(double a, Span<double> x)
    {
        for (int i = 0; i < x.Length; i++)
        {
            x[i] *= a;
        }
    }

    /// <summary>
    /// Subtracts L D L^T of the columns [first, end) from everything to their right. This is where nearly all the time goes, so
    /// both factors are first copied into the order in which the innermost loop reads them.
    /// </summary>
    private static void Update(double[] f, int size, int first, int end)
    {
        int count = size - end;
        int depth = end - first;
        if (count == 0)
        {
            return;
        }
        int slivers = (count + TileRows - 1) / TileRows;
        int strips = (count + TileColumns - 1) / TileColumns;
        double[] left = ArrayPool<double>.Shared.Rent(slivers * TileRows * depth);
        double[] right = ArrayPool<double>.Shared.Rent(strips * TileColumns * depth);
        Pack(f, size, first, end, TileRows, slivers, scale: false, left);
        Pack(f, size, first, end, TileColumns, strips, scale: true, right);

        const int BlockSlivers = 24; // as much of the left factor as fits the second-level cache
        int blocks = (slivers + BlockSlivers - 1) / BlockSlivers;
        if (count >= 512)
        {
            Parallel.For(0, blocks, Block);
        }
        else
        {
            for (int b = 0; b < blocks; b++)
            {
                Block(b);
            }
        }
        ArrayPool<double>.Shared.Return(left);
        ArrayPool<double>.Shared.Return(right);

        void Block(int b)
        {
            int from = b * BlockSlivers;
            int to = Math.Min(from + BlockSlivers, slivers);
            Span<double> edge = stackalloc double[TileRows * TileColumns];
            for (int t = 0; t < strips && t * TileColumns < to * TileRows; t++)
            {
                ref double strip = ref right[t * TileColumns * depth];
                for (int s = Math.Max(from, t * TileColumns / TileRows); s < to; s++)
                {
                    ref double sliver = ref left[s * TileRows * depth];
                    int row = end + s * TileRows;
                    int column = end + t * TileColumns;
                    if (row + TileRows <= size && column + TileColumns <= size)
                    {
                        Tile(depth, ref sliver, ref strip, ref f[row + column * size], size);
                        continue;
                    }
                    edge.Clear();
                    Tile(depth, ref sliver, ref strip, ref edge[0], TileRows);
                    for (int c = 0; c < Math.Min(TileColumns, size - column); c++)
                    {
                        for (int r = 0; r < Math.Min(TileRows, size - row); r++)
                        {
                            f[row + r + (column + c) * size] += edge[r + c * TileRows];
                        }
                    }
                }
            }
        }
    }

    /// <summary>Copies rows [end, size) of the panel in groups of <paramref name="width"/>, padded with zeros.</summary>
    private static void Pack(double[] f, int size, int first, int end, int width, int groups, bool scale, double[] to)
    {
        int depth = end - first;
        for (int p = 0; p < depth; p++)
        {
            ReadOnlySpan<double> column = f.AsSpan((first + p) * size, size);
            double factor = scale ? column[first + p] : 1;
            for (int g = 0; g < groups; g++)
            {
                int row = end + g * width;
                int at = (g * depth + p) * width;
                for (int r = 0; r < width; r++)
                {
                    to[at + r] = row + r < size ? factor * column[row + r] : 0;
                }
            }
        }
    }

    /// <summary>c -= a b^T for one tile.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Tile(int depth, ref double a, ref double b, ref double c, int size)
    {
        nuint width = (nuint)Vector<double>.Count;
        Vector<double> c00 = default, c10 = default, c01 = default, c11 = default;
        Vector<double> c02 = default, c12 = default, c03 = default, c13 = default;
        for (int p = 0; p < depth; p++)
        {
            Vector<double> a0 = Vector.LoadUnsafe(ref a);
            Vector<double> a1 = Vector.LoadUnsafe(ref a, width);
            Vector<double> b0 = new(b);
            Vector<double> b1 = new(Unsafe.Add(ref b, 1));
            c00 = Vector.FusedMultiplyAdd(a0, b0, c00);
            c10 = Vector.FusedMultiplyAdd(a1, b0, c10);
            c01 = Vector.FusedMultiplyAdd(a0, b1, c01);
            c11 = Vector.FusedMultiplyAdd(a1, b1, c11);
            Vector<double> b2 = new(Unsafe.Add(ref b, 2));
            Vector<double> b3 = new(Unsafe.Add(ref b, 3));
            c02 = Vector.FusedMultiplyAdd(a0, b2, c02);
            c12 = Vector.FusedMultiplyAdd(a1, b2, c12);
            c03 = Vector.FusedMultiplyAdd(a0, b3, c03);
            c13 = Vector.FusedMultiplyAdd(a1, b3, c13);
            a = ref Unsafe.Add(ref a, 2 * (int)width);
            b = ref Unsafe.Add(ref b, TileColumns);
        }
        Subtract(ref c, c00, c10);
        Subtract(ref Unsafe.Add(ref c, size), c01, c11);
        Subtract(ref Unsafe.Add(ref c, 2 * size), c02, c12);
        Subtract(ref Unsafe.Add(ref c, 3 * size), c03, c13);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Subtract(ref double c, Vector<double> low, Vector<double> high)
    {
        nuint width = (nuint)Vector<double>.Count;
        (Vector.LoadUnsafe(ref c) - low).StoreUnsafe(ref c);
        (Vector.LoadUnsafe(ref c, width) - high).StoreUnsafe(ref c, width);
    }
}
