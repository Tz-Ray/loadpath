import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { YZ } from '../src/data/types.ts';
import { profileOf } from '../src/geometry/outline.ts';
import type { Vec3 } from '../src/math.ts';
import { approach, inside, pick, type PickOptions, type Target } from '../src/scene/pick.ts';
import { SECTIONS } from '../sample/sections.mjs';

type Given = { outline: YZ[]; holes: YZ[][] };
const beam = profileOf(SECTIONS.beam as Given);
const tube = profileOf(SECTIONS.brace as Given);
const X: Vec3 = [1, 0, 0], Y: Vec3 = [0, 1, 0], Z: Vec3 = [0, 0, 1];
/** Along X, from 0 to 6. */
const lying = (y: number, z: number, profile = beam): Target => ({ from: [0, y, z], axes: [X, Y, Z], range: [0, 6], profile });
const all: PickOptions = { pixel: 0.001, slack: 0, shown: () => true };
/** From the front, looking along +Y. */
const look = (x: number, z: number): { from: Vec3; to: Vec3 } => ({ from: [x, -10, z], to: Y });

test('the nearer of two members is found, with the place where it is met', () => {
    const hit = pick(look(3, 0), [lying(4, 0), lying(0, 0)], all)!;
    assert.equal(hit.index, 1);
    // The web is 6.4 mm thick.
    assert.ok(Math.abs(hit.distance - (10 - 0.0032)) < 1e-9);
    assert.ok(Math.abs(hit.point[0] - 3) < 1e-9);
});

test('between the flanges one looks past a member that is seen from its end', () => {
    // Along the axis of the first, beside its web and between its flanges.
    const ray = { from: [-5, 0.05, 0] as Vec3, to: X };
    const post: Target = { from: [8, 0.05, -2], axes: [Z, X, Y], range: [0, 4], profile: tube };
    assert.equal(pick(ray, [lying(0, 0), post], all)!.index, 1);
    assert.equal(pick({ from: [-5, 0, 0], to: X }, [lying(0, 0), post], all)!.index, 0);
});

test('a tube is hollow', () => {
    assert.equal(pick({ from: [-5, 0.03, 0.02], to: X }, [lying(0, 0, tube)], all), null);
    // Looking right along the axis one means the tube, unless something solid can be seen through it.
    const behind: Target = { from: [8, 0, -2], axes: [Z, X, Y], range: [0, 4], profile: beam };
    assert.equal(pick({ from: [-5, 0, 0], to: X }, [lying(0, 0, tube)], all)!.index, 0);
    assert.equal(pick({ from: [-5, 0, 0], to: X }, [lying(0, 0, tube), behind], all)!.index, 1);
    assert.ok(pick({ from: [-5, 0.074, 0], to: X }, [lying(0, 0, tube)], all));
    assert.equal(inside([0, 0], tube.loops), false);
    assert.equal(inside([0.074, 0], tube.loops), true);
});

test('it ends where its drawn body ends', () => {
    const short: Target = { ...lying(0, 0), range: [0.2, 5.8] };
    assert.equal(pick(look(5.9, 0), [short], all), null);
    assert.ok(pick(look(5.7, 0), [short], all));
});

test('a near miss counts, but only of so many pixels, and never before a hit', () => {
    const above = beam.max[1] + 0.03;
    assert.equal(pick(look(3, above), [lying(0, 0)], { ...all, slack: 5 }), null);
    // At a distance of 10 a pixel is 10 mm wide, and the axis is 229 mm away.
    assert.equal(pick(look(3, above), [lying(0, 0)], { ...all, slack: 25 })!.index, 0);
    assert.equal(pick(look(3, above), [lying(0, 0), lying(3, above)], { ...all, slack: 25 })!.index, 1);
});

test('hidden and cut away members are not found', () => {
    const two = [lying(0, 0), lying(4, 0)];
    assert.equal(pick(look(3, 0), two, { ...all, shown: (i) => i !== 0 })!.index, 1);
    assert.equal(pick(look(3, 0), two, { ...all, kept: (p) => p[1] > 1 })!.index, 1);
});

test('a bent member is found where it is drawn', () => {
    const bent: Vec3[] = [[0, 0, 0], [3, 0, -1], [6, 0, 0]];
    const sagging: Target = { ...lying(0, 0), bent };
    assert.equal(pick(look(3, 0), [sagging], all), null);
    assert.equal(pick(look(3, -1), [sagging], all)!.index, 0);
});

test('the closest approach to a line stays between its ends', () => {
    const { distance, apart } = approach({ from: [0, 0, 5], to: [0, 0, -1] }, [3, -1, 0], [3, 1, 0]);
    assert.ok(Math.abs(distance - 5) < 1e-12 && Math.abs(apart - 3) < 1e-12);
    assert.ok(Math.abs(approach({ from: [0, 5, 5], to: [0, 0, -1] }, [0, -1, 0], [0, 1, 0]).apart - 4) < 1e-12);
    assert.ok(Math.abs(approach({ from: [0, 0, 5], to: [0, 0, -1] }, [0, 1, 0], [0, 1, 0]).apart - 1) < 1e-12);
});

test('five thousand members are looked through quickly', () => {
    const many = Array.from({ length: 5000 }, (_, i) => lying((i % 70) * 0.5, Math.floor(i / 70) * 0.6));
    const start = performance.now();
    for (let i = 0; i < 20; i++) pick(look(3, i), many, { ...all, slack: 7 });
    const each = (performance.now() - start) / 20;
    // A couple of milliseconds on an idle machine. The limit only catches a mistake of another order.
    assert.ok(each < 250, `${each} ms`);
});
