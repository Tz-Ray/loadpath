// The picture: camera, drawing loop, and what is under the pointer. It draws only when something has changed.
import type { Height, Model } from '../data/model.ts';
import type { Mode, Result } from '../data/types.ts';
import { shapesOf } from '../geometry/outline.ts';
import { add, along, clamp, cross, dot, normalize, scale, type Vec3 } from '../math.ts';
import { NO_CUT, Renderer, type Shot } from '../render/renderer.ts';
import { LIT, SAMPLES } from '../render/shaders.ts';
import {
    between, corners, fit, type Frame, orbit, pan, type Pose, project, type Projection, radiusOf, rayAt, refocus, screen, type ViewName, VIEWS, zoom,
} from '../view/camera.ts';
import { steer } from '../view/controls.ts';
import { Overlay } from '../view/overlay.ts';
import type { Label } from './labels.ts';
import { LIGHT, type Palette } from './look.ts';
import { type Hit, pick, type Target } from './pick.ts';
import { curveAt } from './stations.ts';

export type Bend = { kind: 'result'; result: Result } | { kind: 'mode'; mode: Mode } | null;

/** Below this many pictures in a second the finer things are left out while the picture moves. */
const SLOW = 1000 / 24;
const VERY_SLOW = 1000 / 12;

export class Picture {
    readonly model: Model;
    /** Null where the browser cannot draw in three dimensions. The rest of the page still works. */
    readonly renderer: Renderer | null;
    look: Palette = LIGHT;
    pose: Pose;
    frame: Frame = { width: 800, height: 600, inset: { left: 0, right: 0, top: 0, bottom: 0 } };
    labels: Label[] = [];
    mostLabels = 40;
    /** Times the true movement at the height of a swing. */
    bend = 0;
    largest = 0;
    outline = false;
    grow = 0;
    cut: Shot['cut'] = NO_CUT;
    probe: (() => Vec3 | null) | null = null;
    shown: (piece: number) => boolean = () => true;
    /** Marks that can be clicked, before the members. */
    marks: { decision: number; at: Vec3 }[] = [];
    calm = false;
    /** Heights that are marked beside the building. */
    heights: readonly Height[] = [];
    /** Length of the reactions that are drawn under the lowest supports. */
    below = 0;
    shadow = true;
    /** Draw the edges of the members more lightly. */
    quiet = false;
    drawn = 0;

    onClick: (hit: { piece: number | null; mark: number | null }, twice: boolean) => void = () => {};
    onHover: (hit: { piece: number | null; mark: number | null }, at: { x: number; y: number } | null) => void = () => {};
    onKey: (name: string) => boolean = () => false;

    private readonly canvas: HTMLCanvasElement;
    private readonly overlay: Overlay;
    private readonly targets: Target[];
    private readonly radius: number;
    /** Axes of the bent members, worked out when something is first pointed at. */
    private bent: Vec3[][] | null = null;
    /** Where in its swing the picture was last drawn: 1 at rest. */
    private phase = 1;
    private bending: Bend = null;
    private states: Uint8Array;
    private lit: number | null = null;
    private flight: { from: Pose; to: Pose; start: number; time: number } | null = null;
    private swing: { start: number } | null = null;
    private view: Projection;
    private asked = 0;
    private last = 0;
    private pace = 0;
    private moving = false;
    private settle: ReturnType<typeof setTimeout> | undefined;
    private pointer: { x: number; y: number } | null = null;

    constructor(canvas: HTMLCanvasElement, overlay: HTMLCanvasElement, model: Model) {
        [this.canvas, this.model] = [canvas, model];
        const { doc } = model;
        this.radius = radiusOf(model.box) * 1.05 + 2;
        const { profiles, which } = shapesOf(doc.sections);
        const range = (i: number): [number, number] => [model.drawn[2 * i]!, model.drawn[2 * i + 1]!];
        this.targets = doc.members.map((m, i) => ({ from: model.local(m.from), axes: m.axes, range: range(i), profile: profiles[which[m.section]!]! }));
        const bodies = doc.members.map((m, i) => ({
            shape: which[m.section]!, from: model.local(m.from), x: m.axes[0], y: m.axes[1], length: Math.max(model.lengths[i]!, 1e-6), range: range(i),
        }));
        try {
            this.renderer = new Renderer(canvas, profiles, bodies, model.ground, this.radius);
            this.renderer.onRestored = () => this.invalidate();
        } catch (e) {
            console.warn(e);
            this.renderer = null;
        }
        this.states = new Uint8Array(Math.max(4, 4 * doc.members.length));
        this.overlay = new Overlay(overlay, model);
        const { yaw, pitch, lens } = VIEWS.iso;
        this.pose = { target: [0, 0, 0], yaw, pitch, lens, span: model.size };
        this.view = project(this.pose, this.frame, this.radius);
        steer(canvas, {
            grab: (x, y) => this.grab(x, y),
            orbit: (dx, dy) => this.steer(orbit(this.pose, dx, dy)),
            pan: (dx, dy) => this.steer(pan(this.pose, dx, dy, this.frame.height)),
            zoom: (factor, x, y) => {
                this.project();
                this.steer(zoom(this.pose, factor, x, y, this.view, this.frame, [0.15, 8 * model.size]));
            },
            hover: (at) => {
                this.pointer = at;
                this.invalidate();
            },
            click: (x, y, twice) => this.onClick(this.under(x, y), twice),
            key: (name) => this.onKey(name),
        });
    }

    resize(width: number, height: number, inset: Frame['inset']): void {
        this.frame = { width: Math.max(1, width), height: Math.max(1, height), inset };
        this.invalidate();
    }

    /** Colour and flags for each member. */
    setStates(states: Uint8Array): void {
        this.states = states;
        this.light();
    }

    setBend(bending: Bend): void {
        this.bending = bending;
        const count = this.model.doc.members.length;
        const rows = Math.ceil((count * SAMPLES) / 1024);
        const table = new Float32Array(4 * 1024 * Math.max(1, rows));
        for (let i = 0; bending && i < count; i++) {
            const length = this.model.lengths[i]!;
            for (let k = 0; k < SAMPLES; k++) table.set(this.moveOf(i, (length * k) / (SAMPLES - 1)), 4 * (i * SAMPLES + k));
        }
        this.renderer?.setMoves(table);
        this.bent = null;
        this.invalidate();
    }

    /** Movement of a point of a piece, `s` metres from its start, at true scale. */
    moveOf(piece: number, s: number): Vec3 {
        if (this.bending?.kind === 'result') {
            const m = this.bending.result.members[piece];
            return m ? curveAt(m.at, m.move, s) : [0, 0, 0];
        }
        if (this.bending?.kind === 'mode') {
            const move = this.bending.mode.members[piece]!;
            const last = move.length / 3 - 1;
            const at = Array.from({ length: last + 1 }, (_, i) => (this.model.lengths[piece]! * i) / Math.max(1, last));
            return curveAt(at, move, s);
        }
        return [0, 0, 0];
    }

    /** Swings back and forth between the shape and its mirror image. */
    setSwing(on: boolean): void {
        if (on === !!this.swing) return;
        this.swing = on ? { start: performance.now() } : null;
        this.invalidate();
    }

    invalidate(): void {
        this.asked ||= requestAnimationFrame((now) => this.tick(now));
    }

    /** Turns to a named view and shows the whole of what is shown. */
    turn(name: ViewName): void {
        const { yaw, pitch, lens } = VIEWS[name];
        this.fly(this.whole({ ...this.pose, yaw, pitch, lens }));
    }

    fit(): void {
        this.fly(this.whole(this.pose));
    }

    /** Shows a member with enough around it to see where it is. */
    showPieces(pieces: readonly number[]): void {
        const points = pieces.flatMap((i) => [this.targets[i]!.from, this.model.point(i, this.model.lengths[i]!)]);
        this.fly(fit(points, this.steeper(), this.frame, 2.4));
    }

    /** Looks at a joint from the side of its member, from close by. */
    showJoint(points: readonly Vec3[], axis: Vec3, size: number): void {
        const upright = Math.abs(axis[2]) > 0.8;
        let side = upright ? normalize([this.view.back[0], this.view.back[1], 0]) : normalize(cross(axis, [0, 0, 1]));
        // Of the two sides, the one that is nearer to where the reader stands now.
        if (dot(side, this.view.back) < 0) side = scale(side, -1);
        const from = normalize(add(add(side, scale(axis, upright ? 0 : 0.35)), [0, 0, 0.42]));
        const around = points.flatMap((p) => corners({ min: along(p, [1, 1, 1], -size), max: along(p, [1, 1, 1], size) }));
        const pose = { ...this.pose, yaw: Math.atan2(from[1], from[0]), pitch: Math.asin(from[2]), lens: VIEWS.iso.lens };
        this.fly(fit(around, pose, this.frame, 1.15));
    }

    fly(to: Pose): void {
        if (this.calm) this.pose = to;
        else this.flight = { from: this.pose, to, start: performance.now(), time: 420 };
        this.invalidate();
    }

    /** Where a member's middle is on the page, for tests and tips. */
    placeOf(piece: number): { x: number; y: number } | null {
        const [a, b] = this.targets[piece]!.range;
        return screen(this.model.point(piece, (a + b) / 2), this.view);
    }

    /** How far the eye looks from the high end of an axis: below zero if it looks from the low end. */
    towards(axis: 0 | 1 | 2): number {
        return this.view.back[axis];
    }

    get busy(): boolean {
        return this.asked !== 0 || this.flight !== null || this.moving;
    }

    under(x: number, y: number): { piece: number | null; mark: number | null } {
        const view = this.view;
        let [mark, best] = [null as number | null, 14];
        for (const m of this.marks) {
            const p = screen(m.at, view);
            const away = p ? Math.hypot(p.x - x, p.y - y) : Infinity;
            // Of marks that lie on each other, the one that is drawn last and so on top.
            if (away <= best) [mark, best] = [m.decision, away];
        }
        return { mark, piece: mark === null ? (this.pick(x, y)?.index ?? null) : null };
    }

    private pick(x: number, y: number): Hit | null {
        const bent = this.bend !== 0 && this.bending;
        if (bent && (!this.bent || this.swing)) {
            this.bent = this.targets.map((_, i) => {
                const length = this.model.lengths[i]!;
                return Array.from({ length: SAMPLES }, (__, k) => {
                    const s = (length * k) / (SAMPLES - 1);
                    return along(this.model.point(i, s), this.moveOf(i, s), this.bend * this.phase);
                });
            });
        }
        const targets = bent ? this.targets.map((t, i) => ({ ...t, bent: this.bent![i]! })) : this.targets;
        const isCut = this.cut !== NO_CUT;
        return pick(rayAt(x, y, this.view), targets, {
            pixel: 1 / this.view.focal, slack: 7, shown: this.shown, ...(isCut && { kept: (p: Vec3) => this.kept(p) }),
        });
    }

    /** Forget where the bent members were: the magnification has changed. */
    unbend(): void {
        this.bent = null;
    }

    private kept = (p: Vec3): boolean => p[0] * this.cut[0] + p[1] * this.cut[1] + p[2] * this.cut[2] <= this.cut[3];

    private extent(): Vec3[] {
        const points = this.targets.flatMap(({ from, axes, range }, i) =>
            this.shown(i) ? [along(from, axes[0], range[0]), along(from, axes[0], range[1])] : []);
        const kept = points.filter(this.kept);
        if (this.below) kept.push(...kept.filter((p) => p[2] < this.model.ground + 0.6).map((p) => along(p, [0, 0, -1], this.below)));
        return kept.length ? kept : points.length ? points : corners(this.model.box);
    }

    /** All that is shown, with room at its left for the heights. */
    private whole(pose: Pose): Pose {
        const { inset, width, height } = this.frame;
        const margin = width - inset.left - inset.right > 500 ? this.overlay.marginFor(this.heights) : 0;
        const points = this.extent();
        const to = fit(points, pose, { ...this.frame, inset: { ...inset, left: inset.left + margin } });
        // It stays in the middle as long as the heights fit beside it, and makes way only as far as it must.
        const view = project(to, this.frame, this.radius);
        const left = points.reduce((least, p) => Math.min(least, screen(p, view)?.x ?? Infinity), Infinity);
        return pan(to, clamp(inset.left + margin - left, 0, margin / 2), 0, height);
    }

    /** From a flat view a single member is best seen as it is; from a slanted one, not from below. */
    private steeper(): Pose {
        return { ...this.pose, pitch: this.pose.pitch < -0.05 ? VIEWS.iso.pitch : this.pose.pitch };
    }

    private grab(x: number, y: number): void {
        this.flight = null;
        this.project();
        // Around the whole building while it is in sight, and around what is under the pointer from close by.
        const near = this.pose.span < 0.6 * this.model.size;
        const point: Vec3 | undefined = near ? this.pick(x, y)?.point : [0, 0, 0];
        if (point) this.pose = refocus(this.pose, point);
    }

    private steer(pose: Pose): void {
        this.flight = null;
        this.pose = pose;
        this.move();
    }

    /** While the picture moves it may be rougher. A moment later it is drawn once more as it should be. */
    private move(): void {
        this.moving = true;
        clearTimeout(this.settle);
        this.settle = setTimeout(() => {
            this.moving = false;
            this.last = 0;
            this.invalidate();
        }, 160);
        this.invalidate();
    }

    private project(): void {
        this.view = project(this.pose, this.frame, this.radius);
    }

    private light(): void {
        if (this.lit === null || !this.renderer) this.renderer?.setStates(this.states);
        else {
            const states = this.states.slice();
            states[4 * this.lit + 3]! |= LIT;
            this.renderer.setStates(states);
        }
        this.invalidate();
    }

    private point(): void {
        const at = this.pointer;
        const hit = at ? this.under(at.x, at.y) : { piece: null, mark: null };
        if (hit.piece !== this.lit) {
            this.lit = hit.piece;
            this.light();
        }
        this.canvas.style.cursor = hit.piece !== null || hit.mark !== null ? 'pointer' : '';
        this.onHover(hit, at);
    }

    private tick(now: number): void {
        this.asked = 0;
        const { flight } = this;
        if (flight) {
            const t = clamp((now - flight.start) / flight.time, 0, 1);
            this.pose = between(flight.from, flight.to, t * t * (3 - 2 * t));
            if (t >= 1) this.flight = null;
            this.move();
        }
        this.project();
        if (!this.moving && !this.swing) this.point();
        // Pictures that follow each other tell how fast this machine is.
        const rushed = this.moving || this.swing !== null;
        if (rushed && this.last) this.pace = 0.8 * this.pace + 0.2 * Math.min(500, now - this.last);
        this.last = rushed ? now : 0;
        const draft = rushed && this.pace > SLOW;
        this.phase = this.swing ? Math.sin(((now - this.swing.start) / 1000) * 2 * Math.PI * 0.45) : 1;
        this.paint(draft);
        if (this.swing || this.flight) this.invalidate();
    }

    private paint(draft: boolean): void {
        const { width, height } = this.frame;
        const sharp = Math.min(window.devicePixelRatio || 1, 2);
        const pixels = draft && this.pace > VERY_SLOW ? sharp * 0.6 : sharp;
        const bend = this.bend * this.phase;
        const look = { ...this.look, edge: this.look.edge * (this.quiet ? 0.6 : 1), shade: this.shadow ? this.look.shade : 0 };
        this.renderer?.resize(width, height, pixels);
        this.renderer?.draw({
            view: this.view, look, bend, largest: this.largest, outline: this.outline, cut: this.cut, grow: this.grow, draft,
        }, pixels);
        this.overlay.draw({
            view: this.view, frame: this.frame, look: this.look, labels: this.labels, most: this.mostLabels, grow: this.grow, bend,
            kept: this.kept, heights: this.heights, probe: this.probe?.() ?? null,
        }, sharp);
        this.drawn++;
    }
}
