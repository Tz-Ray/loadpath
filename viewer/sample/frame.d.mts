import type { Doc } from '../src/data/types.ts';

export interface FrameOptions {
    baysX?: number;
    baysY?: number;
    storeys?: number;
    seed?: number;
    /** Stations along each piece. */
    stations?: number;
    /** Fewer stations and results, for large frames. */
    light?: boolean;
    program?: string;
}

export function frame(options?: FrameOptions): Doc;
export function sizesFor(pieces: number): Pick<Required<FrameOptions>, 'baysX' | 'baysY' | 'storeys'>;
