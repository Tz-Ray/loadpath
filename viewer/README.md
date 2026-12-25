# The viewer

One HTML file that shows a building as `loadpath` has read, joined, analysed and checked it. It needs no server and no network, and can
be sent by mail. `loadpath check building.ifc --viewer building.html` writes the page from `dist/index.html` with the data in it. The
data is described in [docs/viewer-data.md](../docs/viewer-data.md).

## What it shows

| Tab | |
|---|---|
| Overview | How many members fail, were not checked, and which is worst. Colours by utilisation, role, section or joint confidence. Every member, worst first. The assumptions. |
| Joints | What every end was joined to and how sure that is, the doubtful ones first. A click goes to the joint and shows the gap that was closed, the link to the node, and the member that came second. |
| Loads | The arrows of a load case, and its sum beside that of the reactions. |
| Forces | N, V, M and T on the members, moments on the side in tension, and the reactions. |
| Deflection | The moved shape of any result, larger by a factor that is always given; vibration and buckling modes. |
| Findings | What the program wants a person to know, by severity. What is said of many members is said once, with their names. |

A click on a member opens its data, governing check, diagrams along its length, and how its two ends were joined.

A member that was not checked is hatched, never coloured like one that passes. One that passes every check but the one that a rigid floor
leaves open is hatched too, in a colour of its own. The heights beside the building are those of the axes of beams and of the lowest
support; the data does not say where the storeys themselves are.

## Commands

Node 24 or newer. Nothing but the build tools is installed; the page itself uses no library.

The program takes `dist/index.html` in when it is built itself. After a change here: `npm run build` first, then `dotnet build`.

```sh
npm ci
npm run build                        # type check, then dist/index.html
npm test                             # geometry, picking, diagrams, scales, data
npm run sample                       # a made-up building in sample/out/sample.html
npm run sample -- --members 5000     # a large one
npm run smoke                        # uses the built page in a headless Chromium
npm run shots -- overview joints     # pictures for a person to look at, in sample/out/shots
```

`smoke` and `shots` look for a Chromium that Playwright has installed, or one named by `CHROME`. Without a graphics card a picture takes
seconds. `SMOKE_TIMEOUT` (milliseconds) gives a busy machine more time.

## Where things are

`src/data` reads and checks the document. `src/geometry` turns section outlines into bodies. `src/render` draws them with WebGL 2.
`src/view` has the camera and the controls. `src/scene` decides what is drawn: colours, diagrams, arrows, joints. `src/scale` has the
colours and the automatic sizes. `src/ui` has the panels. `state.ts` holds what the reader has chosen; everything else follows from it.

Text from the building file is only ever put into the page as text, and the page forbids itself to load or run anything else.
