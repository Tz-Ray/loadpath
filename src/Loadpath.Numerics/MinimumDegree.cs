namespace Loadpath.Numerics;

/// <summary>
/// Finds an order of elimination that keeps the factor sparse: always eliminate the unknown with the fewest neighbours left.
/// </summary>
/// <remarks>
/// The quotient-graph method of Amestoy, Davis and Duff, "An approximate minimum degree ordering algorithm" (1996): cliques
/// created by elimination are kept as "elements" instead of being written out, unknowns with the same neighbours are treated
/// as one, and degrees are bounded from above instead of being counted.
/// </remarks>
internal static class MinimumDegree
{
    /// <summary>Returns the unknowns in the order in which to eliminate them.</summary>
    public static int[] Order(SparseSymmetric a)
    {
        int n = a.Size;
        List<int>[] variables = new List<int>[n]; // neighbours not yet covered by an element
        List<int>[] elements = new List<int>[n]; // elements an unknown belongs to
        List<int>?[] members = new List<int>?[n]; // unknowns of an element, named after its pivot
        for (int i = 0; i < n; i++)
        {
            variables[i] = [];
            elements[i] = [];
        }
        for (int j = 0; j < n; j++)
        {
            for (int p = a.Start[j] + 1; p < a.Start[j + 1]; p++)
            {
                variables[a.Row[p]].Add(j);
                variables[j].Add(a.Row[p]);
            }
        }

        int[] weight = new int[n]; // unknowns this one stands for; 0 once it is merged or eliminated
        int[] merged = new int[n]; // next in the chain of unknowns merged into the same one
        int[] mergedEnd = new int[n];
        DegreeLists lists = new(n);
        for (int i = 0; i < n; i++)
        {
            weight[i] = 1;
            merged[i] = -1;
            mergedEnd[i] = i;
            lists.Put(i, variables[i].Count);
        }

        int[] order = new int[n];
        int done = 0;
        int[] mark = new int[n]; // mark[i] == stamp: i is in the current element
        int stamp = 0;
        int[] outside = new int[n]; // for an element: weight of its unknowns outside the current one
        int[] outsideStamp = new int[n];
        int[] elementWeight = new int[n]; // stays right for as long as the element lives
        Dictionary<long, List<int>> sameHash = [];

        while (done < n)
        {
            int pivot = lists.TakeSmallest();
            stamp++;
            mark[pivot] = stamp;
            List<int> current = [];
            int currentWeight = 0;

            void Collect(List<int> candidates)
            {
                foreach (int i in candidates)
                {
                    if (weight[i] > 0 && mark[i] != stamp)
                    {
                        mark[i] = stamp;
                        current.Add(i);
                        currentWeight += weight[i];
                    }
                }
            }

            Collect(variables[pivot]);
            foreach (int e in elements[pivot])
            {
                if (members[e] is { } m)
                {
                    Collect(m);
                    members[e] = null; // absorbed by the new element
                }
            }
            members[pivot] = current;
            Emit(pivot);

            foreach (int i in current)
            {
                foreach (int e in elements[i])
                {
                    if (outsideStamp[e] != stamp)
                    {
                        outsideStamp[e] = stamp;
                        outside[e] = elementWeight[e];
                    }
                    outside[e] -= weight[i];
                }
            }

            sameHash.Clear();
            int remaining = n - done;
            foreach (int i in current)
            {
                lists.Remove(i);
                long degree = currentWeight - weight[i];
                long hash = pivot;
                List<int> e2 = elements[i];
                int kept = 0;
                for (int x = 0; x < e2.Count; x++)
                {
                    int e = e2[x];
                    // Skip elements that are gone, and those that lie wholly within the new one.
                    if (members[e] is not null && outside[e] > 0)
                    {
                        e2[kept++] = e;
                        degree += outside[e];
                        hash += e;
                    }
                }
                e2.RemoveRange(kept, e2.Count - kept);
                e2.Add(pivot);
                List<int> v2 = variables[i];
                kept = 0;
                for (int x = 0; x < v2.Count; x++)
                {
                    int k = v2[x];
                    if (weight[k] > 0 && mark[k] != stamp)
                    {
                        v2[kept++] = k;
                        degree += weight[k];
                        hash += k;
                    }
                }
                v2.RemoveRange(kept, v2.Count - kept);

                if (degree == currentWeight - weight[i])
                {
                    // Its only neighbours are the other unknowns of this element, so eliminating it now costs nothing.
                    currentWeight -= weight[i];
                    remaining -= weight[i];
                    Emit(i);
                    continue;
                }
                lists.Degree[i] = (int)Math.Min(Math.Min(degree, remaining - weight[i]), (long)lists.Degree[i] + currentWeight - weight[i]);
                if (!sameHash.TryGetValue(hash, out List<int>? bucket))
                {
                    sameHash[hash] = bucket = [];
                }
                bucket.Add(i);
            }

            foreach (List<int> bucket in sameHash.Values)
            {
                MergeEqual(bucket);
            }
            current.RemoveAll(i => weight[i] == 0);
            elementWeight[pivot] = currentWeight;
            foreach (int i in current)
            {
                lists.Put(i, Math.Max(0, lists.Degree[i]));
            }
        }
        return order;

        void Emit(int i)
        {
            weight[i] = 0;
            for (int k = i; k >= 0; k = merged[k])
            {
                order[done++] = k;
            }
        }

        void MergeEqual(List<int> bucket)
        {
            for (int x = 0; x < bucket.Count; x++)
            {
                int i = bucket[x];
                if (weight[i] == 0)
                {
                    continue;
                }
                for (int y = x + 1; y < bucket.Count; y++)
                {
                    int j = bucket[y];
                    if (weight[j] > 0 && SameSet(elements[i], elements[j]) && SameSet(variables[i], variables[j]))
                    {
                        lists.Degree[i] -= weight[j];
                        weight[i] += weight[j];
                        weight[j] = 0;
                        merged[mergedEnd[i]] = j;
                        mergedEnd[i] = mergedEnd[j];
                    }
                }
            }
        }
    }

    private static bool SameSet(List<int> a, List<int> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }
        // Lists are short, and usually in the same order because they are filled in the same order.
        for (int k = 0; k < a.Count; k++)
        {
            if (a[k] != b[k] && !b.Contains(a[k]))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Unknowns grouped by degree, in doubly linked lists.</summary>
    private sealed class DegreeLists
    {
        public readonly int[] Degree;
        private readonly int[] head;
        private readonly int[] next;
        private readonly int[] previous;
        private int smallest;

        public DegreeLists(int n)
        {
            Degree = new int[n];
            head = new int[n + 1];
            next = new int[n];
            previous = new int[n];
            Array.Fill(head, -1);
            Array.Fill(previous, -2); // not in any list
        }

        public void Put(int i, int degree)
        {
            degree = Math.Min(degree, head.Length - 1);
            Degree[i] = degree;
            next[i] = head[degree];
            previous[i] = -1;
            if (next[i] >= 0)
            {
                previous[next[i]] = i;
            }
            head[degree] = i;
            smallest = Math.Min(smallest, degree);
        }

        public void Remove(int i)
        {
            if (previous[i] == -2)
            {
                return;
            }
            if (previous[i] >= 0)
            {
                next[previous[i]] = next[i];
            }
            else
            {
                head[Degree[i]] = next[i];
            }
            if (next[i] >= 0)
            {
                previous[next[i]] = previous[i];
            }
            previous[i] = -2;
        }

        public int TakeSmallest()
        {
            while (head[smallest] < 0)
            {
                smallest++;
            }
            int i = head[smallest];
            Remove(i);
            return i;
        }
    }
}
