// The little of WebGL that is needed more than once.
import type { Rgb } from '../scale/colour.ts';

export type GL = WebGL2RenderingContext;

export class Program {
    readonly gl: GL;
    readonly handle: WebGLProgram;
    private readonly places = new Map<string, WebGLUniformLocation | null>();

    /** @param attributes Names in the order of their locations, so that programs can share vertex arrays. */
    constructor(gl: GL, vertex: string, fragment: string, attributes: readonly string[]) {
        this.gl = gl;
        this.handle = gl.createProgram();
        const shaders = [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]] as const;
        for (const [kind, source] of shaders) {
            const shader = gl.createShader(kind)!;
            gl.shaderSource(shader, source);
            gl.compileShader(shader);
            gl.attachShader(this.handle, shader);
            if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS) && !gl.isContextLost()) {
                throw new Error(`shader: ${gl.getShaderInfoLog(shader)}`);
            }
        }
        attributes.forEach((name, i) => gl.bindAttribLocation(this.handle, i, name));
        gl.linkProgram(this.handle);
        if (!gl.getProgramParameter(this.handle, gl.LINK_STATUS) && !gl.isContextLost()) {
            throw new Error(`program: ${gl.getProgramInfoLog(this.handle)}`);
        }
    }

    use(): this {
        this.gl.useProgram(this.handle);
        return this;
    }

    private at(name: string): WebGLUniformLocation | null {
        let place = this.places.get(name);
        if (place === undefined) this.places.set(name, (place = this.gl.getUniformLocation(this.handle, name)));
        return place;
    }

    matrix(name: string, value: Float32Array<ArrayBuffer>): this {
        this.gl.uniformMatrix4fv(this.at(name), false, value);
        return this;
    }

    float(name: string, ...v: readonly number[]): this {
        const at = this.at(name);
        if (v.length === 1) this.gl.uniform1f(at, v[0]!);
        else if (v.length === 2) this.gl.uniform2f(at, v[0]!, v[1]!);
        else if (v.length === 3) this.gl.uniform3f(at, v[0]!, v[1]!, v[2]!);
        else this.gl.uniform4f(at, v[0]!, v[1]!, v[2]!, v[3]!);
        return this;
    }

    colour(name: string, [r, g, b]: Rgb, alpha?: number): this {
        const c = [r / 255, g / 255, b / 255];
        return this.float(name, ...(alpha === undefined ? c : [...c, alpha]));
    }

    colours(name: string, colours: readonly Rgb[]): this {
        this.gl.uniform3fv(this.at(name), new Float32Array(colours.flat().map((v) => v / 255)));
        return this;
    }

    int(name: string, value: number): this {
        this.gl.uniform1i(this.at(name), value);
        return this;
    }
}

export interface Attribute {
    location: number;
    size: number;
    /** Four bytes that make up a colour, instead of floats. */
    bytes?: boolean;
}

/** Interleaved attributes, starting at the buffer that is given. Every one takes whole 4-byte words. */
export function attributes(gl: GL, buffer: WebGLBuffer, list: readonly Attribute[], perInstance: boolean): void {
    gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
    const stride = 4 * list.reduce((sum, a) => sum + (a.bytes ? 1 : a.size), 0);
    let offset = 0;
    for (const { location, size, bytes } of list) {
        gl.enableVertexAttribArray(location);
        gl.vertexAttribPointer(location, size, bytes ? gl.UNSIGNED_BYTE : gl.FLOAT, !!bytes, stride, offset);
        gl.vertexAttribDivisor(location, perInstance ? 1 : 0);
        offset += 4 * (bytes ? 1 : size);
    }
}

/** A table with a row of texels for each member, read by the vertex shader. */
export class Table {
    private readonly gl: GL;
    readonly texture: WebGLTexture;
    private readonly width: number;
    private readonly height: number;
    private readonly kind: 'moves' | 'states';

    constructor(gl: GL, kind: 'moves' | 'states', texels: number, width: number) {
        [this.gl, this.kind, this.width, this.height] = [gl, kind, width, Math.max(1, Math.ceil(texels / width))];
        this.texture = gl.createTexture();
        gl.bindTexture(gl.TEXTURE_2D, this.texture);
        gl.texStorage2D(gl.TEXTURE_2D, 1, kind === 'moves' ? gl.RGBA32F : gl.RGBA8UI, this.width, this.height);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    }

    /** Length of the array that `write` wants: whole rows, four numbers to a texel. */
    get length(): number {
        return 4 * this.width * this.height;
    }

    write(data: Float32Array<ArrayBuffer> | Uint8Array<ArrayBuffer>): void {
        const { gl } = this;
        gl.bindTexture(gl.TEXTURE_2D, this.texture);
        const [format, type] = this.kind === 'moves' ? [gl.RGBA, gl.FLOAT] : [gl.RGBA_INTEGER, gl.UNSIGNED_BYTE];
        gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, this.width, this.height, format, type, data);
    }

    bind(unit: number): void {
        this.gl.activeTexture(this.gl.TEXTURE0 + unit);
        this.gl.bindTexture(this.gl.TEXTURE_2D, this.texture);
    }
}
