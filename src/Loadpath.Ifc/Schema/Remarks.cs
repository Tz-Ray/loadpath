using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>A finding that does not know yet which element it is about.</summary>
internal readonly record struct Remark(Severity Severity, string Code, string Message);

/// <summary>Collects what is decided while one element is read. Saying the same thing twice counts once.</summary>
internal sealed class Remarks
{
    /// <summary>
    /// A shared shape is read once but remarked on for every element that uses it, so the number must stay small.
    /// </summary>
    private const int Most = 50;

    private readonly List<Remark> list = [];

    public IReadOnlyList<Remark> All => list;

    public void Note(string code, string message) => Add(new Remark(Severity.Note, code, message));

    public void Warn(string code, string message) => Add(new Remark(Severity.Warning, code, message));

    public void Add(Remark remark)
    {
        if (list.Count < Most && !list.Contains(remark))
        {
            list.Add(remark);
        }
    }

    public void Clear() => list.Clear();
}
