using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>A straight member made from a body.</summary>
/// <param name="Mesh">Draws the body by its faces, for when it has to be scaled or joined with another.</param>
/// <param name="Exact">Whether the section comes from a profile whose dimensions the file states.</param>
internal sealed record Body(Straight Member, Func<Mesh> Mesh, bool Exact)
{
    public double Volume => (Member.Openwork is > 0 and double known ? known : Member.Area) * Member.Length;
}

/// <summary>Turns the solids of a body representation into one straight member.</summary>
internal sealed class Bodies(IfcData data, Placements placements, Profiles profiles, Curves curves, Meshes meshes)
{
    /// <summary>
    /// A bent member may leave the straight line between its ends by this much, in metres, before it is reported.
    /// </summary>
    private const double Straightness = 1e-3;

    /// <summary>How far the axes of two pieces of one member may lie apart, in metres.</summary>
    private const double InLine = 5e-3;

    /// <summary>The member described by all items of a shape representation.</summary>
    public Body OfRepresentation(StepRecord representation) => data.Once("representation", representation, ReadItems);

    private Body ReadItems(StepRecord representation)
    {
        List<Body> bodies = [];
        Unreadable? failure = null;
        int failed = 0;
        foreach (StepRecord item in representation[3].Items.Select(data.Follow).OfType<StepRecord>())
        {
            try
            {
                bodies.Add(data.Once("item", item, ReadItem));
            }
            catch (Unreadable problem)
            {
                failure ??= problem;
                failed++;
            }
        }

        if (bodies.Count == 0)
        {
            throw failure ?? new Unreadable("body-empty", $"{IfcData.Name(representation)} holds no shape");
        }

        if (failure is not null)
        {
            data.Remarks.Differs(
                "part-unreadable",
                $"{failed} of {failed + bodies.Count} parts of the body were left out: {failure.Message}");
        }

        return bodies.Count == 1 ? bodies[0] : Together(bodies);
    }

    /// <summary>A body in several pieces: the main one if there is one, otherwise a fit to all of them.</summary>
    private Body Together(List<Body> bodies)
    {
        Body largest = bodies.MaxBy(body => body.Volume)!;
        if (largest.Volume > 0.9 * bodies.Sum(body => body.Volume)
            && !bodies.Exists(body => Continues(largest.Member, body.Member)))
        {
            data.Remarks.Note(
                "small-parts-ignored",
                $"the body has {bodies.Count} parts; only the largest, with over 90 % of the volume, is used");
            return largest;
        }

        data.Remarks.Warn(
            "several-solids",
            $"the body consists of {bodies.Count} parts, which were treated as one");
        return Fit(Mesh.Together([.. bodies.Select(body => body.Mesh())]), "section-from-mesh", "the parts were joined");
    }

    /// <summary>Whether a part goes on where the main one stops: it lies in line with it and has as much section.</summary>
    private static bool Continues(Straight main, Straight part)
    {
        Vec3 axis = (main.End - main.Start).Normalized();
        return !ReferenceEquals(main, part) && Math.Abs(part.Area - main.Area) < 0.01 * main.Area
            && Math.Max((part.Start - main.Start).Cross(axis).Length, (part.End - main.Start).Cross(axis).Length) < InLine;
    }

    private Body ReadItem(StepRecord item)
    {
        if (meshes.Read(item) is Mesh mesh)
        {
            return Fit(mesh, "section-from-mesh", "the body is given only by its faces");
        }

        return item.Type switch
        {
            "IFCEXTRUDEDAREASOLID" => Extruded(item),
            "IFCEXTRUDEDAREASOLIDTAPERED" => Tapered(item),
            "IFCREVOLVEDAREASOLID" or "IFCREVOLVEDAREASOLIDTAPERED" => Revolved(item),
            "IFCSWEPTDISKSOLID" or "IFCSWEPTDISKSOLIDPOLYGONAL" => SweptDisk(item),
            "IFCMAPPEDITEM" => Mapped(item),
            "IFCBOOLEANRESULT" or "IFCBOOLEANCLIPPINGRESULT" => Clipped(item),
            "IFCCSGSOLID" => data.Once("item", data.Require(item, 0), ReadItem),
            _ => throw new Unreadable("body-unsupported", $"{IfcData.Name(item)} is not a kind of body that can be read"),
        };
    }

    private Body Extruded(StepRecord solid)
    {
        Profile profile = profiles.Read(data.Require(solid, 0));
        Affine plane = placements.OptionalAxes(solid, 1);
        Vec3 extrusion = Extrusion(solid, plane);
        Vec3 start = plane.Point(profile.Centroid);
        Mesh Draw() => Mesh.Prism(profile.Outline, plane, extrusion);

        if (IsDrawnFromTheSide(profile, extrusion.Length))
        {
            return Fit(Draw(), "drawn-from-side", "the body is extruded across the member, not along it");
        }

        double slope = extrusion.Normalized().Cross(plane.Z).Length;
        if (slope < 1e-3)
        {
            PlacedSection drawn = InSpace(profile, plane);
            return new Body(Straight.Create(start, start + extrusion, drawn, profile.Outline.Area), Draw, profile.Exact);
        }

        // Extruded at a slant: the section is what the body shows across its axis.
        data.Remarks.Note(
            "slanted-extrusion",
            "the body is extruded at a slant to its profile; the section was measured across the axis");
        Affine across = Affine.FromAxes(start, extrusion, plane.Y);
        across = across with { X = -across.Y, Y = across.X };
        Outline outline = profile.Outline.Transformed(p =>
        {
            Vec3 arm = plane.Point(p) - start;
            return new P2(arm.Dot(across.X), arm.Dot(across.Y));
        }) ?? throw new Unreadable("impossible-profile", $"the section of {IfcData.Name(solid)} has no area across the axis");
        PlacedSection section = Sections.FromOutline(outline, across);
        return new Body(Straight.Create(start, start + extrusion, section, outline.Area), Draw, false);
    }

    private Vec3 Extrusion(StepRecord solid, Affine plane)
    {
        Vec3 direction = IfcData.Direction(data.Require(solid, 2));
        return Math.Abs(direction.Z) > 0.05
            ? data.Size(solid, 3) * plane.Direction(direction)
            : throw new Unreadable("impossible-direction", $"{IfcData.Name(solid)} is extruded within the plane of its profile");
    }

    private static PlacedSection InSpace(Profile profile, Affine plane)
    {
        PlacedSection s = profile.Section;
        return new PlacedSection(
            s.Shape, plane.Point(s.Centroid), plane.Direction(s.Up), plane.Direction(s.Side), [.. s.Rim.Select(plane.Direction)]);
    }

    /// <summary>
    /// Stair stringers and plates are often drawn in side view and extruded by their thickness. A short piece of a compact
    /// section is not meant here.
    /// </summary>
    private static bool IsDrawnFromTheSide(Profile profile, double depth)
    {
        if (profile.Section.Shape is not (RectangleShape or OutlineShape))
        {
            return false;
        }

        P2 along = profile.Outline.LongestEdge();
        double length = Math.Max(profile.Outline.Extent(along), profile.Outline.Extent(along.Right));
        double breadth = Math.Min(profile.Outline.Extent(along), profile.Outline.Extent(along.Right));
        return length > 2 * depth && length > 2 * breadth;
    }

    private Body Tapered(StepRecord solid)
    {
        Profile first = profiles.Read(data.Require(solid, 0));
        Profile last = profiles.Read(data.Require(solid, 4));
        Affine plane = placements.OptionalAxes(solid, 1);
        Vec3 extrusion = Extrusion(solid, plane);
        Profile smaller = Smaller(first, last);
        Vec3 start = plane.Point(first.Centroid);
        Vec3 end = plane.Point(last.Centroid) + extrusion;
        return new Body(
            Straight.Create(start, end, InSpace(smaller, plane), smaller.Outline.Area),
            () => Mesh.Prism(smaller.Outline, plane, extrusion),
            smaller.Exact);
    }

    /// <summary>The section that stands for a member with another one at each end.</summary>
    private Profile Smaller(Profile first, Profile last)
    {
        if (ReferenceEquals(first, last))
        {
            return first;
        }

        string change = $"from {Profiles.Describe(first.Section.Shape)} to {Profiles.Describe(last.Section.Shape)}";
        data.Remarks.Differs(
            "tapered-member",
            $"the section changes along the member, {change}; the smaller one is used throughout");
        return first.Outline.Area <= last.Outline.Area ? first : last;
    }

    private Body Revolved(StepRecord solid)
    {
        Profile first = profiles.Read(data.Require(solid, 0));
        Profile last = solid.Type == "IFCREVOLVEDAREASOLIDTAPERED" ? profiles.Read(data.Require(solid, 4)) : first;
        Profile profile = Smaller(first, last);
        Affine plane = placements.OptionalAxes(solid, 1);
        StepRecord axis = data.Require(solid, 2);
        Vec3 pivot = plane.Point(data.Point(data.Require(axis, 0)));
        Vec3 around = plane.Direction(data.Optional(axis, 1) is StepRecord direction ? IfcData.Direction(direction) : Vec3.UnitZ);
        double angle = Math.Clamp(IfcData.Number(solid, 3) * data.AngleUnit, -2 * Math.PI, 2 * Math.PI);
        PlacedSection section = InSpace(profile, plane);
        Vec3 arm = plane.Point(first.Centroid) - pivot;
        Vec3 change = plane.Point(last.Centroid) - pivot - arm;
        Vec3 departure = around.Cross(arm);
        if (departure.Cross(plane.Z).Length > 0.01 * departure.Length)
        {
            throw new Unreadable(
                "impossible-direction",
                $"{IfcData.Name(solid)} turns about an axis that is not in the plane of its profile");
        }

        List<Vec3> path = [.. Enumerable.Range(0, 33).Select(i => pivot + Turned(arm + i / 32.0 * change, around, angle * i / 32))];
        PlacedSection halfway = section with
        {
            Up = Turned(section.Up, around, angle / 2),
            Side = Turned(section.Side, around, angle / 2),
            Rim = [.. section.Rim.Select(p => Turned(p, around, angle / 2))],
        };
        return Bent(path, halfway, profile.Outline.Area, profile.Exact);
    }

    private Body SweptDisk(StepRecord solid)
    {
        IReadOnlyList<Vec3> path = curves.Points(data.Require(solid, 0));
        double radius = data.Size(solid, 1);
        SectionShape shape = new RoundShape(2 * radius);
        if (solid[2].Number is not null)
        {
            double inner = data.Size(solid, 2);
            shape = inner < radius ? new PipeShape(2 * radius, radius - inner)
                : throw new Unreadable("impossible-profile", $"{IfcData.Name(solid)} is a pipe without a wall");
        }

        if (solid[3].Number is not null || solid[4].Number is not null)
        {
            data.Remarks.Warn(
                "sweep-limits-ignored",
                "the pipe or bar may use only a part of its path, but the whole path is used");
        }

        if (path.Count < 2 || ShapeOutline.Of(shape) is not Outline outline)
        {
            throw new Unreadable("impossible-profile", $"{IfcData.Name(solid)} has no usable path or section");
        }

        Vec3 chord = path[^1] - path[0];
        Affine across = Affine.FromAxes(path[0], chord.Length > 0 ? chord : Vec3.UnitZ, Vec3.UnitZ);
        return Bent(path, Sections.Place(shape, new P2(0, 1), outline, across), outline.Area, true);
    }

    /// <summary>A member along a path, replaced by the straight line between the ends of the path.</summary>
    private Body Bent(IReadOnlyList<Vec3> path, PlacedSection section, double area, bool exact)
    {
        Vec3 start = path[0];
        Vec3 chord = path[^1] - start;
        if (chord.Length < Straightness)
        {
            throw new Unreadable(
                "closed-path",
                "the member runs back to where it starts, so no straight member can stand for it");
        }

        double bow = path.Max(p => (p - start).Cross(chord.Normalized()).Length);
        if (bow > Straightness)
        {
            data.Remarks.Differs(
                "curved-member",
                $"the member is bent; the straight line between its ends, up to {IfcData.Millimetres(bow)} away, is used");
        }

        Straight member = Straight.Create(start, path[^1], section, area);
        return new Body(member, () => Drawing(member), exact);
    }

    /// <summary>IfcMappedItem: a shared representation, moved so that its mapping origin comes to lie on the target.</summary>
    private Body Mapped(StepRecord item)
    {
        StepRecord map = data.Require(item, 0);
        Affine by = Mapping(item, map);
        Body body = OfRepresentation(data.Require(map, 1));
        data.Spend(body.Member.Rim.Count);
        return by.KeepsShape
            ? new Body(body.Member.Moved(by), () => body.Mesh().Moved(by), body.Exact)
            : Fit(body.Mesh().Moved(by), "shape-scaled", "the shared shape is scaled where it is used");
    }

    private Affine Mapping(StepRecord item, StepRecord map)
    {
        Affine origin = placements.Axes(data.Require(map, 0));
        if (origin != Affine.Identity)
        {
            data.Remarks.Warn(
                "mapping-origin",
                "the shared shape has an origin of its own, which programs are known to treat differently");
        }

        Affine target = Operator(data.Require(item, 1));
        return target.After(origin.Inverse()!.Value);
    }

    private Affine Operator(StepRecord op)
    {
        Vec3 z = data.Optional(op, 4) is StepRecord third ? IfcData.Direction(third) : Vec3.UnitZ;
        Vec3? x = data.Optional(op, 0) is StepRecord first ? IfcData.Direction(first) : null;
        Affine axes = Affine.FromAxes(data.Point(data.Require(op, 2)), z, x);
        double scale = IfcData.Maybe(op, 3) ?? 1;
        double scaleY = IfcData.Maybe(op, 5) ?? scale;
        double scaleZ = IfcData.Maybe(op, 6) ?? scale;
        bool mirrored = data.Optional(op, 1) is StepRecord second && IfcData.Direction(second).Dot(axes.Y) < 0;
        return scale * scaleY * scaleZ > 0
            ? new Affine(axes.Origin, scale * axes.X, (mirrored ? -scaleY : scaleY) * axes.Y, scaleZ * axes.Z)
            : throw new Unreadable("impossible-size", $"{IfcData.Name(op)} scales a shape to nothing");
    }

    /// <summary>A body with pieces cut off. Boolean results nest as deep as there are cuts, so this walks down them.</summary>
    private Body Clipped(StepRecord result)
    {
        List<Cut> cuts = [];
        HashSet<long> seen = [];
        int ignored = 0;
        StepRecord first = result;
        while (first.Type is "IFCBOOLEANRESULT" or "IFCBOOLEANCLIPPINGRESULT")
        {
            data.Spend(100);
            if (!seen.Add(first.Id))
            {
                throw new Unreadable("circular", $"{IfcData.Name(first)} refers to itself");
            }

            Cut? cut = first[0].Enumeration == "DIFFERENCE" ? CutBy(data.Require(first, 2)) : null;
            if (cut is null)
            {
                ignored++;
            }
            else
            {
                cuts.Add(cut);
            }

            first = data.Require(first, 1);
        }

        cuts.Reverse();
        Body body = data.Once("item", first, ReadItem);
        if (ignored > 0)
        {
            data.Remarks.Differs("cut-ignored", $"{ignored} boolean operations on the body cannot be read; its ends may be wrong");
        }

        (Straight? member, CutCount count) = Cuts.Apply(body.Member, cuts, data.Spend);
        if (member is null)
        {
            throw new Unreadable("cut-away", "the cuts leave nothing of the member");
        }

        if (count.Shortening > 0)
        {
            string change = IfcData.Millimetres(body.Member.Length - member.Length);
            data.Remarks.Note(
                "cut-shortens",
                $"{count.Shortening} cuts through the whole section shorten the member by {change}");
        }

        if (count.Notches > 0)
        {
            data.Remarks.Note(
                "cut-partial",
                $"{count.Notches} cuts leave the length as it is: copes, holes, or cuts beside the member");
        }

        if (count.Lengthwise > 0)
        {
            data.Remarks.Differs(
                "cut-lengthwise",
                $"{count.Lengthwise} cuts run along the member and remove its axis; they are ignored");
        }

        return new Body(member, Draw, body.Exact);

        Mesh Draw()
        {
            if (member.Openwork is null && member.Cuts.All(cut => cut.IsEnd) && Losses.Of(member, true, data.Spend).IsSmall)
            {
                return Drawing(member);
            }

            data.Remarks.Differs("cut-ignored", "the body is scaled or joined with others as if it had not been cut");
            return member.Openwork is null ? Drawing(member) : body.Mesh();
        }
    }

    /// <summary>What a body takes away from another one, as an opening does.</summary>
    /// <exception cref="Unreadable">A part of the body cannot be used as a cut.</exception>
    public IReadOnlyList<Cut> CutsBy(StepRecord representation) => data.Once<IReadOnlyList<Cut>>(
        "cuts",
        representation,
        r => [.. r[3].Items.Select(item => data.Follow(item) ?? throw new Unreadable("missing-part", "a part is missing")).SelectMany(CutsByItem)]);

    private IEnumerable<Cut> CutsByItem(StepRecord item)
    {
        if (item.Type == "IFCMAPPEDITEM")
        {
            StepRecord map = data.Require(item, 0);
            Affine by = Mapping(item, map);
            return by.KeepsShape ? CutsBy(data.Require(map, 1)).Select(cut => cut.Moved(by))
                : throw new Unreadable("cut-ignored", $"{IfcData.Name(item)} is scaled");
        }

        return [CutBy(item) ?? throw new Unreadable("cut-ignored", $"{IfcData.Name(item)} cannot be read as a cut")];
    }

    private Cut? CutBy(StepRecord second)
    {
        try
        {
            return second.Type switch
            {
                "IFCHALFSPACESOLID" or "IFCBOXEDHALFSPACE" => HalfSpace(second),
                "IFCPOLYGONALBOUNDEDHALFSPACE" => HalfSpace(second) with
                {
                    ToOutline = placements.Axes(data.Require(second, 2)).Inverse(),
                    Boundary = curves.Loop(data.Require(second, 3)),
                },
                "IFCEXTRUDEDAREASOLID" => ExtrudedCut(second),
                _ => meshes.Read(second) is Mesh mesh ? MeshCut(mesh) : null,
            };
        }
        catch (Unreadable failure) when (failure.Code != "too-complex")
        {
            return null;
        }
    }

    private Cut HalfSpace(StepRecord halfSpace)
    {
        StepRecord surface = data.Require(halfSpace, 0);
        if (surface.Type != "IFCPLANE")
        {
            throw new Unreadable("cut-ignored", $"{IfcData.Name(surface)} is not a plane");
        }

        // With the flag set, the normal points away from the material of the half-space, which is what is taken away.
        Affine plane = placements.Axes(data.Require(surface, 0));
        return Cut.Behind(plane.Origin, IfcData.Flag(halfSpace, 1) ? -plane.Z : plane.Z);
    }

    private Cut ExtrudedCut(StepRecord solid)
    {
        Profile profile = profiles.Read(data.Require(solid, 0));
        Affine plane = placements.OptionalAxes(solid, 1);
        Affine box = plane with { Z = Extrusion(solid, plane) };
        return new Cut(plane.Origin, null, box.Inverse(), profile.Outline.Outer, true);
    }

    /// <summary>Some programs write even a plain box as faces.</summary>
    private Cut? MeshCut(Mesh mesh)
    {
        if (MeshFit.Fit(mesh, data.Spend) is not { Whole: true, Member: var prism })
        {
            return null;
        }

        Vec3 up = prism.Up.Normalized();
        var box = new Affine(prism.Start, up.Cross(prism.End - prism.Start).Normalized(), up, prism.End - prism.Start);
        return new Cut(prism.Start, null, box.Inverse(), [.. prism.Rim.Select(p => new P2(p.Dot(box.X), p.Dot(box.Y)))], true);
    }

    private Body Fit(Mesh mesh, string code, string reason)
    {
        MeshMember fit = MeshFit.Fit(mesh, data.Spend)
            ?? throw new Unreadable("mesh-flat", "the faces of the body do not enclose any space");
        Straight member = fit.Member;
        data.Remarks.Note(code, $"{reason}; the axis and {Profiles.Describe(member.Shape)} were fitted to it");
        if (!fit.Prismatic)
        {
            // More material than the envelope holds means that parts overlap, and then their sum says nothing.
            double material = (fit.Volume ?? 0) / member.Length;
            member = member with { Openwork = material <= 1.001 * member.Area ? Math.Min(material, member.Area) : 0 };
        }
        else if (fit.Volume is null)
        {
            data.Remarks.Differs(
                "body-open", "the faces of the body do not close, so what may be missing from it cannot be measured");
        }
        else if (fit.Whole && member.Cuts.Count > 0)
        {
            data.Remarks.Note("slanted-end", "the body has a slanted end; the member ends where its centre line does");
        }

        return new Body(member, () => mesh, false);
    }

    /// <summary>The faces of a straight member.</summary>
    private static Mesh Drawing(Straight member)
    {
        Vec3 along = member.End - member.Start;
        Affine across = Affine.FromAxes(member.Start, along, member.Up);
        across = across with { X = -across.Y, Y = across.X };
        Outline outline = Outline.Create([.. member.Rim.Select(p => new P2(p.Dot(across.X), p.Dot(across.Y)))], [])
            ?? throw new Unreadable("mesh-flat", "the section has no area across the axis");
        return Mesh.Prism(outline, across, along);
    }

    private static Vec3 Turned(Vec3 v, Vec3 around, double angle)
    {
        (double sin, double cos) = Math.SinCos(angle);
        return cos * v + sin * around.Cross(v) + (1 - cos) * around.Dot(v) * around;
    }
}
