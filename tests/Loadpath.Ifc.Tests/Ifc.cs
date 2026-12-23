using System.Globalization;
using System.Text;
using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>
/// Writes small IFC files and reads them. Records #1 to #12 are always there: the project with its units, an origin, the
/// directions z, x and y (#6, #7, #8), default axes (#9), a placement at the origin (#10) and a context (#12).
/// </summary>
internal static class Ifc
{
    public const string Metres = "IFCSIUNIT(*,.LENGTHUNIT.,$,.METRE.)";
    public const string Millimetres = "IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.)";
    public const string Feet = "IFCCONVERSIONBASEDUNIT(#11,.LENGTHUNIT.,'FOOT',#13);"
        + "#13=IFCMEASUREWITHUNIT(IFCLENGTHMEASURE(0.3048),#14);#14=IFCSIUNIT(*,.LENGTHUNIT.,$,.METRE.)";
    public const string Radians = "IFCSIUNIT(*,.PLANEANGLEUNIT.,$,.RADIAN.)";
    public const string Degrees = "IFCCONVERSIONBASEDUNIT(#11,.PLANEANGLEUNIT.,'DEGREE',#15);"
        + "#15=IFCMEASUREWITHUNIT(IFCPLANEANGLEMEASURE(0.0174532925199433),#16);#16=IFCSIUNIT(*,.PLANEANGLEUNIT.,$,.RADIAN.)";

    public static string PathOf(string file) => Path.Combine(AppContext.BaseDirectory, "Files", file);

    public static string File(string data, string length = Millimetres, string angle = Radians, string schema = "IFC4") => $"""
        ISO-10303-21;
        HEADER;
        FILE_DESCRIPTION((''),'2;1');
        FILE_NAME('','',(''),(''),'','','');
        FILE_SCHEMA(('{schema}'));
        ENDSEC;
        DATA;
        #1=IFCPROJECT('project',$,$,$,$,$,$,(#12),#2);
        #2=IFCUNITASSIGNMENT((#3,#4));
        #3={length};
        #4={angle};
        #5=IFCCARTESIANPOINT((0.,0.,0.));
        #6=IFCDIRECTION((0.,0.,1.));
        #7=IFCDIRECTION((1.,0.,0.));
        #8=IFCDIRECTION((0.,1.,0.));
        #9=IFCAXIS2PLACEMENT3D(#5,$,$);
        #10=IFCLOCALPLACEMENT($,#9);
        #11=IFCDIMENSIONALEXPONENTS(1,0,0,0,0,0,0);
        #12=IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,#9,$);
        {data}
        ENDSEC;
        END-ISO-10303-21;
        """;

    /// <summary>An element with number #20 and identifier E whose body is the item #30, placed at the origin.</summary>
    public static string Element(string rest, string type = "IFCCOLUMN", string predefined = "$", string placement = "#10") =>
        $"""
        #20={type}('E',$,'E',$,$,{placement},#21,$,{predefined});
        #21=IFCPRODUCTDEFINITIONSHAPE($,$,(#22));
        #22=IFCSHAPEREPRESENTATION(#12,'Body','SweptSolid',(#30));
        {rest}
        """;

    /// <summary>The element whose body is a profile, #31, extruded along z.</summary>
    public static string Extruded(string profile, double depth = 3000, string type = "IFCCOLUMN") =>
        Element($"#30=IFCEXTRUDEDAREASOLID(#31,$,#6,{Number(depth)});#31={profile};", type);

    public static PhysicalModel Read(string file)
    {
        using var stream = new MemoryStream(Encoding.Latin1.GetBytes(file));
        PhysicalModel model = IfcReader.Read(stream, "test");
        Accounted(model);
        return model;
    }

    /// <summary>Reads a file with one element that has to come out as a member.</summary>
    public static (PhysicalMember Member, IReadOnlyList<Finding> Findings) One(string file)
    {
        PhysicalModel model = Read(file);
        Assert.DoesNotContain(model.Findings, f => f.Severity == Severity.Error);
        return (Assert.Single(model.Members), model.Findings);
    }

    /// <summary>Reads a file with one element that has to be left out, and returns why.</summary>
    public static Finding Failure(string file)
    {
        PhysicalModel model = Read(file);
        Assert.Empty(model.Members);
        return Assert.Single(model.Findings, f => f.Severity == Severity.Error);
    }

    /// <summary>The promise of the reader: every element is a member or has exactly one error, and members are sound.</summary>
    public static void Accounted(PhysicalModel model)
    {
        List<string> ids = [.. model.Members.Select(m => m.Id)];
        List<string> lost =
            [.. model.Findings.Where(f => f.Severity == Severity.Error && f.Subject.Length > 0).Select(f => f.Subject)];
        Assert.Equal(model.Read, ids.Count + lost.Count);
        Assert.Equal(model.Read, ids.Concat(lost).Distinct().Count());
        HashSet<string> envelopes = [.. model.Findings.Where(f => f.Code == "envelope-only").Select(f => f.Subject)];
        Assert.All(model.Members, m =>
        {
            Assert.True(double.IsFinite(m.Start.Length + m.End.Length + m.Up.Length));
            Assert.True((m.End - m.Start).Length >= 1e-3);
            Assert.True((m.End - m.Start).Normalized().Cross(m.Up.Normalized()).Length > 1e-3, "Up runs along the member");
            Assert.All(m.ConnectedTo, id => Assert.Contains(id, ids));
            Assert.Equal(m.OpenworkArea is not null, envelopes.Contains(m.Id));
            Assert.InRange(m.OpenworkArea ?? 0, 0, m.Shape is OutlineShape outline ? Enclosed(outline.Points) * (1 + 1e-4) : 0);
        });
    }

    private static double Enclosed(IReadOnlyList<(double Y, double Z)> points) =>
        points.Zip([.. points.Skip(1), points[0]], (a, b) => a.Y * b.Z - b.Y * a.Z).Sum() / 2;

    public static void Near(Vec3 expected, Vec3? actual, double tolerance = 1e-9) =>
        Assert.True(actual is Vec3 a && (a - expected).Length <= tolerance, $"expected {expected}, got {actual}");

    /// <summary>The direction in space of the section's positive y.</summary>
    public static Vec3 Side(PhysicalMember m) => m.Up.Cross(m.End - m.Start).Normalized();

    public static string Number(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.', StringComparison.Ordinal) ? text
            : text.Contains('E', StringComparison.Ordinal) ? text.Replace("E", ".E", StringComparison.Ordinal) : text + ".";
    }

    public static string Triple(Vec3 v) => $"({Number(v.X)},{Number(v.Y)},{Number(v.Z)})";
}
