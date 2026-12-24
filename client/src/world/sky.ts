// A system's background sky: its host galaxy's glow and the stars resolved against it. Pure functions; no rendering.

import { add, anyPerpendicular, dot, length, lerp, normalize, type Vec3 } from "../math/vec";
import type { DiscComponent, GalaxyComponent, SkyInfo, SpheroidComponent } from "../net/protocol";
import { blackbodyColour } from "./blackbody";
import { discGlow, discSampler, paintDisc, type DiscMap } from "./galaxyDisc";
import { saturate, seededRandom } from "./random";

/**
 * The column of a Plummer ellipsoid seen from the system along unit `u`: ∫₀^∞ (1 + m²)^−5/2 dt, m² as in
 * SpheroidComponent, distances in core radii. Along a line m² = At² + 2Bt + C, which reduces the integral to
 * ∫ (s² + K²)^−5/2 ds from s₀ = B/√A, K² = 1 + C − B²/A: exactly (1 − w)²(2 + w) / (3K⁴√A), w = s₀ / √(s₀² + K²).
 */
export function spheroidColumn(spheroid: Pick<SpheroidComponent, "centre" | "pole" | "axisRatio">, u: Vec3): number {
  const n = normalize(spheroid.pole);
  const k = 1 / spheroid.axisRatio ** 2 - 1; // m² = |x|² + k (x·n)²
  const x0: Vec3 = [-spheroid.centre[0], -spheroid.centre[1], -spheroid.centre[2]]; // the system, from the centre
  const un = dot(u, n);
  const xn = dot(x0, n);
  const a = 1 + k * un * un;
  const b = dot(x0, u) + k * xn * un;
  const c = dot(x0, x0) + k * xn * xn;
  const k2 = Math.max(1 + c - (b * b) / a, 1); // m² never goes below 0, so K² ≥ 1 (rounding aside)
  const s0 = b / Math.sqrt(a);
  const root = Math.sqrt(s0 * s0 + k2);
  // 1 − w, without the cancellation of looking away from the centre (s₀ ≫ K).
  const oneMinusW = s0 > 0 ? k2 / (root * (root + s0)) : 1 - s0 / root;
  const w = 1 - oneMinusW;
  return (oneMinusW * oneMinusW * (2 + w)) / (3 * k2 * k2 * Math.sqrt(a));
}

/** The direction a component is brightest in, near enough: towards its centre, or along its long axes from inside it. */
function brightest(component: SpheroidComponent): Vec3 {
  return length(component.centre) > 0 ? normalize(component.centre) : anyPerpendicular(normalize(component.pole));
}

/** A component's glow along unit `u` as a fraction of its glow towards its centre. */
function relativeGlow(component: SpheroidComponent, u: Vec3): number {
  return spheroidColumn(component, u) / spheroidColumn(component, brightest(component));
}

/** The galaxy's spheroids and its discs. */
export const spheroidsOf = (galaxy: readonly GalaxyComponent[]): SpheroidComponent[] => galaxy.filter((c) => c.type === "spheroid");
export const discsOf = (galaxy: readonly GalaxyComponent[]): DiscComponent[] => galaxy.filter((c) => c.type === "disc");

/** Paints a sky's discs (see world/galaxyDisc.ts). */
export const paintDiscs = (sky: SkyInfo): DiscMap[] => discsOf(sky.galaxy).map((disc) => paintDisc(disc, sky.saturation));

/** The spheroids' glow along unit `u`: emissive RGB, each component in its temperature's colour (saturated by `saturation`). */
export function skyGlow(galaxy: readonly SpheroidComponent[], u: Vec3, saturation = 1): Vec3 {
  const out = [0, 0, 0];
  for (const component of galaxy) {
    const v = component.brightness * relativeGlow(component, u);
    const colour = saturate(blackbodyColour(component.temperature), saturation);
    for (let i = 0; i < 3; i++) out[i] += v * colour[i];
  }
  return [out[0], out[1], out[2]];
}

/** All of the galaxy's light along unit `u`, spheroids and painted discs: emissive RGB. */
export function skyLight(sky: SkyInfo, discs: readonly DiscMap[], u: Vec3): Vec3 {
  return [skyGlow(spheroidsOf(sky.galaxy), u, sky.saturation), ...discs.map((map) => discGlow(map, u))].reduce(add);
}

/** How bright the spheroids are along unit `u`, colour aside: where the stars clustered with them are thickest. */
export function glowBrightness(galaxy: readonly SpheroidComponent[], u: Vec3): number {
  let sum = 0;
  for (const component of galaxy) sum += component.brightness * relativeGlow(component, u);
  return sum;
}

/** Stars on the unit sphere: `directions` and `colours` (RGB, the brightness folded in), three values per star. */
export interface StarField {
  directions: Float32Array;
  colours: Float32Array;
}

/** A uniformly random unit vector. */
function randomDirection(random: () => number): Vec3 {
  const z = random() * 2 - 1;
  const a = random() * Math.PI * 2;
  const r = Math.sqrt(1 - z * z);
  return [Math.cos(a) * r, Math.sin(a) * r, z];
}

/** `count` unit vectors spread evenly over the sphere (a Fibonacci lattice). */
export function evenDirections(count: number): Vec3[] {
  const out: Vec3[] = [];
  const golden = Math.PI * (3 - Math.sqrt(5));
  for (let i = 0; i < count; i++) {
    const z = 1 - (2 * (i + 0.5)) / count;
    const r = Math.sqrt(1 - z * z);
    out.push([Math.cos(i * golden) * r, Math.sin(i * golden) * r, z]);
  }
  return out;
}

/** The field of a system with no sky: `count` white stars, evenly spread, mostly faint and a few bright. */
export function plainStars(count: number, seed = 1234567): StarField {
  const random = seededRandom(seed);
  const directions = new Float32Array(count * 3);
  const colours = new Float32Array(count * 3);
  for (let i = 0; i < count; i++) {
    directions.set(randomDirection(random), i * 3);
    const b = 0.4 + 0.6 * random() ** 3; // a few bright: those pass the bloom threshold and glow
    colours.set([b, b, b * (0.85 + random() * 0.15)], i * 3);
  }
  return { directions, colours };
}

/**
 * Brightness of a resolved star (as the vertex colour scales the material's emissive) from a uniform random number:
 * most at the faint end, so together they read as a grain over the glow; a few bright enough to bloom.
 */
export const starBrightness = (r: number): number => 0.12 + 0.88 * r ** 7;

/** A star's hue on a disc: this much of the disc's own light there, the rest its black-body colour. */
const DISC_HUE = 0.7;

/**
 * A sky's resolved stars: a `clustered` fraction drawn where the galaxy's light is (from its spheroids, by rejection
 * against their brightness, and its discs, each in proportion to its light), the rest evenly; each a black body at a
 * temperature uniform in `starTemperature`, saturated by the sky's `saturation`. A disc's stars take most of their
 * colour from the disc: blue along its arms, gold at its heart.
 */
export function skyStars(sky: SkyInfo, discs: readonly DiscMap[] = paintDiscs(sky), seed = 1234567): StarField {
  const random = seededRandom(seed);
  const count = sky.stars;
  const galaxy = spheroidsOf(sky.galaxy);
  const directions = new Float32Array(count * 3);
  const colours = new Float32Array(count * 3);
  // The glow's peak, for the rejection: towards a centre, or anywhere on a coarse grid, with a margin.
  const grid = evenDirections(2048);
  const peak = 1.05 * Math.max(0, ...[...galaxy.map(brightest), ...grid].map((u) => glowBrightness(galaxy, u)));
  const samplers = discs.map(discSampler);
  const glowTotal = (4 * Math.PI * grid.reduce((sum, u) => sum + glowBrightness(galaxy, u), 0)) / grid.length;
  const total = samplers.reduce((sum, s) => sum + s.total, glowTotal);
  const [cold, hot] = sky.starTemperature;
  for (let i = 0; i < count; i++) {
    let u = randomDirection(random);
    let hue: Vec3 | null = null;
    if (total > 0 && random() < sky.clustered) {
      let pick = samplers.length > 0 ? random() * total - glowTotal : -1;
      const sampler = pick < 0 ? undefined : (samplers.find((s) => (pick -= s.total) < 0) ?? samplers[samplers.length - 1]);
      if (sampler) ({ direction: u, hue } = sampler.sample(random));
      else while (random() * peak > glowBrightness(galaxy, u)) u = randomDirection(random);
    }
    directions.set(u, i * 3);
    const b = starBrightness(random());
    const own = saturate(blackbodyColour(cold + (hot - cold) * random()), sky.saturation);
    const colour = hue ? lerp(own, hue, DISC_HUE) : own;
    colours.set([colour[0] * b, colour[1] * b, colour[2] * b], i * 3);
  }
  return { directions, colours };
}
