# Charter: a structural analysis engine for building models

**Goal.** Read a building from an open BIM file (IFC), work out how it carries its loads, check every member against
published design equations, and hand back a calculation report an engineer can follow line by line. In C# on .NET.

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
5. A viewer for deflected shapes and utilisation.

**Not a goal.** Replacing a licensed engineer or commercial software. Nothing here is a sealed design.
