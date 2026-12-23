// How large to draw things that have no size of their own in the picture.

/** The nearest of 1, 2, 5, 10, 20 ... that is not above `x`, so that a scale can be named and compared. */
export function round125(x: number): number {
    if (!(x > 0) || !Number.isFinite(x)) return 1;
    const power = 10 ** Math.floor(Math.log10(x) + 1e-9);
    const first = x / power + 1e-9;
    return (first >= 5 ? 5 : first >= 2 ? 2 : 1) * power;
}

/** Times the true movement, so that the largest one is about a twenty-fifth of the building: plain to see, not a caricature. */
export function magnification(largest: number, size: number): number {
    return largest > 0 ? Math.max(1, round125(size / 25 / largest)) : 1;
}

/** Metres in the picture for each unit of the largest value. */
export const heightScale = (largest: number, height: number): number => (largest > 0 ? height / largest : 0);

/** A slider moves evenly through sizes, not through numbers. */
export const toSlider = (value: number, low: number, high: number): number => Math.log(value / low) / Math.log(high / low);
export const fromSlider = (t: number, low: number, high: number): number => low * (high / low) ** t;
