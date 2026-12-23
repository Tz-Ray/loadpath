using System.Globalization;
using Loadpath.Report.Xlsx;
using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>
/// The calculations of the members shown in full, one block below the other, continued on further sheets if there are very many.
/// </summary>
/// <remarks>
/// Each line has its value twice. Formulas work with the SI values on the right, where no conversion can be forgotten; what a
/// person reads and changes stands in ordinary units on the left. Only the step from one to the other has a factor in it.
/// </remarks>
internal sealed class CalculationSheets
{
    public const string FirstName = "Calculations";
    public const int CheckColumn = 2;
    public const int PlaceColumn = 3;
    public const int RatioColumn = 4;
    public const int ResultColumn = 5;

    private const int Symbol = 1;
    private const int Meaning = 2;
    private const int Text = 3;
    private const int Value = 4;
    private const int UnitName = 5;
    private const int EquationNumber = 6;
    private const int Si = 8;
    private const int SiUnit = 9;
    private const int HeadingRow = 4;

    private static readonly double[] Widths = [9, 46, 58, 16, 12, 11, 2, 13, 8];

    private readonly List<(string Name, List<MemberBlock> Blocks)> _sheets = [(FirstName, [])];
    private readonly Dictionary<MemberCheck, MemberBlock> _blocks = new(ReferenceEqualityComparer.Instance);
    private readonly IReadOnlyList<(MemberCheck Check, MemberLabel Label)> _leftOut;

    /// <param name="commonNotes">Notes that hold for all members and are shown elsewhere.</param>
    public CalculationSheets(
        IReadOnlyList<(MemberCheck Check, MemberLabel Label)> inFull, IReadOnlyList<(MemberCheck Check, MemberLabel Label)> leftOut,
        IReadOnlySet<string> commonNotes, int mostRows)
    {
        _leftOut = leftOut;
        int row = HeadingRow + 2;
        foreach ((MemberCheck check, MemberLabel label) in inFull)
        {
            string[] notes = [.. check.Notes.Where(note => !commonNotes.Contains(note))];
            var block = new MemberBlock(check, label, notes, _sheets[^1].Name, row);
            if (block.LastRow > mostRows && _sheets[^1].Blocks.Count > 0)
            {
                _sheets.Add((string.Create(CultureInfo.InvariantCulture, $"{FirstName} {_sheets.Count + 1}"), []));
                block = new MemberBlock(check, label, notes, _sheets[^1].Name, HeadingRow + 2);
            }

            _sheets[^1].Blocks.Add(block);
            _blocks.Add(check, block);
            row = block.LastRow + 3;
        }
    }

    /// <summary>The block of a member, or null if it is not shown in full.</summary>
    public MemberBlock? Of(MemberCheck check) => _blocks.GetValueOrDefault(check);

    public void Write(WorkbookWriter workbook, ReportOptions options, string footer)
    {
        foreach ((string name, List<MemberBlock> blocks) in _sheets)
        {
            var sheetOptions = new SheetOptions(name, Widths) { FrozenRows = HeadingRow, GridLines = false, Paper = options.Paper, Footer = footer };
            workbook.Sheet(sheetOptions, sheet => Write(sheet, name, blocks, options));
        }
    }

    private void Write(SheetWriter sheet, string name, List<MemberBlock> blocks, ReportOptions options)
    {
        sheet.WriteTitle(name, About(options));
        sheet.NextRow();
        sheet.Write(1, "Yellow cells may be changed, and the ratios follow. The forces and the choice of the worst case do not. Run the program again "
            + "before relying on a change.", Look.Muted);
        sheet.NextRow();
        string[] headings = ["Symbol", "Meaning", "Formula", "Value", "Unit", "Equation", "", "In SI units", ""];
        for (int i = 0; i < headings.Length; i++)
        {
            sheet.Write(i + 1, headings[i], Look.HeadingFor(i + 1 is Value or Si ? Look.Ratio : Look.Text));
        }

        foreach (MemberBlock block in blocks)
        {
            WriteBlock(sheet, block);
        }

        if (name == _sheets[^1].Name)
        {
            WriteLeftOut(sheet);
        }

        string results = Address.Range(ResultColumn, HeadingRow + 1, ResultColumn, Math.Max(sheet.Row, HeadingRow + 1));
        sheet.Mark(results, Test.Equal, $"\"{Words.Failed}\"", Look.Failed);
        sheet.Mark(results, Test.Equal, $"\"{Words.NotChecked}\"", Look.Open);
    }

    private string About(ReportOptions options)
    {
        const string Places = "Places are measured from the start of the member or part.";
        int all = _blocks.Count + _leftOut.Count;
        string shown = string.Create(CultureInfo.InvariantCulture, $"In full: {_blocks.Count:N0} of {all:N0} checked members, ");
        return _leftOut.Count == 0
            ? $"{shown}which is all of them. {Places}"
            : shown + string.Create(CultureInfo.InvariantCulture,
                $"namely all that fail and the {options.InFull:N0} with the highest ratios. The other {_leftOut.Count:N0} are listed at the end. {Places}");
    }

    private static void WriteBlock(SheetWriter sheet, MemberBlock block)
    {
        MemberCheck member = block.Member;
        bool calculated = member.Checks.Any(check => check.Ratio is not null);
        sheet.GoTo(block.FirstRow, 20);
        sheet.BreakPage();
        sheet.Write(1, block.Label.Name, Look.Heading);
        sheet.Write(2, "", Look.Heading);
        sheet.Write(3, "", Look.Heading);
        string ratios = Address.Range(RatioColumn, block.ChecksFrom, RatioColumn, block.ChecksTo);
        string results = Address.Range(ResultColumn, block.ChecksFrom, ResultColumn, block.ChecksTo);
        if (calculated)
        {
            sheet.Formula(RatioColumn, $"MAX({ratios})", member.Checks.Max(check => check.Ratio) ?? 0, Look.Heading with { Format = Look.Ratio.Format });
            sheet.Formula(ResultColumn,
                $"IF(COUNTIF({results},\"{Words.Failed}\")>0,\"{Words.Failed}\",IF(COUNTIF({results},\"{Words.NotChecked}\")>0,\"{Words.NotChecked}\",\"{Words.Passed}\"))",
                Words.Of(member.Outcome), Look.Heading);
        }
        else
        {
            sheet.Write(RatioColumn, "", Look.Heading);
            sheet.Write(ResultColumn, Words.Of(member.Outcome), Look.Heading);
        }

        sheet.Write(EquationNumber, "All members", Look.Link);
        sheet.Link(EquationNumber, Address.On(MembersSheet.Name, "A1"));

        sheet.NextRow();
        string method = member.Method == DesignMethod.Lrfd ? "LRFD" : "ASD";
        string[] facts = [block.Label.Role, block.Label.Storey, block.Label.Section, block.Label.Material, $"{MemberCheck.Specification}, {method}", block.Label.Id];
        sheet.Write(1, string.Join("  |  ", facts.Where(fact => fact.Length > 0)), Look.Muted);

        sheet.GoTo(block.ChecksFrom - 1);
        string[] headings = ["Clause", "Check", "Worst case, or why there is none", "Ratio", "Result", "Equation"];
        for (int i = 0; i < headings.Length; i++)
        {
            sheet.Write(i + 1, headings[i], Look.HeadingFor(i + 1 == RatioColumn ? Look.Ratio : Look.Text) with { Fill = null });
        }

        foreach (Check check in member.Checks)
        {
            WriteCheck(sheet, block, check);
        }

        foreach (CalculationSection section in block.Sections)
        {
            WriteSection(sheet, block, section);
        }

        if (block.Notes.Count > 0)
        {
            sheet.GoTo(block.NotesFrom);
            sheet.Write(1, "Notes", Look.Subheading);
            for (int i = 0; i < block.Notes.Count; i++)
            {
                sheet.WriteSentence(block.NotesFrom + 1 + i, 1, EquationNumber, Widths.Take(EquationNumber).Sum(), block.Notes[i], Look.Text);
            }
        }
    }

    /// <summary>One line of the list of checks, which takes its ratio from the calculation below.</summary>
    private static void WriteCheck(SheetWriter sheet, MemberBlock block, Check check)
    {
        CalculationSection? section = block.SectionOf(check);
        sheet.NextRow();
        sheet.Write(1, check.Clause, Look.Text);
        sheet.Write(CheckColumn, check.Name, section is null ? Look.Text : Look.Link);
        if (section is null)
        {
            sheet.Write(PlaceColumn, check.Reason.Length > 0 ? check.Reason : Words.Place(check), Look.Wrapped);
            sheet.WriteOptional(RatioColumn, check.Ratio, Look.Ratio);
            sheet.Write(ResultColumn, Words.Of(check.Outcome), Look.Text);
            sheet.Write(EquationNumber, check.Equation ?? "", Look.Equation);
            return;
        }

        sheet.Link(CheckColumn, Address.On(block.Sheet, Address.Cell(1, section.HeadingRow)));
        string place = Address.Cell(PlaceColumn, section.HeadingRow);
        string verdict = $"IF({Address.Cell(RatioColumn, sheet.Row)}<=1,\"{Words.Passed}\",\"{Words.Failed}\")";
        if (section.Deciding.Count > 0)
        {
            string same = $"AND({string.Join(",", section.Deciding.Select(s => string.Create(CultureInfo.InvariantCulture, $"{Address.Cell(Si, block.Homes[s].Row)}={s.Value}")))})";
            place = $"IF({same},{place},\"Other equations apply to the changed numbers. Run the program again.\")";
            verdict = $"IF({same},{verdict},\"{Words.NotChecked}\")";
        }

        int ratioRow = section.Rows[block.Merged(check.Steps[^1])];
        sheet.Formula(PlaceColumn, place, Words.Place(check), Look.Wrapped);
        sheet.Formula(RatioColumn, Address.Cell(Value, ratioRow), check.Steps[^1].Value, Look.Ratio);
        sheet.Formula(ResultColumn, verdict, Words.Of(check.Outcome), Look.Text);

        Step? named = check.Equation is null ? null : check.Steps.LastOrDefault(step => step.Equation == check.Equation);
        if (named is not null)
        {
            sheet.Formula(EquationNumber, Address.Cell(EquationNumber, block.Homes[block.Merged(named)].Row), named.Equation!, Look.Equation);
        }
        else
        {
            sheet.Write(EquationNumber, check.Equation ?? "", Look.Equation);
        }
    }

    private static void WriteSection(SheetWriter sheet, MemberBlock block, CalculationSection section)
    {
        sheet.GoTo(section.HeadingRow);
        CellStyle style = Look.Subheading with { LineBelow = "D0D0D0" };
        string[] heading = section.Check is Check check
            ? [check.Clause, check.Name, Words.Place(check)]
            : ["Given numbers that several checks use", "", ""];
        for (int column = 1; column <= SiUnit; column++)
        {
            sheet.Write(column, column <= heading.Length ? heading[column - 1] : "", style);
        }

        foreach (CalculationLine line in section.Lines)
        {
            sheet.GoTo(line.Row);
            WriteLine(sheet, block, section, line, result: section.Check is not null && line == section.Lines[^1]);
        }
    }

    private static void WriteLine(SheetWriter sheet, MemberBlock block, CalculationSection section, CalculationLine line, bool result)
    {
        Step step = line.Step;
        (string toSi, string toDisplay) = Factors(step.Unit);
        (string unit, double perSi) = step.Unit.Display();
        string here = Address.Cell(Value, line.Row);
        string si = Address.Cell(Si, line.Row);
        bool given = line.From is null && step.IsGiven;

        // A resistance factor, for example, is not for the reader to choose.
        bool input = given && step.Equation is null;
        sheet.Write(Symbol, step.Symbol, Look.Strong);
        sheet.Write(Meaning, step.Meaning, Look.Wrapped);

        if (line.From is CalculationLine from)
        {
            Check? source = block.Sections.First(s => s.Lines.Contains(from)).Check;
            sheet.Write(Text, $"from {source?.Name}, above", Look.Link);
            sheet.Link(Text, Address.On(block.Sheet, Address.Cell(1, from.Row)));
        }
        else
        {
            sheet.Write(Text, input ? "given" : given ? "set by the specification" : step.Formula.ToText(), given ? Look.Muted : Look.Wrapped);
        }

        CellStyle look = input ? Look.Input(step.Unit) : Look.Value(step.Unit);
        if (given)
        {
            // Digits beyond the fifteenth come from the conversion.
            sheet.Write(Value, Rounded(step.Value * perSi), look);
        }
        else
        {
            sheet.Formula(Value, si + toDisplay, step.Value * perSi, look with { Bold = result });
        }

        sheet.Write(UnitName, unit, Look.Text);
        if (line.From is null)
        {
            WriteEquation(sheet, block, section, step);
        }

        sheet.Formula(Si,
            line.From is not null ? Address.Cell(Si, line.From.Row)
            : given ? here + toSi
            : step.Formula.ToExcel(CellOf), step.Value, Look.Si);
        sheet.Write(SiUnit, Words.SiUnit(step.Unit), Look.Muted);

        string CellOf(Step term) => Address.Cell(Si, section.Rows[block.Merged(term)]);
    }

    private static void WriteEquation(SheetWriter sheet, MemberBlock block, CalculationSection section, Step step)
    {
        var writer = new EquationFormula(
            term => Address.Cell(Si, section.Rows[block.Merged(term)]), term => Address.Cell(EquationNumber, block.Homes[block.Merged(term)].Row));
        string? formula = writer.Of(step.Formula);
        if (formula is not null && !EquationFormula.IsFixed(formula))
        {
            sheet.Formula(EquationNumber, formula, step.Equation ?? "", Look.Equation);
        }
        else if (step.Equation is not null)
        {
            sheet.Write(EquationNumber, step.Equation, Look.Equation);
        }
    }

    private void WriteLeftOut(SheetWriter sheet)
    {
        if (_leftOut.Count == 0)
        {
            return;
        }

        sheet.GoTo(Math.Max(sheet.Row, HeadingRow) + 3, 20);
        sheet.BreakPage();
        for (int column = 1; column <= EquationNumber; column++)
        {
            sheet.Write(column, column == 1 ? "Members not shown in full" : "", Look.Heading);
        }

        foreach ((MemberCheck check, MemberLabel label) in _leftOut.Take(Address.MaxRows - sheet.Row))
        {
            sheet.NextRow();
            sheet.Write(1, label.Name, Look.Text);
            sheet.Write(3, check.Governing?.Name ?? "", Look.Text);
            sheet.WriteOptional(RatioColumn, check.Governing?.Ratio, Look.Ratio);
            sheet.Write(ResultColumn, Words.Of(check.Outcome), Look.Text);
        }
    }

    /// <summary>
    /// What to append to a cell to get from the display unit to SI and back. Always a whole power of ten, so that nothing is
    /// lost in converting.
    /// </summary>
    private static (string ToSi, string ToDisplay) Factors(Unit unit)
    {
        double perSi = unit.Display().PerSi;
        return perSi switch
        {
            1 => ("", ""),
            > 1 => ("/" + Whole(perSi), "*" + Whole(perSi)),
            _ => ("*" + Whole(1 / perSi), "/" + Whole(1 / perSi)),
        };

        static string Whole(double factor) => Math.Round(factor).ToString("F0", CultureInfo.InvariantCulture);
    }

    private static double Rounded(double value) => double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
