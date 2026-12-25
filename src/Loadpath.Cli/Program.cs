using System.Diagnostics;
using System.Text;
using Loadpath.Ifc;
using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Report;
using Loadpath.Steel;

namespace Loadpath.Cli;

internal static class Program
{
    /// <summary>Everything that was needed was checked and passed.</summary>
    private const int Fine = 0;

    /// <summary>It ran, but something failed, could not be checked or had to be left out.</summary>
    private const int NotProven = 1;

    /// <summary>It could not run, because of what it was given.</summary>
    private const int CouldNotRun = 2;

    /// <summary>It stopped because of a mistake in the program.</summary>
    private const int Broken = 3;

    private const string Help = """
        loadpath reads the frame of a building from an IFC file, works out how its members are joined, and checks them.

          loadpath init   building.ifc [--project project.json]
              Writes a project file with the usual assumptions and the materials found, to be edited.

          loadpath joints building.ifc [--project project.json]
              Lists what every member end was joined to and why, as tab-separated text.

          loadpath check  building.ifc [--project project.json] [--report report.xlsx] [--viewer building.html]
              Loads the frame, analyses it and checks every steel member against AISC 360-16.

        Exit status of check: 0 if every member in the file was read, checked and passed; 1 if anything else came out, which
        includes members that are not of steel, are drawn twice, are joined to nothing, are not drawn as straight bars with
        their whole section, or lie in a rigid floor that hides a part of their forces; 2 if the building could not be analysed
        or something in the command is wrong; 3 if loadpath itself made a mistake. joints ends with 0 if every member end was
        joined to something, otherwise with 1.
        """;

    public static string Name { get; } = $"loadpath {typeof(Program).Assembly.GetName().Version!.ToString(3)}";

    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        return Guard(() => Execute(args, Console.Out, Console.Error), Console.Error);
    }

    /// <summary>Turns whatever goes wrong into a message and an exit status.</summary>
    internal static int Guard(Func<int> work, TextWriter errors)
    {
        try
        {
            return work();
        }
        catch (UserException e)
        {
            errors.WriteLine($"loadpath: {e.Message}");
            return CouldNotRun;
        }
        catch (Exception e)
        {
            // Nobody foresaw this. The person at the keyboard has to know that it is not their building, and whoever mends it where it was.
            Exception cause = e is AggregateException several ? several.Flatten().InnerExceptions[0] : e;
            errors.WriteLine("loadpath: stopped by a mistake in the program. Do not rely on anything it wrote in this run.");
            errors.WriteLine("Please report it with these lines, and with the building file if you may share it:");
            errors.WriteLine($"  {Name}, {cause.GetType().Name}: {cause.Message.ReplaceLineEndings(" ")}");
            foreach (string place in new StackTrace(cause, fNeedFileInfo: false).GetFrames().Select(Place).OfType<string>().Take(8))
            {
                errors.WriteLine($"  at {place}");
            }
            return Broken;
        }

        static string? Place(StackFrame frame) =>
            frame.GetMethod() is { DeclaringType.FullName: string type } method && type.StartsWith("Loadpath.", StringComparison.Ordinal) ? $"{type}.{method.Name}" : null;
    }

    internal static int Execute(string[] args, TextWriter output, TextWriter progress)
    {
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            output.WriteLine(Help);
            return args.Length == 0 ? CouldNotRun : Fine;
        }
        if (args[0] == "--version")
        {
            output.WriteLine(Name);
            return Fine;
        }
        (string file, Dictionary<string, string> options) = args[0] switch
        {
            "init" or "joints" => Parse(args, "--project"),
            "check" => Parse(args, "--project", "--report", "--viewer"),
            _ => throw new UserException($"there is no command {args[0]}. `loadpath help` lists them"),
        };
        string? projectFile = options.GetValueOrDefault("--project");
        if (args[0] == "init")
        {
            projectFile ??= Path.ChangeExtension(file, ".project.json");
            if (File.Exists(projectFile))
            {
                throw new UserException($"{projectFile} exists already and is not overwritten");
            }
            OutputFile.Check([file], [projectFile]);
            Project draft = Draft(Read(file, progress));
            OutputFile.Write(projectFile, s => s.Write(Encoding.UTF8.GetBytes(draft.Write())));
            output.WriteLine($"Wrote {projectFile}. Check the loads and materials in it.");
            foreach (ProjectMaterial unknown in draft.Materials.Where(m => m.Kind == MaterialKind.Steel && m.FyMPa is null))
            {
                output.WriteLine($"The name \"{unknown.Match}\" alone does not say how strong it is. Add its \"fyMPa\" and \"fuMPa\".");
            }
            return Fine;
        }
        OutputFile.Check([file, projectFile], [options.GetValueOrDefault("--report"), options.GetValueOrDefault("--viewer")]);
        Project project = projectFile is null ? new Project() : Project.Read(projectFile);
        PhysicalModel building = Read(file, progress);
        return args[0] == "joints" ? Joints(building, project, output) : Check(building, project, options, output, progress);
    }

    private static int Check(PhysicalModel building, Project project, Dictionary<string, string> options, TextWriter output, TextWriter progress)
    {
        StudyResult study = Study.Run(building, project, progress.WriteLine);
        if (options.TryGetValue("--report", out string? report))
        {
            ReportData data = new(study.Title, Name, study.Building, study.Joined, study.Model, study.Results, study.Checks)
            {
                Notes = study.Notes,
                Findings = study.Findings,
                Date = DateTimeOffset.Now,
            };
            OutputFile.Write(report, s => CalculationReport.Write(s, data));
            progress.WriteLine($"wrote {report}");
        }
        if (options.TryGetValue("--viewer", out string? viewer))
        {
            string page = ViewerData.Page(study);
            OutputFile.Write(viewer, s => s.Write(Encoding.UTF8.GetBytes(page)));
            progress.WriteLine($"wrote {viewer}");
        }
        Summary.Write(study, output);
        return study.AllPassed ? Fine : NotProven;
    }

    private static int Joints(PhysicalModel building, Project project, TextWriter output)
    {
        JoinedModel joined = Study.Join(building, project);
        Dictionary<string, string> names = building.Members.ToDictionary(m => m.Id, m => m.Name);
        output.WriteLine("member\tname\tend\trule\tjoined to\tgap mm\textension mm\toffset mm\tfixity\tconfidence\twhy");
        foreach (JointDecision d in joined.Decisions)
        {
            output.WriteLine(FormattableString.Invariant(
                $"{d.Member}\t{Clean(names[d.Member])}\t{d.End}\t{d.Rule}\t{d.JoinedTo}\t{1000 * d.Gap:0.#}\t{1000 * d.Extension:0.#}\t{1000 * d.Offset:0.#}\t{d.Fixity}\t{d.Confidence:0.00}\t{Clean(d.Explanation)}"));
        }
        return joined.Decisions.All(d => d.Rule != JointRule.Loose) ? Fine : NotProven;

        static string Clean(string text) => text.ReplaceLineEndings(" ").Replace('\t', ' ');
    }

    /// <summary>
    /// A project file with the usual assumptions, and every material of the building spelled out. Strengths that are only guessed, or
    /// that differ from member to member, stay out of it, or the guess would come back as a fact.
    /// </summary>
    internal static Project Draft(PhysicalModel building)
    {
        Materials materials = new([]);
        return new Project
        {
            Title = Path.GetFileNameWithoutExtension(building.Source),
            Materials =
            [
                // The first match counts, so a name that is part of another has to come after it.
                .. building.Members.Where(m => !string.IsNullOrWhiteSpace(m.Material)).GroupBy(m => m.Material!.Trim())
                    .OrderByDescending(g => g.Key.Length).ThenBy(g => g.Key, StringComparer.Ordinal).Select(group =>
                {
                    MaterialChoice[] all = [.. group.Select(m => materials.Of(m.Material, m.Shape)).Distinct()];
                    MaterialChoice m = all[0];
                    bool known = all.Length == 1 && !m.Guessed;
                    return new ProjectMaterial(group.Key)
                    {
                        Kind = m.Kind, FyMPa = known ? Known(m.Material.Fy) : null, FuMPa = known ? Known(m.Material.Fu) : null,
                        StiffnessGPa = m.Material.E / 1e9, DensityKgPerM3 = m.Material.Density,
                    };
                }),
            ],
        };

        static double? Known(double pascals) => pascals > 0 ? pascals / 1e6 : null;
    }

    private static PhysicalModel Read(string file, TextWriter progress)
    {
        try
        {
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
            PhysicalModel building = IfcReader.Read(stream, Path.GetFileName(file));
            progress.WriteLine($"{building.Source} ({building.Schema}): {building.Members.Count} of {building.Read} members read");
            if (building.Members.Count > 0)
            {
                return building;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserException($"cannot read {file}: {e.Message}");
        }
        throw new UserException($"{file} has no beams, columns or braces that could be read");
    }

    private static (string File, Dictionary<string, string> Options) Parse(string[] args, params string[] allowed)
    {
        string? file = null;
        Dictionary<string, string> options = [];
        for (int i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                file = file is null ? args[i] : throw new UserException($"one building at a time: {file} or {args[i]}");
            }
            else if (!allowed.Contains(args[i]))
            {
                throw new UserException($"{args[0]} has no option {args[i]}");
            }
            else if (i + 1 == args.Length || !options.TryAdd(args[i], args[i + 1]))
            {
                throw new UserException($"{args[i]} needs exactly one file name");
            }
            else
            {
                i++;
            }
        }
        return (file ?? throw new UserException($"{args[0]} needs a building file"), options);
    }
}
