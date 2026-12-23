import assert from 'node:assert/strict';
import { test } from 'node:test';
import { corners, basisOf, fit, FLAT, type Frame, orbit, pan, type Pose, project, rayAt, refocus, screen, VIEWS, WIDE, zoom } from '../src/view/camera.ts';
import { cross, dot, length, sub, type Vec3 } from '../src/math.ts';
import { clipped } from '../src/view/overlay.ts';

const near = (a: number, b: number, tolerance = 1e-6): void => assert.ok(Math.abs(a - b) <= tolerance, `${a} is not ${b}`);
const frame: Frame = { width: 1000, height: 700, inset: { left: 100, right: 300, top: 50, bottom: 20 } };
const pose: Pose = { target: [1, 2, 3], yaw: -0.9, pitch: 0.4, span: 30, lens: WIDE };
const box = corners({ min: [-15, -10, -9], max: [15, 10, 9] });

test('the matrix for the graphics card and the sums for the labels agree', () => {
    for (const lens of [WIDE, FLAT]) {
        const view = project({ ...pose, lens }, frame, 25);
        for (const p of box) {
            const m = view.matrix;
            const [x, y, z, w] = [0, 1, 2, 3].map((r) => m[r]! * p[0] + m[4 + r]! * p[1] + m[8 + r]! * p[2] + m[12 + r]!) as [number, number, number, number];
            const s = screen(p, view)!;
            // The matrix is in 32-bit numbers, and the flat view looks from a few kilometres away.
            near(((x / w + 1) / 2) * frame.width, s.x, 0.05);
            near(((1 - y / w) / 2) * frame.height, s.y, 0.05);
            assert.ok(z / w > -1 && z / w < 1, 'outside the depth range');
        }
    }
});

test('the target is in the middle of what the panels leave free', () => {
    const s = screen(pose.target, project(pose, frame, 25))!;
    near(s.x, 100 + 600 / 2);
    near(s.y, 50 + 630 / 2);
});

test('the axes of the picture are at right angles, in the plan as well', () => {
    for (const v of Object.values(VIEWS)) {
        const { right, up, back } = basisOf(v);
        near(length(sub(cross(right, up), back)), 0);
    }
    const plan = basisOf(VIEWS.plan);
    near(dot(plan.right, [1, 0, 0]), 1);
    near(dot(plan.up, [0, 1, 0]), 1);
    const front = basisOf(VIEWS.front);
    near(dot(front.right, [1, 0, 0]), 1);
    near(dot(front.up, [0, 0, 1]), 1);
});

test('everything is in sight, and fills the free part, from every named view', () => {
    for (const { yaw, pitch, lens } of Object.values(VIEWS)) {
        const view = project(fit(box, { ...pose, yaw, pitch, lens }, frame), frame, 25);
        const places = box.map((p) => screen(p, view)!);
        const [xs, ys] = [places.map((p) => p.x), places.map((p) => p.y)];
        assert.ok(Math.min(...xs) >= 100 && Math.max(...xs) <= 700 && Math.min(...ys) >= 50 && Math.max(...ys) <= 680);
        const filled = Math.max((Math.max(...xs) - Math.min(...xs)) / 600, (Math.max(...ys) - Math.min(...ys)) / 630);
        assert.ok(filled > 0.85, `only ${filled} is used`);
    }
});

test('a single point can be looked at', () => {
    const p = fit([[4, 5, 6]], pose, frame);
    assert.ok(p.span > 0 && Number.isFinite(p.span));
    near(length(sub(p.target, [4, 5, 6])), 0);
});

test('zooming keeps what is under the pointer', () => {
    const view = project(pose, frame, 25);
    // On the plane through the target.
    const p: Vec3 = [0, 1, 2].map((i) => pose.target[i]! + 4 * view.right[i]! - 3 * view.up[i]!) as unknown as Vec3;
    const before = screen(p, view)!;
    const after = screen(p, project(zoom(pose, 0.4, before.x, before.y, view, frame, [0.1, 500]), frame, 25))!;
    near(after.x, before.x, 1e-6);
    near(after.y, before.y, 1e-6);
});

test('zooming stops at its limits', () => {
    const view = project(pose, frame, 25);
    assert.equal(zoom(pose, 1e-9, 10, 10, view, frame, [0.1, 500]).span, 0.1);
    assert.equal(zoom(pose, 1e9, 10, 10, view, frame, [0.1, 500]).span, 500);
});

test('changing the depth to turn around does not change the picture', () => {
    const other = refocus(pose, [6, -4, 1]);
    assert.notEqual(other.span, pose.span);
    const [a, b] = [project(pose, frame, 25), project(other, frame, 25)];
    for (const p of box) {
        const [s, t] = [screen(p, a)!, screen(p, b)!];
        near(s.x, t.x);
        near(s.y, t.y);
    }
});

test('a ray through a pixel meets the point that is drawn there', () => {
    for (const lens of [WIDE, FLAT]) {
        const view = project({ ...pose, lens }, frame, 25);
        for (const p of box) {
            const s = screen(p, view)!;
            const ray = rayAt(s.x, s.y, view);
            near(length(cross(sub(p, ray.from), ray.to)), 0, 1e-5);
        }
    }
});

test('turning stops at the zenith, moving follows the hand', () => {
    assert.equal(orbit(pose, 0, 10).pitch, Math.PI / 2);
    const moved = pan(pose, 50, 20, frame.height);
    const [a, b] = [screen(pose.target, project(pose, frame, 25))!, screen(pose.target, project(moved, frame, 25))!];
    near(b.x - a.x, 50);
    near(b.y - a.y, 20);
});

test('a cut outline ends where it is cut', () => {
    const square: Vec3[] = [[0, 0, 5], [4, 0, 5], [4, 4, 5], [0, 4, 5]];
    const cut = clipped(square, (p) => p[0] > 1);
    assert.equal(cut.length, 4);
    assert.ok(cut.every((p) => p[0] > 1 && p[2] === 5));
    assert.ok(Math.abs(Math.min(...cut.map((p) => p[0])) - 1) < 1e-5);
    assert.deepEqual(clipped(square, () => true), square);
    assert.deepEqual(clipped(square, () => false), []);
    assert.deepEqual(clipped([], () => true), []);
});
