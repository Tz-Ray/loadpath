# What holds a member

The strength of a column and of a beam depends on the length over which nothing holds it, and the deflection of a beam on the
length between its supports. A drawing does not say what holds what. A post *under* a girder and a post *on* it look the same, and a
strut between two columns that are both free to bow holds neither of them. So the program does not count joints. It asks the
analytical model how stiff and how loaded they are.

The code is in [Lines.cs](../src/Loadpath.Cli/Lines.cs), [Bracing.cs](../src/Loadpath.Cli/Bracing.cs) and
[Runs.cs](../src/Loadpath.Cli/Runs.cs), the cases below in [SupportTests.cs](../tests/Loadpath.Cli.Tests/SupportTests.cs). Equation
numbers are those of AISC 360-16; appendix 6 is about bracing.

## 1. Through splices

Members that go on from one into the next, straight (within 6 degrees) and rigidly, form one *line*. They buckle and sag as one, in
however many parts they were drawn and with whatever sections. Each member is checked with its own section and its own forces, but
over the lengths of the line. A line *lies* if it is flatter than 45 degrees, otherwise it *stands*.

For the shape of the moment diagram (Cb) the forces beyond the member are needed as well. They count there no more than the greatest
forces in the member itself.

## 2. Is a joint a brace?

Appendix 6 rests on Winter's model. A braced column is taken as a chain of straight links with a hinge at every brace, so that nothing
but the braces keeps it straight. The compression P in the links pushes the braced points out. The stiffness at which the braces just
withstand this is called ideal; with an initial crookedness more is needed, and the specification asks for

    2/phi = 2/0.75 = 2.67 times the ideal stiffness for LRFD, 2 Omega = 4 times for ASD        (6.1 b)

For one brace in the middle of a column the ideal stiffness is 2P/L, for many equal ones it goes up to 4P/L, where L is the distance
between them. That is where the 8P/(phi L) of equation A-6-4 comes from.

The program does the same with the whole frame:

1. It puts a hinge into every line at every joint and at its ends, all at the same time. This is the important point: two columns
   with a strut between them lose their own stiffness together, so that neither can pretend to hold the other.
2. For the line in question it pushes each joint sideways with a unit force, which the outermost joints push back. The movements give
   the flexibility matrix F of the joints, and its inverse is the stiffness E of everything that braces them, whatever that consists
   of.
3. The compression in *all* members, under each strength combination, gives a matrix S: the sum of N times the integral of slope
   times slope. So whatever leans on the same brace is counted, as 6.1 demands.
4. The joints hold if E - 2.67 S is positive definite for every combination. If not, the joint that gives way most is left out and the
   test is repeated with the others. What remains holds.

A member's own bending stiffness has no part in this. It would matter: a column that is free over 2L offers 48EI/(2L)^3 at its
middle, which is 0.23 Pe/P of what is needed there. At low loads every column would brace itself, and in a row of five equal ones, tied
together by struts, each would seem braced nearly up to its buckling load.

An axial compression of 1e-5 of E A is always assumed, or a member without load would be held by anything.

### Columns

The *outermost* joints of a standing line count as held. How they move against each other, and what that does to the columns, is part
of the second-order analysis with its loads for frames out of plumb, and for this chapter C allows K = 1.

The joints between them hold if they pass the test. Those that do not may still help, and in a rigid frame so do the beams at the
ends. So if there are such joints, the buckling length comes from the critical load. For each combination the program finds the
factor f at which the forces of the whole frame make this column buckle:

- With hinges at the ends of the columns only. Of the columns' own stiffness 0.8 is counted, as in the analysis (C2.3), and of the
  braces' stiffness 1/2.67, the same reserve as above.
- If a beam is joined rigidly at one of these joints, also with the frame as it is and 0.8 of all stiffness. The greater factor counts.

The column then buckles at f P, and its length is that of a pinned column which buckles there too:

    length = pi sqrt(E I / (f P)),    not less than the distance of the joints, not more than that of the points that are held

Combinations with less than half the column's greatest compression are left out, as they tell how others buckle. A strut that helps
nothing gets nothing: with it the length is still the full one. A note names the columns for which this was necessary.

### Beams

The analysis knows nothing of the compression in a beam's flange, so for a lying line there is more to do.

- **Sideways.** The force that has to be held back is N + 1.25 Cd M/ho: 1.25 for the 10 of A-6-8 instead of the 8 of A-6-4, Cd between 1
  and 2 where the moment changes its sign (C-A-6-7), ho between the flanges. Only the lying lines get hinges here, for a column that
  a beam rests on does not buckle along with the beam's flange: its bending is a real support. Movement is measured from the
  joint that moves least, since a floor that sways as a whole does no harm to a beam. Joints on the same rigid floor plate do not
  move against each other.
- **Twist.** A beam is also braced where it cannot roll over, for example where it is joined to a column. The model tells the
  stiffness against rolling; needed is (A-6-11, with Cb = 1)

      beta_T = 2.4 L M^2 / (phi E Iy)    with phi = 0.75, or 3.0 instead of 1/phi for ASD

  where L is the length on both sides of the joint up to the next ones that hold.

The compression flange is held at a joint that is braced against twist, or sideways by something that takes hold of the whole section: a
lying member across the beam or a rigid joint. A post that is pinned to one flange does not do that. For buckling sideways
under axial compression N alone counts where twist is prevented, otherwise N and the flange together (6.4).

A floor that lies on a beam all along holds its *top* flange only. This is used if no combination puts the bottom flange in
compression (`floorsHoldBeams`). A splice on a floor plate is no joint for a beam, or its length would depend on the drawing after all.

If an *end* of a line is joined to something that holds neither the flange nor the section against twist, a warning says so, and the
member is checked twice: with that end held, and as if it went on beyond it in mirror image, with Cb = 1. The truth is in between, for
a hold that is too soft still helps. So if the first fails, the member fails. If only the second does, the member counts as not checked,
and the reason names the ratio.

## 3. What holds a beam up

The forces tell. Under all gravity loads together, a support pushes the line up at its joint. A load pushes it down, and so does a
neighbour that needs support itself. A joint is a support if it pushes up with more than a tenth of the strongest support.

- A post standing on a girder is a load, whatever is drawn above it.
- An edge beam that joins the tips of two cantilevers hangs on them.
- Two rafters lean on each other at the ridge. Neither holds the other up.

Deflection is measured from the straight line between two supports, and the limit is a part of their distance. Every pair of supports is
looked at and not only neighbours, for supports may sink together. Beyond the last support it is measured from that support, and the
limit refers to twice the length. The worst of these stretches that the member has a part in is reported.

A stretch between points where a member is held in every way is called a run. Reports have one line for each.

## 4. An example

Two columns HEB300, 6 m high and 10 m apart, stand under a braced roof with P = 2070 kN each. About the weak axis Pe = pi^2 E I / L^2 =
pi^2 x 200 GPa x 8563 cm4 / (6 m)^2 = 4700 kN and phi Pn = 2970 kN; over 3 m phi Pn = 4230 kN.

**A strut IPE200 at half height between them.** It is stiff, but with hinges at half height both columns fold up and take the strut
along. Nothing resists, so E = 0. The strut is no brace, and both columns are checked over 6 m.

**The strut goes on to a braced bay** whose diagonals (40 cm2, 4.24 m, at 45 degrees) meet it at half height. Two of them resist the push:

    E about 2 (E A / l) cos^2 45 = 2 x 200 GPa x 40 cm2 / 4.24 m x 0.5 = 190 MN/m

A column folding by 1 at its middle gives S = P (1/3 m + 1/3 m) = 1.4 MN/m. With the column of the braced bay there are three, which
together need no more than 3 x 2.67 x 1.4 = 11 MN/m. The strut's own elongation makes the brace softer, by far not enough to matter. So
the joint holds in the direction of the strut: 3 m for the weak axis. Across the strut nothing has changed, and over 6 m the strong axis
now decides with phi Pn = 4055 kN.

## 5. Limits

- Braces also need strength, 1 to 2 % of the force that they hold back. That is not checked.
- The stiffness of connections, and of a beam's web between its flanges (A-6-12), is not known and is taken as sufficient. A joint
  between beam and column is assumed to take hold of the whole beam.
- Only what is in the model can hold a member. Walls, sheeting and decks are not. A floor that is a rigid plate still has to be kept in
  place by something, or it holds no column. If walls do that, say so with `floorsHeld`.
- Members are held at joints only, and in two directions. A joint that holds a column sideways but at one flange only is taken as
  a brace for the whole section.
- The factor f is found from the movements that pushes at the joints cause, not from the exact buckling shape, so it comes out too high:
  by 1 % for a column with two pinned or two fixed ends and a joint in the middle, by 7 % with one of each. For rigid frames it also
  contains their sway, which the second-order analysis has already counted, and which makes it too low.
- Columns that hold a beam by their bending count with their full stiffness, although compression makes them softer.
- A lying line of angles, or of other sections with inclined axes, counts as held only at its ends and by a floor plate.
