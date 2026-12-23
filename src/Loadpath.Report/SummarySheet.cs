using System.Globalization;
using Loadpath.Model;
using Loadpath.Report.Xlsx;
using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>The first page: how it turned out, what it rests on, and whether the analysis holds together.</summary>
internal sealed class SummarySheet(
    ReportData data, IReadOnlyList<string> notes, MembersSheet members, JointsSheet joints, CombinationsSheet combinations, LoadsSheet loads,
    ReactionsSheet reactions, FindingsSheet findings)
{
    public const string Name = "Summary";

    private const int LastColumn = 13;
    private const int Verdict = 12;
    private const int WorstMembers = 10;

    /// <summary>Title, description, an empty row and the statement what this is not.</summary>
    private const int RowsAbove = 4;

    /// <summary>Out-of-balance forces up to this share of the load are rounding errors.</summary>
    private const string Tolerance = "0.000001";

    /// <summary>Sums in kilonewtons are rounded to a millinewton, or a sum of nothing would differ from 0 by the error of adding up.</summary>
    private const int Decimals = 6;

    private const string Balanced = "Balanced";
    private const string NotBalanced = "Not balanced";
    private const string NoResult = "No result";

    private static readonly double[] Widths = [30, 22, 11, 11, 11, 11, 11, 11, 11, 11, 11, 13, 12];

    /// <summary>
    /// What to write in each row; null leaves it empty. Rows are collected first because the top of the sheet refers to its end.
    /// </summary>
    private readonly List<Action<SheetWriter, int>?> _rows = [];

    private int _firstBalance;

    /// <summary>Combinations the analysis gave no result for.</summary>
    private string[] _missing = [];

    public void Write(WorkbookWriter workbook, ReportOptions options, string footer)
    {
        HashSet<string> found = [.. data.Results.Where((_, i) => !IsCase(i)).Select(result => result.Name)];
        _missing = [.. data.Model.Combinations.Select(c => c.Name).Where(name => !found.Contains(name))];
        AddResults();
        AddWorst();
        AddInput();
        AddAssumptions();
        AddEquilibrium();

        var sheetOptions = new SheetOptions(Name, Widths) { GridLines = false, Paper = options.Paper, Footer = footer };
        workbook.Sheet(sheetOptions, sheet =>
        {
            string date = data.Date is DateTimeOffset at ? at.ToString(", yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
            sheet.WriteTitle(data.Title, $"Structural calculation report by {data.Program}{date}");
            sheet.WriteSentence(4, 1, LastColumn, Widths.Sum(), "This is not a sealed design. A program worked it out from a drawn model. "
                + "Nothing may be built from it before a licensed engineer has reviewed the model, the loads and the results.", Look.Strong);
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i]?.Invoke(sheet, RowsAbove + 1 + i);
            }
        });
    }

    private void AddResults()
    {
        AddHeading("Result");
        AddFact("Members", null, members.All.Count,
            members.Drawn == members.All.Count ? "" : string.Create(CultureInfo.InvariantCulture, $"of {members.Drawn:N0} drawn ones, some of them in parts"),
            MembersSheet.Name);
        AddCount(Words.Failed, "", Look.Failed);
        AddCount(Words.NotChecked, "Something needed was not checked. This is not a pass; the Members sheet says what is missing.", Look.Open);
        int hidden = members.All.Count(check => check?.PassedButForAxialForce == true);
        if (hidden > 0)
        {
            AddFact("- for the axial force only", null, hidden, "Of those not checked, these passed all else. A rigid floor hides the force along them.");
        }

        AddCount(Words.Passed, "", null);
        if (members.All.Any(check => check?.Governing is not null))
        {
            AddFact("Highest ratio", () => members.Highest, members.All.Max(check => check?.Governing?.Ratio) ?? 0, "1 is the limit.", format: Look.Ratio);
        }

        if (_missing.Length > 0)
        {
            AddFact("Combinations without a result", null, _missing.Length,
                "The analysis gave no answer for them, so the checks do not cover them. The Findings sheet should say why.", highlight: Look.Failed);
        }

        AddFact("Member ends to look at", null, joints.DoubtfulEnds + joints.LooseEnds,
            string.Create(CultureInfo.InvariantCulture,
                $"of {joints.Ends:N0}: {joints.DoubtfulEnds:N0} joined with low confidence, {joints.LooseEnds:N0} joined to nothing"),
            JointsSheet.Name);
        (int errors, int warnings, int remarks) = (findings.Count(Severity.Error), findings.Count(Severity.Warning), findings.Count(Severity.Note));
        AddFact("Findings", null, errors + warnings + remarks,
            $"{Words.Count(errors, "error", "errors")}, {Words.Count(warnings, "warning", "warnings")}, {Words.Count(remarks, "note", "notes")}",
            FindingsSheet.Name);
        if (data.Results.Count > 0)
        {
            AddFact("Results out of balance", () => $"COUNTIF({Verdicts},\"{NotBalanced}\")",
                Enumerable.Range(0, data.Results.Count).Count(i => !IsBalanced(i)),
                string.Create(CultureInfo.InvariantCulture, $"of {data.Results.Count:N0}, compared at the end of this sheet"), highlight: Look.Failed);
        }

        void AddCount(string result, string remark, Highlight? highlight) => AddFact(result, () => members.CountOf(result),
            members.All.Count(check => Words.Of(check?.Outcome ?? Outcome.NotChecked) == result), remark, highlight: highlight);
    }

    private void AddWorst()
    {
        (int Row, MemberCheck Check, MemberLabel Label)[] worst = [.. members.Worst(WorstMembers)];
        if (worst.Length == 0)
        {
            return;
        }

        AddHeading("Highest ratios");
        _rows.Add((sheet, row) =>
        {
            sheet.GoTo(row);
            for (int column = 1; column <= LastColumn; column++)
            {
                string heading = column switch
                {
                    1 => "Member",
                    2 => "Section",
                    3 => "Ratio",
                    4 => "Result",
                    6 => "Governing check",
                    10 => "Worst case",
                    _ => "",
                };
                sheet.Write(column, heading, Look.HeadingFor(column == 3 ? Look.Ratio : Look.Text) with { Fill = null, Wrap = false });
            }

            string ratios = Address.Range(3, row + 1, 3, row + worst.Length);
            sheet.Mark(ratios, Test.GreaterThan, "1", Look.Failed);
            sheet.Bars(ratios, 1, Look.Bar);
            string results = Address.Range(4, row + 1, 4, row + worst.Length);
            sheet.Mark(results, Test.Equal, $"\"{Words.Failed}\"", Look.Failed);
            sheet.Mark(results, Test.Equal, $"\"{Words.NotChecked}\"", Look.Open);
        });
        foreach ((int there, MemberCheck check, MemberLabel label) in worst)
        {
            _rows.Add((sheet, row) =>
            {
                sheet.GoTo(row);
                sheet.Write(1, label.Name, Look.Link);
                sheet.Link(1, MembersSheet.NameCell(there));
                sheet.Write(2, label.Section, Look.Text);
                sheet.Formula(3, MembersSheet.RatioCell(there), check.Governing!.Ratio ?? 0, Look.Ratio);
                sheet.Formula(4, MembersSheet.ResultCell(there), Words.Of(check.Outcome), Look.Text);
                sheet.Formula(6, MembersSheet.GoverningCell(there), check.Governing.Name, Look.Text);
                sheet.Formula(10, MembersSheet.PlaceCell(there), Words.Place(check.Governing), Look.Text);
            });
        }
    }

    private void AddInput()
    {
        PhysicalModel building = data.Building;
        AddHeading("What was read");
        AddText("File", building.Source[(building.Source.LastIndexOfAny(['/', '\\']) + 1)..]);
        AddText("Schema", building.Schema);
        AddFact("Structural members in it", null, building.Read, "");
        AddFact("Understood", null, building.Members.Count,
            building.Members.Count < building.Read ? "The Findings sheet says why the others are missing." : "");

        AddHeading("What was analysed");
        int standing = data.Joined.Structures.Count(s => s.Bases > 0);
        int hanging = data.Joined.Structures.Count - standing;
        AddFact("Structures on the ground", null, standing,
            hanging == 0 ? "" : $"{Words.Count(hanging, "group of members stands", "groups of members stand")} on nothing and could not be analysed.");
        AddFact("Pieces of members", null, data.Model.Members.Count, "Members are cut where others join them.");
        AddFact("Nodes", null, data.Model.Nodes.Count, Words.Count(data.Model.Nodes.Count(n => n.Fixed != Freedoms.None), "support", "supports"));
        AddFact("Load cases", null, data.Model.Cases.Count, "", LoadsSheet.Name);
        AddFact("Combinations", null, data.Model.Combinations.Count, "", CombinationsSheet.Name);
        AddFact("Results", null, data.Results.Count,
            $"{data.Results.Count(r => r.SecondOrder)} of second order, where loads act on the deflected structure", ReactionsSheet.Name);
    }

    private void AddAssumptions()
    {
        AddHeading("Assumptions");
        foreach (string note in notes.DefaultIfEmpty("None were given."))
        {
            _rows.Add((sheet, row) => sheet.WriteSentence(row, 1, LastColumn, Widths.Sum(), note, Look.Text));
        }
    }

    private void AddEquilibrium()
    {
        (string Heading, CellStyle Style)[] columns =
        [
            ("Case or combination", Look.Text), ("Analysis", Look.Text),
            ("Loads X, kN", Look.Force), ("Loads Y, kN", Look.Force), ("Loads Z, kN", Look.Force),
            ("Reactions X, kN", Look.Force), ("Reactions Y, kN", Look.Force), ("Reactions Z, kN", Look.Force),
            ("Difference, kN", Look.Force), ("Share of the load", Look.Tiny), ("Left at a node", Look.Tiny), ("Verdict", Look.Text),
            ("Moves at most, mm", Look.Millimetres),
        ];
        AddHeading("Equilibrium");
        _rows.Add((sheet, row) => sheet.WriteSentence(row, 1, LastColumn, Widths.Sum(), "The loads as given, added up, and the reactions the "
            + "analysis found. Together they must come to nothing. \"Left at a node\" is the largest force out of balance at any node, as a share of "
            + "the largest load.", Look.Muted));
        _rows.Add((sheet, row) =>
        {
            sheet.GoTo(row);
            for (int i = 0; i < columns.Length; i++)
            {
                sheet.Write(i + 1, columns[i].Heading, Look.HeadingFor(columns[i].Style) with { Fill = null });
            }
        });
        _firstBalance = RowsAbove + 1 + _rows.Count;
        for (int i = 0; i < data.Results.Count; i++)
        {
            int index = i;
            _rows.Add((sheet, row) =>
            {
                sheet.GoTo(row);
                WriteBalance(sheet, index);
            });
        }

        foreach (string name in _missing)
        {
            _rows.Add((sheet, row) =>
            {
                sheet.GoTo(row);
                sheet.Write(1, name, Look.Text);
                sheet.Write(2, "combination", Look.Text);
                WriteLoads(sheet, isCase: false, name, Rounded(combinations.Total(name)));
                sheet.Write(Verdict, NoResult, Look.Text);
            });
        }

        if (data.Results.Count + _missing.Length > 0)
        {
            _rows.Add((sheet, _) =>
            {
                sheet.Mark(Verdicts, Test.Equal, $"\"{NotBalanced}\"", Look.Failed);
                sheet.Mark(Verdicts, Test.Equal, $"\"{NoResult}\"", Look.Failed);
            });
        }
        else
        {
            _rows.Add((sheet, row) =>
            {
                sheet.GoTo(row);
                sheet.Write(1, "Nothing was analysed.", Look.Muted);
            });
        }
    }

    private string Verdicts => Address.Range(Verdict, _firstBalance, Verdict, _firstBalance + data.Results.Count + _missing.Length - 1);

    private void AddHeading(string text)
    {
        _rows.Add(null);
        _rows.Add((sheet, row) =>
        {
            sheet.GoTo(row, 20);
            for (int column = 1; column <= LastColumn; column++)
            {
                sheet.Write(column, column == 1 ? text : "", Look.Heading);
            }
        });
    }

    private void AddText(string label, string text) => _rows.Add((sheet, row) =>
    {
        sheet.GoTo(row);
        sheet.Write(1, label, Look.Text);
        sheet.Write(2, text, Look.Text);
    });

    /// <summary>One line with a label, a number and a remark.</summary>
    /// <param name="formula">Where the number comes from; null, or a null result, if it is fixed.</param>
    /// <param name="link">The sheet with the details.</param>
    /// <param name="highlight">For any number above 0.</param>
    private void AddFact(
        string label, Func<string?>? formula, double value, string remark, string? link = null, CellStyle? format = null, Highlight? highlight = null)
        => _rows.Add((sheet, row) =>
        {
            sheet.GoTo(row);
            sheet.Write(1, label, link is null ? Look.Text : Look.Link);
            if (link is not null)
            {
                sheet.Link(1, Address.On(link, "A1"));
            }

            CellStyle style = (format ?? Look.Whole) with { Horizontal = Horizontal.Left };
            if (formula?.Invoke() is string live)
            {
                sheet.Formula(2, live, value, style);
            }
            else
            {
                sheet.Write(2, value, style);
            }

            sheet.Write(3, remark, Look.Muted);
            if (highlight is not null)
            {
                sheet.Mark(Address.Cell(2, row), Test.GreaterThan, "0", highlight);
            }
        });

    private void WriteBalance(SheetWriter sheet, int index)
    {
        AnalysisResult result = data.Results[index];
        bool isCase = IsCase(index);
        (double[] applied, double[] held, double difference, double share) = Balance(index);
        sheet.Write(1, result.Name, Look.Text);
        sheet.Write(2, $"{(isCase ? "case" : "combination")}, {(result.SecondOrder ? "2nd" : "1st")} order", Look.Text);
        WriteLoads(sheet, isCase, result.Name, applied);
        for (int axis = 0; axis < 3; axis++)
        {
            if (reactions.TotalFormula(index, axis) is string formula)
            {
                sheet.Formula(6 + axis, $"ROUND({formula},{Decimals})", held[axis], Look.Force);
            }
            else
            {
                sheet.Write(6 + axis, held[axis], Look.Force);
            }
        }

        int row = sheet.Row;
        string sizes = string.Join(",", Enumerable.Range(3, 6).Select(column => $"ABS({Address.Cell(column, row)})"));
        string left = string.Join(",", Enumerable.Range(3, 3).Select(column => $"ABS({Address.Cell(column, row)}+{Address.Cell(column + 3, row)})"));
        string differenceCell = Address.Cell(9, row);
        string shareCell = Address.Cell(10, row);
        sheet.Formula(9, $"ROUND(MAX({left}),{Decimals})", difference, Look.Force);
        sheet.Formula(10, $"IF({differenceCell}=0,0,{differenceCell}/MAX({sizes}))", share, Look.Tiny);
        sheet.Write(11, result.Residual, Look.Tiny);
        sheet.Formula(Verdict, $"IF(AND({shareCell}<={Tolerance},{Address.Cell(11, row)}<={Tolerance}),\"{Balanced}\",\"{NotBalanced}\")",
            IsBalanced(index) ? Balanced : NotBalanced, Look.Text);
        sheet.Write(13, 1e3 * result.Nodes.Values.Select(m => m.Translation.Length).DefaultIfEmpty(0).Max(), Look.Millimetres);
    }

    private void WriteLoads(SheetWriter sheet, bool isCase, string name, double[] applied)
    {
        for (int axis = 0; axis < 3; axis++)
        {
            string total = isCase ? combinations.CaseTotal(name, axis) : combinations.CombinationTotal(name, axis);
            sheet.Formula(3 + axis, $"ROUND({total},{Decimals})", applied[axis], Look.Force);
        }
    }

    /// <summary>
    /// Whether a result belongs to a load case and not to a combination. Where both have the same name, cases come first.
    /// </summary>
    private bool IsCase(int index)
    {
        string name = data.Results[index].Name;
        return data.Model.Cases.Any(c => c.Name == name)
            && (data.Model.Combinations.All(c => c.Name != name) || data.Results.Take(index).All(r => r.Name != name));
    }

    private bool IsBalanced(int index)
    {
        double limit = double.Parse(Tolerance, CultureInfo.InvariantCulture);
        return Balance(index).Share <= limit && data.Results[index].Residual <= limit;
    }

    private (double[] Applied, double[] Held, double Difference, double Share) Balance(int index)
    {
        string name = data.Results[index].Name;
        Vec3 load = IsCase(index) ? loads.Total(name) : combinations.Total(name);
        Vec3 reaction = reactions.Total(index);
        double[] applied = Rounded(load);
        double[] held = Rounded(reaction);
        double difference = Round(applied.Zip(held, (a, b) => Math.Abs(a + b)).Max());
        return (applied, held, difference, difference == 0 ? 0 : difference / applied.Concat(held).Max(Math.Abs));
    }

    private static double[] Rounded(Vec3 force) => [Round(force.X), Round(force.Y), Round(force.Z)];

    /// <summary>As Excel does it.</summary>
    private static double Round(double value) => Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
}
