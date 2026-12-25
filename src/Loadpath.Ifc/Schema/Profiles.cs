using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>A profile definition in its own plane.</summary>
/// <param name="Section">The shape in that plane, with z = 0. The profile's origin is wherever the file has put it.</param>
/// <param name="Exact">Whether the file states the dimensions, so that they were not measured on an outline.</param>
internal sealed record Profile(string Name, PlacedSection Section, Outline Outline, bool Exact)
{
    public P2 Centroid => Outline.Centroid;
}

/// <summary>
/// Reads profile definitions. The parameterised ones have their origin in the middle of the bounding box, not in the centroid.
/// </summary>
internal sealed class Profiles(IfcData data, Placements placements, Curves curves)
{
    public Profile Read(StepRecord profile) => data.Once("profile", profile, Interpret);

    /// <summary>The section that stands for a member with another one at each end.</summary>
    public Profile Smaller(Profile first, Profile last)
    {
        if (ReferenceEquals(first, last)
            || (first.Section.Shape == last.Section.Shape && first.Section.Up == last.Section.Up && first.Section.Side == last.Section.Side))
        {
            return first;
        }

        string change = $"from {Describe(first.Section.Shape)} to {Describe(last.Section.Shape)}";
        data.Remarks.Differs(
            "tapered-member",
            $"the section changes along the member, {change}; the smaller one is used throughout");
        return first.Outline.Area <= last.Outline.Area ? first : last;
    }

    private Profile Interpret(StepRecord p)
    {
        switch (p.Type)
        {
            case "IFCISHAPEPROFILEDEF":
                Ignored(p, 8, 9);
                return Standard(p, new IShape(data.Size(p, 4), data.Size(p, 3), data.Size(p, 5), data.Size(p, 6), Radius(p, 7)));

            case "IFCASYMMETRICISHAPEPROFILEDEF":
                return UnequalI(p);

            case "IFCRECTANGLEHOLLOWPROFILEDEF":
                if (p[6].Number is not null)
                {
                    data.Remarks.Note("profile-detail-ignored", $"{Title(p)}: the inner corner radius is not kept");
                }

                return Standard(p, new BoxShape(data.Size(p, 4), data.Size(p, 3), data.Size(p, 5), Radius(p, 7)));

            case "IFCRECTANGLEPROFILEDEF":
                return Standard(p, new RectangleShape(data.Size(p, 4), data.Size(p, 3)));

            case "IFCROUNDEDRECTANGLEPROFILEDEF":
                return Drawn(p, true, ShapeOutline.Rectangle(data.Size(p, 4), data.Size(p, 3), Radius(p, 5)));

            case "IFCCIRCLEHOLLOWPROFILEDEF":
                return Standard(p, new PipeShape(2 * data.Size(p, 3), data.Size(p, 4)));

            case "IFCCIRCLEPROFILEDEF":
                return Standard(p, new RoundShape(2 * data.Size(p, 3)));

            case "IFCELLIPSEPROFILEDEF":
                return Measured(p, Outline.Create(ShapeOutline.Ellipse(data.Size(p, 3), data.Size(p, 4)), []), Position(p));

            case "IFCLSHAPEPROFILEDEF":
                Ignored(p, 7, 8);
                return Standard(p, new AngleShape(data.Size(p, 3), LegWidth(p), data.Size(p, 5), Radius(p, 6)));

            case "IFCUSHAPEPROFILEDEF":
                Ignored(p, 8, 9);
                return Standard(
                    p, new ChannelShape(data.Size(p, 3), data.Size(p, 4), data.Size(p, 5), data.Size(p, 6), Radius(p, 7)));

            case "IFCTSHAPEPROFILEDEF":
                Ignored(p, 8, 9, 10, 11);
                return Standard(
                    p, new TeeShape(data.Size(p, 3), data.Size(p, 4), data.Size(p, 5), data.Size(p, 6), Radius(p, 7)));

            case "IFCZSHAPEPROFILEDEF":
                return Zed(p);

            case "IFCCSHAPEPROFILEDEF":
                return LippedChannel(p);

            case "IFCTRAPEZIUMPROFILEDEF":
                return Trapezium(p);

            case "IFCARBITRARYCLOSEDPROFILEDEF" or "IFCARBITRARYPROFILEDEFWITHVOIDS":
                IReadOnlyList<P2> outer = curves.Loop(data.Require(p, 2));
                IEnumerable<StepRecord> holes = p[3].Items.Select(item => data.Follow(item) ?? throw Missing(p));
                return Measured(p, Outline.Create(outer, [.. holes.Select(curves.Loop)]), Affine.Identity);

            case "IFCDERIVEDPROFILEDEF":
                return Derived(p, Read(data.Require(p, 2)), Operator(data.Require(p, 3)));

            case "IFCMIRROREDPROFILEDEF":
                return Derived(p, Read(data.Require(p, 2)), Affine.Identity with { X = -Vec3.UnitX });

            case "IFCCOMPOSITEPROFILEDEF":
                return Composite(p);
        }

        throw new Unreadable("profile-unsupported", $"{Title(p)} is not a kind of profile that can be read");
    }

    private Profile Standard(StepRecord p, SectionShape shape)
    {
        if (!IsPossible(shape))
        {
            throw Impossible(p);
        }

        if (!HasRoomForArcs(p, ShapeOutline.Corners(shape)))
        {
            shape = WithSharpCorners(shape);
        }

        return Placed(p, shape, ShapeOutline.Of(shape) ?? throw Impossible(p));
    }

    /// <summary>A profile whose sizes are given but for which the model has no shape of its own.</summary>
    private Profile Drawn(StepRecord p, bool possible, Corner[] corners)
    {
        if (!possible)
        {
            throw Impossible(p);
        }

        if (!HasRoomForArcs(p, corners))
        {
            corners = [.. corners.Select(corner => corner with { Radius = 0 })];
        }

        Outline outline = ShapeOutline.Polygon(corners) ?? throw Impossible(p);
        return Placed(p, Sections.ShapeOf(outline), outline);
    }

    private bool HasRoomForArcs(StepRecord p, Corner[] corners)
    {
        bool room = ShapeOutline.HasRoomForArcs(corners);
        if (!room)
        {
            data.Remarks.Warn(
                "fillet-impossible",
                $"{Title(p)} gives a corner radius that does not fit in the section; it is taken as 0");
        }

        return room;
    }

    private Profile Placed(StepRecord p, SectionShape shape, Outline drawn)
    {
        Affine position = Position(p);
        Outline outline = drawn.Transformed(point => Flat(position.Point(point))) ?? throw Impossible(p);
        return new Profile(Title(p), Sections.Place(shape, new P2(0, 1), drawn, position), outline, true);
    }

    private Profile Measured(StepRecord p, Outline? drawn, Affine position)
    {
        Outline outline = drawn?.Transformed(point => Flat(position.Point(point))) ?? throw Impossible(p);
        PlacedSection section = Sections.FromOutline(outline, Affine.Identity);
        if (section.Shape is not OutlineShape)
        {
            data.Remarks.Note(
                "section-recognised",
                $"{Title(p)} is only an outline; its dimensions match {Describe(section.Shape)}");
        }

        return new Profile(Title(p), section, outline, false);
    }

    private Profile UnequalI(StepRecord p)
    {
        double flange1 = data.Size(p, 6);
        double flange2 = flange1;
        if (p[9].Number is null)
        {
            data.Remarks.Note("flange-missing", $"{Title(p)} gives no top flange thickness; it is taken equal to the bottom one");
        }
        else
        {
            flange2 = data.Size(p, 9);
        }

        double depth = data.Size(p, 4);
        double web = data.Size(p, 5);
        double width1 = data.Size(p, 3);
        double width2 = data.Size(p, 8);
        return Drawn(
            p,
            IsLess(flange1 + flange2, depth) && IsLess(web, Math.Min(width1, width2)),
            ShapeOutline.UnequalI(depth, web, width1, flange1, Radius(p, 7), width2, flange2, Radius(p, 10)));
    }

    private Profile Zed(StepRecord p)
    {
        double depth = data.Size(p, 3);
        double flangeWidth = data.Size(p, 4);
        double web = data.Size(p, 5);
        double flange = data.Size(p, 6);
        double edgeRadius = data.LengthUnit * (IfcData.Maybe(p, 8) ?? 0);
        return Drawn(
            p,
            IsLess(2 * flange, depth) && IsLess(web, flangeWidth),
            ShapeOutline.Zed(depth, flangeWidth, web, flange, Radius(p, 7), edgeRadius));
    }

    private Profile LippedChannel(StepRecord p)
    {
        double depth = data.Size(p, 3);
        double width = data.Size(p, 4);
        double wall = data.Size(p, 5);
        double lip = data.Size(p, 6);
        return Drawn(
            p,
            IsLess(2 * wall, width) && IsLess(wall, lip) && IsLess(2 * lip, depth),
            ShapeOutline.LippedChannel(depth, width, wall, lip, Radius(p, 7)));
    }

    private Profile Trapezium(StepRecord p)
    {
        double bottom = data.Size(p, 3);
        double top = data.Size(p, 4);
        double y = data.Size(p, 5) / 2;
        double left = data.Length(p, 6) - bottom / 2;
        double middle = (Math.Min(-bottom / 2, left) + Math.Max(bottom / 2, left + top)) / 2;
        return Measured(
            p,
            ShapeOutline.Polygon(
            [
                new(-bottom / 2 - middle, -y), new(bottom / 2 - middle, -y), new(left + top - middle, y), new(left - middle, y),
            ]),
            Position(p));
    }

    private Profile Derived(StepRecord p, Profile parent, Affine by)
    {
        Outline outline = parent.Outline.Transformed(point => Flat(by.Point(point))) ?? throw Impossible(p);
        if (!by.KeepsShape)
        {
            data.Remarks.Note(
                "profile-scaled",
                $"{Title(p)} is a scaled copy of {parent.Name}; its section was measured on the scaled outline");
            return new Profile(Title(p), Sections.FromOutline(outline, Affine.Identity), outline, false);
        }

        PlacedSection s = parent.Section;
        var section = new PlacedSection(
            s.Shape, by.Point(s.Centroid), by.Direction(s.Up), by.Direction(s.Side), [.. s.Rim.Select(by.Direction)]);
        return parent with { Name = Title(p), Section = section, Outline = outline };
    }

    /// <summary>Several profiles side by side. The model has no shape for that, so the largest one stands for all.</summary>
    private Profile Composite(StepRecord p)
    {
        List<Profile> parts = [.. p[2].Items.Select(item => Read(data.Follow(item) ?? throw Missing(p)))];
        if (parts.Count == 0)
        {
            throw Missing(p);
        }

        Profile largest = parts.MaxBy(part => part.Outline.Area)!;
        if (parts.Count > 1)
        {
            double share = largest.Outline.Area / parts.Sum(part => part.Outline.Area);
            data.Remarks.Differs(
                "composite-profile",
                $"{Title(p)} has {parts.Count} parts; only the largest is used, with {share:P0} of the area");
        }

        return largest with { Name = Title(p) };
    }

    /// <summary>IfcCartesianTransformationOperator2D: axes that may be mirrored or scaled.</summary>
    private Affine Operator(StepRecord op)
    {
        Vec3? x = data.Optional(op, 0) is StepRecord first ? IfcData.Direction(first) : null;
        Vec3? y = data.Optional(op, 1) is StepRecord second ? IfcData.Direction(second) : null;
        Vec3 origin = data.Point(data.Require(op, 2));
        double scale = IfcData.Maybe(op, 3) ?? 1;
        double scaleY = IfcData.Maybe(op, 4) ?? scale;
        Vec3 axisX = x ?? (y is Vec3 given ? new Vec3(given.Y, -given.X, 0) : Vec3.UnitX);
        Vec3 left = Vec3.UnitZ.Cross(axisX);
        Vec3 axisY = y is Vec3 wanted && wanted.Dot(left) < 0 ? -left : left;
        return new Affine(origin, scale * axisX, scaleY * axisY, Vec3.UnitZ);
    }

    private Affine Position(StepRecord p) => placements.OptionalAxes(p, 2);

    private double Radius(StepRecord p, int index)
    {
        if (IfcData.Maybe(p, index) is double radius)
        {
            return Math.Max(radius, 0) * data.LengthUnit;
        }

        data.Remarks.Note("fillet-missing", $"{Title(p)} gives no corner radius; it is taken as 0");
        return 0;
    }

    private double LegWidth(StepRecord p)
    {
        if (p[4].Number is not null)
        {
            return data.Size(p, 4);
        }

        data.Remarks.Note("leg-missing", $"{Title(p)} gives one leg only; both are taken as equal");
        return data.Size(p, 3);
    }

    private void Ignored(StepRecord p, params int[] details)
    {
        if (details.Any(index => p[index].Number is not (null or 0)))
        {
            data.Remarks.Note(
                "profile-detail-ignored",
                $"{Title(p)}: rounded edges and sloping faces are not kept, only the mean thickness");
        }
    }

    private static bool IsPossible(SectionShape shape) => shape switch
    {
        IShape s => IsLess(2 * s.Flange, s.Depth) && IsLess(s.Web, s.Width),
        BoxShape s => IsLess(2 * s.Wall, Math.Min(s.Depth, s.Width)),
        PipeShape s => IsLess(2 * s.Wall, s.Diameter),
        ChannelShape s => IsLess(2 * s.Flange, s.Depth) && IsLess(s.Web, s.Width),
        AngleShape s => IsLess(s.Thickness, Math.Min(s.Depth, s.Width)),
        TeeShape s => IsLess(s.Flange, s.Depth) && IsLess(s.Web, s.Width),
        _ => true,
    };

    /// <summary>Less by at least a micrometre, so that it still is after rounding.</summary>
    private static bool IsLess(double part, double whole) => part < whole - 1e-6;

    private static SectionShape WithSharpCorners(SectionShape shape) => shape switch
    {
        IShape s => s with { Fillet = 0 },
        BoxShape s => s with { OuterRadius = 0 },
        ChannelShape s => s with { Fillet = 0 },
        AngleShape s => s with { Fillet = 0 },
        TeeShape s => s with { Fillet = 0 },
        _ => shape,
    };

    private static P2 Flat(Vec3 p) => new(p.X, p.Y);

    private static string Title(StepRecord p) =>
        string.IsNullOrWhiteSpace(p[1].Text) ? $"profile {IfcData.Name(p)}" : $"profile '{p[1].Text}'";

    private static Unreadable Impossible(StepRecord p) =>
        new("impossible-profile", $"the dimensions of {Title(p)} do not make a section ({IfcData.Name(p)})");

    private static Unreadable Missing(StepRecord p) =>
        new("missing-part", $"{IfcData.Name(p)} refers to a record that is not in the file");

    private static double Span(IEnumerable<double> values) => values.Max() - values.Min();

    /// <summary>A shape in words, depth first.</summary>
    public static string Describe(SectionShape shape)
    {
        static string Mm(double metres) => IfcData.Millimetres(metres).Replace(" mm", "", StringComparison.Ordinal);
        return shape switch
        {
            IShape s => $"an I-shape {Mm(s.Depth)} x {Mm(s.Width)} x {Mm(s.Web)} x {Mm(s.Flange)}, fillet {Mm(s.Fillet)} mm",
            BoxShape s => $"a hollow rectangle {Mm(s.Depth)} x {Mm(s.Width)} x {Mm(s.Wall)} mm",
            PipeShape s => $"a pipe {Mm(s.Diameter)} x {Mm(s.Wall)} mm",
            RectangleShape s => $"a rectangle {Mm(s.Depth)} x {Mm(s.Width)} mm",
            RoundShape s => $"a round bar {Mm(s.Diameter)} mm",
            ChannelShape s => $"a channel {Mm(s.Depth)} x {Mm(s.Width)} x {Mm(s.Web)} x {Mm(s.Flange)}, fillet {Mm(s.Fillet)} mm",
            AngleShape s => $"an angle {Mm(s.Depth)} x {Mm(s.Width)} x {Mm(s.Thickness)}, fillet {Mm(s.Fillet)} mm",
            TeeShape s => $"a tee {Mm(s.Depth)} x {Mm(s.Width)} x {Mm(s.Web)} x {Mm(s.Flange)}, fillet {Mm(s.Fillet)} mm",
            OutlineShape s => $"an outline of {s.Points.Count} points, "
                + $"{Mm(Span(s.Points.Select(p => p.Z)))} x {Mm(Span(s.Points.Select(p => p.Y)))} mm",
            _ => "an unknown shape",
        };
    }
}
