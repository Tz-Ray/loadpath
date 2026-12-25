# The project file

A building file has the members, and seldom what an analysis also needs: loads, grades of steel, and which joints are stiff.
That goes into a JSON file, given with `--project`. Everything is optional. `loadpath init building.ifc` writes one with all
defaults and the materials it found, to be edited.

```jsonc
{
  "title": "Clinic, east wing",
  "method": "lrfd",                 // or "asd"
  "loads": {
    "floorDeadKPa": 3.5,            // on every bay between beams, see below; the frame's own weight is added
    "floorLiveKPa": 2.4,
    "roofDeadKPa": 1.0,
    "roofLiveKPa": 1.0,
    "windKPa": 1.0,                 // on the outline of the frame, along X and Y, both ways; see below
    "seismicCoefficient": 0,        // share of the weight that acts sideways, spread over the height ...
    "seismicExponent": 1,           // ... in proportion to weight × height to this power
    "notional": 0.002,              // share of the gravity load that acts sideways, with the wind or earthquake if there is one: columns out of plumb
    "span": "auto",                 // "oneWay": floors span the shorter way; "twoWay": they rest on the nearest beam; "auto": see below
    "rigidFloors": true,            // floors do not change shape in their own plane; see below
    "openings": [[12.5, 3.0, 4.2]]  // a point in each bay without a floor, such as stairs, or beside beams that carry none
  },
  "joints": {
    "beamToColumn": "auto",         // "pinned", "rigid", or "auto": pinned unless the frame would be loose
    "beamToBeam": "auto",
    "columnBase": "auto",
    "floorsHeld": false,            // walls or a core that are not in the model keep the floors in place
    "slack": 1                      // multiplies every gap across which members are joined
  },
  "design": {
    "floorsHoldBeams": true,        // the floor keeps the upper flange from moving sideways
    "netAreaRatio": 0.75,           // of a member in tension at its bolts, effective net area / gross area
    "liveDeflection": 360,          // L/360 under live load alone
    "totalDeflection": 240          // L/240 under dead and live load; null for no limit
  },
  "materials": [                    // the first whose text occurs in the material's name, whatever the case
    { "match": "345 MPa", "kind": "steel", "fyMPa": 345, "fuMPa": 450, "stiffnessGPa": 200, "densityKgPerM3": 7850 }
  ]
}
```

Units are part of the names. A name that is not known is an error, so a misspelt one is not silently ignored.

**Floors.** With "auto", a floor spans the shorter way across bays more than 1.5 times as long as wide, and otherwise rests on
the nearest beam. A bay with nothing above it is a roof, so a terrace gets the load of a roof. Beams above it that enclose nothing
count as something.

The program knows floors only by the beams around them, so it says how many square metres of floor and roof it has loaded on each
level. Compare that with the drawings. Where beams do not close a bay, it does this:

| What the file shows | What is loaded |
|---|---|
| A bay lacks one beam, and a beam beside the gap ends free, as on a balcony without an edge beam | The floor spans from one of the beams beside the gap to the other, up to 12 m, with a warning. If it adjoins a floor, it gets the load of a floor. |
| A bay lacks one beam, but the beams beside the gap carry other bays | Nothing, with a warning: it may be a recess in the outline. |
| Beams border no bay, such as a single cantilever | Nothing, with a warning. |
| All beams of a level enclose nothing, but they lie around an area | Nothing. That is an error, and the building counts as not passed. |
| A sloping beam leads from one floor to the next: a stair, a ramp, or a brace that is drawn as a beam | Nothing, with a warning. |

If there is no floor in such a place, put a point there into `openings`, and the message goes away, except for sloping beams. If
there is one, the building file lacks a beam. If one bay lies inside another, such as a stair tower that stands free in a hall, the
point empties only the inner one, whose area is not loaded twice either way. Floors that reach out beyond the outermost beams are not seen at all.

**Wind.** The pressure acts on the outline of the frame as it is seen along X and along Y, from the lowest support up to the highest
beam, a pitched roof up to its ridge. The outline is cut into upright strips. In each strip a level takes half of the wall below it
and half of the wall above it, and what lies between the eaves and the ridge goes to the roof alone. **The lower half of the lowest
storey goes to the ground directly**, so the frame never gets the whole outline. The report has both areas. Parts that stand behind
each other above a common floor, and structures that are not joined, do not shelter each other. Between beams of one height that
enclose no bay, the wall goes on across gaps of up to 12 m. Friction, uplift and pressure inside the building are left out.

**Columns out of plumb.** AISC 360-16 lets notional loads be left out beside wind and earthquake where second-order effects are
small (C2.2b(4)). The program always adds them, in the direction of the wind or the earthquake. That is allowed and on the safe side.

**Rigid floors.** A floor that keeps its shape takes up the forces along the beams in it, so the analysis finds none there. Whatever
goes through these beams in truth, such as wind on its way to a brace, is not known, and the check of each is left open at that
point: it is "not fully checked", and the building is not counted as passed. With `false` the floors carry nothing sideways, the
beams take it all, and they are checked for it.

A floor with beams that slope by more than 2 %, or that spans a metre of height, is never rigid. It takes little: where beams of
different depth meet, the short pieces between their axes may slope that much. If such a floor were rigid, its beams would wedge
between points that cannot move apart, and seem to carry like arches. The findings say which floors this is about.
`floorsHeld` holds rigid floors only, and warns if one is not.

**Joints.** With "auto", all joints start out pinned. If a part of the frame can then move freely, or would buckle under its loads,
the program looks at how it moves and makes rigid the joints that turn most. Each time it says how many, where and why. Where
even that is not enough, it adds an imaginary prop, tells you the force in it, and counts the building as not passed.
"pinned" and "rigid" are never changed.

**Grades.** Common names such as `A992`, `S355` or `345 MPa` are recognised. For standards with several grades the name has to say
which: `A572 Gr. 50`, `A913 Grade 65`, `A500 Grade B`, `A53 Grade B`. For A500 it also matters whether a tube is round. Where the name
leaves room, as `A572` alone does, the weakest grade that fits is taken, with a warning; a name that says nothing is taken as S235, the
weakest common grade. `init` leaves `fyMPa` out for these, and says so. Members of concrete and timber carry load, but are not
checked, so a building with some of them is never counted as passed. A rule under `materials` that leaves out `kind` goes by the name,
too: one that gives only the stiffness of "concrete" does not make steel of it. Where a name gives two strengths, the lower one is taken
as the yield strength, with a warning.
