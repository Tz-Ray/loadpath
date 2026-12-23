// Colours of the picture. The page around it takes its own from style.css.
import type { Look } from '../render/renderer.ts';
import { MOVEMENT, rgb, type Rgb } from '../scale/colour.ts';

export interface Palette extends Look {
    /** Members that only carry something else: diagrams, loads. */
    plain: Rgb;
    /** Sides of a force diagram. */
    positive: Rgb;
    negative: Rgb;
    load: Rgb;
    support: Rgb;
    /** The members of a joint that is looked at. */
    own: Rgb;
    other: Rgb;
    runnerUp: Rgb;
    faint: Rgb;
}

export const LIGHT: Palette = {
    paper: rgb('#f5f6f5'),
    ink: rgb('#1c2024'),
    cutFace: rgb('#33393f'),
    shade: 0.07,
    edge: 0.62,
    ghost: 0.13,
    ramp: MOVEMENT.light.map(rgb),
    plain: rgb('#d4d8da'),
    positive: rgb('#2f6fb8'),
    negative: rgb('#d2691e'),
    load: rgb('#6a4ce2'),
    support: rgb('#6d757c'),
    own: rgb('#3a7fc8'),
    other: rgb('#1fa78b'),
    runnerUp: rgb('#b9a6e8'),
    faint: rgb('#8a9197'),
};

export const DARK: Palette = {
    paper: rgb('#16191c'),
    ink: rgb('#e9ecee'),
    cutFace: rgb('#c9ced2'),
    shade: 0,
    edge: 0.3,
    ghost: 0.12,
    ramp: MOVEMENT.dark.map(rgb),
    plain: rgb('#5b646c'),
    positive: rgb('#5b9be0'),
    negative: rgb('#e08340'),
    load: rgb('#a48ff2'),
    support: rgb('#9aa3aa'),
    own: rgb('#4a90dc'),
    other: rgb('#25b799'),
    runnerUp: rgb('#8d7cc4'),
    faint: rgb('#7f888f'),
};
