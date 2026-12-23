using Loadpath.Model;

namespace Loadpath.Steel.Tests;

/// <summary>US units, which most published examples use, and short ways to set up a member.</summary>
internal static class Kit
{
    public const double Inch = 0.0254;
    public const double Foot = 12 * Inch;
    public const double Inch2 = Inch * Inch;
    public const double Inch3 = Inch2 * Inch;
    public const double Inch4 = Inch2 * Inch2;
    public const double Inch6 = Inch4 * Inch2;
    public const double Kip = 4448.2216152605;
    public const double Ksi = Kip / Inch2;
    public const double KipFoot = Kip * Foot;
    public const double KipInch = Kip * Inch;

    public static Material Grade(double fyKsi, double eKsi = 29000) => new("steel", eKsi * Ksi, 11200 * Ksi, 7850, fyKsi * Ksi, 65 * Ksi);

    /// <summary>The section of a published example, with the properties the source gives put in place of the calculated ones.</summary>
    public static Section With(
        SectionShape shape, double a, double ix, double iy, double sx = 0, double zx = 0, double sy = 0, double zy = 0, double j = 0, double cw = 0)
    {
        Section own = Sections.Of("test", shape);
        return own with
        {
            Area = a * Inch2,
            Iy = ix * Inch4,
            Iz = iy * Inch4,
            Sy = sx > 0 ? sx * Inch3 : own.Sy,
            Zy = zx > 0 ? zx * Inch3 : own.Zy,
            Sz = sy > 0 ? sy * Inch3 : own.Sz,
            Zz = zy > 0 ? zy * Inch3 : own.Zz,
            J = j > 0 ? j * Inch4 : own.J,
            Cw = cw > 0 ? cw * Inch6 : own.Cw,
        };
    }

    /// <summary>The same forces all along the member.</summary>
    public static Demand Uniform(double length, double n = 0, double mx = 0, double my = 0, double vy = 0, double vx = 0, double t = 0)
    {
        InnerForces forces = new(n, vx, vy, t, mx, my);
        return new Demand("uniform", [new Station(0, forces, default), new Station(length, forces, default)]);
    }

    /// <summary>Forces that vary along the member, given at evenly spaced stations.</summary>
    public static Demand Varying(double length, Func<double, InnerForces> forces, int pieces = 20)
        => new("varying", [.. Enumerable.Range(0, pieces + 1).Select(i => new Station(length * i / pieces, forces((double)i / pieces), default))]);

    public static MemberCheck Lrfd(SteelMember member, params Demand[] demands) => SteelChecks.Check(member, DesignMethod.Lrfd, demands);

    public static MemberCheck Asd(SteelMember member, params Demand[] demands) => SteelChecks.Check(member, DesignMethod.Asd, demands);

    /// <summary>The least capacity among the checks whose name contains a text.</summary>
    public static double Capacity(this MemberCheck result, string name)
        => result.Checks.Where(c => c.Capacity is not null && c.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).Min(c => c.Capacity!.Value);

    public static Check Named(this MemberCheck result, string name)
        => Assert.Single(result.Checks, c => c.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The value of a symbol in the first check that uses it.</summary>
    public static double Value(this MemberCheck result, string symbol)
        => result.Checks.SelectMany(c => c.Steps).First(s => s.Symbol == symbol).Value;

    public static void Near(double expected, double actual, double relative)
        => Assert.True(Math.Abs(actual - expected) <= relative * Math.Abs(expected), $"expected {expected:G6} within {relative:P2}, got {actual:G6}");
}
