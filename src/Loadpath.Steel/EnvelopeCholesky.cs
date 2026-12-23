namespace Loadpath.Steel;

/// <summary>
/// A symmetric positive definite matrix assembled from small ones and factored within its envelope. Unknowns are taken in
/// reverse breadth-first order, which for the thin walls of a steel section leaves an envelope a few nodes wide.
/// </summary>
internal sealed class EnvelopeCholesky
{
    private readonly int[] _place;
    private readonly int[] _first;
    private readonly double[][] _rows;

    /// <param name="elements">Small matrices with the unknown of each row, or -1 for rows to leave out.</param>
    /// <param name="shared">How many unknowns at the end are linked to many others; they are eliminated last.</param>
    public EnvelopeCholesky(IReadOnlyList<(int[] Unknowns, double[,] Matrix)> elements, int count, int shared)
    {
        _place = Order(elements, count, shared);
        _first = [.. Enumerable.Range(0, count)];
        foreach (var (unknowns, _) in elements)
        {
            int[] places = [.. unknowns.Where(u => u >= 0).Select(u => _place[u])];
            foreach (int place in places)
            {
                _first[place] = Math.Min(_first[place], places.Min());
            }
        }

        _rows = [.. _first.Select((first, row) => new double[row - first + 1])];
        foreach (var (unknowns, matrix) in elements)
        {
            for (int i = 0; i < unknowns.Length; i++)
            {
                for (int j = 0; j < unknowns.Length; j++)
                {
                    if (unknowns[i] >= 0 && unknowns[j] >= 0 && _place[unknowns[i]] is int row && _place[unknowns[j]] is int column
                        && column <= row)
                    {
                        _rows[row][column - _first[row]] += matrix[i, j];
                    }
                }
            }
        }

        for (int row = 0; row < count; row++)
        {
            double[] current = _rows[row];
            for (int column = _first[row]; column < row; column++)
            {
                current[column - _first[row]] = (current[column - _first[row]] - Overlap(row, column)) / _rows[column][^1];
            }

            double pivot = current[^1] - Overlap(row, row);
            current[^1] = pivot > 0 ? Math.Sqrt(pivot) : throw new InvalidOperationException("the matrix is not positive definite");
        }
    }

    /// <summary>Into how many unconnected parts the unknowns fall, shared ones aside.</summary>
    public int Pieces { get; private set; }

    public double[] Solve(double[] right)
    {
        double[] x = new double[right.Length];
        for (int i = 0; i < right.Length; i++)
        {
            x[_place[i]] = right[i];
        }

        for (int row = 0; row < x.Length; row++)
        {
            double[] entries = _rows[row];
            x[row] = (x[row] - Product(entries.AsSpan(0, entries.Length - 1), x.AsSpan(_first[row]))) / entries[^1];
        }

        for (int row = x.Length - 1; row >= 0; row--)
        {
            x[row] /= _rows[row][^1];
            for (int column = _first[row]; column < row; column++)
            {
                x[column] -= _rows[row][column - _first[row]] * x[row];
            }
        }

        return [.. _place.Select(place => x[place])];
    }

    /// <summary>Product of the parts of two rows that lie left of the given column.</summary>
    private double Overlap(int row, int column)
    {
        int from = Math.Max(_first[row], _first[column]);
        return Product(_rows[row].AsSpan(from - _first[row], column - from), _rows[column].AsSpan(from - _first[column]));
    }

    private static double Product(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }

    private int[] Order(IReadOnlyList<(int[] Unknowns, double[,] Matrix)> elements, int count, int shared)
    {
        int ordinary = count - shared;
        List<int>[] elementsOf = [.. Enumerable.Range(0, ordinary).Select(_ => new List<int>())];
        for (int e = 0; e < elements.Count; e++)
        {
            foreach (int unknown in elements[e].Unknowns.Where(u => u >= 0 && u < ordinary))
            {
                elementsOf[unknown].Add(e);
            }
        }

        int[] place = [.. Enumerable.Range(0, count)];
        bool[] placed = new bool[ordinary];
        int left = ordinary;
        for (int start = 0; start < ordinary; start++)
        {
            if (!placed[start])
            {
                // The unknown reached last lies at one end of the section, which is where a second search starts best.
                Pieces++;
                foreach (int unknown in Reached(Reached(start)[^1]))
                {
                    place[unknown] = --left;
                    placed[unknown] = true;
                }
            }
        }

        return place;

        List<int> Reached(int start)
        {
            var found = new List<int> { start };
            var seen = new HashSet<int> { start };
            for (int i = 0; i < found.Count; i++)
            {
                found.AddRange(elementsOf[found[i]].SelectMany(e => elements[e].Unknowns)
                    .Where(u => u >= 0 && u < ordinary && seen.Add(u)));
            }

            return found;
        }
    }
}
