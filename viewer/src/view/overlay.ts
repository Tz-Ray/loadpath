// Text over the picture, on a flat canvas: numbers at the members, levels beside the building, the axes in the corner.
import type { Height, Model } from '../data/model.ts';
import { add, along, scale, type Vec3 } from '../math.ts';
import type { Rgb } from '../scale/colour.ts';
import { arrange, type Label, type Rect } from '../scene/labels.ts';
import type { Palette } from '../scene/look.ts';
import { fixed } from '../units.ts';
import { type Frame, type Projection, screen } from './camera.ts';

const FONT = '"Segoe UI", system-ui, -apple-system, Roboto, "Helvetica Neue", sans-serif';
/** Not of the storeys: the data does not say where those are. */
const HEADING = 'Axis heights, m';

/** The corners of an outline that are kept, and the points where a cut goes through its sides. */
export function clipped(corners: readonly Vec3[], kept: (p: Vec3) => boolean): Vec3[] {
    return corners.flatMap((a, i) => {
        const b = corners[(i + 1) % corners.length]!;
        const [first, second] = [kept(a), kept(b)];
        if (first === second) return first ? [a] : [];
        // Halving finds the place without knowing what cuts.
        let [inside, outside] = first ? [a, b] : [b, a];
        for (let k = 0; k < 24; k++) {
            const middle = scale(add(inside, outside), 0.5);
            if (kept(middle)) inside = middle;
            else outside = middle;
        }
        return first ? [a, inside] : [inside];
    });
}

const css = ([r, g, b]: Rgb): string => `rgb(${r} ${g} ${b})`;

export interface Drawn {
    view: Projection;
    frame: Frame;
    look: Palette;
    labels: readonly Label[];
    /** The most labels to show at once. */
    most: number;
    grow: number;
    bend: number;
    kept: (p: Vec3) => boolean;
    heights: readonly Height[];
    /** A point to ring: where the reader points in a diagram. */
    probe: Vec3 | null;
}

export class Overlay {
    private readonly canvas: HTMLCanvasElement;
    private readonly pen: CanvasRenderingContext2D;
    private readonly model: Model;

    constructor(canvas: HTMLCanvasElement, model: Model) {
        [this.canvas, this.pen, this.model] = [canvas, canvas.getContext('2d')!, model];
    }

    draw(d: Drawn, pixels: number): void {
        const { pen, canvas } = this;
        const { width, height } = d.frame;
        const [w, h] = [Math.round(width * pixels), Math.round(height * pixels)];
        if (canvas.width !== w || canvas.height !== h) [canvas.width, canvas.height] = [w, h];
        pen.setTransform(pixels, 0, 0, pixels, 0, 0);
        pen.clearRect(0, 0, width, height);
        pen.textBaseline = 'middle';
        pen.lineJoin = 'round';
        this.marks(d);
        this.labels(d);
        this.axes(d);
        const probe = d.probe && screen(d.probe, d.view);
        if (probe) {
            pen.beginPath();
            pen.arc(probe.x, probe.y, 6, 0, 2 * Math.PI);
            [pen.lineWidth, pen.strokeStyle, pen.fillStyle] = [2, css(d.look.ink), css(d.look.paper)];
            pen.fill();
            pen.stroke();
        }
    }

    private heightText({ level }: Height): string {
        const height = level + this.model.centre[2];
        return `${height >= 0 ? '+' : ''}${fixed(height, 2)}`;
    }

    /** Width that the marks of the heights need beside the building. */
    marginFor(heights: readonly Height[]): number {
        this.pen.font = `400 12px ${FONT}`;
        return Math.max(0, ...[HEADING, ...heights.map((h) => this.heightText(h))].map((t) => this.pen.measureText(t).width + 34));
    }

    /** Written over a rim of paper, so that it can be read on top of steel. */
    private write(text: string, x: number, y: number, colour: Rgb, paper: Rgb, strong = false): void {
        const { pen } = this;
        pen.font = `${strong ? 600 : 400} ${strong ? 13 : 12}px ${FONT}`;
        [pen.lineWidth, pen.strokeStyle, pen.fillStyle] = [4, css(paper), css(colour)];
        pen.strokeText(text, x, y);
        pen.fillText(text, x, y);
    }

    private labels({ view, frame, look, labels, most, grow, bend, kept }: Drawn): void {
        const { inset } = frame;
        const free: Rect = {
            x: inset.left + 4, y: inset.top + 4, width: frame.width - inset.left - inset.right - 8, height: frame.height - inset.top - inset.bottom - 8,
        };
        const seen = labels.slice(0, 400).flatMap((label) => {
            let at = label.at;
            if (!kept(at)) return [];
            if (label.grow) at = along(at, label.grow, grow);
            if (label.move) at = along(at, label.move, bend);
            const place = screen(at, view);
            if (!place || place.x < free.x || place.y < free.y || place.x > free.x + free.width || place.y > free.y + free.height) return [];
            this.pen.font = `${label.strong ? 600 : 400} ${label.strong ? 13 : 12}px ${FONT}`;
            return [{ label, x: place.x, y: place.y, width: this.pen.measureText(label.text).width + 4, height: 16 }];
        });
        // Equal loads lie side by side by the dozen. Once in a neighbourhood is enough.
        const said = seen.filter((s, i) => s.label.strong || !seen.slice(0, i).some((o) =>
            o.label.text === s.label.text && Math.abs(o.x - s.x) < 150 && Math.abs(o.y - s.y) < 60));
        this.pen.textAlign = 'left';
        // A phone has room for a few.
        arrange(said, free, Math.min(most, Math.ceil((free.width * free.height) / 14_000))).forEach((place, i) => {
            const { label } = said[i]!;
            if (place) this.write(label.text, place.x + 2, place.y + 8, label.colour ?? look.ink, look.paper, label.strong);
        });
    }

    /** Heights, marked beside the building as in an elevation: numbers in a column, each with a line to its floor. */
    private marks({ view, frame, look, grow, bend, heights, kept }: Drawn): void {
        const { pen } = this;
        // From above they would all fall on one point.
        if (Math.abs(view.back[2]) > 0.85) return;
        const marks = heights.toSorted((a, b) => a.level - b.level).flatMap((height) => {
            const { level, corners } = height;
            const places = clipped(corners.map(([x, y]): Vec3 => [x, y, level]), kept).flatMap((p) => screen(p, view) ?? []);
            return places.length ? [{ text: this.heightText(height), ...places.reduce((a, b) => (b.x < a.x ? b : a)) }] : [];
        });
        if (!marks.length) return;
        // A building that moves or carries diagrams needs more air.
        const right = Math.min(...marks.map((m) => m.x)) - (grow || bend ? 30 : 18);
        pen.font = `400 12px ${FONT}`;
        if (right - Math.max(...[HEADING, ...marks.map((m) => m.text)].map((t) => pen.measureText(t).width)) < frame.inset.left + 4) return;
        let below = Infinity;
        pen.textAlign = 'right';
        for (const { text, x, y } of marks) {
            if (below - y < 15 || y < frame.inset.top) continue;
            below = y;
            [pen.lineWidth, pen.strokeStyle, pen.globalAlpha] = [1, css(look.faint), 0.55];
            pen.beginPath();
            pen.moveTo(right + 5, y);
            pen.lineTo(x - 6, y);
            pen.stroke();
            pen.globalAlpha = 1;
            this.write(text, right, y, look.faint, look.paper);
        }
        if (below - 17 > frame.inset.top) this.write(HEADING, right, below - 17, look.faint, look.paper);
    }

    private axes({ view, frame, look }: Drawn): void {
        const { pen } = this;
        const [x, y] = [frame.width - frame.inset.right - 40, frame.height - frame.inset.bottom - 40];
        pen.textAlign = 'center';
        for (const [name, axis] of [['X', [1, 0, 0]], ['Y', [0, 1, 0]], ['Z', [0, 0, 1]]] as const) {
            const [dx, dy] = [[0, 1, 2], [0, 1, 2]].map((ii, k) => ii.reduce((sum, i) => sum + axis[i]! * (k ? view.up : view.right)[i]!, 0)) as [number, number];
            // An axis that points at the reader has no direction on the page.
            if (Math.hypot(dx, dy) < 0.15) continue;
            [pen.lineWidth, pen.strokeStyle] = [1.25, css(look.faint)];
            pen.beginPath();
            pen.moveTo(x, y);
            pen.lineTo(x + 20 * dx, y - 20 * dy);
            pen.stroke();
            this.write(name, x + 28 * dx, y - 28 * dy, look.faint, look.paper);
        }
    }
}
