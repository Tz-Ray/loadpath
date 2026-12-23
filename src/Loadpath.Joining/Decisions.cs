using System.Globalization;
using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>Puts into words what happened to each member end.</summary>
internal static class Decisions
{
    public static JointDecision Of(
        Body body, int end, JointMap map, Contacts contacts, Ground ground, Fixities fixities,
        IReadOnlyDictionary<(string, int), string> looseNodes)
    {
        Joint? joint = map.AtEnd(body, end);
        (Fixity fixity, FixityRule fixityRule) = fixities.Of(body, end);
        var memberEnd = (MemberEnd)end;
        Miss? miss = contacts.Misses[2 * body.Index + end];
        if (joint is null)
        {
            miss ??= ground.Hanging.GetValueOrDefault((body.Index, end));
            double sure = miss is null ? 1 : miss.Beside ? 0.5 : Math.Clamp(miss.Gap / miss.Allowed - 1, 0, 1);
            return new(
                body.Id, memberEnd, JointRule.Loose, null, 0, looseNodes[(body.Id, end)], 0, 0, 0, fixity, fixityRule,
                sure, miss?.Target.Id, miss?.Gap ?? 0, Nothing(miss));
        }

        if (miss is not null && joint.Attachments.Exists(a => a.Body == miss.Target))
            miss = null;
        double at = body.Project(joint.Position);
        double extension = end == 0 ? -at : at - body.Length;
        double offset = (body.Axis(at) - joint.Position).Length;
        if (ground.Holds(body, end))
        {
            (double sure, string why) = ground.Why(body, end);
            (fixity, fixityRule) = fixities.OnGround(body, end);
            return new(
                body.Id, memberEnd, JointRule.Ground, null, 0, joint.Node, 0, extension, offset, fixity, fixityRule,
                sure, miss?.Target.Id, miss?.Gap ?? 0, $"Stands on the ground: {why}.");
        }

        Contact contact = map.ContactsIn(body, joint)
            .OrderByDescending(c => c.Other(body).Rank).ThenByDescending(c => c.Other(body).Size)
            .ThenBy(c => Math.Round(c.Gap, 6)).ThenBy(c => c.Other(body).Index).First();
        Body other = contact.Other(body);
        return new(
            body.Id, memberEnd, contact.Rule, other.Id, Math.Clamp(other.Project(joint.Position), 0, other.Length), joint.Node,
            contact.Gap, extension, offset, fixity, fixityRule, contact.Confidence, miss?.Target.Id, miss?.Gap ?? 0,
            Explain(body, contact));
    }

    public static string Metres(double length) => length.ToString("0.000 m", CultureInfo.InvariantCulture);

    private static string Nothing(Miss? miss) => miss switch
    {
        null => "Nothing is near this end.",
        { Beside: true } => $"It points past {miss.Target.Id}, {Metres(miss.Gap)} ahead, not at it.",
        _ => $"{miss.Target.Id} is {Metres(miss.Gap)} ahead; at most {Metres(miss.Allowed)} is allowed.",
    };

    private static string Explain(Body body, Contact contact)
    {
        string other = contact.Other(body).Id;
        string gap = contact.Gap < Rules.Negligible
            ? "The bodies touch."
            : $"The gap is {Metres(contact.Gap)}; at most {Metres(contact.Allowed)} is allowed.";
        bool own = contact.From.Body == body;
        return contact.Rule switch
        {
            JointRule.Splice => $"It continues as {other}. {gap}",
            JointRule.Bearing => $"It crosses {other} here. {gap}",
            JointRule.Meeting => $"It reaches no member, but its axis meets that of {other}, which ends here too. {gap}",
            JointRule.Stated => $"The file says it is connected to {other}. {gap}",
            _ => own ? $"Its axis reaches {other}. {gap}" : $"The axis of {other} reaches it here. {gap}",
        };
    }
}
