using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Reads one beam, column or member.</summary>
internal sealed class Members
{
    /// <summary>Assemblies whose members seldom hold up the building.</summary>
    private static readonly HashSet<string> Secondary =
        ["IFCSTAIR", "IFCSTAIRFLIGHT", "IFCRAMP", "IFCRAMPFLIGHT", "IFCRAILING", "IFCCURTAINWALL", "IFCWINDOW", "IFCDOOR"];

    private readonly IfcData data;
    private readonly Relations relations;
    private readonly Placements placements;
    private readonly Curves curves;
    private readonly Profiles profiles;
    private readonly Bodies bodies;
    private readonly Materials materials;

    /// <summary>What a body lost, by its cuts, which are one list for all members with that body.</summary>
    private readonly Dictionary<(IReadOnlyList<(Cut, bool)> Cuts, SectionShape Shape, bool FlangesCount), Loss> losses = [];

    public Members(IfcData data, Relations relations)
    {
        this.data = data;
        this.relations = relations;
        placements = new Placements(data);
        curves = new Curves(data, placements);
        profiles = new Profiles(data, placements, curves);
        bodies = new Bodies(data, placements, profiles, curves, new Meshes(data, placements, curves));
        materials = new Materials(data);
    }

    /// <summary>The member, without its connections, which need all the others.</summary>
    /// <exception cref="Unreadable">The element cannot be represented.</exception>
    public PhysicalMember Read(StepRecord element, string id)
    {
        Affine placement = placements.OfElement(element);
        MaterialUse material = materials.Read(relations.MaterialOf(element));
        IReadOnlyList<Vec3>? axis = Axis(element);
        Straight unplaced = Shape(element, axis, material) with { Rim = [] };
        Straight member = unplaced.Moved(placement);
        RequireSound(member);
        if (member.Openwork is double area)
        {
            string share = area > 0
                ? $"it holds {IfcData.SquareCentimetres(area)} of material on average, {area / member.Area:P0} of the envelope"
                : "how much of it is material cannot be told, because its faces leave gaps or its parts overlap";
            data.Remarks.Warn(
                "envelope-only",
                "the section is not the same all along, so only its envelope is known, whose area and stiffness are too high; "
                    + share);
        }

        Vec3? axisStart = null;
        Vec3? axisEnd = null;
        if (axis is not null)
        {
            axisStart = placement.Point(axis[0]);
            axisEnd = placement.Point(axis[^1]);
            if ((axisEnd.Value - axisStart.Value).Dot(member.End - member.Start) < 0)
            {
                (axisStart, axisEnd) = (axisEnd, axisStart);
            }
        }

        string? predefined = Predefined(element[8]) ?? Predefined(relations.TypeOf(element)?[9] ?? default);
        MemberRole role = Roles.Of(element.Type, predefined, member.End - member.Start, data.Remarks);
        if (predefined == "MULLION" || relations.IsPartOf(element, Secondary))
        {
            data.Remarks.Note(
                "maybe-not-structural",
                "the member belongs to a stair, a railing or a facade, and may not be part of the frame");
        }

        Loss loss = Lost(element, unplaced, member, role);
        string?[] names = [element[2].Text, element[4].Text, element[7].Text];
        string name = names.FirstOrDefault(text => !string.IsNullOrWhiteSpace(text)) ?? "";
        string? storey = relations.StoreyOf(element);
        return new PhysicalMember(
            id, name, role, member.Start, member.End, member.Up, member.Shape, material.Name, storey, axisStart, axisEnd, [])
        {
            OpenworkArea = member.Openwork,
            NotAsDrawn = data.Remarks.Difference,
            StartCoped = loss.StartCoped,
            EndCoped = loss.EndCoped,
        };
    }

    /// <summary>What cuts and openings take from the section, with a warning if it is more than the checks may overlook.</summary>
    private Loss Lost(StepRecord element, Straight unplaced, Straight member, MemberRole role)
    {
        List<(Cut Cut, bool IsEnd)> cuts = [.. member.Cuts];
        IReadOnlyList<StepRecord?> openings = relations.OpeningsIn(element);
        int unknown = 0;
        foreach (StepRecord? opening in openings)
        {
            if (TakenBy(opening) is IReadOnlyList<Cut> taken)
            {
                cuts.AddRange(taken.Select(cut => (cut, false)));
            }
            else
            {
                unknown++;
            }
        }

        if (openings.Count > 0)
        {
            data.Remarks.Note("openings-ignored", $"{openings.Count} openings in the member are not taken into account");
        }

        if (unknown > 0)
        {
            data.Remarks.Differs("opening-unreadable", $"{unknown} openings in the member have no shape that can be measured");
        }

        // A lattice is not checked, whatever is cut from it.
        bool flangesCount = role != MemberRole.Beam;
        Loss loss = member.Openwork is not null ? default
            : openings.Count > unknown ? Losses.Of(member with { Cuts = cuts }, flangesCount, data.Spend)
            : InBody(unplaced, flangesCount);
        bool measured = cuts.Exists(cut => cut.Cut.Outside is not null);
        if (!loss.IsSmall)
        {
            string what = measured ? "parts of the section that are missing from the body are too large"
                : "cuts and openings in the member are too large";
            data.Remarks.Differs("section-cut", $"{what} to be left out: {loss}; the whole section is used");
        }
        else if (measured && loss.ToString() is { Length: > 0 } small)
        {
            data.Remarks.Note("body-partial", $"what is missing from the body is small and left out: {small}");
        }

        return loss;
    }

    private Loss InBody(Straight member, bool flangesCount)
    {
        (IReadOnlyList<(Cut, bool)>, SectionShape, bool) key = (member.Cuts, member.Shape, flangesCount);
        if (!losses.TryGetValue(key, out Loss loss))
        {
            losses[key] = loss = Losses.Of(member, flangesCount, data.Spend);
        }

        return loss;
    }

    /// <summary>The cuts that make an opening, in the coordinates of the building, or null if they cannot be read.</summary>
    private IReadOnlyList<Cut>? TakenBy(StepRecord? opening)
    {
        try
        {
            if (opening is null || Representation(opening, r => IsBody(r) || r[1].Text == "Reference") is not StepRecord body)
            {
                return null;
            }

            Affine placement = placements.OfElement(opening);
            return [.. bodies.CutsBy(body).Select(cut => cut.Moved(placement))];
        }
        catch (Unreadable failure) when (failure.Code != "too-complex")
        {
            return null;
        }
    }

    private static string? Predefined(StepValue value) =>
        value.Enumeration is "NOTDEFINED" or "USERDEFINED" ? null : value.Enumeration;

    private Straight Shape(StepRecord element, IReadOnlyList<Vec3>? axis, MaterialUse material)
    {
        Profile? first = material.Profile is StepRecord record ? Stated(record) : null;
        Profile? last = material.Taper?.Profile is StepRecord other ? Stated(other) : null;
        Profile? stated = first is not null && last is not null ? profiles.Smaller(first, last) : first;
        if (material.Taper is not null && (first is null || last is null))
        {
            data.Remarks.Differs("tapered-member", "the section changes along the member, and it cannot be read at both ends");
        }

        if (Representation(element, IsBody) is StepRecord representation)
        {
            Body body = bodies.OfRepresentation(representation);
            return stated is null ? body.Member : Compared(body, stated);
        }

        if (axis is not null && first is not null && stated is not null)
        {
            data.Remarks.Note("body-from-axis", $"the element has no body; it was built from its axis and {stated.Name}");
            bodies.Straighten(axis);
            return OnAxis(
                axis[0], axis[^1], stated, OffAxis(first, material.CardinalPoint),
                last is null ? null : OffAxis(last, material.Taper?.CardinalPoint));
        }

        throw new Unreadable("no-body", "the element has neither a body nor an axis with a profile");
    }

    /// <summary>The section named by the material. The body is what counts, so a failure here is only worth a remark.</summary>
    private Profile? Stated(StepRecord record)
    {
        try
        {
            return profiles.Read(record);
        }
        catch (Unreadable failure)
        {
            data.Remarks.Warn(
                "material-profile-unreadable",
                $"the profile given with the material cannot be read: {failure.Message}");
            return null;
        }
    }

    /// <summary>
    /// Checks the body against the profile given with the material. Where the body was only measured, a profile that matches in
    /// size and area knows the dimensions better, fillets above all. That includes a body that is not the same all along, where
    /// what is missing from the profile is measured afterwards, as it is for openings.
    /// </summary>
    private Straight Compared(Body body, Profile stated)
    {
        Straight member = body.Member;
        SectionShape shape = stated.Section.Shape;
        (double depth, double width) = Extent(member.Shape);
        (double statedDepth, double statedWidth) = Extent(shape);
        bool Close(double a, double b) => Math.Abs(a - b) <= 0.02 * Math.Max(a, b) + 1e-4;
        bool same = Close(depth, statedDepth) && Close(width, statedWidth);
        bool turned = Close(depth, statedWidth) && Close(width, statedDepth);
        double area = stated.Outline.Area;
        // A drawing without fillets lacks up to 8 % of the area, and stiffeners add to it. More than that is another section.
        double drawn = member.Openwork ?? member.Area;
        bool filled = body.Exact || (drawn > 0.9 * area && drawn < 1.2 * area
            && (member.Shape is OutlineShape || member.Shape.GetType() == shape.GetType()));
        if ((!same && !turned) || !filled)
        {
            data.Remarks.Warn(
                "section-mismatch",
                $"the body shows {Profiles.Describe(member.Shape)}, but the material comes with {stated.Name}; the body is used");
            return member;
        }

        // Only shapes that look the same from both ends can take over without knowing which way they face.
        bool symmetric = shape is IShape or BoxShape or RectangleShape or PipeShape or RoundShape;
        if (body.Exact || !stated.Exact || !symmetric || shape == member.Shape)
        {
            return member;
        }

        data.Remarks.Note(
            "section-from-profile-set",
            $"the dimensions of the section are those of {stated.Name}, given with the material");
        Vec3 up = same ? member.Up : member.Up.Cross(member.End - member.Start).Normalized();
        return member with { Shape = shape, Up = up, Openwork = null };
    }

    private static (double Depth, double Width) Extent(SectionShape shape)
    {
        P2 size = ShapeOutline.Of(shape)?.Size ?? default;
        return (size.Y, size.X);
    }

    /// <summary>A section placed on the reference axis.</summary>
    /// <param name="offAtStart">Where the centroid lies beside the axis, in the plane of the profile.</param>
    /// <param name="offAtEnd">The same at the end, if it is another place there.</param>
    private Straight OnAxis(Vec3 start, Vec3 end, Profile profile, P2 offAtStart, P2? offAtEnd)
    {
        Vec3 along = end - start;
        if (along.Length < 1e-6)
        {
            throw new Unreadable("no-length", "the reference axis has no length");
        }

        // The standard puts such an axis on z, and the profile in the plane of x and y.
        Affine plane = Affine.Identity with { Origin = start };
        if (along.Normalized().Z < 1 - 1e-6)
        {
            Affine across = Affine.FromAxes(start, along, Vec3.UnitZ);
            plane = across with { X = -across.Y, Y = across.X };
            data.Remarks.Note(
                "section-turn-assumed",
                "the axis does not run along z of the element; the depth of the section is taken to point to z");
        }

        PlacedSection s = profile.Section;
        var section = new PlacedSection(
            s.Shape, plane.Point(offAtStart), plane.Direction(s.Up), plane.Direction(s.Side), [.. s.Rim.Select(plane.Direction)]);
        return Straight.Create(section.Centroid, plane.Point(offAtEnd ?? offAtStart) + along, section, profile.Outline.Area);
    }

    private P2 OffAxis(Profile profile, long? cardinalPoint) => profile.Centroid - OnProfile(profile.Outline, cardinalPoint);

    /// <summary>IfcCardinalPointReference. Left is towards positive x, because the standard looks along the axis.</summary>
    private P2 OnProfile(Outline outline, long? cardinalPoint)
    {
        P2 middle = 0.5 * (outline.Min + outline.Max);
        P2 centroid = outline.Centroid;
        if (cardinalPoint is null)
        {
            data.Remarks.Note(
                "cardinal-point-missing",
                "no cardinal point is given; the origin of the profile is taken to lie on the axis");
            return new P2(0, 0);
        }

        if (cardinalPoint is >= 15 and <= 19)
        {
            data.Remarks.Warn("shear-centre", "the section is placed by its shear centre, which is taken to be its centroid");
        }

        switch (cardinalPoint)
        {
            case >= 1 and <= 9:
                long column = (cardinalPoint.Value - 1) % 3;
                long row = (cardinalPoint.Value - 1) / 3;
                return new P2(
                    column == 0 ? outline.Max.X : column == 1 ? middle.X : outline.Min.X,
                    row == 0 ? outline.Min.Y : row == 1 ? middle.Y : outline.Max.Y);
            case 10 or 15:
                return centroid;
            case 11 or 16:
                return new P2(centroid.X, outline.Min.Y);
            case 12 or 17:
                return new P2(outline.Max.X, centroid.Y);
            case 13 or 18:
                return new P2(outline.Min.X, centroid.Y);
            case 14 or 19:
                return new P2(centroid.X, outline.Max.Y);
        }

        data.Remarks.Warn("cardinal-point-unknown", $"cardinal point {cardinalPoint} is not defined; the centroid is used");
        return centroid;
    }

    /// <summary>The points of the axis representation in the coordinates of the element, or null.</summary>
    private IReadOnlyList<Vec3>? Axis(StepRecord element)
    {
        if (Representation(element, r => r[1].Text == "Axis") is not StepRecord representation)
        {
            return null;
        }

        try
        {
            StepRecord curve = (representation[3].Items is [var first, ..] ? data.Follow(first) : null)
                ?? throw new Unreadable("missing-part", $"{IfcData.Name(representation)} holds no curve");
            if (representation[3].Items.Count > 1 && Representation(element, IsBody) is null)
            {
                data.Remarks.Differs(
                    "axis-partial", $"the axis consists of {representation[3].Items.Count} curves, of which only the first is used");
            }

            IReadOnlyList<Vec3> points = curves.Points(curve);
            return points.Count >= 2 && (points[^1] - points[0]).Length > 1e-6
                ? points
                : throw new Unreadable("no-length", $"{IfcData.Name(curve)} has no length");
        }
        catch (Unreadable failure) when (failure.Code != "too-complex")
        {
            data.Remarks.Warn("axis-unreadable", $"the reference axis is left out: {failure.Message}");
            return null;
        }
    }

    private StepRecord? Representation(StepRecord element, Func<StepRecord, bool> wanted) =>
        data.Optional(element, 6)?[2].Items.Select(data.Follow).OfType<StepRecord>().FirstOrDefault(wanted);

    /// <summary>Old files do not always name the representation, but its type tells solids from drawings.</summary>
    private static bool IsBody(StepRecord representation) => representation[1].Text switch
    {
        "Body" or "Facetation" or "Body-FallBack" => true,
        null or "" =>
            representation[2].Text is "SweptSolid" or "AdvancedSweptSolid" or "Clipping" or "CSG" or "SolidModel" or "Brep"
            or "AdvancedBrep" or "SurfaceModel" or "Tessellation" or "MappedRepresentation",
        _ => false,
    };

    private static void RequireSound(Straight member)
    {
        double length = member.Length;
        if (!double.IsFinite(length + member.Start.Length + member.End.Length + member.Up.Length))
        {
            throw new Unreadable("not-a-number", "the coordinates of the member are not finite");
        }

        if (length < 1e-3)
        {
            throw new Unreadable("no-length", $"the member is only {IfcData.Millimetres(length)} long");
        }
    }
}
