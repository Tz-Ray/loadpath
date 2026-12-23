/** Points along each member at which its movement is known to the graphics card. */
export const SAMPLES = 13;
/** Texels in a row of the tables that hold something for each member. */
export const ROW = 1024;

/** What a member's state says, beside its colour. */
export const SHOWN = 1;
export const GHOST = 2;
export const STRIPED = 4;
export const LIT = 8;

const HEAD = `#version 300 es
precision highp float;
precision highp int;
precision highp usampler2D;
`;

/** Puts a point of a member of unit length where it belongs, bent as far as the analysis says times uBend. */
const MEMBER = `
in vec3 iFrom;
in vec3 iX;
in vec3 iY;
in vec3 iRange;
in float iMember;
uniform mat4 uMatrix;
uniform highp sampler2D uMoves;
uniform usampler2D uStates;
uniform float uBend;
uniform int uGhosts;

vec3 moveAt(int member, float u) {
    float f = clamp(u, 0., 1.) * float(${SAMPLES} - 1);
    int k = min(int(f), ${SAMPLES} - 2);
    int i = member * ${SAMPLES} + k;
    vec3 a = texelFetch(uMoves, ivec2(i % ${ROW}, i / ${ROW}), 0).xyz;
    vec3 b = texelFetch(uMoves, ivec2((i + 1) % ${ROW}, (i + 1) / ${ROW}), 0).xyz;
    return mix(a, b, f - float(k));
}

struct Placed { vec3 at; vec3 x; vec3 y; vec3 z; float along; float moved; uvec4 state; bool drawn; };

Placed place(vec3 p) {
    Placed o;
    int member = int(iMember);
    o.state = texelFetch(uStates, ivec2(member % ${ROW}, member / ${ROW}), 0);
    bool ghost = (o.state.a & ${GHOST}u) != 0u;
    o.drawn = (o.state.a & ${SHOWN}u) != 0u && (uGhosts < 0 || ghost == (uGhosts == 1));
    o.x = iX;
    o.y = iY;
    o.along = mix(iRange.y, iRange.z, p.x);
    o.at = iFrom + iX * o.along;
    o.moved = 0.;
    if (uBend != 0.) {
        float u = clamp(o.along / iRange.x, 0., 1.);
        float h = .5 / float(${SAMPLES} - 1);
        float a = max(u - h, 0.), b = min(u + h, 1.);
        vec3 move = moveAt(member, u);
        vec3 slope = (moveAt(member, b) - moveAt(member, a)) * uBend / ((b - a) * iRange.x);
        o.moved = length(move);
        o.at += move * uBend;
        o.x = normalize(iX + slope);
        o.y = normalize(iY - o.x * dot(o.x, iY));
    }
    o.z = cross(o.x, o.y);
    o.at += o.y * p.y + o.z * p.z;
    return o;
}
`;

export const SOLID_VERTEX = `${HEAD}${MEMBER}
in vec3 aPlace;
in vec3 aNormal;
in float aLight;
uniform bool uShadow;
uniform vec3 uSun;
uniform float uGround;
out vec3 vAt;
out vec3 vNormal;
out float vLight;
out float vStripe;
out float vMoved;
flat out uvec4 vState;

void main() {
    Placed p = place(aPlace);
    vAt = p.at;
    vNormal = p.x * aNormal.x + p.y * aNormal.y + p.z * aNormal.z;
    vLight = aLight;
    vStripe = p.along + aPlace.y + aPlace.z;
    vMoved = p.moved;
    vState = p.state;
    vec3 at = p.at;
    // The shadow is the building itself, pressed flat along the light.
    if (uShadow) at = vec3(at.xy - uSun.xy / uSun.z * (at.z - uGround), uGround);
    gl_Position = p.drawn ? uMatrix * vec4(at, 1.) : vec4(2., 2., 2., 1.);
}`;

const CUT = `
uniform vec4 uCut;
void cut(vec3 p) { if (dot(uCut.xyz, p) > uCut.w) discard; }
`;

export const SOLID_FRAGMENT = `${HEAD}${CUT}
in vec3 vAt;
in vec3 vNormal;
in float vLight;
in float vStripe;
in float vMoved;
flat in uvec4 vState;
uniform bool uShadow;
uniform vec4 uShade;
uniform vec3 uSun;
uniform vec3 uEye;
uniform vec3 uPaper;
uniform vec3 uCutFace;
uniform vec2 uHaze;
uniform float uGhostAlpha;
uniform float uVeil;
uniform float uStripes;
uniform float uLargest;
uniform vec3 uRamp[5];
out vec4 colour;

vec3 ramp(float t) {
    float f = clamp(t, 0., 1.) * 4.;
    int i = min(int(f), 3);
    return mix(uRamp[i], uRamp[i + 1], f - float(i));
}

void main() {
    cut(vAt);
    if (uShadow) { colour = uShade; return; }
    vec3 toEye = uEye - vAt;
    float far = length(toEye);
    vec3 base = uLargest > 0. ? ramp(vMoved / uLargest) : vec3(vState.rgb) / 255.;
    if ((vState.a & ${STRIPED}u) != 0u && uLargest <= 0.) {
        float s = vStripe / uStripes;
        float wide = fwidth(s);
        float stripe = smoothstep(.5 - wide, .5 + wide, abs(fract(s) - .5) * 2.);
        base = mix(base, base * .62, mix(stripe, .5, smoothstep(.35, .8, wide)));
    }
    if ((vState.a & ${LIT}u) != 0u) base = mix(base, vec3(1.), .32);
    vec3 lit;
    if (!gl_FrontFacing) lit = uCutFace;
    else {
        vec3 n = normalize(vNormal);
        float sky = n.z * .5 + .5;
        float sun = max(dot(n, uSun), 0.);
        float lamp = max(dot(n, toEye / far), 0.);
        lit = base * (.60 + .13 * sky + .24 * sun + .17 * lamp) * mix(.58, 1., vLight);
    }
    // What is further away is fainter, as in a drawing where the lines behind are thinner.
    lit = mix(lit, uPaper, .42 * smoothstep(uHaze.x, uHaze.y, far));
    colour = vec4(lit, ((vState.a & ${GHOST}u) != 0u ? uGhostAlpha : 1.) * uVeil);
}`;

export const EDGE_VERTEX = `${HEAD}${MEMBER}
in vec3 aPlace;
in vec4 aFaces;
in float aSharp;
uniform vec3 uEye;
uniform float uFocal;
uniform float uSize;
uniform vec2 uNudge;
uniform vec2 uHaze;
out vec3 vAt;
out float vAlpha;

void main() {
    Placed p = place(aPlace);
    vAt = p.at;
    vec3 toEye = uEye - p.at;
    float far = length(toEye);
    float a = dot(p.y * aFaces.x + p.z * aFaces.y, toEye);
    float b = dot(p.y * aFaces.z + p.z * aFaces.w, toEye);
    float turns = aSharp > .5 || a * b < 0. ? 1. : 0.;
    // Seen from afar the lines of one member would run together into black.
    float pixels = uSize * uFocal / far;
    vAlpha = turns * mix(.12, 1., smoothstep(3., 16., pixels)) * mix(1., .35, smoothstep(uHaze.x, uHaze.y, far));
    gl_Position = p.drawn ? uMatrix * vec4(p.at, 1.) : vec4(2., 2., 2., 1.);
    gl_Position.xy += uNudge * gl_Position.w;
}`;

export const EDGE_FRAGMENT = `${HEAD}${CUT}
in vec3 vAt;
in float vAlpha;
uniform vec4 uInk;
uniform bool uSolid;
out vec4 colour;

void main() {
    cut(vAt);
    float alpha = uInk.a * (uSolid ? step(.001, vAlpha) : vAlpha);
    if (alpha < .01) discard;
    colour = vec4(uInk.rgb, alpha);
}`;

/** Lines with a width: in pixels, or in metres if it is below zero. Ends of unequal width make the head of an arrow. */
export const LINE_VERTEX = `${HEAD}
in vec3 iA;
in vec3 iGrowA;
in vec3 iB;
in vec3 iGrowB;
in vec2 iWidth;
in float iDash;
in vec4 iColour;
uniform mat4 uMatrix;
uniform vec2 uView;
uniform float uFocal;
uniform float uNear;
uniform float uPixels;
uniform float uGrow;
out vec4 vColour;
out vec3 vAt;
out float vRun;
flat out float vDash;

void main() {
    vec3 a3 = iA + iGrowA * uGrow, b3 = iB + iGrowB * uGrow;
    vec4 a = uMatrix * vec4(a3, 1.), b = uMatrix * vec4(b3, 1.);
    // The part behind the eye would come out mirrored.
    float ta = a.w < uNear ? (uNear - a.w) / (b.w - a.w) : 0.;
    float tb = b.w < uNear ? (uNear - b.w) / (a.w - b.w) : 0.;
    bool gone = a.w < uNear && b.w < uNear;
    vec4 a4 = mix(a, b, ta), b4 = mix(b, a, tb);
    vec2 sa = a4.xy / a4.w * uView * .5, sb = b4.xy / b4.w * uView * .5;
    vec2 run = sb - sa;
    float l = length(run);
    vec2 d = l > 1e-6 ? run / l : vec2(1., 0.);
    bool second = gl_VertexID >= 2;
    vec4 p = second ? b4 : a4;
    float w = second ? iWidth.y : iWidth.x;
    float wide = w >= 0. ? w * uPixels : -w * uFocal / p.w;
    float side = (gl_VertexID & 1) == 0 ? .5 : -.5;
    gl_Position = gone ? vec4(2., 2., 2., 1.) : p;
    gl_Position.xy += vec2(-d.y, d.x) * side * wide * 2. / uView * p.w;
    vColour = iColour;
    vAt = second ? b3 : a3;
    vRun = (second ? l : 0.) / uPixels;
    vDash = iDash;
}`;

export const LINE_FRAGMENT = `${HEAD}${CUT}
in vec4 vColour;
in vec3 vAt;
in float vRun;
flat in float vDash;
uniform float uAlpha;
out vec4 colour;

void main() {
    cut(vAt);
    if (vDash > 0. && fract(vRun / vDash) > .55) discard;
    colour = vec4(vColour.rgb, vColour.a * uAlpha);
}`;

export const FILL_VERTEX = `${HEAD}
in vec3 aAt;
in vec3 aGrow;
in vec4 aColour;
uniform mat4 uMatrix;
uniform float uGrow;
out vec4 vColour;
out vec3 vAt;

void main() {
    vAt = aAt + aGrow * uGrow;
    vColour = aColour;
    gl_Position = uMatrix * vec4(vAt, 1.);
}`;

export const FILL_FRAGMENT = `${HEAD}${CUT}
in vec4 vColour;
in vec3 vAt;
out vec4 colour;

void main() {
    cut(vAt);
    colour = vColour;
}`;

/** Round marks of a fixed size in pixels. An open ring stands for an end that is joined to nothing. */
export const MARK_VERTEX = `${HEAD}
in vec3 aAt;
in float aSize;
in float aOpen;
in vec4 aColour;
uniform mat4 uMatrix;
uniform float uPixels;
uniform vec3 uEye;
out vec4 vColour;
out vec3 vAt;
flat out float vSize;
flat out float vOpen;

void main() {
    vAt = aAt;
    vColour = aColour;
    vSize = aSize * uPixels;
    vOpen = aOpen;
    // Marks lie on the axis, inside the steel. They are drawn as if they were half a metre nearer.
    gl_Position = uMatrix * vec4(aAt + normalize(uEye - aAt) * .5, 1.);
    gl_PointSize = vSize + 2.;
}`;

export const MARK_FRAGMENT = `${HEAD}${CUT}
in vec4 vColour;
in vec3 vAt;
flat in float vSize;
flat in float vOpen;
uniform float uAlpha;
uniform float uPixels;
uniform vec3 uRim;
out vec4 colour;

void main() {
    cut(vAt);
    float r = length(gl_PointCoord - .5) * (vSize + 2.);
    float edge = vSize * .5;
    float inside = 1. - smoothstep(edge - 1., edge + .5, r);
    float rim = smoothstep(edge - 1.3 * uPixels - .7, edge - 1.3 * uPixels + .3, r);
    float hole = 1. - smoothstep(edge * .52 - .5, edge * .52 + .5, r);
    float alpha = inside * (vOpen > .5 ? 1. - hole : 1.) * vColour.a * uAlpha;
    if (alpha < .01) discard;
    colour = vec4(mix(vColour.rgb, uRim, vOpen > .5 ? 0. : rim * .8), alpha);
}`;
