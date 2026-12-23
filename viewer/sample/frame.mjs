// Makes up a braced steel frame as loadpath would describe it: members drawn a little short of each other, joints with
// their reasons, loads carried down by simple beam formulas, and checks. Only good for looking at the viewer.
import { SECTIONS } from './sections.mjs';

const E = 200e9;
const FY = 345e6;
const STEEL = 77e3; // N/m3
const GUSSET = 0.15;
const [BAY_X, BAY_Y] = [7.5, 6.5];
const PINNED = 48; // about local y and z

const add = (a, b, s = 1) => a.map((v, i) => v + s * b[i]);
const mix = (a, b, t) => a.map((v, i) => v + t * (b[i] - v));
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const dot = (a, b) => a.reduce((s, v, i) => s + v * b[i], 0);
const unit = (a) => a.map((v) => v / Math.hypot(...a));
const six = (v) => (v === 0 || Math.abs(v) < 1e-14 ? 0 : Number(v.toPrecision(6)));
const metres = (v) => `${v.toFixed(3)} m`;

/** The same numbers every time. */
function dice(seed) {
    let s = seed >>> 0;
    return () => {
        s = (s + 0x6d2b79f5) >>> 0;
        let t = Math.imul(s ^ (s >>> 15), 1 | s);
        t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
        return ((t ^ (t >>> 14)) >>> 0) / 2 ** 32;
    };
}

/** @param options.light Fewer results, for large frames */
export function frame({ baysX = 4, baysY = 3, storeys = 5, seed = 11, stations = 9, light = false, program = 'loadpath 0.1.0' } = {}) {
    const random = dice(seed);
    const LETTERS = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$';
    const newId = () => Array.from({ length: 22 }, (_, i) => LETTERS[Math.floor(random() * (i ? 64 : 4))]).join('');

    const sectionKeys = Object.keys(SECTIONS);
    const [nodes, members, decisions, findings] = [[], [], [], []];
    const CASES = ['Dead', 'Live', 'Wind X', 'Wind Y'];
    const loads = CASES.map((name) => ({ name, nodes: [], lines: [] }));
    const [DEAD, LIVE, WIND_X, WIND_Y] = [0, 1, 2, 3];
    const none = () => CASES.map(() => 0);

    // Levels are the tops of the beams. The nodes of a floor lie on the axes of its girders.
    const tops = Array.from({ length: storeys + 1 }, (_, k) => (k ? 4.5 + 3.8 * (k - 1) : 0));
    const axisOf = (k, section) => (k ? tops[k] - section.d / 2 : 0);
    const level = (k) => axisOf(k, SECTIONS.girder);
    const names = tops.map((_, k) => (k === 0 ? 'Ground' : k === storeys ? 'Roof' : `Level ${k + 1}`));
    const addNode = (at, fixed = 0) => nodes.push({ id: `N${nodes.length + 1}`, at, fixed }) - 1;
    const [frameX, frameY] = [Math.floor(baysX / 2), Math.min(1, baysY - 1)];
    const braced = (i, j) => ((j === 0 || j === baysY) && (i === frameX || i === frameX + 1)) || ((i === 0 || i === baysX) && (j === frameY || j === frameY + 1));

    const grid = Array.from({ length: baysX + 1 }, (_, i) => Array.from({ length: baysY + 1 }, (_, j) =>
        tops.map((_, k) => addNode([i * BAY_X, j * BAY_Y, level(k)], k ? 0 : braced(i, j) ? 63 : 39))));

    /** What each case hangs on a node, downwards. */
    const hung = new Map();
    const hang = (node, load) => hung.set(node, add(hung.get(node) ?? none(), load));

    /** All members, each with what is needed to work out its forces later. */
    const drawn = [];
    function member({ name, role, storey, section, at, from, to, up, ends, ...rest }) {
        const s = SECTIONS[section];
        const x = unit(add(to, from, -1));
        const z = unit(add(up, x, -dot(up, x)));
        const y = cross(z, x);
        const id = newId();
        const length = Math.hypot(...add(to, from, -1));
        const cuts = rest.cuts ?? [0, length];
        const first = members.length;
        for (let p = 0; p + 1 < cuts.length; p++) {
            members.push({
                id: `${id}/${p + 1}`, source: id, name, role, storey, section: sectionKeys.indexOf(section), material: role === 'Brace' || s.holes.length ? 'A500 Gr. C' : 'A992',
                start: at[p], end: at[p + 1], from: add(from, x, cuts[p]), to: add(from, x, cuts[p + 1]), axes: [x, y, z],
                releases: [p === 0 && ends[0].pinned ? PINNED : 0, p === cuts.length - 2 && ends[1].pinned ? PINNED : 0],
            });
        }
        const made = { id, name, role, section: s, first, pieces: cuts.length - 1, cuts, length, x, y, z, at, ends, ...rest };
        drawn.push(made);
        return made;
    }

    const usualGap = (allowed) => {
        const r = random();
        return r < 0.93 ? 0.008 + 0.006 * random() : r < 0.98 ? (0.2 + 0.35 * random()) * allowed : (0.72 + 0.2 * random()) * allowed;
    };
    /**
     * An end that frames into the side of `other`, whose face is `face` away from the node. As in the program, that is the face of the
     * box around its section: a beam between the flanges of a column is measured from their edges.
     */
    const frames = (section, other, face, offset = 0) => {
        const allowed = 0.5 * SECTIONS[section].size;
        const gap = usualGap(allowed);
        return { rule: 'Frames', other, gap, allowed, extension: face + gap, offset, pinned: true };
    };

    const sources = {};
    const columnAt = (i, j, k) => sources[`C${i},${j},${k}`];

    // Columns come in lifts of two storeys.
    for (let i = 0; i <= baysX; i++) {
        for (let j = 0; j <= baysY; j++) {
            for (let k = 0; k < storeys; k += 2) {
                const top = Math.min(storeys, k + 2);
                const canopy = k === 0 && j === 0 && i >= 1 && i <= 3 && i < baysX;
                const at = grid[i][j].slice(k, top + 1);
                const heights = tops.map((_, l) => level(l)).slice(k, top + 1);
                if (canopy) {
                    at.splice(1, 0, addNode([i * BAY_X, 0, 3]));
                    heights.splice(1, 0, 3);
                }
                const from = [i * BAY_X, j * BAY_Y, level(k)];
                const lift = member({
                    name: `Column ${'ABCDEFGHIJKLMNOPQRSTUVWXYZ'[i % 26]}${j + 1}/${k / 2 + 1}`, role: 'Column', storey: names[k], section: k < 2 ? 'lower' : 'upper', at, from,
                    to: [i * BAY_X, j * BAY_Y, level(top)], up: [0, 1, 0], cuts: heights.map((h) => h - heights[0]), column: { i, j, k, top },
                    ends: [k ? { rule: 'Splice', gap: 0, extension: 0, offset: 0 } : { rule: 'Ground', gap: 0, extension: 0, offset: 0 }, top === storeys ? { rule: 'Frames', gap: 0, extension: -SECTIONS.girder.d / 2, offset: 0 } : { rule: 'Splice', gap: 0, extension: 0, offset: 0 }],
                });
                for (let l = k + 1; l <= top; l++) sources[`C${i},${j},${l}`] = lift.id;
                sources[`B${i},${j},${k}`] = lift;
                if (k) {
                    const below = sources[`B${i},${j},${k - 2}`];
                    below.ends[1].other = lift.id;
                    lift.ends[0].other = below.id;
                } else sources[`C${i},${j},0`] = lift.id;
            }
        }
    }

    const heavy = Math.max(1, storeys - 1); // plant room
    const floorLoad = (k) => [3.5e3, k === storeys ? 1.0e3 : k === heavy ? 4.8e3 : 2.9e3, 0, 0];
    for (let k = 1; k <= storeys; k++) {
        const columnSection = SECTIONS[k <= 2 ? 'lower' : 'upper'];
        const up = [0, 0, 1];
        const drop = axisOf(k, SECTIONS.beam) - level(k);
        const thirds = [];
        // Girders run along Y and carry two beams each.
        for (let i = 0; i <= baysX; i++) {
            thirds[i] = [];
            for (let j = 0; j < baysY; j++) {
                const from = [i * BAY_X, j * BAY_Y, level(k)];
                const at = [grid[i][j][k], ...[1, 2].map((m) => addNode(add(from, [0, (m * BAY_Y) / 3, 0]))), grid[i][j + 1][k]];
                const girder = member({
                    name: `Girder ${k + 1}-${i + 1}${'ABCDEFGH'[j % 8]}`, role: 'Beam', storey: names[k], section: 'girder', at, from, to: add(from, [0, BAY_Y, 0]), up,
                    cuts: [0, BAY_Y / 3, (2 * BAY_Y) / 3, BAY_Y], level: k,
                    ends: [frames('girder', columnAt(i, j, k), columnSection.d / 2), frames('girder', columnAt(i, j + 1, k), columnSection.d / 2)],
                    uniform: none(), points: [none(), none()],
                });
                thirds[i][j] = girder;
                // At the top the column has no end that reaches anything: it is the girder that comes to it.
                if (k === storeys) {
                    [j, j + 1].forEach((row, n) => {
                        const { ends } = sources[`B${i},${row},${2 * Math.floor((storeys - 1) / 2)}`];
                        const { gap, allowed } = girder.ends[n];
                        ends[1] = { rule: 'Frames', other: girder.id, theirs: true, gap, allowed, extension: -SECTIONS.girder.d / 2, offset: 0 };
                    });
                }
            }
        }
        for (let i = 0; i < baysX; i++) {
            for (let j = 0; j <= baysY; j++) {
                const edge = j === 0 || j === baysY;
                const from = [i * BAY_X, j * BAY_Y, level(k) + drop];
                member({
                    name: `Beam ${k + 1}-${'ABCDEFGHIJ'[j % 10]}${i + 1}`, role: 'Beam', storey: names[k], section: 'beam', at: [grid[i][j][k], grid[i + 1][j][k]], from,
                    to: add(from, [BAY_X, 0, 0]), up, level: k,
                    ends: [frames('beam', columnAt(i, j, k), columnSection.b / 2, drop), frames('beam', columnAt(i + 1, j, k), columnSection.b / 2, drop)],
                    uniform: floorLoad(k).map((q, c) => q * (BAY_Y / (edge ? 6 : 3)) + (edge && c === DEAD ? 3e3 : 0)), points: [],
                });
                // One bay of the plant room carries a water tank that its beams are too weak for.
                const tank = k === heavy && i === 1 && j === 1;
                for (let m = 1; j < baysY && m <= 2; m++) {
                    const [a, b] = [thirds[i][j], thirds[i + 1][j]];
                    const start = add(from, [0, (m * BAY_Y) / 3, 0]);
                    member({
                        name: `Beam ${k + 1}-${'ABCDEFGHIJ'[j % 10]}${i + 1}.${m}`, role: 'Beam', storey: names[k], section: 'beam', at: [a.at[m], b.at[m]], from: start,
                        to: add(start, [BAY_X, 0, 0]), up, level: k,
                        ends: [frames('beam', a.id, SECTIONS.girder.b / 2, drop), frames('beam', b.id, SECTIONS.girder.b / 2, drop)],
                        uniform: floorLoad(k).map((q, c) => ((q + (tank && c === LIVE ? 2.7e3 : 0)) * BAY_Y) / 3), points: [], carriedBy: [[a, m - 1], [b, m - 1]],
                    });
                }
            }
        }
    }

    // One brace for each storey and frame, turning back and forth on the way up.
    const wind = 1.1e3;
    const storeyForce = (k, width) => wind * width * ((tops[Math.min(storeys, k + 1)] - tops[k - 1]) / 2 || 0);
    const shear = (k, width) => tops.reduce((sum, _, l) => (l >= k && l > 0 ? sum + storeyForce(l, width) : sum), 0) / 2;
    const brace = (name, a, b, k, up, windCase, width) => {
        const [from, to] = [nodes[a].at, nodes[b].at];
        const length = Math.hypot(...add(to, from, -1));
        const [run, rise] = [(to[0] - from[0] || to[1] - from[1]) / length, (to[2] - from[2]) / length];
        const axial = none();
        axial[windCase] = shear(k, width) / run;
        const column = SECTIONS[k <= 2 ? 'lower' : 'upper'];
        const end = (node) => {
            // It leans against the column of its own storey at both ends, also where that column starts on another one.
            const [i, j] = grid.flatMap((row, i) => row.map((levels, j) => (levels.includes(node) ? [i, j] : null))).find(Boolean);
            const other = columnAt(i, j, k);
            const inside = (up[1] ? column.b : column.d) / 2 / Math.abs(run);
            const allowed = SECTIONS.brace.size + SECTIONS.lower.size;
            const gap = GUSSET * (0.5 + 1.2 * random());
            return { rule: 'Brace', other, gap, allowed, extension: inside + gap, offset: 0, pinned: true };
        };
        member({ name, role: 'Brace', storey: names[k - 1], section: 'brace', at: [a, b], from, to, up, axial, ends: [end(a), end(b)] });
        // It pulls its upper node down and its lower node up.
        hang(b, axial.map((n) => n * rise));
        hang(a, axial.map((n) => -n * rise));
        if (k === 1) pushed.push({ node: a, windCase, force: -shear(1, width) });
    };
    const pushed = [];
    for (let k = 1; k <= storeys; k++) {
        const flip = k % 2 === 0;
        for (const j of [0, baysY]) {
            const [i0, i1] = flip ? [frameX + 1, frameX] : [frameX, frameX + 1];
            brace(`Brace X${j ? 2 : 1}-${k}`, grid[i0][j][k - 1], grid[i1][j][k], k, [0, 1, 0], WIND_X, baysY * BAY_Y);
        }
        for (const i of [0, baysX]) {
            const [j0, j1] = flip ? [frameY + 1, frameY] : [frameY, frameY + 1];
            brace(`Brace Y${i ? 2 : 1}-${k}`, grid[i][j0][k - 1], grid[i][j1][k], k, [1, 0, 0], WIND_Y, baysX * BAY_X);
        }
        for (let j = 0; j <= baysY; j++) loads[WIND_X].nodes.push({ node: grid[0][j][k], force: [storeyForce(k, baysY * BAY_Y) * (j % baysY ? 1 : 0.5) / baysY, 0, 0] });
        for (let i = 0; i <= baysX; i++) loads[WIND_Y].nodes.push({ node: grid[i][0][k], force: [0, storeyForce(k, baysX * BAY_X) * (i % baysX ? 1 : 0.5) / baysX, 0] });
    }

    // A canopy over the entrance. Its last edge beam was drawn too short.
    const canopies = [];
    for (let i = 1; i <= Math.min(3, baysX - 1); i++) {
        const lift = sources[`B${i},0,0`];
        const inner = lift.at[1];
        const [x, y] = [i * BAY_X, -2.8];
        const [foot, head] = [addNode([x, y, 0], 39), addNode([x, y, 3.3])];
        const post = member({
            name: `Canopy post ${i}`, role: 'Column', storey: names[0], section: 'post', at: [foot, head], from: [x, y, 0], to: [x, y, 3.3], up: [0, 1, 0], small: true,
            ends: [{ rule: 'Ground', gap: 0, extension: 0, offset: 0 }, { rule: 'Frames', gap: 0.004, allowed: 0.127, extension: SECTIONS.edge.d / 2 + 0.004, offset: 0, pinned: true }],
        });
        const rafter = member({
            name: `Canopy beam ${i}`, role: 'Beam', storey: names[0], section: 'edge', at: [inner, head], from: [x, 0, 3], to: [x, y, 3.3], up: [0, 0, 1], level: 0, uniform: [1.6e3, 2.2e3, 0, 0], points: [],
            ends: [frames('edge', lift.id, SECTIONS.lower.d / 2), { rule: 'Frames', other: post.id, gap: 0, allowed: 0.127, extension: 0, offset: 0, pinned: true }],
        });
        post.ends[1].other = rafter.id;
        canopies.push({ rafter, head });
    }
    canopies.slice(0, -1).forEach(({ rafter, head }, n) => {
        const next = canopies[n + 1];
        const loose = n === canopies.length - 2;
        const from = nodes[head].at;
        const stop = loose ? BAY_X - 0.36 : BAY_X;
        const tip = loose ? addNode(add(from, [stop, 0, 0])) : next.head;
        member({
            name: `Canopy edge ${n + 1}`, role: 'Beam', storey: names[0], section: 'edge', at: [head, tip], from, to: add(from, [stop, 0, 0]), up: [0, 0, 1], level: 0,
            uniform: [0.4e3, 0.5e3, 0, 0], points: [], cantilever: loose,
            ends: [{ rule: 'Frames', other: rafter.id, gap: 0.01, allowed: 0.127, extension: 0.72 * SECTIONS.edge.b + 0.01, offset: 0, pinned: !loose },
                loose ? { rule: 'Loose', gap: 0, extension: 0, offset: 0, runnerUp: next.rafter.id, runnerUpGap: 0.342, allowed: 0.127 }
                    : { rule: 'Frames', other: next.rafter.id, gap: 0.01, allowed: 0.127, extension: 0.28 * SECTIONS.edge.b + 0.01, offset: 0, pinned: true }],
        });
    });

    // Loads go down: beams onto girders, girders onto columns. `drawn` is in that order but for the secondary beams.
    const line = (piece, load, length, c) => load && loads[c].lines.push({ member: piece, from: 0, to: length, a: [0, 0, -load], b: [0, 0, -load] });
    for (const m of drawn) {
        const own = STEEL * m.section.A;
        m.own = own;
        for (let p = 0; p < m.pieces; p++) {
            const length = m.cuts[p + 1] - m.cuts[p];
            line(m.first + p, own + (m.uniform?.[DEAD] ?? 0), length, DEAD);
            if (m.uniform) line(m.first + p, m.uniform[LIVE], length, LIVE);
        }
        if (m.uniform) m.uniform = m.uniform.map((q, c) => q + (c === DEAD ? own : 0));
        if (m.role === 'Brace') for (const n of m.at) hang(n, [(own * m.length) / 2, 0, 0, 0]);
    }
    const beams = drawn.filter((m) => m.uniform);
    const carried = (m) => m.points.map((P, i) => ({ a: m.cuts[i + 1], P }));
    for (const m of [...beams.filter((b) => !b.points.length), ...beams.filter((b) => b.points.length)]) {
        const L = m.length;
        const right = m.uniform.map((q, c) => (m.cantilever ? 0 : (q * L) / 2 + carried(m).reduce((s, { a, P }) => s + (P[c] * a) / L, 0)));
        const left = m.uniform.map((q, c) => q * L + m.points.reduce((s, P) => s + P[c], 0) - right[c]);
        m.left = left;
        [left, right].forEach((r, e) => {
            const on = m.carriedBy?.[e];
            if (on) on[0].points[on[1]] = add(on[0].points[on[1]], r);
            else hang(m.at[e ? m.at.length - 1 : 0], r);
        });
    }

    // Movements of the nodes, for each case.
    const moves = nodes.map(() => CASES.map(() => [0, 0, 0]));
    const reactions = CASES.map(() => new Map());
    const react = (c, node, force) => reactions[c].set(node, add(reactions[c].get(node) ?? [0, 0, 0], force));
    const H = tops.at(-1);
    const sway = [WIND_X, WIND_Y].map((c) => {
        const [width, run] = c === WIND_X ? [baysY * BAY_Y, BAY_X] : [baysX * BAY_X, BAY_Y];
        let u = 0;
        return tops.map((_, k) => {
            if (k === 0) return 0;
            const rise = tops[k] - tops[k - 1];
            const L = Math.hypot(run, rise);
            u += (shear(k, width) * L ** 3) / (E * SECTIONS.brace.A * run ** 2) + 0.0009 * (k / storeys) * rise;
            return u;
        });
    });
    const swayAt = (which, z) => {
        const k = Math.min(storeys - 1, Math.max(0, tops.findLastIndex((t) => t <= z)));
        return sway[which][k] + ((sway[which][k + 1] - sway[which][k]) * (z - tops[k])) / (tops[k + 1] - tops[k]);
    };
    const drift = (at) => [[0, 0, 0], [0, 0, 0], [swayAt(0, at[2]) * (1 + 0.12 * (at[1] / (baysY * BAY_Y) - 0.5)), 0, 0], [0, swayAt(1, at[2]) * (1 + 0.08 * (at[0] / (baysX * BAY_X) - 0.5)), 0]];

    // Columns from the top down for the forces, then from the bottom up for the shortening.
    const stacks = Map.groupBy(drawn.filter((m) => m.role === 'Column'), (m) => (m.column ? `${m.column.i},${m.column.j}` : m.id));
    for (const lifts of stacks.values()) {
        lifts.sort((a, b) => nodes[b.at[0]].at[2] - nodes[a.at[0]].at[2]);
        let weight = none();
        for (const m of lifts) {
            m.press = [];
            for (let p = m.pieces - 1; p >= 0; p--) {
                weight = add(weight, p === m.pieces - 1 && lifts.indexOf(m) > 0 ? none() : (hung.get(m.at[p + 1]) ?? none()));
                const top = weight;
                weight = add(weight, [m.own * (m.cuts[p + 1] - m.cuts[p]), 0, 0, 0]);
                m.press[p] = { top, bottom: weight };
            }
            // The node between two lifts is counted once, with the lower one.
            if (lifts.indexOf(m) < lifts.length - 1) weight = add(weight, hung.get(m.at[0]) ?? none());
        }
        const foot = lifts.at(-1);
        const down = add(weight, hung.get(foot.at[0]) ?? none());
        CASES.forEach((_, c) => react(c, foot.at[0], [0, 0, down[c]]));
        let short = none();
        for (const m of lifts.toReversed()) {
            for (let p = 0; p < m.pieces; p++) {
                const { top, bottom } = m.press[p];
                short = add(short, add(top, bottom).map((n) => (n / 2) * (m.cuts[p + 1] - m.cuts[p]) / (E * m.section.A)));
                const node = m.at[p + 1];
                const side = drift(nodes[node].at);
                moves[node] = CASES.map((_, c) => [side[c][0], side[c][1], -short[c]]);
            }
        }
    }
    for (const { node, windCase, force } of pushed) react(windCase, node, windCase === WIND_X ? [force, 0, 0] : [0, force, 0]);

    /** Bending of a simple beam, or of one that is held at its start only. */
    const sag = (m, s, c) => {
        const [L, EI, q] = [m.length, E * m.section.Iy, m.uniform[c]];
        if (m.cantilever) return (q * s ** 2 * (6 * L ** 2 - 4 * L * s + s ** 2)) / (24 * EI);
        let d = (q * s * (L ** 3 - 2 * L * s ** 2 + s ** 3)) / (24 * EI);
        for (const { a, P } of carried(m)) {
            const b = L - a;
            d += s <= a ? (P[c] * b * s * (L ** 2 - b ** 2 - s ** 2)) / (6 * L * EI) : (P[c] * a * (L - s) * (2 * L * s - s ** 2 - a ** 2)) / (6 * L * EI);
        }
        return d;
    };
    const order = [...drawn.filter((m) => m.points?.length), ...drawn.filter((m) => m.uniform && !m.points.length)];
    for (const m of order) {
        const [a, b] = [moves[m.at[0]], moves[m.at.at(-1)]];
        if (m.cantilever) moves[m.at[1]] = a.map((move, c) => add(move, [0, 0, -sag(m, m.length, c)]));
        m.at.slice(1, -1).forEach((n, i) => (moves[n] = CASES.map((_, c) => add(mix(a[c], b[c], m.cuts[i + 1] / m.length), [0, 0, -sag(m, m.cuts[i + 1], c)]))));
    }

    /** One case, one piece: values at its stations. */
    const perCase = members.map(() => []);
    for (const m of drawn) {
        for (let p = 0; p < m.pieces; p++) {
            const [s0, s1] = [m.cuts[p], m.cuts[p + 1]];
            CASES.forEach((_, c) => {
                const out = { at: [], move: [], n: [], vy: [], vz: [], t: [], my: [], mz: [] };
                const steps = s1 - s0 > 5 && !light ? 2 * (stations - 1) : stations - 1;
                const [a, b] = [moves[m.at[0]][c], moves[m.at.at(-1)][c]];
                for (let i = 0; i <= steps; i++) {
                    const t = i / steps;
                    const s = s0 + (s1 - s0) * t;
                    let [n, vy, vz, my, mz] = [0, 0, 0, 0, 0];
                    let move;
                    if (m.uniform) {
                        const before = carried(m).slice(0, p);
                        vz = m.uniform[c] * s + before.reduce((sum, { P }) => sum + P[c], 0) - m.left[c];
                        my = (m.uniform[c] * s ** 2) / 2 + before.reduce((sum, { a: x, P }) => sum + P[c] * (s - x), 0) - m.left[c] * s;
                        if (m.cantilever) my += (m.uniform[c] * m.length ** 2) / 2;
                        move = add(mix(a, b, s / m.length), [0, 0, -sag(m, s, c)]);
                        if (m.cantilever) move = add(a, [0, 0, -sag(m, s, c)]);
                    } else if (m.role === 'Brace') {
                        n = m.axial[c] + (c === DEAD ? m.own * m.x[2] * (s - m.length / 2) : 0);
                        move = mix(a, b, t);
                    } else {
                        const { top, bottom } = m.press[p];
                        n = -(bottom[c] + (top[c] - bottom[c]) * t);
                        // A little bending from the storeys leaning one after the other.
                        const big = m.small ? 0 : c === WIND_Y ? 14e3 : c === WIND_X ? 6e3 : 0;
                        const odd = (tops.findIndex((_, k) => k && Math.abs(level(k) - (nodes[m.at[0]].at[2] + s0)) < 0.01) % 2 ? -1 : 1) * big * (1 - nodes[m.at[0]].at[2] / (1.4 * H));
                        const [m0, m1] = [m.column?.k === 0 && p === 0 ? 0 : odd, p === m.pieces - 1 && m.column?.top === storeys ? 0 : -odd];
                        const [value, slope] = [m0 + (m1 - m0) * t, (m1 - m0) / (s1 - s0)];
                        if (c === WIND_Y) [my, vz] = [value, slope];
                        if (c === WIND_X) [mz, vy] = [value, -slope];
                        const [u, v] = [moves[m.at[p]][c], moves[m.at[p + 1]][c]];
                        const bow = (t * (1 - t) * (s1 - s0) ** 2 * (m0 + m1)) / (4 * E * m.section.Iy);
                        move = add(mix(u, v, t), c === WIND_Y ? [0, bow, 0] : [bow, 0, 0]);
                    }
                    out.at.push(s - s0);
                    out.move.push(...move);
                    for (const [k, v] of Object.entries({ n, vy, vz, t: 0, my, mz })) out[k].push(v);
                }
                perCase[m.first + p].push(out);
            });
        }
    }

    const combinations = [
        { name: '1.4D', factors: [1.4, 0, 0, 0] }, { name: '1.2D + 1.6L', factors: [1.2, 1.6, 0, 0] },
        { name: '1.2D + 0.5L + 1.0Wx', factors: [1.2, 0.5, 1, 0] }, { name: '1.2D + 0.5L + 1.0Wy', factors: [1.2, 0.5, 0, 1] },
        { name: '0.9D + 1.0Wx', factors: [0.9, 0, 1, 0] },
    ].filter((_, i) => !light || i === 1 || i === 2);
    const sum = (f, get) => f.reduce((total, factor, c) => {
        if (factor === 0) return total;
        const values = get(c);
        return total ? total.map((v, i) => v + factor * values[i]) : values.map((v) => factor * v);
    }, null);
    const result = (name, kind, factors) => ({
        name, kind, secondOrder: kind === 'Combination', residual: six((1 + random()) * 1e-11),
        members: perCase.map((cases) => Object.fromEntries(Object.keys(cases[0]).map((k) => [k, (k === 'at' ? cases[0].at : sum(factors, (c) => cases[c][k])).map(six)]))),
        nodes: sum(factors, (c) => moves.flatMap((m) => m[c])).map(six),
        reactions: nodes.flatMap(({ fixed }, node) => (fixed ? [{ node, force: sum(factors, (c) => reactions[c].get(node) ?? [0, 0, 0]).map(six), moment: [0, 0, 0] }] : [])),
    });
    const results = [
        ...(light ? [] : CASES.map((name, c) => result(name, 'Case', CASES.map((_, i) => (i === c ? 1 : 0))))),
        ...combinations.map(({ name, factors }) => result(name, 'Combination', factors)),
    ];

    // Checks, roughly after AISC 360.
    for (const m of drawn) {
        const { A, Zy, d, tw, rz } = m.section;
        const slender = (m.role === 'Beam' ? 0 : Math.max(...m.cuts.slice(1).map((c, i) => c - m.cuts[i]))) / rz;
        const fe = slender ? (Math.PI ** 2 * E) / slender ** 2 : Infinity;
        const fcr = FY / fe <= 2.25 ? 0.658 ** (FY / fe) * FY : 0.877 * fe;
        for (let p = 0; p < m.pieces; p++) {
            let best = { ratio: -1 };
            for (const r of results.filter((x) => x.kind === 'Combination')) {
                const f = r.members[m.first + p];
                f.at.forEach((at, i) => {
                    const bend = Math.abs(f.my[i]) / (0.9 * FY * Zy);
                    const push = f.n[i] < 0 ? -f.n[i] / (0.9 * fcr * A) : f.n[i] / (0.9 * FY * A);
                    const options = m.role === 'Beam'
                        ? [{ name: 'Flexure about x', clause: 'F2', equation: 'F2-1', ratio: bend }, { name: 'Shear along the web', clause: 'G2.1', equation: 'G2-1', ratio: Math.abs(f.vz[i]) / (0.6 * FY * d * tw) }]
                        : bend > 0.005 ? [{ name: 'Axial force and bending', clause: 'H1.1', equation: push >= 0.2 ? 'H1-1a' : 'H1-1b', ratio: push >= 0.2 ? push + (8 / 9) * bend : push / 2 + bend }]
                            : [f.n[i] < 0 ? { name: 'Compression', clause: 'E3', equation: 'E3-1', ratio: push } : { name: 'Tension', clause: 'D2', equation: 'D2-1', ratio: push }];
                    for (const o of options) if (o.ratio > best.ratio) best = { ...o, combination: r.name, at };
                });
            }
            const { name, clause, equation, ratio, combination, at } = best;
            const skipped = m.section === SECTIONS.edge;
            members[m.first + p].check = {
                outcome: ratio > 1 ? 'Failed' : skipped ? 'NotChecked' : 'Passed', ratio: six(ratio), name, clause, equation, combination, at: six(at),
                reason: skipped ? 'Lateral-torsional buckling of a channel loaded away from its shear centre is not covered.' : '',
            };
        }
    }
    // A few without any check at all.
    for (const m of drawn.filter((x) => x.small)) {
        for (let p = 0; p < m.pieces; p++) members[m.first + p].check = { outcome: 'NotChecked', name: '', clause: '', combination: '', at: 0, reason: 'The material “Steel, painted” has no known strength.' };
    }

    const explain = (e, other) => {
        const gap = e.gap < 1e-4 ? 'The bodies touch.' : `The gap is ${metres(e.gap)}; at most ${metres(e.allowed)} is allowed.`;
        if (e.rule === 'Ground') return 'Stands on the ground: the lower end of a column with nothing below it.';
        if (e.rule === 'Loose') return `${e.runnerUp} is ${metres(e.runnerUpGap)} ahead; at most ${metres(e.allowed)} is allowed.`;
        if (e.rule === 'Splice') return `It continues as ${other}. ${gap}`;
        return e.theirs ? `The axis of ${other} reaches it here. ${gap}` : `Its axis reaches ${other}. ${gap}`;
    };
    for (const m of drawn) {
        m.ends.forEach((e, k) => {
            const other = e.other ?? (e.rule === 'Frames' ? beams.find((b) => b.at.includes(m.at.at(-1)))?.id : undefined);
            decisions.push({
                source: m.id, end: k ? 'End' : 'Start', rule: e.rule, ...(other && { joinedTo: other }), node: k ? m.at.at(-1) : m.at[0], gap: six(e.gap),
                extension: six(e.extension), offset: six(Math.abs(e.offset)), fixity: e.pinned || e.rule === 'Loose' ? 'Pinned' : 'Rigid',
                confidence: six(e.rule === 'Loose' ? Math.min(1, Math.max(0, e.runnerUpGap / e.allowed - 1)) : e.gap ? 1 - e.gap / e.allowed : 1),
                ...(e.runnerUp && { runnerUp: e.runnerUp, runnerUpGap: e.runnerUpGap }), explanation: explain(e, other),
            });
            if (e.rule === 'Loose') findings.push({ severity: 'Warning', code: 'near-miss', subject: m.id, message: `Its end is joined to nothing. ${explain(e)}` });
        });
    }
    // Some doubtful ends had another candidate.
    decisions.filter((d) => d.rule === 'Frames' && d.confidence < 0.6).forEach((d, i) => {
        if (i % 2) return;
        const node = nodes[d.node].at;
        const away = (m) => {
            const s = Math.min(m.length, Math.max(0, dot(add(node, nodes[m.at[0]].at, -1), m.x)));
            return Math.hypot(...add(node, add(nodes[m.at[0]].at, m.x, s), -1));
        };
        const near = drawn.filter((m) => m.id !== d.source && m.id !== d.joinedTo && m.role !== 'Brace').sort((a, b) => away(a) - away(b))[0];
        Object.assign(d, { runnerUp: near.id, runnerUpGap: six(d.gap + 0.08 + 0.1 * random()) });
    });
    const some = (role, n) => drawn.filter((m) => m.role === role)[n];
    findings.push(
        { severity: 'Error', code: 'no-geometry', subject: newId(), message: 'Beam “Lintel 2” is left out: it has no body that can be understood.' },
        { severity: 'Warning', code: 'section-from-mesh', subject: some('Beam', 9).id, message: 'Its section was measured from triangles, not read: W21X44 is the nearest standard shape, 1.2 mm off at most.' },
        { severity: 'Warning', code: 'overlapping-members', subject: some('Beam', 30).id, message: `It runs inside ${some('Beam', 31).id} for 0.240 m. Both were kept.` },
        { severity: 'Warning', code: 'isolated-member', subject: newId(), message: 'It is joined to no other member.' },
        ...drawn.filter((m) => m.role === 'Brace').slice(0, 6).map((m, i) => ({ severity: 'Note', code: 'brace-crosses', subject: m.id, message: `Crosses these members without being joined to them: ${some('Beam', 40 + 3 * i).id}, ${some('Beam', 41 + 3 * i).id}.` })),
        { severity: 'Note', code: 'material-assumed', message: 'No strength is given for “A992”. 345 MPa was taken from the standard of that name.' },
    );

    const field = (f) => members.map((m) => Array.from({ length: 7 }, (_, i) => f(mix(m.from, m.to, i / 6), m, i / 6)).flat().map(six));
    const middle = [(baysX * BAY_X) / 2, (baysY * BAY_Y) / 2];
    const rising = (z) => Math.sin((Math.PI * Math.max(0, z)) / (2 * H)) ** 1.15;
    const waving = (z) => Math.sin((3 * Math.PI * Math.max(0, z)) / (2 * H));
    const reach = Math.hypot(...middle);
    const modes = [
        { kind: 'Vibration', value: 1.27, extent: 'Building', share: [0, 0.79, 0], members: field(([, , z]) => [0, rising(z), 0]) },
        { kind: 'Vibration', value: 1.52, share: [0.81, 0, 0], members: field(([, , z]) => [rising(z), 0, 0]) },
        { kind: 'Vibration', value: 1.98, share: [0.004, 0.006, 0], members: field(([x, y, z]) => [(-(y - middle[1]) / reach) * rising(z), ((x - middle[0]) / reach) * rising(z), 0]) },
        { kind: 'Vibration', value: 4.11, share: [0, 0.12, 0], members: field(([, , z]) => [0, waving(z), 0]) },
        { kind: 'Buckling', value: 4.31, combination: '1.2D + 1.6L', members: field((_, m, t) => (m.role === 'Column' && m.from[2] < 1 && m.to[2] > 3.5 ? [Math.sin(Math.PI * t), 0, 0] : [0, 0, 0])) },
        { kind: 'Buckling', value: 5.02, combination: '1.2D + 1.6L', members: field(([, , z]) => [rising(z), 0.2 * rising(z), 0]) },
    ].slice(0, light ? 1 : 6);

    const round = (list) => list.map(six);
    return {
        format: 1,
        title: 'Sample office frame (made-up numbers)',
        program,
        notes: [
            'This building does not exist. Its forces, checks and joints were made up to show the viewer.',
            'Dead load 3.5 kPa on every floor, and 3 kN/m of cladding along the edges.',
            'Live load 2.9 kPa, 4.8 kPa in the plant room, 1.0 kPa on the roof. No reduction for area.',
            'Wind pressure 1.1 kPa over the whole height, along X and along Y, carried by the braced frames alone.',
            'Beams and braces are pinned at both ends. Column splices are rigid.',
            'Nothing here is a design.',
        ],
        sections: sectionKeys.map((k) => ({ name: SECTIONS[k].name, outline: SECTIONS[k].outline.map(round), holes: SECTIONS[k].holes.map((hole) => hole.map(round)) })),
        nodes: nodes.map((n) => ({ ...n, at: round(n.at) })),
        members: members.map((m) => ({ ...m, from: round(m.from), to: round(m.to), axes: m.axes.map(round) })),
        decisions,
        findings,
        loads,
        results,
        modes,
    };
}

/** Bays and storeys that give at least so many pieces. */
export function sizesFor(pieces) {
    for (let n = 1; ; n++) {
        const [baysX, baysY, storeys] = [2 + n, 1 + n, 2 + n];
        const perFloor = baysX * (baysY + 1) + 2 * baysX * baysY + 3 * (baysX + 1) * baysY + (baysX + 1) * (baysY + 1) + 4;
        if (perFloor * storeys >= pieces) return { baysX, baysY, storeys };
    }
}
