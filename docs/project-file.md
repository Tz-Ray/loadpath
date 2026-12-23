# The project file

A building file has the members, and seldom what an analysis also needs: loads, grades of steel, and which joints are stiff.
That goes into a JSON file, given with `--project`. Everything is optional. `loadpath init building.ifc` writes one with all
defaults and the materials it found, to be edited.

```jsonc
{
  "title": "Clinic, east wing",
  "method": "lrfd",                 // or "asd"
  "loads": {
    "floorDeadKPa": 3.5,            // on every bay that beams enclose; the frame's own weight is added
    "floorLiveKPa": 2.4,
    "roofDeadKPa": 1.0,
    "roofLiveKPa": 1.0,
    "windKPa": 1.0,                 // on the outline of the frame, along X and Y, both ways
    "seismicCoefficient": 0,        // share of the weight that acts sideways, spread over the height ...
    "seismicExponent": 1,           // ... in proportion to weight × height to this power
    "notional": 0.002,              // share of the gravity load that acts sideways when there is no wind or earthquake: columns out of plumb
    "span": "auto",                 // "oneWay": floors span the shorter way; "twoWay": they rest on the nearest beam; "auto": see below
    "rigidFloors": true,            // floors do not change shape in their own plane; see below
    "openings": [[12.5, 3.0, 4.2]]  // a point in each bay without a floor, such as stairs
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
the nearest beam.

**Rigid floors.** A floor that keeps its shape takes up the forces along the beams in it, so the analysis finds none there. Whatever
goes through these beams in truth, such as wind on its way to a brace, is not known, and the check of each is left open at that
point: it is "not fully checked", and the building is not counted as passed. With `false` the floors carry nothing sideways, the
beams take it all, and they are checked for it.

**Joints.** With "auto", all joints start out pinned. If a part of the frame can then move freely, or would buckle under its loads,
the program looks at how it moves and makes rigid the joints that turn most. Each time it says how many, where and why. Where
even that is not enough, it adds an imaginary prop, tells you the force in it, and counts the building as not passed.
"pinned" and "rigid" are never changed.

**Grades.** Common names such as `A992`, `S355` or `345 MPa` are recognised. For standards with several grades the name has to say
which: `A572 Gr. 50`, `A913 Grade 65`, `A500 Grade B`, `A53 Grade B`. For A500 it also matters whether a tube is round. Where the name
leaves room, as `A572` alone does, the weakest grade that fits is taken, with a warning; a name that says nothing is taken as S235, the
weakest common grade. `init` leaves `fyMPa` out for these, and says so. Members of concrete and timber carry load, but are not
checked, so a building with some of them is never counted as passed.
