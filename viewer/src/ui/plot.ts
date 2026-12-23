// Diagrams along one member, drawn flat.
import { clamp } from '../math.ts';
import { type Peak, peaks, stretches, valueAt } from '../scene/stations.ts';
import { svg } from './dom.ts';
import { effect } from './signal.ts';

export interface Curve {
    title: string;
    note: string;
    at: readonly number[];
    values: readonly number[];
    /** Where to write numbers; the largest values if it is not given. */
    marks?: readonly Peak[];
    format: (value: number) => string;
}

export interface Size {
    width: number;
    height: number;
}

export interface Drawing {
    /** Areas on either side of zero. */
    areas: { path: string; positive: boolean }[];
    line: string;
    /** Height of zero. */
    zero: number;
    x: (s: number) => number;
    y: (value: number) => number;
    labels: { x: number; y: number; text: string; anchor: 'start' | 'middle' | 'end'; px: number; py: number }[];
}

const MARGIN = 15;

/** Works out the diagram: positive values up, zero always in the picture, a number at each peak. */
export function lay({ at, values, format, marks }: Pick<Curve, 'at' | 'values' | 'format' | 'marks'>, { width, height }: Size): Drawing {
    const length = at.at(-1) ?? 1;
    const top = Math.max(0, ...values);
    const bottom = Math.min(0, ...values);
    const found = marks ?? peaks(at, values, 0.15);
    // Room for a number above and below, if there is one to write there.
    const [above, below] = [top > 0 ? MARGIN : 3, bottom < 0 ? MARGIN : 3];
    const per = top > bottom ? (height - above - below) / (top - bottom) : 0;
    const zero = top > bottom ? above + top * per : height / 2;
    const x = (s: number): number => (s / length) * width;
    const y = (v: number): number => zero - v * per;
    const n = (v: number): string => v.toFixed(1);
    const areas = stretches(at, values).map(({ from, to, a, b }) => ({
        path: `M${n(x(from))} ${n(zero)}V${n(y(a))}L${n(x(to))} ${n(y(b))}V${n(zero)}Z`,
        positive: a + b > 0,
    }));
    const line = values.map((v, i) => `${i ? 'L' : 'M'}${n(x(at[i]!))} ${n(y(v))}`).join('');
    const labels = found.map((peak) => {
        const [px, py] = [x(peak.x), y(peak.value)];
        const anchor = px < 34 ? 'start' : px > width - 34 ? 'end' : 'middle';
        return {
            px, py, anchor, text: format(peak.value),
            x: anchor === 'start' ? Math.max(px, 1) : anchor === 'end' ? Math.min(px, width - 1) : px, y: peak.value > 0 ? py - 4 : py + 11,
        } as const;
    });
    return { areas, line, zero, x, y, labels };
}

/**
 * @param joints Places where the member is divided.
 * @param probe Where the reader points, shared by all diagrams of the member.
 */
export function plot(curve: Curve, size: Size, joints: readonly number[], probe: { (): number | null; set(v: number | null): void }): SVGSVGElement {
    const { areas, line, zero, x, y, labels } = lay(curve, size);
    const { width, height } = size;
    const length = curve.at.at(-1) ?? 1;
    const spoken = labels.map((l) => `${l.text} at ${((l.px / width) * length).toFixed(2)} m`).join(', ');
    const cursor = svg('g', { class: 'cursor' });
    const drawing = svg('svg', {
        viewBox: `0 0 ${width} ${height}`, class: 'plot', role: 'img', 'aria-label': `${curve.title}: ${spoken || 'zero'}`,
        pointermove: (e: PointerEvent) => {
            const box = (e.currentTarget as Element).getBoundingClientRect();
            probe.set(clamp((e.clientX - box.left) / box.width, 0, 1) * length);
        },
        pointerleave: () => probe.set(null),
    },
        ...areas.map((a) => svg('path', { d: a.path, class: a.positive ? 'above' : 'below' })),
        svg('path', { d: `M0 ${zero}H${width}`, class: 'zero' }),
        ...joints.map((s) => svg('path', { d: `M${x(s)} ${zero - 3}V${zero + 3}`, class: 'zero' })),
        svg('path', { d: line, class: 'line' }),
        svg('g', { class: 'peaks' }, ...labels.flatMap((l) => [
            svg('circle', { cx: l.px, cy: l.py, r: 2 }),
            svg('text', { x: l.x, y: l.y, 'text-anchor': l.anchor }, l.text),
        ])),
        cursor,
    );
    effect(() => {
        const s = probe();
        drawing.classList.toggle('probed', s !== null);
        if (s === null) return cursor.replaceChildren();
        const value = valueAt(curve.at, curve.values, s);
        const [px, py] = [x(s), y(value)];
        const right = px > width - 80;
        cursor.replaceChildren(
            svg('path', { d: `M${px} 0V${height}` }),
            svg('circle', { cx: px, cy: py, r: 3 }),
            svg('text', { x: right ? px - 6 : px + 6, y: clamp(py - 5, 10, height - 3), 'text-anchor': right ? 'end' : 'start' }, curve.format(value)),
        );
    });
    return drawing;
}
