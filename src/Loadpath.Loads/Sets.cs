namespace Loadpath.Loads;

/// <summary>Sorts things into sets that hang together, directly or through others.</summary>
internal sealed class Sets<T> where T : notnull
{
    private readonly Dictionary<T, T> above = [];

    /// <summary>The one that stands for the whole set.</summary>
    public T Top(T item)
    {
        while (above.TryGetValue(item, out T? next))
        {
            if (above.TryGetValue(next, out T? last))
            {
                above[item] = last; // keeps the chains short
            }
            item = next;
        }
        return item;
    }

    public void Join(T a, T b)
    {
        (a, b) = (Top(a), Top(b));
        if (!a.Equals(b))
        {
            above[a] = b;
        }
    }
}
