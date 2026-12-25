using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>Writes the viewer page with everything in it, as docs/viewer-data.md describes.</summary>
internal static class ViewerData
{
    private const string Place = "\"LOADPATH_DATA\"";

    /// <summary>How many strength combinations the page gets, or it grows beyond what a browser likes.</summary>
    private const int MostCombinations = 8;

    /// <summary>How many of the worst members always get the combination that governs them.</summary>
    private const int WorstMembers = 10;

    /// <exception cref="UserException">The program was built without the page.</exception>
    public static string Page(StudyResult study)
    {
        using Stream? stream = typeof(ViewerData).Assembly.GetManifestResourceStream("viewer.html");
        if (stream is null)
        {
            throw new UserException("this copy of loadpath was built without the viewer. Run `npm ci && npm run build` in viewer/ and build again");
        }
        using StreamReader reader = new(stream, Encoding.UTF8);
        string page = reader.ReadToEnd();
        int at = page.IndexOf(Place, StringComparison.Ordinal);
        if (at < 0)
        {
            throw new InvalidOperationException("the viewer page has no place for the data");
        }
        return string.Concat(page.AsSpan(0, at), Json(study), page.AsSpan(at + Place.Length));
    }

    public static string Json(StudyResult study)
    {
        using MemoryStream buffer = new();
        // The default encoder also writes < as \u003c, which keeps names in the file from ending the script.
        using (Utf8JsonWriter json = new(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.Default }))
        {
            new Writer(json, study).Write();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private sealed class Writer(Utf8JsonWriter json, StudyResult study)
    {
        /// <summary>Places are to a tenth of a millimetre even at the map coordinates of a survey, where six digits are half a metre.</summary>
        private const string Many = "G6", Few = "G4", Exact = "0.####";

        private const double Gravity = 9.80665;

        private readonly Dictionary<string, int> node = Numbered(study.Model.Nodes.Select(n => n.Id));
        private readonly Dictionary<string, int> piece = Numbered(study.Model.Members.Select(m => m.Id));
        private readonly Dictionary<string, PhysicalMember> physical = study.Building.Members.ToDictionary(m => m.Id);
        private string digits = Many;

        public void Write()
        {
            json.WriteStartObject();
            json.WriteNumber("format", 1);
            json.WriteString("title", study.Title);
            json.WriteString("program", Program.Name);
            AnalysisResult[] shown = Shown(out string? left);
            Array("notes", left is null ? study.Notes : [.. study.Notes, left], n => json.WriteStringValue(n));
            Section[] sections = [.. study.Model.Members.Select(m => m.Section).Distinct()];
            Array("sections", sections, WriteSection);
            Array("nodes", study.Model.Nodes, n =>
            {
                json.WriteStartObject();
                json.WriteString("id", n.Id);
                Position("at", n.Position);
                json.WriteNumber("fixed", (int)n.Fixed);
                json.WriteEndObject();
            });
            Dictionary<Section, int> number = sections.Select((s, i) => (s, i)).ToDictionary(p => p.s, p => p.i);
            Dictionary<string, (MemberCheck, double)> checks = Checks();
            Array("members", study.Model.Members, m => WriteMember(m, number[m.Section], checks));
            Array("decisions", study.Joined.Decisions.Where(d => node.ContainsKey(d.Node)), WriteDecision);
            Array("findings", study.Building.Findings.Concat(study.Joined.Findings).Concat(study.Findings), f =>
            {
                json.WriteStartObject();
                json.WriteString("severity", f.Severity.ToString());
                json.WriteString("code", f.Code);
                if (f.Subject.Length > 0)
                {
                    json.WriteString("subject", f.Subject);
                }
                json.WriteString("message", f.Message);
                json.WriteEndObject();
            });
            Array("loads", study.Model.Cases, WriteLoads);
            HashSet<string> cases = [.. study.Model.Cases.Select(c => c.Name)];
            Array("results", shown, r => WriteResult(r, cases.Contains(r.Name)));
            json.WriteStartArray("modes");
            if (study.Sway is VibrationMode sway)
            {
                WriteVibration(sway, "Building");
            }
            foreach (VibrationMode mode in study.Vibration)
            {
                WriteVibration(mode, mode.Shape.IsLocal ? "Local" : null);
            }
            foreach (BucklingMode mode in study.Buckling)
            {
                WriteMode("Buckling", mode.Factor, mode.Shape, () => json.WriteString("combination", study.BucklingUnder));
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }

        /// <summary>
        /// Load cases, service combinations, and the strength combinations that govern the worst members, filled up with those that govern most.
        /// </summary>
        private AnalysisResult[] Shown(out string? left)
        {
            HashSet<string> strength = [.. study.Model.Combinations.Select(c => c.Name).Where(n => !Study.IsService(n))];
            Dictionary<string, string> source = study.Runs.ToDictionary(r => r.Id, r => r.Source.Id);
            Check[] governing = [.. study.Checks.Where(c => c.Governing is not null).OrderByDescending(c => c.Governing!.Ratio).DistinctBy(c => source[c.Member]).Select(c => c.Governing!)];
            string[] worst = [.. governing.Take(WorstMembers).Select(c => c.Combination).Where(strength.Contains).Distinct()];
            IEnumerable<string> frequent = governing.Where(c => strength.Contains(c.Combination)).GroupBy(c => c.Combination).OrderByDescending(g => g.Count()).Select(g => g.Key);
            HashSet<string> chosen =
                [.. worst.Concat(frequent).Concat(study.Results.Select(r => r.Name).Where(strength.Contains)).Distinct().Take(Math.Max(MostCombinations, worst.Length))];
            int more = study.Results.Count(r => strength.Contains(r.Name)) - chosen.Count;
            left = more > 0 ? $"The viewer shows {chosen.Count} strength combinations: those that govern the {WorstMembers} worst members, and then those that govern most. {more} more were checked." : null;
            return [.. study.Results.Where(r => !strength.Contains(r.Name) || chosen.Contains(r.Name))];
        }

        private void WriteSection(Section section)
        {
            json.WriteStartObject();
            json.WriteString("name", section.Name);
            OutlineShape outline = section.Shape is null ? new([], []) : Sections.Outline(section.Shape);
            Array("outline", outline.Points, Point);
            Array("holes", outline.Holes, hole => Array(null, hole, Point));
            json.WriteEndObject();

            void Point((double Y, double Z) p)
            {
                json.WriteStartArray();
                Number(p.Y);
                Number(p.Z);
                json.WriteEndArray();
            }
        }

        /// <summary>The check that covers each piece, and how far the piece starts from the start of what was checked.</summary>
        private Dictionary<string, (MemberCheck, double)> Checks()
        {
            Dictionary<string, MemberCheck> of = study.Checks.ToDictionary(c => c.Member);
            return study.Runs.Where(r => of.ContainsKey(r.Id)).SelectMany(r => r.Pieces.Select((p, i) => (p.Id, (of[r.Id], r.From[i])))).ToDictionary(p => p.Id, p => p.Item2);
        }

        private void WriteMember(Member m, int section, Dictionary<string, (MemberCheck Check, double From)> checks)
        {
            PhysicalMember source = physical[m.Source!];
            Vec3 from = study.Model.Nodes[node[m.Start]].Position + m.StartOffset;
            Vec3 to = study.Model.Nodes[node[m.End]].Position + m.EndOffset;
            Vec3 x = (to - from).Normalized();
            Vec3 y = m.Up.Cross(x).Normalized();
            json.WriteStartObject();
            json.WriteString("id", m.Id);
            json.WriteString("source", source.Id);
            json.WriteString("name", source.Name);
            json.WriteString("role", source.Role.ToString());
            if (source.Storey is string storey)
            {
                json.WriteString("storey", storey);
            }
            json.WriteNumber("section", section);
            json.WriteString("material", m.Material.Name);
            json.WriteNumber("start", node[m.Start]);
            json.WriteNumber("end", node[m.End]);
            Position("from", from);
            Position("to", to);
            json.WriteStartArray("axes");
            Vector(null, x);
            Vector(null, y);
            Vector(null, x.Cross(y));
            json.WriteEndArray();
            json.WriteStartArray("releases");
            json.WriteNumberValue((int)m.StartRelease);
            json.WriteNumberValue((int)m.EndRelease);
            json.WriteEndArray();
            if (checks.TryGetValue(m.Id, out var found))
            {
                WriteCheck(found.Check, found.From);
            }
            json.WriteEndObject();
        }

        private void WriteCheck(MemberCheck check, double from)
        {
            Check shown = check.Governing ?? check.Checks.First(c => c.Outcome == check.Outcome);
            string[] open = [.. check.Checks.Where(c => c.Outcome == Outcome.NotChecked).Select(c => $"{c.Name}: {c.Reason}")];
            json.WriteStartObject("check");
            json.WriteString("outcome", check.Outcome.ToString());
            if (shown.Ratio is double ratio)
            {
                json.WritePropertyName("ratio");
                Number(ratio);
            }
            json.WriteString("name", shown.Name);
            json.WriteString("clause", shown.Clause);
            if (shown.Equation is string equation)
            {
                json.WriteString("equation", equation);
            }
            json.WriteString("combination", shown.Combination);
            json.WritePropertyName("at");
            Number(shown.At - from);
            if (check.PassedButForAxialForce)
            {
                json.WriteBoolean("butForAxialForce", true);
            }
            json.WriteString("reason", check.Outcome == Outcome.NotChecked && open.Length > 0 ? string.Join("; ", open) : shown.Reason);
            json.WriteEndObject();
        }

        private void WriteDecision(JointDecision d)
        {
            json.WriteStartObject();
            json.WriteString("source", d.Member);
            json.WriteString("end", d.End.ToString());
            json.WriteString("rule", d.Rule.ToString());
            if (d.JoinedTo is string to)
            {
                json.WriteString("joinedTo", to);
            }
            json.WriteNumber("node", node[d.Node]);
            Named("gap", d.Gap);
            Named("extension", d.Extension);
            Named("offset", d.Offset);
            json.WriteString("fixity", d.Fixity.ToString());
            Named("confidence", d.Confidence);
            if (d.RunnerUp is string second)
            {
                json.WriteString("runnerUp", second);
                Named("runnerUpGap", d.RunnerUpGap);
            }
            json.WriteString("explanation", d.Explanation);
            json.WriteEndObject();
        }

        private void WriteLoads(LoadCase load)
        {
            json.WriteStartObject();
            json.WriteString("name", load.Name);
            if (load.SelfWeight != 0)
            {
                Named("ownWeight", load.SelfWeight * Gravity * study.Model.Members.Sum(m => m.Section.Area * m.Material.Density * study.Results[0].Members[m.Id].Length));
            }
            Array("nodes", load.Loads.OfType<NodeLoad>(), l =>
            {
                json.WriteStartObject();
                json.WriteNumber("node", node[l.Node]);
                Vector("force", l.Force);
                json.WriteEndObject();
            });
            Array("lines", load.Loads.OfType<LineLoad>(), l =>
            {
                json.WriteStartObject();
                json.WriteNumber("member", piece[l.Member]);
                Named("from", l.From);
                Named("to", l.To);
                Vector("a", l.AtFrom);
                Vector("b", l.AtTo);
                json.WriteEndObject();
            });
            json.WriteEndObject();
        }

        private void WriteResult(AnalysisResult result, bool isCase)
        {
            json.WriteStartObject();
            json.WriteString("name", result.Name);
            json.WriteString("kind", isCase ? "Case" : "Combination");
            json.WriteBoolean("secondOrder", result.SecondOrder);
            Named("residual", result.Residual);
            Thinning thinning = new(result);
            digits = Few;
            Array("members", study.Model.Members, m =>
            {
                IReadOnlyList<Station> stations = thinning.Of(result.Members[m.Id].Stations);
                json.WriteStartObject();
                Array("at", stations, s => Number(s.At));
                Array("move", stations, s => Three(s.Displacement));
                Array("n", stations, s => Number(s.Forces.N));
                Array("vy", stations, s => Number(s.Forces.Vy));
                Array("vz", stations, s => Number(s.Forces.Vz));
                Array("t", stations, s => Number(s.Forces.T));
                Array("my", stations, s => Number(s.Forces.My));
                Array("mz", stations, s => Number(s.Forces.Mz));
                json.WriteEndObject();
            });
            Array("nodes", study.Model.Nodes, n => Three(result.Nodes[n.Id].Translation));
            digits = Many;
            Array("reactions", result.Reactions, r =>
            {
                json.WriteStartObject();
                json.WriteNumber("node", node[r.Key]);
                Vector("force", r.Value.Force);
                Vector("moment", r.Value.Moment);
                json.WriteEndObject();
            });
            json.WriteEndObject();
        }

        private void WriteVibration(VibrationMode mode, string? extent) => WriteMode("Vibration", mode.Frequency, mode.Shape, () =>
        {
            if (extent is not null)
            {
                json.WriteString("extent", extent);
            }
            Vector("share", mode.MassShare);
        });

        private void WriteMode(string kind, double value, ModeShape shape, Action more)
        {
            double largest = shape.Members.Values.SelectMany(m => m).Select(v => v.Length).DefaultIfEmpty(0).Max();
            json.WriteStartObject();
            json.WriteString("kind", kind);
            Named("value", value);
            more();
            digits = Few;
            Array("members", study.Model.Members, m => Array(null, shape.Members[m.Id], v => Three(largest > 0 ? v / largest : v)));
            digits = Many;
            json.WriteEndObject();
        }

        private void Array<T>(string? name, IEnumerable<T> items, Action<T> write)
        {
            if (name is null)
            {
                json.WriteStartArray();
            }
            else
            {
                json.WriteStartArray(name);
            }
            foreach (T item in items)
            {
                write(item);
            }
            json.WriteEndArray();
        }

        private void Vector(string? name, Vec3 v)
        {
            if (name is not null)
            {
                json.WritePropertyName(name);
            }
            json.WriteStartArray();
            Three(v);
            json.WriteEndArray();
        }

        private void Position(string name, Vec3 v)
        {
            digits = Exact;
            Vector(name, v);
            digits = Many;
        }

        private void Three(Vec3 v)
        {
            Number(v.X);
            Number(v.Y);
            Number(v.Z);
        }

        private void Named(string name, double value)
        {
            json.WritePropertyName(name);
            Number(value);
        }

        private void Number(double value)
        {
            // Exponents such as 1E-05 are valid JSON. Infinity is not, and never belongs here.
            Span<char> text = stackalloc char[32];
            if (!double.IsFinite(value) || !value.TryFormat(text, out int length, digits, CultureInfo.InvariantCulture))
            {
                throw new InvalidOperationException($"{value} cannot be written");
            }
            json.WriteRawValue(text[..length], skipInputValidation: true);
        }

        private static Dictionary<string, int> Numbered(IEnumerable<string> ids) => ids.Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i);
    }
}
