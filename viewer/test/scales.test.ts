import assert from 'node:assert/strict';
import { test } from 'node:test';
import { frame } from '../sample/frame.mjs';
import { Model, statusOf } from '../src/data/model.ts';
import type { Decision, Doc } from '../src/data/types.ts';
import { fromSlider, magnification, round125, toSlider } from '../src/scale/auto.ts';
import { COLOURINGS, confidenceClass, CONFIDENCE, FAILED, LOOSE_CLASS, MOVEMENT, PARTLY, rgb, type Rgb, UNCHECKED, UTILISATION } from '../src/scale/colour.ts';
import { sideOf } from '../src/scene/layers.ts';
import { arrange } from '../src/scene/labels.ts';
import { ratio, show, significant, times } from '../src/units.ts';
import { verdict } from '../src/ui/parts.ts';
import { power } from '../src/ui/results.ts';

// How colours look to people who lack one kind of cone (Machado, Oliveira and Fernandes 2009), and how far apart two of
// them are to the eye (distance in OKLab, times 100).
const linear = (c: Rgb): number[] => c.map((v) => (v / 255 <= 0.04045 ? v / 255 / 12.92 : ((v / 255 + 0.055) / 1.055) ** 2.4));
const times3 = (m: number[][], v: number[]): number[] => m.map((row) => row.reduce((s, k, i) => s + k * v[i]!, 0));
const EYES = {
    usual: [[1, 0, 0], [0, 1, 0], [0, 0, 1]],
    protan: [[0.152286, 1.052583, -0.204868], [0.114503, 0.786281, 0.099216], [-0.003882, -0.048116, 1.051998]],
    deutan: [[0.367322, 0.860646, -0.227968], [0.280085, 0.672501, 0.047413], [-0.01182, 0.04294, 0.968881]],
};
function lab(colour: string, eye: number[][]): number[] {
    const seen = times3(eye, linear(rgb(colour))).map((v) => Math.min(1, Math.max(0, v)));
    const cones = times3([[0.4122214708, 0.5363325363, 0.0514459929], [0.2119034982, 0.6806995451, 0.1073969566], [0.0883024619, 0.2817188376, 0.6299787005]], seen);
    return times3([[0.2104542553, 0.793617785, -0.0040720468], [1.9779984951, -2.428592205, 0.4505937099], [0.0259040371, 0.7827717662, -0.808675766]], cones.map(Math.cbrt));
}
const apart = (a: string, b: string, eye: number[][]): number => {
    const [p, q] = [lab(a, eye), lab(b, eye)];
    return 100 * Math.hypot(...p.map((v, i) => v - q[i]!));
};

test('a failure cannot be taken for anything else, by any eyes', () => {
    for (const [name, eye] of Object.entries(EYES)) {
        for (const { colour } of [...UTILISATION, ...CONFIDENCE, { colour: UNCHECKED }, { colour: PARTLY }]) {
            const d = apart(FAILED, colour, eye);
            assert.ok(d > 15, `${name}: ${colour} is only ${d.toFixed(1)} from failed`);
        }
    }
});

test('neighbours on the scale can be told apart', () => {
    for (const eye of Object.values(EYES)) {
        for (const scale of [UTILISATION, CONFIDENCE]) {
            scale.slice(1).forEach(({ colour }, i) => assert.ok(apart(colour, scale[i]!.colour, eye) > 8, `${scale[i]!.colour} and ${colour}`));
        }
    }
});

test('the scale of movements runs one way from light to dark, and the other way on a dark page', () => {
    const lightness = (list: readonly string[]): number[] => list.map((c) => lab(c, EYES.usual)[0]!);
    lightness(MOVEMENT.light).reduce((a, b) => (assert.ok(b < a), b));
    lightness(MOVEMENT.dark).reduce((a, b) => (assert.ok(b > a), b));
});

const doc = frame({ baysX: 3, baysY: 2, storeys: 3 }) as unknown as Doc;

test('members fall into the right class of utilisation', () => {
    const given = [0.1, 0.25, 0.26, 0.9, 1, 1.0001, undefined];
    given.forEach((r, i) => {
        const c = { ...doc.members[i]!.check!, outcome: (r ?? 0) > 1 ? 'Failed' as const : 'Passed' as const };
        if (r === undefined) delete c.ratio;
        else c.ratio = r;
        doc.members[i]!.check = c;
    });
    doc.members[7]!.check!.outcome = 'NotChecked';
    delete doc.members[8]!.check;
    doc.members[9]!.check!.outcome = 'NotRequired';
    Object.assign(doc.members[10]!.check!, { outcome: 'NotChecked', ratio: 0.4, butForAxialForce: true });
    const model = new Model(doc);
    const { classes, of } = COLOURINGS.utilisation.make(model);
    assert.deepEqual([...of.slice(0, 11)], [0, 0, 1, 3, 4, 5, 8, 7, 7, 8, 6]);
    assert.equal(classes[5]!.colour, FAILED);
    // What was not fully checked is hatched, and nothing else is. The bands of the scale hold passed pieces only.
    assert.deepEqual(classes.flatMap((c, i) => (c.striped ? [i] : [])), [6, 7]);
    for (const eye of Object.values(EYES)) {
        for (const { colour } of [...UTILISATION, { colour: UNCHECKED }]) assert.ok(apart(PARTLY, colour, eye) > 8, colour);
    }
    const passed = doc.members.filter(({ check }) => statusOf(check) === 'passed' && check!.ratio !== undefined).length;
    assert.equal(classes.slice(0, UTILISATION.length).reduce((sum, c) => sum + c.count, 0), passed);
    assert.equal(classes.reduce((sum, c) => sum + c.count, 0), doc.members.length);
    assert.equal(verdict({ status: 'partly', ratio: 0.4 }), '0.40, open');
});

test('every colouring puts every piece in one of its classes', () => {
    const model = new Model(doc);
    for (const { make } of Object.values(COLOURINGS)) {
        const { classes, of } = make(model);
        classes.forEach((c, i) => assert.equal(c.count, of.filter((k) => k === i).length));
        assert.equal(of.length, doc.members.length);
    }
});

test('an eighth section and beyond share a class', () => {
    const many = structuredClone(doc);
    many.sections = Array.from({ length: 12 }, (_, i) => ({ ...many.sections[0]!, name: `S${i}` }));
    many.members.forEach((m, i) => (m.section = i % 12));
    const { classes } = COLOURINGS.section.make(new Model(many));
    assert.equal(classes.length, 8);
    assert.equal(classes[7]!.label, '5 others');
});

test('confidence of a joint, and an end that is joined to nothing', () => {
    const d = (confidence: number, rule = 'Frames'): Decision => ({ confidence, rule }) as Decision;
    assert.deepEqual([1, 0.9, 0.89, 0.5, 0.3, 0.1, 0].map((c) => confidenceClass(d(c))), [0, 0, 1, 2, 3, 4, 4]);
    assert.equal(confidenceClass(d(1, 'Loose')), LOOSE_CLASS);
});

test('moments are drawn on the side in tension', () => {
    const axes = [[1, 0, 0], [0, 1, 0], [0, 0, 1]] as const;
    // Positive My stretches the +z side, positive Mz the -y side. Gravity gives negative My: below the beam.
    assert.deepEqual(sideOf('my', axes), [0, 0, 1]);
    assert.deepEqual(sideOf('mz', axes).map((v) => v + 0), [0, -1, 0]);
});

test('magnifications are round and never shrink', () => {
    assert.deepEqual([0.3, 1, 1.9, 2, 4.99, 5, 99, 100, 740].map(round125), [0.2, 1, 1, 2, 2, 5, 50, 100, 500]);
    assert.equal(magnification(0.02, 40), 50);
    assert.equal(magnification(3, 40), 1);
    assert.equal(magnification(0, 40), 1);
    assert.ok(Math.abs(fromSlider(toSlider(37, 1, 1000), 1, 1000) - 37) < 1e-9);
});

test('numbers as engineers write them', () => {
    assert.equal(show(-123_456, 'force'), '−123\u00a0kN');
    assert.equal(show(-12_505_600, 'force'), '−12,506\u00a0kN');
    assert.equal(show(12_345, 'moment'), '12.3\u00a0kN·m');
    assert.equal(show(0.0234, 'movement'), '23.4\u00a0mm');
    assert.equal(show(1e-9, 'movement'), '0\u00a0mm');
    assert.equal(show(0.4, 'force', 1e6), '0\u00a0kN');
    assert.equal(show(7.5, 'length'), '7.50\u00a0m');
    assert.equal(significant(0.012345), '0.0123');
    assert.equal(significant(-1234), '−1234');
    assert.deepEqual([10, 200, 1.5, 2000].map(times), ['10', '200', '1.5', '2,000']);
    assert.equal(power(1.2e-11), '1 × 10⁻¹¹');
    // Two decimals must not hide a failure, or invent one.
    assert.deepEqual([0.834, 1, 1.004, 0.9996, 1.0000001].map(ratio), ['0.83', '1.00', '1.004', '0.9996', '1.000000']);
});

test('labels do not cover each other, and the first has the choice', () => {
    const bounds = { x: 0, y: 0, width: 200, height: 100 };
    const boxes = Array.from({ length: 9 }, () => ({ x: 100, y: 50, width: 60, height: 16 }));
    const places = arrange(boxes, bounds, 20);
    // Above and below the point. Beside it there is no room left between those two.
    assert.deepEqual(places.filter(Boolean), [{ x: 70, y: 29, width: 60, height: 16 }, { x: 70, y: 55, width: 60, height: 16 }]);
    assert.equal(arrange(boxes, bounds, 1).filter(Boolean).length, 1);
    // In a low picture only the sides are free.
    assert.deepEqual(arrange(boxes.map((b) => ({ ...b, y: 15 })), { ...bounds, height: 30 }, 20).filter(Boolean),
        [{ x: 105, y: 7, width: 60, height: 16 }, { x: 35, y: 7, width: 60, height: 16 }]);
    const crowd = Array.from({ length: 60 }, (_, i) => ({ x: (i * 37) % 200, y: (i * 23) % 100, width: 40, height: 12 }));
    const set = arrange(crowd, bounds, 99).filter((p) => p !== null);
    assert.ok(set.length > 5);
    set.forEach((a, i) => set.slice(i + 1).forEach((b) =>
        assert.ok(a.x + a.width <= b.x || b.x + b.width <= a.x || a.y + a.height <= b.y || b.y + b.height <= a.y)));
    assert.deepEqual(arrange([{ x: 500, y: 50, width: 60, height: 16 }], bounds, 5), [null]);
});
