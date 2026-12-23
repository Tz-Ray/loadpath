// Draws the building. Members of one shape share one body, drawn once for all of them, so five thousand members are a
// few dozen draw calls and bending them is a matter of one number.
import { clamp, group, type Vec3 } from '../math.ts';
import { edges, EDGE_STRIDE, partsFor, solid } from '../geometry/extrude.ts';
import type { Profile } from '../geometry/outline.ts';
import type { Rgb } from '../scale/colour.ts';
import type { Projection } from '../view/camera.ts';
import { attributes, type GL, Program, Table } from './gl.ts';
import { FillSet, LineSet, MarkSet } from './sets.ts';
import * as shaders from './shaders.ts';

export interface Body {
    /** Which of the profiles it has. */
    shape: number;
    from: Vec3;
    x: Vec3;
    y: Vec3;
    length: number;
    /** Where the drawn body starts and ends along the axis. */
    range: readonly [number, number];
}

export interface Look {
    paper: Rgb;
    ink: Rgb;
    cutFace: Rgb;
    shade: number;
    /** Strength of the edge lines. */
    edge: number;
    ghost: number;
    ramp: readonly Rgb[];
}

export interface Shot {
    view: Projection;
    look: Look;
    /** Times the true movement. */
    bend: number;
    /** The movement at the end of the colour scale; 0 to use the members' own colours. */
    largest: number;
    /** Draw the outline of the unmoved building as well. */
    outline: boolean;
    /** Keep only what has x·(first three) up to the fourth. */
    cut: readonly [number, number, number, number];
    /** Height of the force diagrams, in metres for each unit. */
    grow: number;
    /** Leave out what is not needed while the picture moves. */
    draft: boolean;
}

export const NO_CUT = [0, 0, 0, 1] as const;

const SUN: Vec3 = [-0.36, -0.5, 0.79];
const INSTANCE = 13;

interface Shape {
    solids: WebGLVertexArrayObject;
    indices: number;
    edges: WebGLVertexArrayObject;
    edgeVertices: number;
    buffers: WebGLBuffer[];
}

/** All members of one shape, or those of them that are singled out. */
interface Batch {
    profile: Profile;
    count: number;
    instances: WebGLBuffer;
    straight: Shape;
    bent: Shape | null;
}

interface Layer<T> {
    data: T;
    count: number;
    array: { vao: WebGLVertexArrayObject; buffer: WebGLBuffer } | null;
}

type LineLayer = Layer<Float32Array<ArrayBuffer>> & { hidden: number };

const LINE = ['iA', 'iGrowA', 'iB', 'iGrowB', 'iWidth', 'iDash', 'iColour'] as const;

/** What lives on the graphics card. It is lost, and made again, when the browser takes the card away. */
interface Card {
    solid: Program;
    edge: Program;
    line: Program;
    fill: Program;
    mark: Program;
    moves: Table;
    states: Table;
    batches: Batch[];
    singled: Batch[];
}

export class Renderer {
    readonly canvas: HTMLCanvasElement;
    /** Called when the card is back after it was lost. */
    onRestored: () => void = () => {};
    private readonly gl: GL;
    private readonly profiles: readonly Profile[];
    private readonly bodies: readonly Body[];
    private readonly ground: number;
    private readonly radius: number;
    /** Straight parts of a bent member. */
    private readonly segments: number;
    private card: Card;
    private states: Uint8Array<ArrayBuffer>;
    private hasGhosts = false;
    private moves: Float32Array<ArrayBuffer>;
    private singled: readonly number[] = [];
    private readonly lines = new Map<string, LineLayer>();
    private readonly fills = new Map<string, Layer<Float32Array<ArrayBuffer>> & { solid: boolean }>();
    private marks: Layer<Float32Array<ArrayBuffer>> = { data: new Float32Array(), count: 0, array: null };

    /** @throws if the browser has no WebGL 2 */
    constructor(canvas: HTMLCanvasElement, profiles: readonly Profile[], bodies: readonly Body[], ground: number, radius: number) {
        const gl = canvas.getContext('webgl2', { alpha: false, antialias: true, stencil: true, powerPreference: 'high-performance' });
        if (!gl) throw new Error('WebGL 2 is not available');
        [this.canvas, this.gl, this.profiles, this.bodies, this.ground, this.radius] = [canvas, gl, profiles, bodies, ground, radius];
        this.segments = partsFor(bodies.reduce((sum, { shape }) => sum + profiles[shape]!.loops.flat().length, 0));
        this.card = this.build();
        this.states = new Uint8Array(this.card.states.length);
        this.moves = new Float32Array(this.card.moves.length);
        canvas.addEventListener('webglcontextlost', (e) => e.preventDefault());
        canvas.addEventListener('webglcontextrestored', () => {
            this.card = this.build();
            this.card.states.write(this.states);
            this.card.moves.write(this.moves);
            for (const layer of [...this.lines.values(), ...this.fills.values(), this.marks]) layer.array = null;
            this.single(this.singled);
            this.onRestored();
        });
    }

    /** Red, green, blue and flags for each member. */
    setStates(states: Uint8Array): void {
        this.states.set(states);
        this.hasGhosts = states.some((v, i) => i % 4 === 3 && (v & shaders.GHOST) !== 0);
        this.card.states.write(this.states);
    }

    /** x, y, z and nothing for each of the SAMPLES points of each member. */
    setMoves(moves: Float32Array): void {
        this.moves.set(moves);
        this.card.moves.write(this.moves);
    }

    /** Members to draw a strong line around. */
    single(bodies: readonly number[]): void {
        this.singled = bodies;
        for (const b of this.card.singled) this.discard(b);
        this.card.singled = this.batches(bodies);
    }

    /** @param hidden How strongly the lines show through what is in front of them, 0 to 1. */
    setLines(name: string, set: LineSet | null, hidden = 0): void {
        this.replace(this.lines, name, set && { data: set.take(), count: set.count, array: null, hidden });
    }

    setFill(name: string, set: FillSet | null, isSolid = false): void {
        this.replace(this.fills, name, set && { data: set.take(), count: set.count, array: null, solid: isSolid });
    }

    setMarks(set: MarkSet | null): void {
        this.release(this.marks);
        this.marks = { data: set?.take() ?? new Float32Array(), count: set?.count ?? 0, array: null };
    }

    /** Sizes the picture. @param pixels Device pixels for each CSS pixel. */
    resize(width: number, height: number, pixels: number): void {
        const [w, h] = [Math.max(1, Math.round(width * pixels)), Math.max(1, Math.round(height * pixels))];
        if (this.canvas.width !== w) this.canvas.width = w;
        if (this.canvas.height !== h) this.canvas.height = h;
    }

    draw(shot: Shot, pixels: number): void {
        const { gl, card } = this;
        const { look, view, draft } = shot;
        if (gl.isContextLost()) return;
        const [width, height] = [gl.drawingBufferWidth, gl.drawingBufferHeight];
        gl.viewport(0, 0, width, height);
        gl.clearColor(look.paper[0] / 255, look.paper[1] / 255, look.paper[2] / 255, 1);
        gl.depthMask(true);
        gl.colorMask(true, true, true, true);
        gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT);
        gl.enable(gl.DEPTH_TEST);
        gl.depthFunc(gl.LEQUAL);
        gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
        const isCut = shot.cut !== NO_CUT;
        card.moves.bind(0);
        card.states.bind(1);

        const middle = view.eye[0] * view.back[0] + view.eye[1] * view.back[1] + view.eye[2] * view.back[2];
        const haze = [Math.max(view.near, middle - 0.5 * this.radius), middle + 1.05 * this.radius] as const;
        const everywhere = (p: Program): Program => p.use().matrix('uMatrix', view.matrix).float('uCut', ...shot.cut);
        const members = (p: Program): Program =>
            everywhere(p).int('uMoves', 0).int('uStates', 1).float('uBend', shot.bend).float('uEye', ...view.eye).float('uHaze', ...haze);

        const solids = members(card.solid)
            .colour('uPaper', look.paper).colour('uCutFace', look.cutFace).float('uSun', ...SUN).float('uGround', this.ground)
            .float('uGhostAlpha', look.ghost).float('uLargest', shot.largest).colours('uRamp', look.ramp);
        const bodies = (ghosts: -1 | 0 | 1, batches: readonly Batch[] = card.batches, veil = 1, bent = shot.bend !== 0): void => {
            solids.use().int('uGhosts', ghosts).float('uVeil', veil);
            for (const batch of batches) {
                const shape = this.shape(batch, bent);
                solids.float('uStripes', Math.max(1.6 * batch.profile.size, 0.12));
                gl.bindVertexArray(shape.solids);
                gl.drawElementsInstanced(gl.TRIANGLES, shape.indices, gl.UNSIGNED_INT, 0, batch.count);
            }
        };
        const outlines = (batches: readonly Batch[], bend: number, ghosts: -1 | 0 | 1, alpha: number, nudge: readonly [number, number], whole = false): void => {
            members(card.edge).float('uBend', bend).int('uGhosts', ghosts).colour('uInk', look.ink, alpha)
                .float('uFocal', view.focal * pixels).float('uNudge', ...nudge).int('uSolid', whole ? 1 : 0);
            for (const batch of batches) {
                const shape = this.shape(batch, bend !== 0);
                card.edge.float('uSize', batch.profile.size);
                gl.bindVertexArray(shape.edges);
                gl.drawArraysInstanced(gl.LINES, 0, shape.edgeVertices, batch.count);
            }
        };

        // Seen from right above, the shadow would only be a second, shifted plan.
        const shade = look.shade * clamp((0.95 - view.back[2]) / 0.2, 0, 1);
        if (view.back[2] > 0.03 && !draft && shade > 0) {
            gl.enable(gl.BLEND);
            gl.enable(gl.STENCIL_TEST);
            gl.depthMask(false);
            // Each pixel is darkened once, however many members shade it.
            gl.stencilFunc(gl.EQUAL, 0, 0xff);
            gl.stencilOp(gl.KEEP, gl.KEEP, gl.INCR);
            solids.int('uShadow', 1).colour('uShade', look.ink, shade);
            // Its ends move along. That it bends between them could hardly be seen on the ground, and would double the work.
            bodies(0, card.batches, 1, false);
            solids.int('uShadow', 0);
            gl.disable(gl.STENCIL_TEST);
            gl.depthMask(true);
            gl.disable(gl.BLEND);
        }

        // Inside faces are seen only where a member is cut open.
        if (isCut) gl.disable(gl.CULL_FACE);
        else gl.enable(gl.CULL_FACE);
        gl.enable(gl.POLYGON_OFFSET_FILL);
        gl.polygonOffset(1, 1);
        solids.int('uShadow', 0);
        bodies(0);
        gl.disable(gl.POLYGON_OFFSET_FILL);
        gl.disable(gl.CULL_FACE);

        gl.enable(gl.BLEND);
        if (!draft) {
            gl.depthMask(false);
            outlines(card.batches, shot.bend, 0, look.edge, [0, 0]);
            gl.depthMask(true);
        }
        this.drawFills(everywhere(card.fill), true, shot.grow);
        gl.depthMask(false);
        if (shot.outline) outlines(card.batches, 0, -1, 0.3, [0, 0]);
        this.drawFills(everywhere(card.fill), false, shot.grow);
        this.drawLines(everywhere(card.line), shot, pixels, false);
        this.drawMarks(everywhere(card.mark).colour('uRim', look.ink).float('uEye', ...view.eye), pixels);

        if (this.hasGhosts) {
            // Of all ghosts only the nearest shows at each pixel, or a crowd of them would add up to fog.
            gl.depthMask(true);
            gl.colorMask(false, false, false, false);
            gl.enable(gl.POLYGON_OFFSET_FILL);
            bodies(1);
            gl.colorMask(true, true, true, true);
            gl.depthMask(false);
            bodies(1);
            gl.disable(gl.POLYGON_OFFSET_FILL);
            if (!draft) outlines(card.batches, shot.bend, 1, look.edge * 0.4, [0, 0]);
        }

        this.drawLines(everywhere(card.line), shot, pixels, true);
        if (card.singled.length) {
            const around = (count: number, alpha: number): void => {
                for (let i = 0; i < count; i++) {
                    const angle = ((i + 0.5) * 2 * Math.PI) / count;
                    const step = 2 * 1.2 * pixels;
                    outlines(card.singled, shot.bend, -1, alpha, [(step * Math.cos(angle)) / width, (step * Math.sin(angle)) / height], true);
                }
            };
            // What is hidden of a selected member shines through what hides it. The stencil keeps 2 where the member itself
            // is in sight, so that its near side is not covered by its own far side.
            const [HIDDEN, SEEN] = [1, 2];
            gl.enable(gl.CULL_FACE);
            gl.enable(gl.STENCIL_TEST);
            gl.clear(gl.STENCIL_BUFFER_BIT);
            gl.enable(gl.POLYGON_OFFSET_FILL);
            gl.colorMask(false, false, false, false);
            gl.stencilFunc(gl.ALWAYS, SEEN, 0xff);
            gl.stencilOp(gl.KEEP, gl.KEEP, gl.REPLACE);
            bodies(-1, card.singled);
            gl.colorMask(true, true, true, true);
            gl.depthFunc(gl.GREATER);
            gl.stencilFunc(gl.EQUAL, 0, 0xff);
            gl.stencilOp(gl.KEEP, gl.KEEP, gl.INCR);
            bodies(-1, card.singled, 0.55);
            gl.disable(gl.POLYGON_OFFSET_FILL);
            gl.disable(gl.CULL_FACE);
            gl.stencilFunc(gl.GEQUAL, HIDDEN, 0xff);
            gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP);
            around(4, 0.22);
            gl.disable(gl.STENCIL_TEST);
            gl.depthFunc(gl.LEQUAL);
            around(8, 1);
        }
        gl.depthMask(true);
        gl.disable(gl.BLEND);
        gl.bindVertexArray(null);
    }

    private build(): Card {
        const { gl } = this;
        const instance = ['iFrom', 'iX', 'iY', 'iRange', 'iMember'];
        const texels = this.bodies.length;
        const card: Card = {
            solid: new Program(gl, shaders.SOLID_VERTEX, shaders.SOLID_FRAGMENT, ['aPlace', 'aNormal', 'aLight', ...instance]),
            edge: new Program(gl, shaders.EDGE_VERTEX, shaders.EDGE_FRAGMENT, ['aPlace', 'aFaces', 'aSharp', ...instance]),
            line: new Program(gl, shaders.LINE_VERTEX, shaders.LINE_FRAGMENT, LINE),
            fill: new Program(gl, shaders.FILL_VERTEX, shaders.FILL_FRAGMENT, ['aAt', 'aGrow', 'aColour']),
            mark: new Program(gl, shaders.MARK_VERTEX, shaders.MARK_FRAGMENT, ['aAt', 'aSize', 'aOpen', 'aColour']),
            moves: new Table(gl, 'moves', texels * shaders.SAMPLES, shaders.ROW),
            states: new Table(gl, 'states', texels, shaders.ROW),
            batches: this.batches(this.bodies.map((_, i) => i)),
            singled: [],
        };
        gl.bindVertexArray(null);
        return card;
    }

    private batches(which: readonly number[]): Batch[] {
        const { gl } = this;
        return [...group(which, (i) => this.bodies[i]!.shape)].map(([shape, list]) => {
            const data = new Float32Array(INSTANCE * list.length);
            list.forEach((i, k) => {
                const b = this.bodies[i]!;
                data.set([...b.from, ...b.x, ...b.y, b.length, ...b.range, i], INSTANCE * k);
            });
            const instances = gl.createBuffer();
            gl.bindBuffer(gl.ARRAY_BUFFER, instances);
            gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
            const profile = this.profiles[shape]!;
            return { profile, count: list.length, instances, straight: this.makeShape(profile, instances, 1), bent: null };
        });
    }

    /** The finely divided shape is made only when something bends. */
    private shape(batch: Batch, bent: boolean): Shape {
        return bent ? (batch.bent ??= this.makeShape(batch.profile, batch.instances, this.segments)) : batch.straight;
    }

    private makeShape(profile: Profile, instances: WebGLBuffer, segments: number): Shape {
        const { gl } = this;
        const buffers: WebGLBuffer[] = [gl.createBuffer()];
        const array = (data: Float32Array<ArrayBuffer>, own: readonly { location: number; size: number }[]): WebGLVertexArrayObject => {
            const vao = gl.createVertexArray();
            gl.bindVertexArray(vao);
            const buffer = gl.createBuffer();
            buffers.push(buffer);
            gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
            gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
            attributes(gl, buffer, own, false);
            attributes(gl, instances, [3, 3, 3, 3, 1].map((size, i) => ({ location: 3 + i, size })), true);
            return vao;
        };
        const mesh = solid(profile, segments);
        const solids = array(mesh.vertices, [{ location: 0, size: 3 }, { location: 1, size: 3 }, { location: 2, size: 1 }]);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, buffers[0]!);
        gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, mesh.indices, gl.STATIC_DRAW);
        const lines = edges(profile, segments);
        const edgeArray = array(lines, [{ location: 0, size: 3 }, { location: 1, size: 4 }, { location: 2, size: 1 }]);
        gl.bindVertexArray(null);
        return { solids, indices: mesh.indices.length, edges: edgeArray, edgeVertices: lines.length / EDGE_STRIDE, buffers };
    }

    private discard({ instances, straight, bent }: Batch): void {
        this.gl.deleteBuffer(instances);
        for (const shape of [straight, bent]) {
            this.gl.deleteVertexArray(shape?.solids ?? null);
            this.gl.deleteVertexArray(shape?.edges ?? null);
            for (const buffer of shape?.buffers ?? []) this.gl.deleteBuffer(buffer);
        }
    }

    private replace<L extends Layer<Float32Array<ArrayBuffer>>>(layers: Map<string, L>, name: string, layer: L | null): void {
        this.release(layers.get(name));
        if (layer?.count) layers.set(name, layer);
        else layers.delete(name);
    }

    private release(layer: Layer<unknown> | undefined): void {
        this.gl.deleteVertexArray(layer?.array?.vao ?? null);
        this.gl.deleteBuffer(layer?.array?.buffer ?? null);
    }

    private bind(layer: Layer<Float32Array<ArrayBuffer>>, sizes: readonly (number | 'colour')[], perInstance: boolean): void {
        const { gl } = this;
        if (layer.array) {
            gl.bindVertexArray(layer.array.vao);
            return;
        }
        const [vao, buffer] = [gl.createVertexArray(), gl.createBuffer()];
        layer.array = { vao, buffer };
        gl.bindVertexArray(vao);
        gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
        gl.bufferData(gl.ARRAY_BUFFER, layer.data, gl.STATIC_DRAW);
        attributes(gl, buffer, sizes.map((s, location) => (s === 'colour' ? { location, size: 4, bytes: true } : { location, size: s })), perInstance);
    }

    private drawFills(program: Program, isSolid: boolean, grow: number): void {
        program.float('uGrow', grow);
        for (const layer of this.fills.values()) {
            if (layer.solid !== isSolid) continue;
            this.bind(layer, [3, 3, 'colour'], false);
            this.gl.drawArrays(this.gl.TRIANGLES, 0, layer.count);
        }
    }

    /** First what is in plain sight; later, over everything, a faint trace of what is hidden. */
    private drawLines(program: Program, { view, grow }: Shot, pixels: number, hidden: boolean): void {
        const { gl } = this;
        program.float('uView', gl.drawingBufferWidth, gl.drawingBufferHeight).float('uFocal', view.focal * pixels)
            .float('uNear', view.near).float('uPixels', pixels).float('uGrow', grow);
        if (hidden) gl.disable(gl.DEPTH_TEST);
        for (const layer of this.lines.values()) {
            const alpha = hidden ? layer.hidden : 1;
            if (alpha === 0) continue;
            program.float('uAlpha', alpha);
            this.bind(layer, [3, 3, 3, 3, 2, 1, 'colour'], true);
            gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, layer.count);
        }
        gl.enable(gl.DEPTH_TEST);
    }

    private drawMarks(program: Program, pixels: number): void {
        const { gl } = this;
        if (!this.marks.count) return;
        this.bind(this.marks, [3, 1, 1, 'colour'], false);
        program.float('uPixels', pixels);
        // Hidden marks stay faintly visible, or a doubtful joint inside a column would never be found.
        gl.disable(gl.DEPTH_TEST);
        program.float('uAlpha', 0.35);
        gl.drawArrays(gl.POINTS, 0, this.marks.count);
        gl.enable(gl.DEPTH_TEST);
        program.float('uAlpha', 1);
        gl.drawArrays(gl.POINTS, 0, this.marks.count);
    }
}
