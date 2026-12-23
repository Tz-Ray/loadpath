using Loadpath.Model;
using static Loadpath.Steel.Tests.Kit;

namespace Loadpath.Steel.Tests;

/// <summary>Members of all kinds, some chosen to reach every branch of the rules and some at random.</summary>
internal static class Samples
{
    /// <summary>One shape for each course that the rules can take, with its name.</summary>
    public static readonly IReadOnlyDictionary<string, SectionShape> Shapes = new Dictionary<string, SectionShape>
    {
        ["rolled"] = new IShape(0.300, 0.150, 0.0071, 0.0107, 0.015),
        ["rolled, noncompact flange"] = new IShape(0.300, 0.300, 0.0085, 0.011, 0.027),
        ["rolled, slender flange"] = new IShape(0.300, 0.300, 0.0085, 0.006, 0.010),
        ["welded, compact"] = new IShape(0.400, 0.200, 0.010, 0.016),
        ["welded, noncompact flange"] = new IShape(0.400, 0.400, 0.010, 0.016),
        ["welded, slender flange"] = new IShape(0.400, 0.400, 0.010, 0.008),
        ["welded, noncompact web"] = new IShape(1.000, 0.300, 0.008, 0.020),
        ["welded, noncompact web and flange"] = new IShape(1.000, 0.400, 0.008, 0.016),
        ["welded, noncompact web, slender flange"] = new IShape(1.000, 0.500, 0.008, 0.010),
        ["welded, slender web"] = new IShape(1.500, 0.300, 0.008, 0.020),
        ["welded, slender web, noncompact flange"] = new IShape(1.500, 0.400, 0.008, 0.016),
        ["welded, slender web and flange"] = new IShape(1.500, 0.500, 0.008, 0.012),
        ["channel"] = new ChannelShape(0.200, 0.080, 0.006, 0.011, 0.013),
        ["tee"] = new TeeShape(0.150, 0.150, 0.0071, 0.0107, 0.015),
        ["tee, slender stem"] = new TeeShape(0.200, 0.150, 0.006, 0.0107, 0.015),
        ["tube, compact"] = new BoxShape(0.200, 0.100, 0.008, 0.012),
        ["tube, noncompact flange"] = new BoxShape(0.200, 0.200, 0.0065, 0.010),
        ["tube, slender flange"] = new BoxShape(0.200, 0.200, 0.004, 0.006),
        ["tube, noncompact web"] = new BoxShape(0.400, 0.150, 0.005, 0.0075),
        ["tube, slender web"] = new BoxShape(0.600, 0.150, 0.004, 0.006),
        ["pipe, compact"] = new PipeShape(0.200, 0.008),
        ["pipe, noncompact"] = new PipeShape(0.500, 0.008),
        ["pipe, slender"] = new PipeShape(1.000, 0.005),
        ["round bar"] = new RoundShape(0.05),
        ["flat bar"] = new RectangleShape(0.100, 0.020),
    };

    public static TheoryData<string> Names => [.. Shapes.Keys];

    public static Material S355 => new("S355", 200e9, 77.2e9, 7850, 355e6, 490e6);

    /// <summary>A member of the given shape that has compression, moments about both axes and shears.</summary>
    public static (SteelMember Member, Demand Demand) Loaded(SectionShape shape, double length = 6)
    {
        Section section = Sections.Of("s", shape);
        double axial = 0.05 * S355.Fy * section.Area;
        return (new SteelMember("m", section, S355, length) { Lz = 1.1 * length, Braces = [0.4 * length] },
            Varying(length, x => new InnerForces(-axial, axial / 20, axial / 10, 0,
                0.1 * S355.Fy * section.Sy * 4 * x * (1 - x), 0.05 * S355.Fy * section.Sz * (1 - 2 * x)), 8));
    }

    /// <summary>The same with a torque all along that takes about the given part of what makes the section yield in shear.</summary>
    public static Demand Twisted(SteelMember member, Demand demand, double part)
    {
        double lever = member.Section.Shape switch
        {
            IShape s => Math.Max(s.Web, s.Flange),
            ChannelShape s => Math.Max(s.Web, s.Flange),
            TeeShape s => Math.Max(s.Web, s.Flange),
            _ => Math.Sqrt(member.Section.Area),
        };
        double torque = part * 0.6 * member.Material.Fy * member.Section.J / lever;
        return demand with { Stations = [.. demand.Stations.Select(s => s with { Forces = s.Forces with { T = torque } })] };
    }

    /// <summary>A shape with dimensions anyone could weld or roll, most of the time, and some odd ones.</summary>
    public static SectionShape Random(Random random)
    {
        double Between(double low, double high) => low * Math.Pow(high / low, random.NextDouble());
        double depth = Between(0.05, 2), width = Between(0.04, 0.8);
        double flange = Math.Min(Between(0.002, 0.08), 0.4 * depth), web = Math.Min(Between(0.002, 0.05), 0.8 * width);
        double room = Math.Min((depth - 2 * flange) / 2, (width - web) / 2);
        double fillet = random.Next(2) * 0.5 * random.NextDouble() * room;
        double wall = Between(0.002, 0.45 * Math.Min(depth, width));
        return random.Next(7) switch
        {
            0 or 1 => new IShape(depth, width, web, flange, fillet),
            2 => new ChannelShape(depth, width, web, flange, fillet),
            3 => new TeeShape(depth, width, web, flange, fillet),
            4 or 5 => new BoxShape(depth, width, wall, random.Next(2) * 1.5 * Math.Min(wall, 0.3 * Math.Min(depth, width))),
            _ => new PipeShape(depth, Math.Min(wall, 0.45 * depth)),
        };
    }
}
