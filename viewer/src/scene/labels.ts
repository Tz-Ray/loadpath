// Words and numbers in the picture. They are put where there is room, the important ones first.
import type { Vec3 } from '../math.ts';
import type { Rgb } from '../scale/colour.ts';

export interface Label {
    at: Vec3;
    /** Added times the height of the force diagrams. */
    grow?: Vec3;
    /** Added times the magnification of the movement. */
    move?: Vec3;
    text: string;
    colour?: Rgb;
    /** Higher is placed first. */
    weight: number;
    strong?: boolean;
}

export interface Rect {
    x: number;
    y: number;
    width: number;
    height: number;
}

const apart = (a: Rect, b: Rect): boolean =>
    a.x + a.width <= b.x || b.x + b.width <= a.x || a.y + a.height <= b.y || b.y + b.height <= a.y;

/**
 * Finds room for boxes near their points: above, below, or beside. Those that would cover an earlier one are left out.
 * @returns the place of each box, or null
 */
export function arrange(boxes: readonly { x: number; y: number; width: number; height: number }[], bounds: Rect, most: number): (Rect | null)[] {
    const placed: Rect[] = [];
    return boxes.map(({ x, y, width, height }) => {
        if (placed.length >= most) return null;
        const GAP = 5;
        const tries: Rect[] = [
            { x: x - width / 2, y: y - height - GAP, width, height },
            { x: x - width / 2, y: y + GAP, width, height },
            { x: x + GAP, y: y - height / 2, width, height },
            { x: x - width - GAP, y: y - height / 2, width, height },
        ];
        const place = tries.find((r) =>
            r.x >= bounds.x && r.y >= bounds.y && r.x + r.width <= bounds.x + bounds.width && r.y + r.height <= bounds.y + bounds.height
            && placed.every((p) => apart(p, r)));
        if (!place) return null;
        placed.push(place);
        return place;
    });
}
