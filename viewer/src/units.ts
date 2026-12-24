// The document is in SI base units; engineers read kilonewtons and millimetres.

const MINUS = '−';
/** Keeps a number and its unit on one line. */
const NBSP = '\u00a0';

/** `digits` significant figures, without an exponent, with a true minus sign. */
export function significant(value: number, digits = 3): string {
    if (value === 0 || !Number.isFinite(value)) return value === 0 ? '0' : '–';
    const magnitude = Math.floor(Math.log10(Math.abs(value)));
    const text = Math.abs(value).toFixed(Math.max(0, Math.min(12, digits - 1 - magnitude)));
    return Number(text) === 0 ? '0' : (value < 0 ? MINUS : '') + text;
}

export const fixed = (value: number, decimals: number): string => {
    const text = Math.abs(value).toFixed(decimals);
    return (value < 0 && Number(text) !== 0 ? MINUS : '') + text.replace(/^\d{4,}/, (whole) => Number(whole).toLocaleString('en'));
};

export type Quantity = 'force' | 'moment' | 'movement' | 'length' | 'line';

const UNITS: Record<Quantity, { per: number; unit: string }> = {
    force: { per: 1e3, unit: 'kN' },
    moment: { per: 1e3, unit: 'kN·m' },
    movement: { per: 1e-3, unit: 'mm' },
    length: { per: 1, unit: 'm' },
    line: { per: 1e3, unit: 'kN/m' },
};

export const unitOf = (quantity: Quantity): string => UNITS[quantity].unit;

/** Whether a value is written as 0: tenths of a newton or of a micrometre say nothing. */
export const isNothing = (value: number, quantity: Quantity): boolean => Math.abs(value) / UNITS[quantity].per < 0.005;

/** `scale` is the largest value in sight: what is a millionth of it is rounding, and is shown as 0. */
export function show(value: number, quantity: Quantity, scale = 0): string {
    const { per, unit } = UNITS[quantity];
    const shown = Math.abs(value) < 1e-6 * Math.abs(scale) ? 0 : value;
    const v = shown / per;
    if (quantity === 'length') return `${fixed(v, 2)}${NBSP}${unit}`;
    return `${isNothing(shown, quantity) ? '0' : Math.abs(v) >= 100 ? fixed(v, 0) : significant(v, Math.abs(v) < 1 ? 2 : 3)}${NBSP}${unit}`;
}

/** Two decimals, and more where two would hide on which side of 1 it is: 1.004 is not 1.00. */
export function ratio(value: number): string {
    let decimals = 2;
    while (decimals < 6 && value !== 1 && Number(value.toFixed(decimals)) === 1) decimals++;
    return value.toFixed(decimals);
}

/** A magnification: 10, 200, 1.5. */
export const times = (factor: number): string => Number(factor.toPrecision(factor < 10 ? 2 : 3)).toLocaleString('en');

export const percent = (share: number): string => `${Math.round(100 * share)} %`;

export const plural = (n: number, one: string, many = `${one}s`): string => `${n.toLocaleString('en')} ${n === 1 ? one : many}`;
