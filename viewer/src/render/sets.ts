// Lists of lines, triangles and marks, packed as the graphics card wants them. The scene builds them; they know nothing
// of WebGL, so they can be looked into by tests.
import type { Vec3 } from '../math.ts';
import type { Rgb } from '../scale/colour.ts';

/** Grows as needed. Colours are four bytes in one word between the floats. */
class Words {
    private data = new Float32Array(1024);
    private words = new Uint32Array(this.data.buffer);
    length = 0;

    put(...floats: number[]): void {
        this.reserve(floats.length);
        for (const f of floats) this.data[this.length++] = f;
    }

    colour([r, g, b]: Rgb, alpha: number): void {
        this.reserve(1);
        this.words[this.length++] = ((Math.round(alpha * 255) << 24) | (b << 16) | (g << 8) | r) >>> 0;
    }

    take(): Float32Array<ArrayBuffer> {
        return this.data.slice(0, this.length);
    }

    private reserve(more: number): void {
        if (this.length + more <= this.data.length) return;
        const larger = new Float32Array(2 * this.data.length);
        // Copied as whole numbers: a colour read as a float may be "not a number" and come out changed.
        new Uint32Array(larger.buffer).set(this.words);
        this.data = larger;
        this.words = new Uint32Array(larger.buffer);
    }
}

const NONE: Vec3 = [0, 0, 0];

export interface LineStyle {
    colour: Rgb;
    alpha?: number;
    /** In pixels; below zero in metres. */
    width: number;
    endWidth?: number;
    /** Length of a dash with its gap, in pixels. */
    dash?: number;
}

export class LineSet {
    static readonly STRIDE = 16;
    private readonly words = new Words();

    /** `growA` and `growB` are added to the ends times a factor that can be changed without building the set again. */
    add(a: Vec3, b: Vec3, { colour, alpha = 1, width, endWidth = width, dash = 0 }: LineStyle, growA = NONE, growB = NONE): void {
        this.words.put(...a, ...growA, ...b, ...growB, width, endWidth, dash);
        this.words.colour(colour, alpha);
    }

    /** An arrow whose point is at `tip`; `shaft` leads to it. */
    arrow(tip: Vec3, shaft: Vec3, head: number, style: LineStyle): void {
        const l = Math.hypot(...shaft);
        if (l === 0) return;
        const h = Math.min(head, l * 0.6);
        const back = (s: number): Vec3 => [tip[0] - (shaft[0] * s) / l, tip[1] - (shaft[1] * s) / l, tip[2] - (shaft[2] * s) / l];
        this.add(back(l), back(h * 0.8), style);
        this.add(back(h), tip, { ...style, width: -h * 0.62, endWidth: 0 });
    }

    get count(): number {
        return this.words.length / LineSet.STRIDE;
    }

    take(): Float32Array<ArrayBuffer> {
        return this.words.take();
    }
}

export class FillSet {
    static readonly STRIDE = 7;
    private readonly words = new Words();

    triangle(points: readonly [Vec3, Vec3, Vec3], colour: Rgb, alpha = 1, grow: readonly [Vec3, Vec3, Vec3] = [NONE, NONE, NONE]): void {
        points.forEach((p, i) => {
            this.words.put(...p, ...grow[i]!);
            this.words.colour(colour, alpha);
        });
    }

    get count(): number {
        return this.words.length / FillSet.STRIDE;
    }

    take(): Float32Array<ArrayBuffer> {
        return this.words.take();
    }
}

export class MarkSet {
    static readonly STRIDE = 6;
    private readonly words = new Words();

    add(at: Vec3, size: number, colour: Rgb, open = false): void {
        this.words.put(...at, size, open ? 1 : 0);
        this.words.colour(colour, 1);
    }

    get count(): number {
        return this.words.length / MarkSet.STRIDE;
    }

    take(): Float32Array<ArrayBuffer> {
        return this.words.take();
    }
}
