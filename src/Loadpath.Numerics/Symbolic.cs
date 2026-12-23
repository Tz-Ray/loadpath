namespace Loadpath.Numerics;

/// <summary>
/// Everything about a factorization that depends only on where the entries are, not on their values: the order of elimination,
/// and the "supernodes", groups of consecutive columns with the same rows below them that are handled as dense blocks.
/// </summary>
public sealed class Symbolic
{
    /// <summary>One dense block. Its front is a square matrix over its own columns followed by <see cref="Below"/>.</summary>
    internal sealed class Supernode
    {
        public int First;
        public int Columns;
        public int[] Below = [];
        public int Parent = -1;
        public List<int> Children = [];

        /// <summary>Where each of <see cref="Below"/> lies in the parent's front.</summary>
        public int[] InParent = [];

        /// <summary>Work of this supernode and everything under it, in multiplications.</summary>
        public double WorkBelow;

        public int Front => Columns + Below.Length;
    }

    internal readonly Supernode[] Supernodes;

    /// <summary>The original number of each unknown, in order of elimination.</summary>
    internal readonly int[] Original;

    /// <summary>For each stored entry of the matrix, the supernode it goes to and where in the front.</summary>
    internal readonly int[] EntryStart;
    internal readonly int[] Entry;
    internal readonly int[] EntryPlace;

    private readonly int[] patternStart;
    private readonly int[] patternRow;

    private Symbolic(SparseSymmetric a, int[] original, Supernode[] supernodes)
    {
        Original = original;
        Supernodes = supernodes;
        patternStart = a.Start;
        patternRow = a.Row;

        int n = a.Size;
        int[] position = Inverse(original);
        int[] owner = new int[n];
        for (int s = 0; s < supernodes.Length; s++)
        {
            Array.Fill(owner, s, supernodes[s].First, supernodes[s].Columns);
        }
        int[] counts = new int[supernodes.Length + 1];
        int[] entryOwner = new int[a.Count];
        for (int j = 0; j < n; j++)
        {
            for (int p = a.Start[j]; p < a.Start[j + 1]; p++)
            {
                entryOwner[p] = owner[Math.Min(position[j], position[a.Row[p]])];
                counts[entryOwner[p] + 1]++;
            }
        }
        for (int s = 0; s < supernodes.Length; s++)
        {
            counts[s + 1] += counts[s];
        }
        EntryStart = [.. counts];
        Entry = new int[a.Count];
        EntryPlace = new int[a.Count];
        for (int j = 0; j < n; j++)
        {
            for (int p = a.Start[j]; p < a.Start[j + 1]; p++)
            {
                int column = Math.Min(position[j], position[a.Row[p]]);
                int row = Math.Max(position[j], position[a.Row[p]]);
                Supernode s = supernodes[entryOwner[p]];
                int at = counts[entryOwner[p]]++;
                Entry[at] = p;
                EntryPlace[at] = Place(s, row) + (column - s.First) * s.Front;
            }
        }
        foreach (Supernode s in supernodes)
        {
            if (s.Parent >= 0)
            {
                s.InParent = Array.ConvertAll(s.Below, row => Place(supernodes[s.Parent], row));
            }
        }
    }

    public int Size => Original.Length;

    /// <summary>Entries in the factor, diagonal included.</summary>
    public long FactorCount => Supernodes.Sum(s => (long)s.Columns * (s.Columns + 1) / 2 + (long)s.Columns * s.Below.Length);

    /// <summary>Multiplications needed for one factorization.</summary>
    public double Work => Supernodes.Where(s => s.Parent < 0).Sum(s => s.WorkBelow);

    /// <summary>Position of a row within a front.</summary>
    private static int Place(Supernode s, int row) =>
        row < s.First + s.Columns ? row - s.First : s.Columns + Array.BinarySearch(s.Below, row);

    internal bool Fits(SparseSymmetric a) =>
        ReferenceEquals(a.Start, patternStart) && ReferenceEquals(a.Row, patternRow)
        || a.Start.AsSpan().SequenceEqual(patternStart) && a.Row.AsSpan().SequenceEqual(patternRow);

    public static Symbolic Analyze(SparseSymmetric a)
    {
        int[] order = MinimumDegree.Order(a);
        order = Postorder(order, EliminationTree(a, order));
        return new Symbolic(a, order, Merge(Fundamental(a, order)));
    }

    private static int[] Inverse(int[] order)
    {
        int[] position = new int[order.Length];
        for (int k = 0; k < order.Length; k++)
        {
            position[order[k]] = k;
        }
        return position;
    }

    /// <summary>For each unknown, its neighbours that are eliminated before it, or after it. Both in the new numbering.</summary>
    private static (int[] Start, int[] Other) Neighbours(SparseSymmetric a, int[] position, bool after)
    {
        int n = a.Size;
        int[] start = new int[n + 1];
        ForEachPair((of, _) => start[of + 1]++);
        for (int i = 0; i < n; i++)
        {
            start[i + 1] += start[i];
        }
        int[] next = [.. start];
        int[] other = new int[start[n]];
        ForEachPair((of, neighbour) => other[next[of]++] = neighbour);
        return (start, other);

        void ForEachPair(Action<int, int> action)
        {
            for (int j = 0; j < n; j++)
            {
                for (int p = a.Start[j] + 1; p < a.Start[j + 1]; p++)
                {
                    int early = Math.Min(position[j], position[a.Row[p]]);
                    int late = Math.Max(position[j], position[a.Row[p]]);
                    action(after ? early : late, after ? late : early);
                }
            }
        }
    }

    /// <summary>Liu's algorithm. The parent of a column is the first row below the diagonal of the factor.</summary>
    private static int[] EliminationTree(SparseSymmetric a, int[] order)
    {
        int n = a.Size;
        (int[] start, int[] column) = Neighbours(a, Inverse(order), after: false);
        int[] parent = new int[n];
        int[] ancestor = new int[n]; // shortcuts towards the root
        Array.Fill(parent, -1);
        Array.Fill(ancestor, -1);
        for (int i = 0; i < n; i++)
        {
            for (int p = start[i]; p < start[i + 1]; p++)
            {
                int j = column[p];
                while (ancestor[j] >= 0 && ancestor[j] != i)
                {
                    (j, ancestor[j]) = (ancestor[j], i);
                }
                if (ancestor[j] < 0)
                {
                    ancestor[j] = i;
                    parent[j] = i;
                }
            }
        }
        return parent;
    }

    /// <summary>Renumbers so that every subtree is consecutive. The factor has the same entries as before.</summary>
    private static int[] Postorder(int[] order, int[] parent)
    {
        int n = order.Length;
        int[] firstChild = new int[n];
        int[] sibling = new int[n];
        Array.Fill(firstChild, -1);
        for (int j = n - 1; j >= 0; j--)
        {
            if (parent[j] >= 0)
            {
                sibling[j] = firstChild[parent[j]];
                firstChild[parent[j]] = j;
            }
        }
        int[] result = new int[n];
        int done = 0;
        Stack<int> stack = new();
        for (int root = 0; root < n; root++)
        {
            if (parent[root] >= 0)
            {
                continue;
            }
            sibling[root] = -1;
            stack.Push(root);
            while (stack.Count > 0)
            {
                int j = stack.Peek();
                if (firstChild[j] >= 0)
                {
                    int child = firstChild[j];
                    firstChild[j] = sibling[child];
                    stack.Push(child);
                }
                else
                {
                    result[done++] = order[stack.Pop()];
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Finds the supernodes that lose nothing: a column joins the one before it if that is its only child and has exactly the
    /// same rows below.
    /// </summary>
    private static List<Supernode> Fundamental(SparseSymmetric a, int[] order)
    {
        int n = a.Size;
        (int[] start, int[] row) = Neighbours(a, Inverse(order), after: true);
        List<Supernode> all = [];
        List<int>?[] waiting = new List<int>?[n]; // supernodes whose first row below is this column
        int[] mark = new int[n]; // the last supernode seen to have this row
        Array.Fill(mark, -1);
        for (int j = 0; j < n; j++)
        {
            ReadOnlySpan<int> own = row.AsSpan(start[j], start[j + 1] - start[j]);
            List<int> children = waiting[j] ?? [];
            waiting[j] = null;
            int id = all.Count - 1;
            if (children.Count == 1 && children[0] == id && AllMarked(own, id))
            {
                all[id].Columns++;
                all[id].Below = all[id].Below[1..];
            }
            else
            {
                id++;
                List<int> below = [];
                Collect(own);
                foreach (int child in children)
                {
                    all[child].Parent = id;
                    Collect(all[child].Below.AsSpan(1));
                }
                below.Sort();
                all.Add(new Supernode { First = j, Columns = 1, Below = [.. below] });

                void Collect(ReadOnlySpan<int> rows)
                {
                    foreach (int r in rows)
                    {
                        if (mark[r] != id)
                        {
                            mark[r] = id;
                            below.Add(r);
                        }
                    }
                }
            }
            if (all[id].Below.Length > 0)
            {
                (waiting[all[id].Below[0]] ??= []).Add(id);
            }
        }
        return all;

        bool AllMarked(ReadOnlySpan<int> rows, int id)
        {
            foreach (int r in rows)
            {
                if (mark[r] != id)
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>
    /// Joins small supernodes with the parent that follows them, at the price of storing some zeros. Dense blocks of a decent
    /// size are worth far more than the zeros cost.
    /// </summary>
    private static Supernode[] Merge(List<Supernode> all)
    {
        int[] into = [.. Enumerable.Range(0, all.Count)];
        double[] zeros = new double[all.Count];
        Stack<int> kept = new();
        for (int s = 0; s < all.Count; s++)
        {
            Supernode node = all[s];
            while (kept.TryPeek(out int before) && all[before].Parent >= 0 && Find(all[before].Parent) == s)
            {
                Supernode child = all[before];
                int columns = child.Columns + node.Columns;
                double added = (double)child.Columns * (node.Front - child.Below.Length);
                double total = zeros[before] + zeros[s] + added;
                double share = total / (columns * (columns + 1.0) / 2 + (double)columns * node.Below.Length);
                if (!(columns <= 8 || columns <= 16 && share < 0.5 || columns <= 48 && share < 0.1 || share < 0.05))
                {
                    break;
                }
                node.First = child.First;
                node.Columns = columns;
                zeros[s] = total;
                into[before] = s;
                kept.Pop();
            }
            kept.Push(s);
        }

        int[] survivors = [.. kept.Reverse()];
        int[] number = new int[all.Count];
        Supernode[] result = new Supernode[survivors.Length];
        for (int k = 0; k < survivors.Length; k++)
        {
            number[survivors[k]] = k;
            result[k] = all[survivors[k]];
        }
        for (int k = 0; k < result.Length; k++)
        {
            Supernode node = result[k];
            for (int c = 0; c < node.Columns; c++)
            {
                node.WorkBelow += (node.Front - c) * (double)(node.Front - c) / 2;
            }
            if (node.Parent >= 0)
            {
                node.Parent = number[Find(node.Parent)];
                result[node.Parent].Children.Add(k);
            }
            foreach (int child in node.Children)
            {
                node.WorkBelow += result[child].WorkBelow;
            }
        }
        return result;

        int Find(int s)
        {
            while (into[s] != s)
            {
                s = into[s] = into[into[s]];
            }
            return s;
        }
    }
}
