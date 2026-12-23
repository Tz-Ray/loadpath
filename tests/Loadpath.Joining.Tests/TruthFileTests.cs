using System.Text.Json;
using Loadpath.Model;

namespace Loadpath.Joining.Tests;

public class TruthFileTests
{
    /// <summary>As somebody might write it by hand for a real model.</summary>
    private const string Json = """
        {
          // The secondary beam really stops short of the girder: it hangs from the slab.
          "joints": [["C1", "G"], ["C2", "G"]],
          "bases": ["C1", "C2"],
        }
        """;

    private static readonly PhysicalMember[] Members =
    [
        Make.Column("C1", new(0, 0, 0), new(0, 0, 4)), Make.Column("C2", new(6, 0, 0), new(6, 0, 4)),
        Make.Beam("G", new(0.16, 0, 3.85), new(5.84, 0, 3.85)), Make.Beam("S", new(2, 0.1, 3.85), new(2, 3, 3.85)),
    ];

    [Fact]
    public void A_joined_model_is_scored_against_a_file_written_by_hand()
    {
        Score score = Score.Of(Make.Join(Members), Truth.FromJson(Json));

        // C1-G and C2-G are right. G-S was joined but should not be.
        Assert.Equal(new Tally(Right: 2, Extra: 1, Missed: 0), score.Connections);
        Assert.Equal(new Tally(2, 1, 0), score.Joints);
        Assert.Equal(new Tally(2, 0, 0), score.Bases);
        Assert.Equal(2.0 / 3, score.Connections.Precision, 12);
        Assert.Equal(1, score.Connections.Recall);
        Assert.Equal(0.8, score.Connections.F1, 12);
    }

    [Fact]
    public void Only_joints_of_labelled_members_count()
    {
        Truth truth = Truth.FromJson("""{ "joints": [["C1", "G"]], "bases": ["C1"], "labelled": ["C1"] }""");

        Score score = Score.Of(Make.Join(Members), truth);

        Assert.Equal(new Tally(1, 0, 0), score.Connections);
        Assert.Equal(new Tally(1, 0, 0), score.Joints);
        Assert.Equal(new Tally(1, 0, 0), score.Bases);
    }

    [Fact]
    public void A_joined_model_gives_a_draft_to_correct()
    {
        JoinedModel model = Make.Join(Members);

        Score score = Score.Of(model, Truth.FromJson(Truth.Draft(model).ToJson()));

        Assert.Equal((1, 1, 1), (score.Connections.F1, score.Joints.F1, score.Bases.F1));
    }

    [Fact]
    public void A_file_without_joints_is_refused() => Assert.Throws<JsonException>(() => Truth.FromJson("""{ "bases": [] }"""));
}
