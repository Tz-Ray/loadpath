using System.Text.RegularExpressions;
using Loadpath.Model;

namespace Loadpath.Cli;

/// <summary>Names sections the way drawings do.</summary>
internal static partial class SectionNames
{
    /// <summary>The designation in the member's name, such as W12X26 or IPE 300, or else the dimensions in millimetres.</summary>
    public static string Of(PhysicalMember member) =>
        Designation().Match(member.Name) is { Success: true } match ? match.Value : Dimensions(member.Shape);

    private static string Dimensions(SectionShape shape) => shape switch
    {
        IShape s => $"I {Mm(s.Depth)}x{Mm(s.Width)}x{Mm(s.Web)}x{Mm(s.Flange)}",
        BoxShape s => $"Box {Mm(s.Depth)}x{Mm(s.Width)}x{Mm(s.Wall)}",
        PipeShape s => $"Pipe {Mm(s.Diameter)}x{Mm(s.Wall)}",
        RectangleShape s => $"Bar {Mm(s.Depth)}x{Mm(s.Width)}",
        RoundShape s => $"Round {Mm(s.Diameter)}",
        ChannelShape s => $"Channel {Mm(s.Depth)}x{Mm(s.Width)}x{Mm(s.Web)}x{Mm(s.Flange)}",
        AngleShape s => $"Angle {Mm(s.Depth)}x{Mm(s.Width)}x{Mm(s.Thickness)}",
        TeeShape s => $"Tee {Mm(s.Depth)}x{Mm(s.Width)}x{Mm(s.Web)}x{Mm(s.Flange)}",
        OutlineShape s => $"Outline {Mm(s.Points.Max(p => p.Z) - s.Points.Min(p => p.Z))}x{Mm(s.Points.Max(p => p.Y) - s.Points.Min(p => p.Y))}",
        _ => shape.GetType().Name,
    };

    private static string Mm(double metres) => FormattableString.Invariant($"{metres * 1000:0.#}");

    [GeneratedRegex("""
        (?<![A-Z0-9])(?:
            (?:W|M|S|HP|C|MC|WT|MT|ST)\d{1,4}X\d+(?:\.\d+)?
          | (?:HSS|L|TS)\d[\d./-]*X\d[\d./-]*(?:X\d[\d./-]*)?
          | (?:IPE|IPN|HEA|HEB|HEM|HE|UPN|UPE|UB|UC|PFC)\s?\d{2,4}(?:\s?[ABM]\b)?(?:X\d+(?:X\d+)?)?
        )(?![A-Z0-9])
        """, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Designation();
}
