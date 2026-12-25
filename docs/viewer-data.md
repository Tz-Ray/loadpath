# What the viewer is given

`loadpath` writes one HTML file that needs no server and no network. It is the built page from `viewer/` with one JSON
document in place of the text `"LOADPATH_DATA"` inside

```html
<script type="application/json" id="data">"LOADPATH_DATA"</script>
```

`<` is written as `\u003c` in it, so nothing in a building file can end the script. Everything is in SI units (m, N, N·m, Pa, Hz,
kg) with Z up. Places are rounded to a tenth of a millimetre, other numbers to six significant digits, diagrams and shapes to four. Fields marked `?` may be missing.

```jsonc
{
  "format": 1,
  "title": "Shed.ifc",
  "program": "loadpath 0.1.0",
  "notes": ["Dead load 3.5 kPa ..."],            // assumptions a reader must know, as plain sentences
  "sections": [
    { "name": "W12X26", "outline": [[y, z], ...], "holes": [[[y, z], ...], ...] }   // in local axes about the centroid
  ],
  "nodes": [
    { "id": "N1", "at": [x, y, z], "fixed": 63 } // bits: 1 X, 2 Y, 4 Z, 8 about X, 16 about Y, 32 about Z; 0 if free
  ],
  "members": [                                   // the pieces analysed: one physical member may be several
    {
      "id": "3Uw.../1", "source": "3Uw...", "name": "Beam B12", "role": "Beam",      // or Column, Brace
      "storey": "Level 2"?, "section": 0, "material": "A992",
      "start": 0, "end": 1,                      // indices into nodes
      "from": [x, y, z], "to": [x, y, z],        // where it really starts and ends; rigid links join these to the nodes
      "axes": [[x, y, z], [x, y, z], [x, y, z]], // local x (along), y, z (up the web), unit vectors
      "releases": [0, 48],                       // bits as above, but local axes: what the joint does not hold
      "check": {                                 // the governing check; missing if the member was not checked
        "outcome": "Passed",                     // or Failed, NotChecked, NotRequired
        "ratio": 0.83?,                          // also with NotChecked, if another check of the member did give one
        "name": "Flexure about x", "clause": "F2", "equation": "F2-2"?, "combination": "1.2D + 1.6L", "at": 3.1,
        "butForAxialForce": true?,               // only with NotChecked: all else passed, but a rigid floor hides the force along the member
        "reason": ""                             // what was not checked and why
      }?
    }
  ],
  "decisions": [                                 // two for every physical member: what each end was joined to and why
    // also for members that have no piece, because they were left out of the analysis
    { "source": "3Uw...", "end": "Start", "rule": "Frames", "joinedTo": "1Ab..."?, "node": 4, "gap": 0.012, "extension": 0.15,
      "offset": 0.0, "fixity": "Pinned", "confidence": 0.9, "runnerUp": "2Cd..."?, "runnerUpGap": 0.4?, "explanation": "..." }
  ],
  "findings": [
    { "severity": "Warning", "code": "section-from-mesh", "subject": "3Uw..."?, "message": "..." }   // or Note, Error
  ],
  "loads": [                                     // for each load case, what acts on the pieces: for drawing arrows
    { "name": "Dead", "ownWeight": 8955000?,     // N, all members together, if it acts in this case; not among the rest
      "nodes": [{ "node": 4, "force": [x, y, z] }],
      "lines": [{ "member": 7, "from": 0.0, "to": 6.1, "a": [x, y, z], "b": [x, y, z] }] }   // N/m at each end, linear between
  ],
  "results": [                                   // load cases, then combinations: those for strength that govern the ten worst members,
                                                 // and more that govern many, up to eight in all; a note says how many are left out
    {
      "name": "1.2D + 1.6L", "kind": "Combination",   // or Case
      "secondOrder": true, "residual": 1e-11,
      "members": [                               // in the order of "members"
        // Stations are not the same in every result: those that would lie on a line between others are left out. The ones with the
        // largest moments and the largest sag are always there.
        { "at": [0, 1.5, ...], "move": [x, y, z, x, y, z, ...],     // displacement at each station, global axes
          "n": [...], "vy": [...], "vz": [...], "t": [...], "my": [...], "mz": [...] }
      ],
      "nodes": [x, y, z, x, y, z, ...],          // displacement of each node
      "reactions": [{ "node": 0, "force": [x, y, z], "moment": [x, y, z] }]
    }
  ],
  "modes": [                                     // shapes to any scale; largest translation 1
    // Hz; evenly spaced points. Extent: the sway of the building as a whole, with its mass gathered at the nodes, or a mode of
    // single members that bow out between nodes that hardly move. Missing if it is neither.
    { "kind": "Vibration", "value": 1.27, "extent": "Building"?, "share": [0.8, 0, 0]?, "members": [[x, y, z, x, y, z, ...], ...] },
    { "kind": "Buckling", "value": 4.3, "combination": "1.2D + 1.6L", "members": [...] }                          // load factor
  ]
}
```

Inner forces act on the part towards the start; N is positive in tension; positive My puts the +z side in tension. A gravity
load on a simple beam gives negative My, and its bending moment diagram is drawn on the tension side.
