using System.Globalization;
using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>Plain words for what the other parts of the program express by names in code.</summary>
internal static class Words
{
    public const string Passed = "Passed";
    public const string Failed = "Failed";
    public const string NotChecked = "Not checked";

    public static string Of(Outcome outcome) => outcome switch
    {
        Outcome.Passed => Passed,
        Outcome.Failed => Failed,
        Outcome.NotChecked => NotChecked,
        _ => "Not required",
    };

    public static string Of(JointRule rule) => rule switch
    {
        JointRule.Frames => "frames into its side",
        JointRule.Splice => "continues in line",
        JointRule.Bearing => "lies on or crosses",
        JointRule.Brace => "brace reaches it",
        JointRule.Meeting => "axes meet",
        JointRule.Stated => "stated in the file",
        JointRule.Ground => "stands on the ground",
        _ => "joined to nothing",
    };

    public static string Of(FixityRule rule) => rule switch
    {
        FixityRule.BeamToColumn => "option, beam to column",
        FixityRule.BeamToBeam => "option, beam to beam",
        FixityRule.Brace => "braces are pinned",
        FixityRule.Continuous => "runs through",
        FixityRule.HoldsJoint => "or the joint could turn freely",
        FixityRule.OnlySupport => "or the member would fall",
        FixityRule.Base => "column base",
        _ => "free end",
    };

    /// <summary>The combination that gave the result, and where along the member.</summary>
    public static string Place(Check check) => check.Combination.Length == 0 ? ""
        : string.Create(CultureInfo.InvariantCulture, $"{check.Combination}, at {check.At:0.00} m");

    public static string SiUnit(Unit unit) => unit switch
    {
        Unit.None => "",
        Unit.Metre => "m",
        Unit.SquareMetre => "m²",
        Unit.CubicMetre => "m³",
        Unit.Metre4 => "m⁴",
        Unit.Metre6 => "m⁶",
        Unit.Newton => "N",
        Unit.NewtonMetre => "N·m",
        Unit.Pascal => "Pa",
        _ => unit.ToString(),
    };

    public static string Movement(SupportMovement movement)
    {
        (Vec3 t, Vec3 r) = (1e3 * movement.Translation, 1e3 * movement.Rotation);
        string text = string.Create(CultureInfo.InvariantCulture, $"moves by ({t.X:0.0##}, {t.Y:0.0##}, {t.Z:0.0##}) mm");
        return r == Vec3.Zero ? text
            : string.Create(CultureInfo.InvariantCulture, $"{text}, turns by ({r.X:0.0##}, {r.Y:0.0##}, {r.Z:0.0##}) mrad");
    }

    public static string Count(int number, string one, string many) => string.Create(CultureInfo.InvariantCulture, $"{number:N0} {(number == 1 ? one : many)}");
}
