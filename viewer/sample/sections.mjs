// Outlines and rounded properties of a few common shapes, in metres. Good enough for a picture, not for design.

/** Quarter circle about (cy, cz), from angle a to angle b in degrees. */
const arc = (cy, cz, r, a, b, steps = 4) =>
    Array.from({ length: steps + 1 }, (_, i) => {
        const angle = ((a + ((b - a) * i) / steps) * Math.PI) / 180;
        return [cy + r * Math.cos(angle), cz + r * Math.sin(angle)];
    });

function wide(name, d, b, tw, tf, r, A, Iy, Iz, Zy) {
    const [h, w, f] = [d / 2, b / 2, d / 2 - tf];
    const [y, z] = [tw / 2 + r, f - r];
    return {
        name, d, b, tw, A, Iy, Iz, Zy, size: Math.max(d, b), rz: Math.sqrt(Iz / A),
        outline: [
            [-w, -h], [w, -h], [w, -f], ...arc(y, -z, r, 270, 180), ...arc(y, z, r, 180, 90), [w, f], [w, h],
            [-w, h], [-w, f], ...arc(-y, z, r, 90, 0), ...arc(-y, -z, r, 0, -90), [-w, -f],
        ],
        holes: [],
    };
}

function tube(name, b, t, A, I, Z) {
    const round = (half, r) => [[1, -1, 270], [1, 1, 0], [-1, 1, 90], [-1, -1, 180]]
        .flatMap(([sy, sz, a]) => arc(sy * (half - r), sz * (half - r), r, a, a + 90, 3));
    return { name, d: b, b, tw: t, A, Iy: I, Iz: I, Zy: Z, size: b, rz: Math.sqrt(I / A), outline: round(b / 2, 2 * t), holes: [round(b / 2 - t, t).reverse()] };
}

function channel(name, d, b, tw, tf, A, Iy, Iz, Zy) {
    const [h, back] = [d / 2, -0.28 * b];
    return {
        name, d, b, tw, A, Iy, Iz, Zy, size: d, rz: Math.sqrt(Iz / A),
        outline: [[back, -h], [back + b, -h], [back + b, -h + tf], [back + tw, -h + tf], [back + tw, h - tf], [back + b, h - tf], [back + b, h], [back, h]],
        holes: [],
    };
}

export const SECTIONS = {
    girder: wide('W21X44', 0.525, 0.165, 0.0089, 0.0114, 0.013, 83.9e-4, 351e-6, 8.6e-6, 1560e-6),
    beam: wide('W16X26', 0.399, 0.14, 0.0064, 0.0088, 0.01, 49.5e-4, 125e-6, 4e-6, 724e-6),
    lower: wide('W14X90', 0.356, 0.369, 0.0112, 0.018, 0.015, 171e-4, 416e-6, 151e-6, 2570e-6),
    upper: wide('W14X61', 0.353, 0.254, 0.0095, 0.0164, 0.015, 115e-4, 266e-6, 44.5e-6, 1670e-6),
    brace: tube('HSS6X6X1/4', 0.152, 0.0059, 33.8e-4, 11.9e-6, 183e-6),
    post: tube('HSS5X5X3/16', 0.127, 0.0044, 21.2e-4, 5.3e-6, 97e-6),
    edge: channel('C10X15.3', 0.254, 0.066, 0.0061, 0.0111, 28.9e-4, 28.1e-6, 0.95e-6, 260e-6),
};
