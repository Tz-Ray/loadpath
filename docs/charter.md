# Charter: loadpath

A structural analysis engine that starts from a building file.

**Goal.** Read a building from an open BIM file (IFC), work out how it carries its loads, check every member against
published design equations, and hand back a calculation report an engineer can follow line by line. In C# on .NET.

**What is new in it.** Frame solvers are plentiful. No open tool was found that turns the *drawn* frame of a building file
into a *connected* one and says, for every member end, what it was joined to, how far it had to move, by which rule, and
what is still loose. Loadpath does that, and measures how often it is right (see [research.md](research.md), section 6).

**What makes it hard**
- 3-D frame finite elements, sparse direct solvers written from scratch, second-order (P-Delta) effects, buckling and
  vibration modes.
- Turning architectural geometry into an analytical model: finding which members actually meet.
- Load combinations multiply every check by dozens of cases, so it has to be fast as well as right.

**How it is judged.** Against closed-form solutions and published benchmark problems, with the error stated for each one.
Equilibrium must hold for every model solved. Results that cannot be verified are listed as unverified.

**Milestones**
1. Linear 3-D frames, verified against closed-form beam and frame solutions.
2. Sparse solver, scaling measurements, modal and buckling analysis.
3. IFC import with a connectivity report.
4. Steel member checks, load combinations, and an Excel calculation report with live formulas.
5. A viewer for joints, forces, deflected shapes and utilisation.

**Not a goal.** Replacing a licensed engineer or commercial software. Nothing here is a sealed design.
