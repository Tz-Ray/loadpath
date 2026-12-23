namespace Loadpath.Report.Xlsx;

internal enum Horizontal
{
    /// <summary>Text to the left, numbers to the right.</summary>
    General,
    Left,
    Center,
    Right,
}

/// <summary>How a cell looks. Colours are six hexadecimal digits, red first.</summary>
internal sealed record CellStyle
{
    public static readonly CellStyle Normal = new();

    /// <summary>An Excel number format.</summary>
    public string Format { get; init; } = "General";

    public bool Bold { get; init; }

    public bool Italic { get; init; }

    public bool Underline { get; init; }

    public double Size { get; init; } = 11;

    public string Color { get; init; } = "000000";

    public string? Fill { get; init; }

    /// <summary>Colour of a thin line under the cell, or null for none.</summary>
    public string? LineBelow { get; init; }

    public Horizontal Horizontal { get; init; }

    /// <summary>Whether text starts at the top of a tall cell and not at its bottom.</summary>
    public bool AtTop { get; init; }

    public bool Wrap { get; init; }

    /// <summary>Marks the content as text even if somebody edits the cell, like an apostrophe typed in front of it.</summary>
    public bool KeepAsText { get; init; }
}

/// <summary>What a conditional format changes about a cell.</summary>
internal sealed record Highlight(string Color, string Fill, bool Bold = false);
