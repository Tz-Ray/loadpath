using System.Buffers;

namespace Loadpath.Report.Xlsx;

/// <summary>What has to be known about a sheet before its first row is written.</summary>
/// <param name="Name">See <see cref="Check"/> for what Excel allows.</param>
/// <param name="Widths">Column widths from column A on, in digits of the normal font.</param>
internal sealed record SheetOptions(string Name, IReadOnlyList<double> Widths)
{
    /// <summary>The longest name a sheet can have.</summary>
    public const int MaxName = 31;

    private static readonly SearchValues<char> Forbidden = SearchValues.Create(@"\/?*[]:");

    /// <summary>Rows that stay in view at the top. Printing repeats the last of them on every page.</summary>
    public int FrozenRows { get; init; }

    public int FrozenColumns { get; init; }

    public bool GridLines { get; init; } = true;

    public PaperSize Paper { get; init; }

    /// <summary>Text at the foot of every printed page, before the page number.</summary>
    public string Footer { get; init; } = "";

    /// <exception cref="ArgumentException">Excel would refuse a file with this sheet name.</exception>
    public static void Check(string name, IEnumerable<string> taken)
    {
        string? problem =
            name.Length == 0 ? "is empty"
            : name.Length > MaxName ? $"is longer than {MaxName} characters"
            : name.AsSpan().ContainsAny(Forbidden) ? @"contains one of \ / ? * [ ] :"
            : name[0] == '\'' || name[^1] == '\'' ? "begins or ends with an apostrophe"
            : CellText.Clean(name) != name || name.AsSpan().ContainsAny('\n', '\t') ? "contains a control character"
            : name.Equals("History", StringComparison.OrdinalIgnoreCase) ? "is reserved by Excel"
            : taken.Contains(name, StringComparer.OrdinalIgnoreCase) ? "is already in use"
            : null;
        if (problem is not null)
        {
            throw new ArgumentException($"the sheet name \"{name}\" {problem}", nameof(name));
        }
    }
}
