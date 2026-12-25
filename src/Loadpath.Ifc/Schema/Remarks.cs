using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>A finding that does not know yet which element it is about.</summary>
/// <param name="Differs">Whether the drawn member is not the one that will be checked, so that it cannot pass.</param>
internal readonly record struct Remark(Severity Severity, string Code, string Message, bool Differs = false);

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

    /// <summary>A warning that the section or the axis that is checked is not what the file draws.</summary>
    public void Differs(string code, string message) => Add(new Remark(Severity.Warning, code, message, true));

    /// <summary>Why the member cannot be checked as it is drawn, or null if it can.</summary>
    public string? Difference => list.Exists(remark => remark.Differs)
        ? string.Join("; ", list.Where(remark => remark.Differs).Select(remark => remark.Message)) : null;

    public void Add(Remark remark)
    {
        // Where there are too many, one that takes away the pass is still kept.
        bool room = list.Count < Most || (remark.Differs && !list.Exists(other => other.Differs));
        if (room && !list.Contains(remark))
        {
            list.Add(remark);
        }
    }

    public void Clear() => list.Clear();
}
