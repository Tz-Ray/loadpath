using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Loadpath.Ifc.Tests;
using Loadpath.Model;

namespace Loadpath.Cli.Tests;

public sealed class ProgramTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("loadpath-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void From_building_file_to_report()
    {
        string portal = Path.Combine(folder, "portal.ifc"), project = Path.Combine(folder, "portal.project.json"), report = Path.Combine(folder, "r.xlsx");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "portal.ifc"), portal);
        Assert.Equal(0, Run("init", portal).Status);
        Assert.Contains("\"S355\"", File.ReadAllText(project), StringComparison.Ordinal);
        Assert.Contains("not overwritten", Assert.Throws<UserException>(() => Run("init", portal)).Message, StringComparison.Ordinal);

        (int status, string output) = Run("check", portal, "--project", project, "--report", report);
        Assert.Contains("Members checked: ", output, StringComparison.Ordinal);
        Assert.InRange(status, 0, 1);
        using ZipArchive workbook = ZipFile.OpenRead(report);
        Assert.NotNull(workbook.GetEntry("xl/workbook.xml"));
        Assert.Empty(Directory.GetFiles(folder, "*.part"));

        (status, output) = Run("joints", portal);
        Assert.Equal(0, status);
        Assert.Equal(1 + 2 * 4, output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("check", "missing.ifc")]
    [InlineData("check", "a.ifc", "b.ifc")]
    [InlineData("check", "a.ifc", "--report")]
    [InlineData("check", "a.ifc", "--colour", "red")]
    [InlineData("joints", "a.ifc", "--report", "r.xlsx")]
    [InlineData("fly", "a.ifc")]
    public void Refuses_what_it_does_not_understand(params string[] args) => Assert.Throws<UserException>(() => Run(args));

    /// <summary>Nothing that was read is ever written over, whatever name it goes by, and two outputs never share a file.</summary>
    [Fact]
    public void Refuses_to_write_over_what_it_reads()
    {
        string portal = Path.Combine(folder, "portal.ifc"), project = Path.Combine(folder, "p.json"), sub = Path.Combine(folder, "sub");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "portal.ifc"), portal);
        File.WriteAllText(project, "{}");
        Directory.CreateDirectory(sub);
        byte[] before = File.ReadAllBytes(portal);

        Refused("--report", portal);
        Refused("--viewer", portal);
        Refused("--report", Path.Combine(sub, "..", "portal.ifc"));
        Refused("--report", Path.Combine(folder, "PORTAL.ifc")); // one file on many systems
        Refused("--project", project, "--report", project);
        Refused("--report", Path.Combine(folder, "x"), "--viewer", Path.Combine(folder, "x"));
        Refused("--report", folder);
        Refused("--report", folder + Path.DirectorySeparatorChar);
        Refused("--report", Path.Combine(folder, "nowhere", "r.xlsx"));
        Assert.Throws<UserException>(() => Run("init", portal, "--project", folder));
        Assert.Throws<UserException>(() => Run("init", portal, "--project", portal));
        if (!OperatingSystem.IsWindows()) // where links need special rights
        {
            File.CreateSymbolicLink(Path.Combine(folder, "link.xlsx"), portal);
            Directory.CreateSymbolicLink(Path.Combine(folder, "again"), folder);
            Refused("--report", Path.Combine(folder, "link.xlsx"));
            Refused("--report", Path.Combine(folder, "again", "portal.ifc"));
            Refused("--report", Path.Combine(folder, "again", "again", "x"), "--viewer", Path.Combine(folder, "x"));
        }
        Assert.Equal(before, File.ReadAllBytes(portal));
        Assert.Equal("{}", File.ReadAllText(project));
        Assert.Empty(Directory.GetFiles(folder, "*part*", SearchOption.TopDirectoryOnly));

        void Refused(params string[] options)
        {
            using StringWriter progress = new();
            Assert.Throws<UserException>(() => Program.Execute(["check", portal, .. options], TextWriter.Null, progress));
            Assert.Empty(progress.ToString()); // before any work, not after
        }
    }

    [Fact]
    public void A_wrong_unit_is_named_as_the_likely_cause()
    {
        string file = Path.Combine(folder, "tiny.ifc");
        string portal = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "portal.ifc"));
        string tiny = portal.Replace(".LENGTHUNIT.,.MILLI.", ".LENGTHUNIT.,.MICRO.", StringComparison.Ordinal); // as if metres were taken for millimetres
        Assert.NotEqual(portal, tiny);
        File.WriteAllText(file, tiny);
        UserException e = Assert.Throws<UserException>(() => Run("check", file));
        Assert.Contains("unit", e.Message, StringComparison.Ordinal);
    }

    /// <summary>A bolt hole in the beam changes nothing, an opening for a duct takes away its pass.</summary>
    [Theory]
    [InlineData(30, 30, "3 passed, 0 failed, 1 not fully checked; 0 not checked at all")]
    [InlineData(150, 400, "2 passed, 0 failed, 2 not fully checked; 0 not checked at all")]
    public void An_opening_in_the_file_reaches_the_verdict(int depth, int length, string verdict)
    {
        string file = Path.Combine(folder, "opening.ifc"), portal = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "portal.ifc"));
        File.WriteAllText(file, portal.Replace("/* brace */", $"""
            #200=IFCRELVOIDSELEMENT('0000000000000000000R11',$,$,$,#71,#201);
            #201=IFCOPENINGELEMENT('0000000000000000000O01',$,$,$,$,#202,#203,$,$);
            #202=IFCLOCALPLACEMENT(#70,#204);
            #203=IFCPRODUCTDEFINITIONSHAPE($,$,(#206));
            #204=IFCAXIS2PLACEMENT3D(#205,$,$);
            #205=IFCCARTESIANPOINT((0.,-150.,3000.));
            #206=IFCSHAPEREPRESENTATION(#12,'Body','SweptSolid',(#207));
            #207=IFCEXTRUDEDAREASOLID(#208,$,#6,{length}.);
            #208=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,300.,{depth}.);
            """, StringComparison.Ordinal));
        (int status, string output) = Run("check", file);
        Assert.Contains($"Members checked: {verdict}", output, StringComparison.Ordinal);
        Assert.Equal(1, status);
    }

    /// <summary>
    /// Four columns, four braces and four beams, of which one is given by its faces alone. Everything passes until a piece is
    /// missing that is over the limits.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0, 0, true)]
    [InlineData(40, 20, 3000, 3040, true)] // a bolt hole
    [InlineData(40, 20, 3000, 3042, false)]
    [InlineData(0, 150, 2800, 3200, false)] // a window for a duct
    [InlineData(150, 100, 0, 290, true)] // a cope
    [InlineData(150, 100, 0, 310, false)]
    [InlineData(0, 300, 2700, 3300, false)] // two pieces with nothing between them
    public void Only_a_body_with_all_its_parts_passes(double y, double depth, double from, double to, bool passes) =>
        Verdict(Table(Blocks.Body(200, Blocks.Ipe300(), new Block(y, depth, from, to))), passes);

    /// <summary>The same table, with one beam made of two solids.</summary>
    [Theory]
    [InlineData(3000, true)]
    [InlineData(3300, false)]
    public void Two_pieces_pass_only_if_they_meet(int second, bool passes) => Verdict(Table($"""
        #200=IFCEXTRUDEDAREASOLID(#32,$,#9,3000.);
        #201=IFCEXTRUDEDAREASOLID(#32,#202,#9,{6000 - second}.);
        #202=IFCAXIS2PLACEMENT3D(#203,$,$);
        #203=IFCCARTESIANPOINT((0.,0.,{second}.));
        """, "#200,#201"), passes);

    private void Verdict(string building, bool passes)
    {
        string file = Path.Combine(folder, "table.ifc"), project = Path.Combine(folder, "table.json");
        File.WriteAllText(file, building);
        File.WriteAllText(project, """{ "loads": { "rigidFloors": false } }""");
        (int status, string output) = Run("check", file, "--project", project);
        Assert.Contains($"Members checked: {(passes ? "12 passed, 0 failed, 0" : "11 passed, 0 failed, 1")} not fully checked; 0 not checked at all", output, StringComparison.Ordinal);
        Assert.Equal(passes ? 0 : 1, status);
    }

    /// <summary>A table of 6 x 6 x 4 m. The body of the first beam is 6 m long and in millimetres.</summary>
    private static string Table(string body, string items = "#200")
    {
        var members = new StringBuilder();
        int next = 50;
        foreach ((double x, double y) in new[] { (0.0, 0.0), (6000, 0), (0, 6000), (6000, 6000) })
        {
            Add("COLUMN", (x, y, 0), "0.,0.,1.", "1.,0.,0.", "#21");
        }

        Add("BEAM", (0, 0, 4000), "1.,0.,0.", "0.,1.,0.", items);
        Add("BEAM", (0, 6000, 4000), "1.,0.,0.", "0.,1.,0.", "#22");
        Add("BEAM", (0, 0, 4000), "0.,1.,0.", "-1.,0.,0.", "#22");
        Add("BEAM", (6000, 0, 4000), "0.,1.,0.", "-1.,0.,0.", "#22");
        Add("MEMBER", (0, 0, 0), "6.,0.,4.", "0.,1.,0.", "#23");
        Add("MEMBER", (0, 6000, 0), "6.,0.,4.", "0.,1.,0.", "#23");
        Add("MEMBER", (0, 0, 0), "0.,6.,4.", "1.,0.,0.", "#23");
        Add("MEMBER", (6000, 0, 0), "0.,6.,4.", "1.,0.,0.", "#23");
        return $"""
            ISO-10303-21;
            HEADER;
            FILE_DESCRIPTION((''),'2;1');
            FILE_NAME('','',(''),(''),'','','');
            FILE_SCHEMA(('IFC4'));
            ENDSEC;
            DATA;
            #1=IFCPROJECT('P',$,$,$,$,$,$,(#6),#2);
            #2=IFCUNITASSIGNMENT((#3,#4));
            #3=IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.);
            #4=IFCSIUNIT(*,.PLANEANGLEUNIT.,$,.RADIAN.);
            #6=IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,#7,$);
            #7=IFCAXIS2PLACEMENT3D(#8,$,$);
            #8=IFCCARTESIANPOINT((0.,0.,0.));
            #9=IFCDIRECTION((0.,0.,1.));
            #10=IFCMATERIAL('S355',$,'Steel');
            #11=IFCRELASSOCIATESMATERIAL('M',$,$,$,({string.Join(',', Enumerable.Range(0, 12).Select(i => $"#{50 + 10 * i}"))}),#10);
            #21=IFCEXTRUDEDAREASOLID(#31,$,#9,4000.);
            #22=IFCEXTRUDEDAREASOLID(#32,$,#9,6000.);
            #23=IFCEXTRUDEDAREASOLID(#33,$,#9,7211.102550927979);
            #31=IFCISHAPEPROFILEDEF(.AREA.,'HEB200',$,200.,200.,9.,15.,18.,$,$);
            #32=IFCISHAPEPROFILEDEF(.AREA.,'IPE300',$,150.,300.,7.1,10.7,15.,$,$);
            #33=IFCCIRCLEHOLLOWPROFILEDEF(.AREA.,'CHS114.3x5',$,57.15,5.);
            {members}{body}
            ENDSEC;
            END-ISO-10303-21;
            """;

        void Add(string type, (double X, double Y, double Z) at, string along, string across, string solid)
        {
            members.AppendLine(CultureInfo.InvariantCulture, $"""
                #{next}=IFC{type}('E{next}',$,'E{next}',$,$,#{next + 1},#{next + 2},$,$);
                #{next + 1}=IFCLOCALPLACEMENT($,#{next + 3});
                #{next + 2}=IFCPRODUCTDEFINITIONSHAPE($,$,(#{next + 4}));
                #{next + 3}=IFCAXIS2PLACEMENT3D(#{next + 5},#{next + 6},#{next + 7});
                #{next + 4}=IFCSHAPEREPRESENTATION(#6,'Body','SweptSolid',({solid}));
                #{next + 5}=IFCCARTESIANPOINT(({at.X:0.0},{at.Y:0.0},{at.Z:0.0}));
                #{next + 6}=IFCDIRECTION(({along}));
                #{next + 7}=IFCDIRECTION(({across}));
                """);
            next += 10;
        }
    }

    /// <summary>What nobody foresaw is told apart from a building that failed and from input that was refused.</summary>
    [Fact]
    public void A_mistake_in_the_program_has_an_exit_status_of_its_own()
    {
        using StringWriter errors = new();
        Assert.Equal(2, Program.Guard(() => throw new UserException("no such file"), errors));
        Assert.Equal($"loadpath: no such file{Environment.NewLine}", errors.ToString());

        errors.GetStringBuilder().Clear();
        Assert.Equal(3, Program.Guard(() => throw new AggregateException(new KeyNotFoundException("node N7")), errors));
        string text = errors.ToString();
        Assert.Contains("mistake in the program", text, StringComparison.Ordinal);
        Assert.Contains("KeyNotFoundException: node N7", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".cs", text, StringComparison.Ordinal); // no places on the machine where it was built
        Assert.Equal(0, Program.Guard(() => 0, errors));
        Assert.Contains("3 if", Run("help").Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "loads": { "floorDead": 3 } }""")] // the unit is part of the name
    [InlineData("""{ "loads": { "floorDeadKPa": 3500 } }""")]
    [InlineData("""{ "loads": { "floorDeadKPa": -1 } }""")]
    [InlineData("""{ "loads": { "openings": [[1, 2]] } }""")]
    [InlineData("""{ "loads": null }""")]
    [InlineData("""{ "joints": { "beamToColumn": 1 } }""")]
    [InlineData("""{ "joints": { "beamToColumn": "loose" } }""")]
    [InlineData("""{ "materials": [{ "fyMPa": 355 }] }""")]
    [InlineData("""{ "materials": [{ "match": "x", "fyMPa": 355, "fuMPa": 300 }] }""")]
    [InlineData("""{ "design": { "netAreaRatio": 0 } }""")]
    [InlineData("null")]
    public void Refuses_projects_that_make_no_sense(string text) => Assert.Throws<JsonException>(() => Project.Parse(text));

    [Fact]
    public void Projects_survive_writing_and_reading()
    {
        Project project = Project.Parse("""
            {
              // comments are welcome
              "method": "asd", "title": "Shed",
              "loads": { "windKPa": 0.5, "span": "twoWay", "openings": [[1, 2, 3.5]] },
              "joints": { "beamToColumn": "rigid", "columnBase": "auto" },
              "materials": [{ "match": "mystery", "kind": "steel", "fyMPa": 300, "stiffnessGPa": 205 }],
            }
            """);
        Assert.Equal(project.Write(), Project.Parse(project.Write()).Write());
        Assert.Equal(JointChoice.Rigid, project.Joints.BeamToColumn);
        MaterialChoice m = new Materials(project.Materials).Of("Mystery metal", Ipe);
        Assert.Equal((300e6, 205e9, false), (m.Material.Fy, m.Material.E, m.Guessed));
    }

    /// <summary>A rule that states something else about concrete does not make steel of it.</summary>
    [Fact]
    public void A_rule_without_a_kind_goes_by_the_name()
    {
        Project project = Project.Parse("""
            {
              "materials": [
                { "match": "concrete", "stiffnessGPa": 30 }, { "match": "GL24", "densityKgPerM3": 420 },
                { "match": "glued", "kind": "timber" }, { "match": "beam", "fyMPa": 275 }
              ]
            }
            """);
        Material concrete = Of("Concrete C30/37", MaterialKind.Concrete), timber = Of("GL24h", MaterialKind.Timber);
        Assert.Equal((30e9, 2400, 0), (concrete.E, concrete.Density, concrete.Fy));
        Assert.Equal((11e9, 420, 0), (timber.E, timber.Density, timber.Fy));
        Assert.Equal(11e9, Of("Glued laminated", MaterialKind.Timber).E);
        Assert.Equal((200e9, 275e6), (Of("beam", MaterialKind.Steel).E, Of("beam", MaterialKind.Steel).Fy));
        Assert.Equal(project.Write(), Project.Parse(project.Write()).Write());

        Material Of(string name, MaterialKind kind)
        {
            MaterialChoice choice = new Materials(project.Materials).Of(name, Ipe);
            Assert.Equal(kind, choice.Kind);
            return choice.Material;
        }
    }

    /// <summary>Of two strengths in a name the lower one is where the steel yields, in whatever order they come. What was made of it is told.</summary>
    [Theory]
    [InlineData("Steel Fu 450 MPa, Fy 345 MPa", 345, 450, true)]
    [InlineData("Fy 345 MPa / Fu 450 MPa", 345, 450, true)]
    [InlineData("Steel 490 N/mm2 355 N/mm2", 355, 0, true)]
    [InlineData("Steel 355 MPa (355 N/mm2)", 355, 0, false)]
    [InlineData("S355JR 470 MPa", 355, 490, false)]
    public void Names_with_two_strengths(string name, double fy, double fu, bool guessed)
    {
        MaterialChoice choice = new Materials([]).Of(name, Ipe);
        Assert.Equal((fy * 1e6, fu * 1e6, guessed), (choice.Material.Fy, choice.Material.Fu, choice.Guessed));
    }

    [Theory]
    [InlineData("Metal - Steel - 345 MPa", "Steel", 345, 450)]
    [InlineData("ASTM A992", "Steel", 345, 450)]
    [InlineData("S355JR", "Steel", 355, 490)]
    [InlineData("S 275", "Steel", 235, 360)] // not recognised, so the weakest
    [InlineData("Concrete, Cast-in-Place - 35 MPa", "Concrete", 0, 0)]
    [InlineData("C30/37", "Concrete", 0, 0)]
    [InlineData("wood_spruce_beam", "Timber", 0, 0)]
    [InlineData("Aluminum 6061", "Other", 0, 0)]
    [InlineData(null, "Steel", 235, 360)]
    public void Materials_from_their_names(string? name, string kind, double fy, double fu)
    {
        MaterialChoice choice = new Materials([]).Of(name, Ipe);
        Assert.Equal(kind, choice.Kind.ToString());
        Assert.Equal((fy * 1e6, fu * 1e6), (choice.Material.Fy, choice.Material.Fu));
        Assert.Equal(fy == 235, choice.Guessed);
    }

    /// <summary>Standards with several grades: the grade decides, and for A500 also whether the tube is round.</summary>
    [Theory]
    [InlineData("ASTM A572 Gr. 42", "I", 290, 415, false)]
    [InlineData("ASTM A572 Gr. 50", "I", 345, 450, false)]
    [InlineData("ASTM A572/A572M-15 Grade 55", "I", 380, 485, false)]
    [InlineData("A572Gr.60", "I", 415, 520, false)]
    [InlineData("Steel, A572-65", "I", 450, 550, false)]
    [InlineData("A572 Grade 345", "I", 345, 450, false)]
    [InlineData("A572 Gr 50 (345 MPa)", "I", 345, 450, false)]
    [InlineData("A572 - 380 MPa", "I", 380, 485, false)]
    [InlineData("ASTM A572", "I", 290, 415, true)]
    [InlineData("ASTM A572 Gr. 70", "I", 290, 415, true)] // no such grade
    [InlineData("A572 42/50", "I", 290, 415, true)]
    [InlineData("ASTM A913 Grade 65", "I", 450, 550, false)]
    [InlineData("ASTM A913", "I", 345, 450, true)]
    [InlineData("Steel ASTM A500, Grade B", "round", 290, 400, false)]
    [InlineData("Steel ASTM A500, Grade B", "square", 315, 400, false)]
    [InlineData("A500 Gr. C", "round", 315, 425, false)]
    [InlineData("ASTM A500 GR.C", "square", 345, 425, false)]
    [InlineData("A500-B", "round", 290, 400, false)]
    [InlineData("A500 Grade A", "round", 230, 310, false)]
    [InlineData("A500 Grade D", "square", 250, 400, false)]
    [InlineData("ASTM A500", "square", 250, 310, true)] // Grade D yields first, Grade A breaks first
    [InlineData("ASTM A500", "round", 230, 310, true)]
    [InlineData("A500 Gr. B/C", "square", 315, 400, true)]
    [InlineData("A500 Grade B", "I", 290, 400, true)] // neither round nor square
    [InlineData("ASTM A53 Grade B", "round", 240, 415, false)]
    [InlineData("ASTM A53", "round", 205, 330, true)]
    [InlineData("ASTM A36", "I", 250, 400, false)]
    [InlineData("ASTM A1085", "square", 345, 450, false)]
    public void Grades_within_a_standard(string name, string shape, double fy, double fu, bool guessed)
    {
        SectionShape section = shape switch { "round" => Round, "square" => Square, _ => Ipe };
        MaterialChoice choice = new Materials([]).Of(name, section);
        Assert.Equal((fy, fu, guessed), (choice.Material.Fy / 1e6, choice.Material.Fu / 1e6, choice.Guessed));
    }

    /// <summary>A project file that <c>init</c> wrote must not turn a guess into a fact, nor one material into another.</summary>
    [Fact]
    public void Drafts_leave_out_what_nobody_knows()
    {
        string file = Path.Combine(folder, "portal.ifc"), project = Path.Combine(folder, "portal.project.json");
        string portal = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "portal.ifc"));
        File.WriteAllText(file, portal.Replace("IFCMATERIAL('S355'", "IFCMATERIAL('Steel'", StringComparison.Ordinal));
        Assert.Contains("fyMPa", Run("init", file).Output, StringComparison.Ordinal);
        ProjectMaterial steel = Assert.Single(Project.Read(project).Materials);
        Assert.Equal(("Steel", null, null), (steel.Match, steel.FyMPa, steel.FuMPa));

        PhysicalMember[] members = [Of("A500", Round), Of("A500", Square), Of("A500 Gr. B", Round), Of("A500 Gr. B", Square), Of("A992", Round)];
        Project draft = Program.Draft(new("x.ifc", "IFC4", members, members.Length, []));
        Assert.All(members, m => Assert.Equal(new Materials([]).Of(m.Material, m.Shape).Material, new Materials(draft.Materials).Of(m.Material, m.Shape).Material));
        Assert.Equal(345, draft.Materials.Single(m => m.Match == "A992").FyMPa);

        static PhysicalMember Of(string material, SectionShape shape) =>
            new($"{material} {shape}", material, MemberRole.Beam, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ, shape, material, null, null, null, []);
    }

    private static readonly SectionShape Ipe = new IShape(0.3, 0.15, 0.0071, 0.0107, 0.015), Round = new PipeShape(0.1143, 0.005), Square = new BoxShape(0.1, 0.1, 0.006, 0.009);

    [Theory]
    [InlineData("M_W-Wide Flange:W460X60:W460X60:242236", "W460X60")]
    [InlineData("HSS6X6X1/4 post", "HSS6X6X1/4")]
    [InlineData("Beam IPE 300 left", "IPE 300")]
    [InlineData("L4X4X1/2", "L4X4X1/2")]
    [InlineData("Column 12", "I 300x150x7.1x10.7")]
    [InlineData("SWITCH1X2", "I 300x150x7.1x10.7")]
    public void Sections_from_the_names_of_members(string name, string section) => Assert.Equal(section, SectionNames.Of(
        new("id", name, MemberRole.Beam, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ, new IShape(0.3, 0.15, 0.0071, 0.0107), null, null, null, null, [])));

    private static (int Status, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int status = Program.Execute(args, output, TextWriter.Null);
        return (status, output.ToString());
    }
}
