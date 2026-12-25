# Joining: from drawn members to a connected model

A building file draws a beam up to the face of a column, or a few millimetres short of it. An analysis needs both to share a
node. `Loadpath.Joining` finds out which members meet, places the nodes, and says for every member end what it did and why.

```csharp
JoinedModel joined = Joiner.Join(physicalModel, new JoiningOptions(member => (section, material)));
```

`joined.Decisions` has two entries per member, one for each end. `joined.Findings` is what a person should look at.
`joined.ToAnalysisModel(cases, combinations)` is what the solver takes.

## The rules

Every member is treated as a solid bar: a box as deep and wide as its section, along a straight axis. There is no global
tolerance. Every limit is a proportion of the *size* of the members involved, the larger of a section's depth and width. All
of them are in [Rules.cs](../src/Loadpath.Joining/Rules.cs).

**What an end is joined to**

1. **Reach.** Each end is extended along its own axis until it meets another bar. It is joined to the first one it meets, if
   the gap is small enough. What lies behind the first one is hidden by it. The axis need not hit the other bar squarely: it
   is enough that a quarter of the member's depth faces it.

   | end of a | may stop short by |
   | --- | --- |
   | beam | half its size; a quarter if it points at the end of another beam |
   | column | its size, so that columns can go on above a slab |
   | brace | 1.5 times the sum of both sizes, for the gusset plate |

   If the file has a reference axis that runs on past the body, the end may reach as far as that axis. A brace is passed over
   if a beam or a column is in reach too.
2. **Overshoot.** An end drawn right through the other bar and out at the far side still counts, up to half the other's size.
3. **Lying across.** Bars that lie on each other or run through each other are joined where they cross, if the clear distance
   is under 5 % of their mean size: purlins on a rafter, a beam over a column.
4. **Braces that cross** each other or a beam on their way are *not* joined there. A brace drawn in two halves is joined to
   the one that runs between them.
5. **Expansion joints.** If a beam's end is already carried by something nearer, a further joint across a gap is taken back.
   Two beams in line, one of them already carried, are joined only if the gap is under a tenth of their size.
6. **A second look.** An end that nothing carries yet gets more room: 20 % instead of 5 % for lying on something, and its axis
   may pass just beside the other bar.
7. **Stated connections.** If the file itself says two members are connected, up to four times the usual gap is accepted.
   Beyond that, it is reported and not joined.
8. **Meeting in mid-air.** Loose ends whose extended axes cross are joined to each other.

**Where the node goes.** On the axis of the member that carries the others: columns before beams before braces, then members
that run through, then the larger one. Along that axis it is level with the largest member that frames in. Contacts that cover
the same stretch of a member share one node. Members keep their drawn axes: each is lengthened or shortened along itself to be
level with the node, and what remains sideways becomes a rigid link (`StartOffset`, `EndOffset`). Members are cut wherever
others join them, into `id/1`, `id/2` and so on.

**What stands on the ground.** The lower end of a column with nothing below it. If that is more than 2 m above the lowest base
of the same structure, it is still a base but is reported as doubtful. A structure that would have no base gets its lowest
columns as bases if they stand on beams, which must then be ground beams; this is reported too. The lower end of a brace is a
base if it touches nothing but other braces and is level with the nearest column base.

**Pinned or rigid.** A drawing does not show this, so it is assumed, and each assumption can be changed in `JoiningOptions`.

| end | default |
| --- | --- |
| beam at a column; head of a column under a beam that runs over it | pinned |
| beam at another beam that runs through | pinned |
| foot of a column | pinned, but held against turning about the vertical |
| brace | pinned, always |
| two pieces of one column or beam in line | rigid |
| a member joined at one end only (cantilever, mast), or a structure on a single base | rigid |
| a joint in which every member would be pinned | rigid, or its node could spin |

These defaults make an unbraced frame a mechanism. Joining does not check for that.

**Confidence** is the part of the allowed gap that was *not* needed: 1 if the bars touch, near 0 at the limit, halved if only
the edge of the section faces the other bar. It is not a probability. `RunnerUp` names the nearest member that the end was not
joined to.

**Findings**

| code | meaning |
| --- | --- |
| `bad-geometry`, `zero-length`, `duplicate-id`, `duplicate-member` | left out of the model (errors) |
| `loose-end`, `near-miss` | an end joined to nothing, with the nearest candidate and its distance; also members that pass closely |
| `isolated-member`, `separate-structure`, `no-base` | parts that do not hang together, or that nothing holds up |
| `doubtful-base` | a base high above the others, or on a beam |
| `overlapping-members`, `inside-joint` | drawn over each other on one line; too short to have a piece of its own |
| `stated-connection-not-found` | the file says connected, the drawing says far apart |
| `brace-crosses`, `joined-in-passing` | crossings that were not joined, and crossings that were |

The result does not depend on the order of the members, on where the building stands, or on how it is turned in plan.

## How often it is right

**No real building has been measured yet.** The numbers below come from generated buildings whose joints are known, and the
generator was written by the same author as the rules. It draws what that author thought of. Expect worse on real files.

There are seven families: regular and irregular floors, braced frames (X, V, inverted V, single), transfer beams and
mezzanines, pitched sheds with purlins, truss halls, and two buildings side by side with pipe racks and masts passing close by.
Members stop where real ones do. Then every coordinate of every end gets a random error, whose standard deviation is the
"error" in the tables; one end in fifty gets four times as much. Ends are rounded to 1, 5 or 10 mm.

The rules were tuned on seeds 1 to 30. The tables come from 100 other seeds per family that no rule was changed for. A third
set guards the thresholds in the tests.

A *connection* is a pair of members in one joint. *Precision* is the share of connections found that are real, *recall* the
share of real ones that were found. *Joints* counts a joint as right only if exactly the right members are in it. All numbers
are percentages; *joints*, *bases* and the baselines are F1, which combines precision and recall.

The baselines use one tolerance for everything, as conversion scripts do. *Merging* joins ends that are close to each other.
*Snapping* also joins ends to nearby axes. Both get the tolerance that turns out best after seeing the answers.

| error | connections | precision | recall | joints | bases | best merging | best snapping | its joints |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 0 mm | 119762 | 99.92 | 100.00 | 99.91 | 100.00 | 78.54 at 800 mm | 97.70 at 500 mm | 94.26 |
| 5 mm | 116376 | 99.75 | 99.99 | 99.75 | 100.00 | 79.54 at 800 mm | 97.63 at 500 mm | 94.22 |
| 10 mm | 116378 | 99.73 | 99.95 | 99.62 | 100.00 | 79.51 at 800 mm | 97.62 at 500 mm | 94.22 |
| 20 mm | 116378 | 99.64 | 99.66 | 98.76 | 99.97 | 79.48 at 800 mm | 97.55 at 500 mm | 94.04 |
| 40 mm | 116374 | 99.45 | 97.47 | 93.37 | 99.87 | 79.44 at 800 mm | 97.25 at 500 mm | 93.19 |

**Snapping is better than its reputation, if the tolerance is right.** Here is the F1 of its connections by tolerance, with
10 mm of error. Nobody knows the best one beforehand, and it differs between buildings.

| 50 mm | 100 mm | 150 mm | 200 mm | 300 mm | 400 mm | 500 mm | 600 mm | 800 mm | 1000 mm |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 28.15 | 41.79 | 64.60 | 81.45 | 91.58 | 95.28 | 97.62 | 97.20 | 95.29 | 92.51 |

By family, F1 of connections, ours / snapping with the best tolerance *for that family*:

| family | 0 mm | 5 mm | 10 mm | 20 mm | 40 mm |
| --- | --- | --- | --- | --- | --- |
| Regular floors | 100.00 / 100.00 | 99.98 / 100.00 | 99.97 / 100.00 | 99.89 / 100.00 | 99.37 / 99.98 |
| Irregular floors | 100.00 / 99.34 | 100.00 / 99.33 | 100.00 / 99.25 | 99.95 / 99.19 | 99.58 / 99.14 |
| Braced frames | 100.00 / 98.70 | 100.00 / 98.89 | 100.00 / 98.91 | 99.95 / 98.94 | 99.28 / 98.90 |
| Transfers and mezzanines | 100.00 / 99.99 | 100.00 / 99.98 | 99.99 / 99.97 | 99.91 / 99.97 | 99.40 / 99.96 |
| Sheds | 100.00 / 99.91 | 100.00 / 99.71 | 99.89 / 99.63 | 99.28 / 99.18 | 96.09 / 97.57 |
| Truss halls | 100.00 / 99.79 | 100.00 / 99.73 | 99.94 / 99.73 | 99.74 / 99.72 | 97.88 / 99.63 |
| Close neighbours | 99.53 / 96.82 | 98.63 / 97.56 | 98.58 / 97.29 | 98.27 / 96.32 | 96.71 / 93.34 |

So on plain frames a well-chosen tolerance does as well as the rules, and with 40 mm of error it does better in four of the
seven families. The rules win where members pass close by without touching, where braces miss the joint, and by needing no
tolerance.

By the roles of the two members, precision / recall:

| roles | 0 mm | 5 mm | 10 mm | 20 mm | 40 mm |
| --- | --- | --- | --- | --- | --- |
| beam to beam | 99.87 / 100.00 | 99.59 / 99.99 | 99.56 / 99.92 | 99.47 / 99.43 | 99.21 / 96.32 |
| beam to column | 99.90 / 100.00 | 99.73 / 100.00 | 99.71 / 99.99 | 99.66 / 99.87 | 99.47 / 98.77 |
| brace to any | 100.00 / 100.00 | 100.00 / 100.00 | 99.99 / 99.95 | 99.91 / 99.78 | 99.83 / 97.72 |
| column to column | 100.00 / 100.00 | 100.00 / 100.00 | 100.00 / 100.00 | 99.75 / 99.80 | 98.91 / 98.91 |

If members are drawn to the working points and not cut back, as in some files, the rules reach 99.94 / 100.00 without error and
99.77 / 99.78 with 20 mm. The best snapping reaches 98.52 and 98.47.

`Slack` multiplies all allowed gaps. It matters little, which suggests that the limits are not finely balanced. Precision /
recall:

| slack | 0 mm | 20 mm | 40 mm |
| --- | --- | --- | --- |
| 0.5 | 99.99 / 99.91 | 99.87 / 98.61 | 99.64 / 93.38 |
| 1 | 99.92 / 100.00 | 99.64 / 99.66 | 99.45 / 97.47 |
| 2 | 99.80 / 100.00 | 99.57 / 99.75 | 99.38 / 98.19 |

Share of decisions that were right, by confidence. Low confidence does point at the mistakes, but most decisions with low
confidence are right.

| confidence | 0 mm | 10 mm | 40 mm |
| --- | --- | --- | --- |
| 0.0 to 0.2 | 88 of 101 decisions | 91 of 393 | 98 of 1113 |
| 0.2 to 0.4 | 98 of 754 | 97 of 1228 | 99 of 3203 |
| 0.4 to 0.6 | 99.9 of 7737 | 99.9 of 6484 | 99.8 of 10623 |
| 0.6 to 1.0 | 100.00 of 67806 | 99.99 of 66400 | 99.95 of 58275 |

**Speed.** 24,566 members took 12 s of processor time (15 s on the clock, on a busy machine). Time grows with the square of the
number of members that touch at *one* place: 3,000 members through one point take most of a minute.

## Known failures

Causes were looked up on the tuning seeds, so that the reported ones stay unseen.

- **A cantilever that ends 50 to 150 mm from the next building is joined to it.** All false joints in clean drawings are of
  this kind. The gap is no larger than that of a real joint, and nothing else holds the tip. One such mistake ties all members
  of two joints together: 15 wrong decisions made 77 wrong connections. Four of the 15 had a confidence above 0.6, so little
  warns of them except that two buildings came out as one structure.
- **A joint can fall apart into two nodes without a finding.** With 20 mm of error, one lost connection in four was not
  reported, with 40 mm nearly four in ten. In nine of ten such cases both members were still joined to others of the same
  joint, so the force still finds a way, through a short piece of the member that carries them.
- **Purlins come loose first.** Nothing but contact joins them to the rafter. An end drawn higher above it than a fifth of
  their mean size is loose, and two purlins that meet over a rafter are not always put in the same joint. This is why sheds do
  worst with 40 mm of error. A purlin that runs on over inner rafters gets only the tight limit of 5 % there. The generator
  does not draw such purlins, so that is not measured.
- **Walls, slabs and foundations are unknown.** A beam that rests on a concrete wall has a loose end there. A column on a
  basement wall becomes a doubtful base.
- **Braces that cross are never joined**, even if they are bolted together at the crossing.
- **Curved and tapered members** are taken as straight bars of one section, a tapered one with that of its smaller end if the file
  names the sections at both. They are analysed like this but never counted as passed.
- **Mechanisms are not detected**, only prevented at single nodes. An unbraced frame with the default pins has none of its
  sway stiffness, and the solver has to find that out.
- **Not measured:** connections stated by the file, and reference axes that run on to the grid lines. The generator writes
  neither. Both rules have hand-made tests only.

## Measuring a real model

Write down what is really joined, by looking at the building. Every joint lists all members in it:

```json
{
  "joints": [["C1", "G4", "G5"], ["G4", "S12"]],
  "bases": ["C1"],
  "labelled": ["C1", "S12"]
}
```

`labelled` is optional. With it, only joints and bases of those members count, so that a sample of a large model is enough.
`Truth.Draft(joined).ToJson()` gives a first draft to correct; correcting a draft is quicker but hides mistakes that one does
not look for.

```csharp
Score score = Score.Of(joined, Truth.FromJson(File.ReadAllText("truth.json")));
// score.Connections, score.Joints and score.Bases have Precision, Recall and F1.
```

The tables above are printed by a test that takes several minutes and is not part of the default run:

```
dotnet run --project tests/Loadpath.Joining.Tests -c Release -- -explicit only -method "*AccuracyTests.Report" -showLiveOutput
```
