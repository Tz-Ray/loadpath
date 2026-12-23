import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { YZ } from '../src/data/types.ts';
import { edges, EDGE_STRIDE, partsFor, solid, SOLID_STRIDE } from '../src/geometry/extrude.ts';
import { area, openness, profileOf, shapesOf, triangulate } from '../src/geometry/outline.ts';
import { cross, dot, sub, type Vec3 } from '../src/math.ts';
import { SECTIONS } from '../sample/sections.mjs';

const near = (a: number, b: number, tolerance = 1e-9): void => assert.ok(Math.abs(a - b) <= tolerance, `${a} is not ${b}`);
const profiles = Object.values(SECTIONS).map((s) => [s.name, profileOf(s as { outline: YZ[]; holes: YZ[][] })] as const);
const steel = (loops: YZ[][]): number => loops.reduce((sum, l) => sum + area(l), 0);

test('triangles cover the steel of every section, and no hole', () => {
    for (const [name, { loops }] of profiles) {
        const triangles = triangulate(loops);
        let sum = 0;
        for (let i = 0; i < triangles.length; i += 3) {
            const a = area(triangles.slice(i, i + 3));
            assert.ok(a > 0, `${name}: a triangle runs the wrong way`);
            sum += a;
        }
        near(sum, steel(loops), 1e-9);
    }
});

test('several holes are all left open', () => {
    const square = (y: number, z: number, r: number): YZ[] => [[y - r, z - r], [y + r, z - r], [y + r, z + r], [y - r, z + r]];
    const { loops } = profileOf({ outline: square(0, 0, 1), holes: [square(-0.5, 0.5, 0.2), square(0.5, 0.5, 0.2), square(0.5, -0.5, 0.2), square(-0.5, -0.5, 0.2)] });
    const triangles = triangulate(loops);
    near(triangles.reduce((sum, _, i) => (i % 3 ? sum : sum + area(triangles.slice(i, i + 3))), 0), 4 - 4 * 0.16);
});

test('the direction in which an outline is given does not matter, nor do repeated points', () => {
    const outline: YZ[] = [[0, 0], [2, 0], [2, 1], [0, 1]];
    for (const given of [outline, outline.toReversed(), [...outline, outline[0]!]]) {
        const { loops: [loop], size } = profileOf({ outline: given, holes: [] });
        near(area(loop!), 2);
        assert.equal(loop!.length, 4);
        assert.equal(size, 2);
    }
});

test('the many points of a fillet are thinned out, and corners stay', () => {
    // As a program writes it: 24 straight parts in each fillet of a W460X60.
    const [b, h, tf, tw, r] = [0.153, 0.455, 0.0133, 0.008, 0.0118];
    const fillet = (y: number, z: number, from: number): YZ[] => Array.from({ length: 25 }, (_, i) => {
        const angle = from - (i / 24) * (Math.PI / 2);
        return [y + r * Math.cos(angle), z + r * Math.sin(angle)];
    });
    const [y, z] = [tw / 2 + r, h / 2 - tf - r];
    const outline: YZ[] = [
        [-b / 2, -h / 2], [b / 2, -h / 2], [b / 2, -h / 2 + tf], ...fillet(y, -z, -Math.PI / 2), ...fillet(y, z, Math.PI),
        [b / 2, h / 2 - tf], [b / 2, h / 2], [-b / 2, h / 2], [-b / 2, h / 2 - tf], ...fillet(-y, z, Math.PI / 2), ...fillet(-y, -z, 0), [-b / 2, -h / 2 + tf],
    ];
    assert.equal(outline.length, 108);
    const { loops: [loop], min, max } = profileOf({ outline, holes: [] });
    assert.ok(loop!.length <= 36, `${loop!.length} points`);
    near(area(loop!) / area(outline), 1, 2e-3);
    assert.deepEqual([min, max], [[-b / 2, -h / 2], [b / 2, h / 2]]);
    for (const corner of [outline[0]!, outline[1]!, outline[2]!]) assert.ok(loop!.includes(corner));
    // A pipe stays round, and no edge is drawn along it.
    const ring = (n: number, radius: number): YZ[] => Array.from({ length: n }, (_, i) => [radius * Math.cos((2 * Math.PI * i) / n), radius * Math.sin((2 * Math.PI * i) / n)]);
    const pipe = profileOf({ outline: ring(144, 0.1), holes: [ring(144, 0.09)] });
    assert.ok(pipe.loops[0]!.length <= 72);
    near(area(pipe.loops[0]!) / area(ring(144, 0.1)), 1, 3e-3);
    const along = (p: ReturnType<typeof profileOf>): number => {
        const data = edges(p, 1);
        let count = 0;
        // Lines along the member: their two ends differ in t.
        for (let i = 0; i < data.length; i += 2 * EDGE_STRIDE) if (data[i] !== data[i + EDGE_STRIDE] && data[i + EDGE_STRIDE - 1] === 1) count++;
        return count;
    };
    assert.equal(along(pipe), 0);
    assert.equal(along(profileOf({ outline: ring(18, 0.1), holes: [] })), 0);
    assert.equal(along(profileOf({ outline, holes: [] })), 8);
});

test('a section without an outline is still drawn', () => {
    for (const outline of [[], [[0, 0], [1, 0]], [[0, 0], [1, 0], [2, 0]]] as YZ[][]) assert.ok(area(profileOf({ outline, holes: [] }).loops[0]!) > 0);
});

test('the body is closed and faces outwards: its volume is area times length', () => {
    for (const [name, profile] of profiles) {
        for (const segments of [1, 5]) {
            const { vertices, indices } = solid(profile, segments);
            const at = (i: number): Vec3 => [...vertices.subarray(i * SOLID_STRIDE, i * SOLID_STRIDE + 3)] as unknown as Vec3;
            const normal = (i: number): Vec3 => [...vertices.subarray(i * SOLID_STRIDE + 3, i * SOLID_STRIDE + 6)] as unknown as Vec3;
            let six = 0;
            for (let i = 0; i < indices.length; i += 3) {
                const [a, b, c] = [indices[i]!, indices[i + 1]!, indices[i + 2]!];
                six += dot(at(a), cross(at(b), at(c)));
                const face = cross(sub(at(b), at(a)), sub(at(c), at(a)));
                assert.ok(dot(face, normal(a)) > 0, `${name}: a face looks inwards`);
            }
            near(six / 6, steel(profile.loops), 1e-8);
        }
    }
});

test('corners get lines, curves do not', () => {
    const sharp = (profile: (typeof profiles)[number][1]): number => {
        const e = edges(profile, 1);
        let count = 0;
        for (let i = 0; i < e.length; i += 2 * EDGE_STRIDE) if (e[i] !== e[i + EDGE_STRIDE] && e[i + 7] === 1) count++;
        return count;
    };
    const of = (name: string): number => sharp(profiles.find(([n]) => n === name)![1]);
    assert.equal(of('C10X15.3'), 8);
    // An I-shape has twelve corners; the four beside the web are rounded off.
    assert.equal(of('W16X26'), 8);
    assert.equal(of('HSS6X6X1/4'), 0);
});

test('less light reaches the corner beside the web than the outside', () => {
    const { loops, size, max } = profiles.find(([n]) => n === 'W16X26')![1];
    const outside = openness([0, max[1]], [0, 1], loops, size);
    const web = openness([0.0032, 0], [1, 0], loops, size);
    const corner = openness([0.02, max[1] - 0.0088], [0, -1], loops, size);
    near(outside, 1);
    assert.ok(corner < web && web < outside, `${corner} ${web} ${outside}`);
});

test('bent members get fewer parts in a large building, and always meet the known points', () => {
    assert.deepEqual([500 * 20, 1700 * 20, 5000 * 20].map(partsFor), [12, 6, 4]);
    for (const parts of [12, 6, 4]) assert.equal(12 % parts, 0);
});

test('sections of one shape are drawn as one', () => {
    const bar = (b: number): { outline: YZ[]; holes: YZ[][] } => ({ outline: [[0, 0], [b, 0], [b, 1], [0, 1]], holes: [] });
    const { profiles, which } = shapesOf([bar(1), bar(2), bar(1), bar(2)]);
    assert.equal(profiles.length, 2);
    assert.deepEqual(which, [0, 1, 0, 1]);
    assert.equal(profiles[which[3]!]!.size, 2);
});
