using Loadpath.Model;

namespace Loadpath.Steel;

/// <summary>A section with its axes turned to the principal ones.</summary>
/// <param name="Section">
/// Properties about the principal axes. If the axes had to be turned its shape is the outline in the turned axes.
/// </param>
/// <param name="Rotation">
/// Angle in radians from local y to the principal axis nearest to it, positive towards local z. A member with this section
/// needs its Up vector turned by the same angle about its own axis: up' = cos·z - sin·y.
/// </param>
public sealed record PrincipalSection(Section Section, double Rotation);

/// <summary>Section properties from the outline of a cross-section.</summary>
/// <remarks>
/// Area, second moments and moduli are integrated along the outline and include fillets. For I-shapes, channels, angles and
/// tees J is the sum over the plates with the corrections of El Darwish and Johnston for junctions and ends; for boxes it is
/// Bredt's formula plus the wall's own share. For any other outline J, Cw and the shear areas are solved by finite elements
/// over the section. Against those, J by formula is within 2 % for ordinary proportions, and the shear areas within 10 %
/// or, across the flanges of channels, 15 %.
/// Cw of closed and solid sections is neglected and given as 0. The root radius is the only rounding of rolled shapes that is
/// known, so tapered flanges and rounded toes are not in the figures.
/// </remarks>
public static class Sections
{
    /// <summary>
    /// Properties about axes through the centroid parallel to local y and z. A frame solver that takes y and z for principal
    /// axes needs <see cref="Principal"/> for angles and other shapes whose axes are not.
    /// </summary>
    /// <exception cref="ArgumentException">The dimensions do not make a section.</exception>
    public static Section Of(string name, SectionShape shape)
    {
        Validate(shape);
        return shape switch
        {
            PipeShape s => Round(name, s.Diameter, s.Diameter - 2 * s.Wall, s),
            RoundShape s => Round(name, s.Diameter, 0, s),
            _ => Build(name, shape, Region.Of(shape), Constants(shape)),
        };
    }

    /// <summary>Properties about the principal axes, and how far these are turned from local y and z.</summary>
    /// <exception cref="ArgumentException">The dimensions do not make a section.</exception>
    public static PrincipalSection Principal(string name, SectionShape shape)
    {
        Section section = Of(name, shape);
        Region region = Region.Of(shape);
        if (Math.Abs(region.Iyz) <= 1e-9 * (region.Iy + region.Iz))
        {
            return new PrincipalSection(section, 0);
        }

        double angle = Math.Atan(2 * region.Iyz / (region.Iz - region.Iy)) / 2;
        if (Math.Abs(angle) > Math.PI / 4 - 1e-6)
        {
            // Both principal axes are equally near, so take the strong one.
            angle = -Math.Sign(region.Iyz) * Math.PI / 4;
        }

        (double sin, double cos) = Math.SinCos(angle);
        double Turned(double along, double across) => 1 / (cos * cos / along + sin * sin / across);
        var constants = new SectionConstants(section.J, section.Cw, Turned(section.ShearY, section.ShearZ),
            Turned(section.ShearZ, section.ShearY));
        Region turned = region.Turned(angle);
        return new PrincipalSection(Build(name, turned.ToOutline(), turned, constants), angle);
    }

    /// <summary>Where the shear centre lies from the centroid, along local y and z.</summary>
    public static (double Y, double Z) ShearCentre(SectionShape shape)
    {
        Validate(shape);
        Region region = Region.Of(shape);
        switch (shape)
        {
            case ChannelShape s:
                (double width, double depth) = (s.Width - s.Web / 2, s.Depth - s.Flange);
                double beyondWeb = 3 * width * width * s.Flange / (6 * width * s.Flange + depth * s.Web);
                return (s.Web / 2 - beyondWeb - region.CentroidY, 0);
            case TeeShape s:
                return (0, s.Depth - s.Flange / 2 - region.CentroidZ);
            case AngleShape s:
                return (s.Thickness / 2 - region.CentroidY, s.Thickness / 2 - region.CentroidZ);
            case OutlineShape:
                var solution = new CrossSectionSolution(region);
                return (solution.CentreY, solution.CentreZ);
            default:
                return (0, 0);
        }
    }

    /// <summary>The outline of any shape as a polygon about its centroid, arcs cut into short straight pieces.</summary>
    /// <exception cref="ArgumentException">The dimensions do not make a section.</exception>
    public static OutlineShape Outline(SectionShape shape)
    {
        Validate(shape);
        return Region.Of(shape).Turned(0).ToOutline();
    }

    private readonly record struct SectionConstants(double J, double Cw, double ShearY, double ShearZ);

    private static Section Build(string name, SectionShape shape, Region region, SectionConstants constants)
    {
        (double reachY, double reachZ) = region.Reach();
        (double zy, double zz) = region.PlasticModuli();
        return new Section(name, region.Area, region.Iy, region.Iz, constants.J, constants.ShearY, constants.ShearZ,
            region.Iy / reachZ, region.Iz / reachY, zy, zz, constants.Cw, shape);
    }

    private static Section Round(string name, double outer, double inner, SectionShape shape)
    {
        double area = Math.PI / 4 * (outer * outer - inner * inner);
        double i = Math.PI / 64 * (Math.Pow(outer, 4) - Math.Pow(inner, 4));
        double z = (Math.Pow(outer, 3) - Math.Pow(inner, 3)) / 6;

        // Cowper's coefficient at Poisson's ratio 0: 6/7 for a solid bar, 1/2 for a thin tube.
        double ratio = Math.Pow(inner / outer, 2), square = Math.Pow(1 + ratio, 2);
        double shear = area * 6 * square / (7 * square + 20 * ratio);
        return new Section(name, area, i, i, 2 * i, shear, shear, 2 * i / outer, 2 * i / outer, z, z, 0, shape);
    }

    private static SectionConstants Constants(SectionShape shape)
    {
        switch (shape)
        {
            case IShape s:
                {
                    double between = s.Depth - s.Flange;
                    double j = 2 * Strip(s.Width, s.Flange, 2) + Strip(s.Depth - 2 * s.Flange, s.Web, 0)
                        + 2 * TeeJunction(s.Web, s.Flange, s.Fillet);
                    return new(j, s.Flange * Math.Pow(s.Width, 3) * between * between / 24, 5.0 / 3 * s.Width * s.Flange,
                        between * s.Web);
                }

            case ChannelShape s:
                {
                    (double width, double between) = (s.Width - s.Web / 2, s.Depth - s.Flange);
                    double j = 2 * Strip(s.Width, s.Flange, 2) + Strip(s.Depth - 2 * s.Flange, s.Web, 0)
                        + 2 * Corner(s.Web, s.Flange, s.Fillet);
                    double cw = s.Flange * Math.Pow(width, 3) * between * between / 12
                        * (3 * width * s.Flange + 2 * between * s.Web) / (6 * width * s.Flange + between * s.Web);

                    // Shear flow along the flanges is that of bending about z, which a tip starts with nothing.
                    double toCentroid = width * width * s.Flange / (2 * width * s.Flange + between * s.Web), rest = width - toCentroid;
                    double iz = 2 * s.Flange * width * (width * width / 12 + Math.Pow(width / 2 - toCentroid, 2))
                        + between * s.Web * toCentroid * toCentroid;
                    double flow = 2 * s.Flange * Math.Pow(width, 3)
                        * (rest * rest / 3 - rest * width / 4 + width * width / 20)
                        + s.Web * toCentroid * toCentroid * Math.Pow(between, 3) / 12;
                    return new(j, cw, iz * iz / flow, between * s.Web);
                }

            case TeeShape s:
                {
                    double stem = s.Depth - s.Flange / 2;
                    double j = Strip(s.Width, s.Flange, 2) + Strip(s.Depth - s.Flange, s.Web, 1) + TeeJunction(s.Web, s.Flange, s.Fillet);
                    return new(j, Math.Pow(s.Width * s.Flange, 3) / 144 + Math.Pow(stem * s.Web, 3) / 36,
                        5.0 / 6 * s.Width * s.Flange, 5.0 / 6 * s.Depth * s.Web);
                }

            case AngleShape s:
                {
                    double t = s.Thickness;
                    double j = Strip(s.Width, t, 2) + Strip(s.Depth - t, t, 1) + Corner(t, t, s.Fillet);
                    double cw = Math.Pow(t, 3) / 36 * (Math.Pow(s.Width - t / 2, 3) + Math.Pow(s.Depth - t / 2, 3));
                    return new(j, cw, 5.0 / 6 * s.Width * t, 5.0 / 6 * s.Depth * t);
                }

            case BoxShape s:
                {
                    double corner = Math.Max(0, s.OuterRadius - s.Wall / 2);
                    double around = 2 * (s.Depth + s.Width - 2 * s.Wall) - 2 * (4 - Math.PI) * corner;
                    double enclosed = (s.Depth - s.Wall) * (s.Width - s.Wall) - (4 - Math.PI) * corner * corner;
                    return new(4 * enclosed * enclosed * s.Wall / around + around * Math.Pow(s.Wall, 3) / 3, 0,
                        WallShearArea(s.Width - s.Wall, s.Depth - s.Wall), WallShearArea(s.Depth - s.Wall, s.Width - s.Wall));

                    // I² over the integral of (first moment)² / t around the wall, for shear along h.
                    double WallShearArea(double h, double b) => s.Wall * h * Math.Pow(h / 6 + b / 2, 2)
                        / (h * h / 60 + h * b / 12 + b * b / 8 + b * b * b / (24 * h));
                }

            case RectangleShape s:
                {
                    (double thin, double wide) = (Math.Min(s.Depth, s.Width), Math.Max(s.Depth, s.Width));
                    double ends = Enumerable.Range(0, 20).Select(i => 2 * i + 1)
                        .Sum(n => Math.Tanh(n * Math.PI * wide / (2 * thin)) / Math.Pow(n, 5));
                    double j = wide * Math.Pow(thin, 3) / 3 * (1 - 192 / Math.Pow(Math.PI, 5) * thin / wide * ends);
                    return new(j, 0, 5.0 / 6 * thin * wide, 5.0 / 6 * thin * wide);
                }

            default:
                {
                    var solution = new CrossSectionSolution(Region.Of(shape));
                    return new(solution.J, solution.Cw, solution.ShearY, solution.ShearZ);
                }
        }
    }

    /// <summary>J of a plate, less what its ends lose, whether free or at a corner.</summary>
    private static double Strip(double length, double t, int ends) => length * Math.Pow(t, 3) / 3 - 0.105 * ends * Math.Pow(t, 4);

    /// <summary>What J gains where a web runs into the middle of a flange.</summary>
    private static double TeeJunction(double web, double flange, double r)
    {
        double w = web / flange, f = r / flange;
        double factor = -0.042 + 0.2204 * w + 0.1355 * f - 0.0865 * w * f - 0.0725 * w * w;
        double circle = (Math.Pow(flange + r, 2) + (r + web / 4) * web) / (2 * r + flange);
        return factor * Math.Pow(circle, 4);
    }

    /// <summary>What J gains where a web runs into the end of a flange.</summary>
    private static double Corner(double web, double flange, double r)
    {
        double w = web / flange, f = r / flange;
        double factor = -0.0908 + 0.2621 * w + 0.1231 * f - 0.0752 * w * f - 0.0945 * w * w;
        double circle = 2 * (3 * r + web + flange - Math.Sqrt(2 * (2 * r + web) * (2 * r + flange)));
        return factor * Math.Pow(circle, 4);
    }

    private static void Validate(SectionShape shape)
    {
        bool sound = shape switch
        {
            IShape s => Positive(s.Depth, s.Width, s.Web, s.Flange) && s.Fillet >= 0 && s.Web + 2 * s.Fillet < s.Width
                && 2 * (s.Flange + s.Fillet) < s.Depth,
            ChannelShape s => Positive(s.Depth, s.Width, s.Web, s.Flange) && s.Fillet >= 0 && s.Web + s.Fillet < s.Width
                && 2 * (s.Flange + s.Fillet) < s.Depth,
            TeeShape s => Positive(s.Depth, s.Width, s.Web, s.Flange) && s.Fillet >= 0 && s.Web + 2 * s.Fillet < s.Width
                && s.Flange + s.Fillet < s.Depth,
            AngleShape s => Positive(s.Depth, s.Width, s.Thickness) && s.Fillet >= 0
                && s.Thickness + s.Fillet < Math.Min(s.Depth, s.Width),
            BoxShape s => Positive(s.Depth, s.Width, s.Wall) && s.OuterRadius >= 0 && 2 * s.Wall < Math.Min(s.Depth, s.Width)
                && 2 * s.OuterRadius <= Math.Min(s.Depth, s.Width),
            PipeShape s => Positive(s.Diameter, s.Wall) && 2 * s.Wall < s.Diameter,
            RectangleShape s => Positive(s.Depth, s.Width),
            RoundShape s => Positive(s.Diameter),
            OutlineShape s => s.Points.Count >= 3 && s.Holes.All(hole => hole.Count >= 3)
                && s.Points.Concat(s.Holes.SelectMany(hole => hole)).All(p => double.IsFinite(p.Y) && double.IsFinite(p.Z))
                && Region.Of(s) is { Area: > 0, Iy: > 0, Iz: > 0 },
            _ => false,
        };
        if (!sound)
        {
            throw new ArgumentException($"these dimensions do not make a section: {shape}", nameof(shape));
        }
    }

    private static bool Positive(params double[] lengths) => lengths.All(length => length > 0 && double.IsFinite(length));
}
