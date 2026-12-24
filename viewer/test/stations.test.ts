import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { Member } from '../src/data/types.ts';
import { curveAt, finely, moveAt, peaks, stretches, valueAt } from '../src/scene/stations.ts';
import { curves, sag, whole } from '../src/ui/detail.ts';
import { lay } from '../src/ui/plot.ts';

const near = (a: number, b: number, tolerance = 1e-9): void => assert.ok(Math.abs(a - b) <= tolerance, `${a} is not ${b}`);

/** A simple beam of 8 m under 10 kN/m, as the engine gives it: bending is below zero where the underside is stretched. */
const at = [0, 1, 2.5, 4, 5.5, 7, 8];
const my = at.map((x) => -10e3 * x * (8 - x) / 2);
const vz = at.map((x) => 10e3 * x - 40e3);

test('values between stations', () => {
    assert.equal(valueAt(at, vz, 2), -20e3);
    assert.equal(valueAt(at, vz, -1), -40e3);
    assert.equal(valueAt(at, vz, 99), 40e3);
    assert.equal(valueAt([0], [7], 3), 7);
    // Where a value jumps there are two stations at one place. Beyond it the second counts.
    assert.equal(valueAt([0, 2, 2, 4], [1, 1, 5, 5], 2), 5);
    assert.equal(valueAt([0, 2, 2, 4], [1, 1, 5, 5], 1.999), 1);
    assert.deepEqual(moveAt([0, 2], [0, 0, 0, 2, 4, 6], 1), [1, 2, 3]);
});

test('the curve of a moved member goes through its stations and has no corners', () => {
    const f = (x: number): number => 3 + 2 * x - 0.7 * x * x;
    const move = at.flatMap((x) => [f(x), 0, x]);
    for (let x = 0; x <= 8; x += 0.13) {
        const p = curveAt(at, move, x);
        near(p[0], f(x));
        near(p[1], 0);
        near(p[2], x);
    }
    const kink = [0, 0, 0, 0, 0, 1, 0, 0, 0];
    const slope = (x: number): number => (curveAt([0, 1, 2], kink, x + 1e-6)[2] - curveAt([0, 1, 2], kink, x - 1e-6)[2]) / 2e-6;
    near(slope(0.999), slope(1.001), 0.02);
});

test('between few stations the curve is filled in, and the stations stay as they are', () => {
    // The program leaves out what lies nearly on a line, so a beam may come with three stations.
    const sagging = (x: number): number => -x * (8 - x);
    const few = [0, 4, 8];
    const fine = finely(few, few.flatMap((x) => [0, 0, sagging(x)]));
    assert.equal(fine.at.length, 9);
    assert.equal(fine.move.length, 27);
    fine.at.forEach((x, i) => near(fine.move[3 * i + 2]!, sagging(x)));
    // A jump: two stations at one place.
    const jump = finely([0, 2, 2, 4], [0, 0, 0, 0, 0, 1, 0, 0, 5, 0, 0, 5]);
    assert.equal(jump.at.length, 10);
    assert.deepEqual([jump.move[3 * 4 + 2], jump.move[3 * 5 + 2]], [1, 5]);
    assert.deepEqual(finely([0], [1, 2, 3]), { at: [0], move: [1, 2, 3] });
});

test('peaks are labelled once on each side of zero, and trifles not at all', () => {
    assert.deepEqual(peaks(at, my), [{ x: 4, value: -80e3 }]);
    assert.deepEqual(peaks(at, vz), [{ x: 8, value: 40e3 }, { x: 0, value: -40e3 }]);
    assert.deepEqual(peaks([0, 1, 2], [5, 5, 5]), [{ x: 0, value: 5 }]);
    assert.deepEqual(peaks([0, 1], [0, 0]), []);
    assert.deepEqual(peaks([0, 1], [100, -1]), [{ x: 0, value: 100 }]);
    assert.deepEqual(peaks([], []), []);
});

test('a diagram is cut where it changes sides', () => {
    assert.deepEqual(stretches([0, 4], [-10, 30]), [{ from: 0, to: 1, a: -10, b: 0 }, { from: 1, to: 4, a: 0, b: 30 }]);
    assert.deepEqual(stretches([0, 1, 2], [0, 0, 3]), [{ from: 1, to: 2, a: 0, b: 3 }]);
});

test('bending of a loaded beam is drawn below its axis, where it is stretched', () => {
    const size = { width: 300, height: 80 };
    const { y, zero, labels, areas } = lay({ at, values: my, format: String }, size);
    assert.ok(y(-80e3) > zero, 'below is further down the page');
    assert.ok(areas.every((a) => !a.positive));
    assert.equal(labels.length, 1);
    near(labels[0]!.px, 150);
    assert.ok(labels[0]!.y <= size.height && labels[0]!.y > labels[0]!.py);
});

test('numbers at the ends stay inside the drawing', () => {
    const { labels } = lay({ at, values: vz, format: String }, { width: 300, height: 80 });
    assert.deepEqual(labels.map((l) => l.anchor), ['end', 'start']);
    assert.ok(labels.every((l) => l.x >= 0 && l.x <= 300 && l.y > 5 && l.y <= 80));
});

test('a diagram of zeros is a line in the middle', () => {
    const { zero, areas, labels } = lay({ at: [0, 5], values: [0, 0], format: String }, { width: 300, height: 80 });
    assert.deepEqual([zero, areas.length, labels.length], [40, 0, 0]);
});

test('a force that is written as 0 is drawn as none', () => {
    const flat = (v: number): number[] => at.map(() => v);
    const none = flat(0);
    const beam = (n: number) => ({ at, move: at.flatMap(() => [0, 0, 0]), n: flat(n), vy: none, vz, t: none, my, mz: none });
    const drawn = (n: number): readonly number[] => curves({ model: { piece: () => ({ axes: [[1, 0, 0], [0, 1, 0], [0, 0, 1]] }) as unknown as Member } },
        { pieces: [0], offsets: [0] }, { members: [beam(n)] }).find((c) => c.title === 'N')!.values;
    // Rounding beside a shear of 40 kN.
    assert.deepEqual(drawn(0.5), none);
    assert.deepEqual(drawn(-4.9), none);
    assert.deepEqual(drawn(6), flat(6));
});

test('pieces are put end to end, and deflection is measured between the ends', () => {
    const piece = (from: number, to: number): { at: number[]; move: number[] } & Record<'n' | 'vy' | 'vz' | 't' | 'my' | 'mz', number[]> => {
        const s = [from, (from + to) / 2, to];
        const zero = [0, 0, 0];
        // The whole beam sinks by 5 mm at one end and 9 mm at the other, and sags 10 mm more in the middle.
        return { at: s.map((x) => x - from), move: s.flatMap((x) => [0, 0, -(0.005 + 0.0005 * x + 0.01 * (1 - ((x - 4) / 4) ** 2))]), n: zero, vy: zero, vz: zero, t: zero, my: zero, mz: zero };
    };
    const all = whole({ pieces: [1, 0], offsets: [0, 3] }, { members: [piece(3, 8), piece(0, 3)] })!;
    assert.deepEqual(all.at, [0, 1.5, 3, 3, 5.5, 8]);
    const down = sag(all, [0, 0, 1]);
    near(down[0]!, 0);
    near(down.at(-1)!, 0);
    near(down[2]!, -0.01 * (1 - 1 / 16));
    assert.equal(whole({ pieces: [0], offsets: [0] }, { members: [null] }), null);
});
