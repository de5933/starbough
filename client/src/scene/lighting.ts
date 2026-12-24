/** Pure choices behind the renderer's lights and shadows (WorldView applies them). */

/** Light intensity of full sunlight at 1 AU: harsh enough that a lit hull blooms a little, as in space. */
export const SUN_LIGHT_AT_1AU = 10;
/** Brightest the sun light gets (close to the star), so near-star scenes do not white out. */
export const SUN_LIGHT_MAX = 10;
/** Below this irradiance (fraction of 1 AU) the sun light and its shadows are switched off. */
export const SUN_OFF_BELOW = 1e-4;

/**
 * Scene light intensity for a sun irradiance (1 = full sunlight at 1 AU). The eye adapts, so the
 * inverse-square law is compressed with a square root: Mars still reads as sunlit, Jupiter as dim
 * but visible. 0 when the sun is effectively out (eclipse, deep space).
 */
export function sunLightIntensity(irradiance: number): number {
  if (!(irradiance >= SUN_OFF_BELOW)) return 0; // also catches NaN
  return Math.min(SUN_LIGHT_MAX, SUN_LIGHT_AT_1AU * Math.sqrt(irradiance));
}

/** A star's light dimmer than this (scene intensity) is switched off, with its shadows: under 1% of the light at 1 AU. */
export const SUN_LIGHT_FLOOR = 0.02;
/** Most stars lit at once (the brightest); each is a directional light in every lit material. */
export const MAX_SUN_LIGHTS = 3;
/** Most stars casting shadows at once (the brightest lit ones): each is a cascaded shadow map, rendered every frame. */
export const MAX_SHADOWED_SUNS = 2;

/**
 * Scene light intensity of each star, given each one's irradiance (1 = full sunlight at 1 AU). The eye adapts to all
 * the light at once, not to each star, so the total is compressed as sunLightIntensity does, and each star keeps
 * its true share of it: a companion half as bright as the main star gives half its light, and a second shadow as
 * deep. Stars below SUN_LIGHT_FLOOR are 0 (off).
 */
export function sunLightIntensities(irradiances: readonly number[]): number[] {
  const valid = irradiances.map((i) => (i > 0 && Number.isFinite(i) ? i : 0));
  const total = valid.reduce((a, b) => a + b, 0);
  const exposure = total > 0 ? sunLightIntensity(total) / total : 0;
  return valid.map((i) => {
    const power = i * exposure;
    return power >= SUN_LIGHT_FLOOR ? power : 0;
  });
}

/**
 * How much of the scene's sunlight (total intensity `power`) a planet or moon seen from space is drawn with. Indoors
 * and on the ground the light near a star may dazzle; a whole world in it would be a white disc, and one far out a
 * murk, with nothing of its surface to see. So its light varies far less: about its true colours in full sun, half
 * that at the outer giants. It still goes dark in an eclipse.
 */
export function bodyExposure(power: number): number {
  return power > 0 ? Math.min(1.7, 1.4 * power ** 0.25) / power : 1;
}

/** Irradiance (fraction of 1 AU sunlight) at which a star's lens flare is at its faintest; dimmer stars have none. */
export const FLARE_FAINTEST = 1e-10;
/** Strength of the faintest lens flare (0–1). */
export const FLARE_MIN = 0.15;

/**
 * Strength (0–1) of a star's lens flare and disc for its unobstructed irradiance: logarithmic, as the eye sees
 * brightness (one decade of irradiance is 2.5 magnitudes), so a companion star hundreds of AU away (1e-8, brighter
 * than Venus from Earth) still flares, faintly. 1 from full sunlight at 1 AU up; FLARE_MIN at FLARE_FAINTEST; 0 below.
 */
export function flareStrength(irradiance: number): number {
  if (!(irradiance >= FLARE_FAINTEST)) return 0; // also catches NaN
  if (irradiance >= 1) return 1;
  const decades = Math.log10(irradiance) / Math.log10(FLARE_FAINTEST); // 0 at 1, 1 at the faintest
  return 1 - (1 - FLARE_MIN) * decades;
}

/** Sun shadows reach this far from the camera (m): across a 100 m ring and the ship docked on its axis. */
export const SUN_SHADOW_MAX_Z = 250;
export const SUN_CASCADES = 4;
/**
 * Blend of logarithmic (1) and uniform (0) cascade splits. With the camera's 5 cm near plane, pure
 * log splits make the first cascade under half a metre; 0.85 gives roughly 10 / 22 / 53 / 250 m, so
 * the first cascade covers the room you stand in and the last the far side of the ring.
 */
export const SUN_CASCADE_LAMBDA = 0.85;

/**
 * Far distance (from the camera, m) of each cascade, as Babylon's CascadedShadowGenerator splits the
 * view between `near` and `far` (practical split scheme: a lambda-weighted mix of log and uniform).
 */
export function cascadeBreaks(near: number, far: number, count: number, lambda: number): number[] {
  const breaks: number[] = [];
  for (let i = 1; i <= count; i++) {
    const p = i / count;
    const log = near * (far / near) ** p;
    const uniform = near + (far - near) * p;
    breaks.push(lambda * (log - uniform) + uniform);
  }
  return breaks;
}

/** A frame's interior light, as a candidate for a (costly, cube-mapped) shadow generator. */
export interface FrameLight {
  frame: string;
  /** Distance from the player to the light (m). */
  distance: number;
}

/** How many frame lights cast shadows at once: each is six shadow-map renders a frame. */
export const MAX_SHADOWED_FRAME_LIGHTS = 1;
/** Frame lights further than this from the player (m) never get shadows: you could not see them. */
export const FRAME_LIGHT_SHADOW_REACH = 300;

/**
 * Which frame lights get shadows: the light of the player's own frame first, then the nearest others
 * within reach, up to `max`. Returned in priority order.
 */
export function shadowedFrameLights(
  lights: readonly FrameLight[],
  playerFrame: string | null,
  max = MAX_SHADOWED_FRAME_LIGHTS,
  reach = FRAME_LIGHT_SHADOW_REACH,
): string[] {
  const own = lights.filter((l) => l.frame === playerFrame);
  const others = lights.filter((l) => l.frame !== playerFrame && l.distance <= reach).sort((a, b) => a.distance - b.distance);
  return [...own, ...others].slice(0, Math.max(0, max)).map((l) => l.frame);
}

/**
 * Far plane for a point light's cube shadow map (m): the farthest corner of the box (min, max) seen
 * from the light at `origin`, plus a margin. A tight range keeps depth precision, and so the bias, small.
 */
export function pointShadowRange(origin: readonly number[], min: readonly number[], max: readonly number[], margin = 1): number {
  let squared = 0;
  for (let i = 0; i < 3; i++) {
    const d = Math.max(Math.abs(min[i] - origin[i]), Math.abs(max[i] - origin[i]));
    squared += d * d;
  }
  return Math.sqrt(squared) + margin;
}

/** Reach of a model's `Lamp*` marker lights (m). */
export const LAMP_RANGE = 60;

/**
 * Which point lights (frame lights and lamps) to switch on: those within their range of the camera, nearest first, at
 * most `budget` of them. Materials take only so many lights at once; past that Babylon would drop some at random.
 * `candidates` give each light's distance from the camera and range; the result is true for each one to switch on.
 */
export function chooseLights(candidates: readonly { distance: number; range: number }[], budget: number): boolean[] {
  const order = candidates
    .map((c, i) => ({ ...c, i }))
    .filter((c) => c.distance < c.range)
    .sort((a, b) => a.distance - b.distance)
    .slice(0, Math.max(0, budget));
  const on = candidates.map(() => false);
  for (const c of order) on[c.i] = true;
  return on;
}

/**
 * Point-light slots: every lit material is compiled for a fixed set of lights (the fill, MAX_SUN_LIGHTS suns, the
 * flashlight, the shadow slot and PLAIN_LIGHT_SLOTS more), all always on. A light "off" is a light at zero intensity:
 * switching a Babylon light on or off changes the light count every material is compiled for, so each one rebuilds
 * its shaders (the hitch when the flashlight was toggled, or a lamp came into reach).
 */
export const PLAIN_LIGHT_SLOTS = 3;

/**
 * Which lamps (frame lights and `Lamp*` markers) the slots light: the shadow slot takes `shadowed` (a candidate index,
 * if within its range), the plain slots the nearest others within their range, nearest first (chooseLights).
 */
export function assignLightSlots(
  candidates: readonly { distance: number; range: number }[],
  shadowed: number | null,
  plainSlots = PLAIN_LIGHT_SLOTS,
): { shadow: number | null; plain: number[] } {
  const shadow = shadowed !== null && candidates[shadowed] && candidates[shadowed].distance < candidates[shadowed].range ? shadowed : null;
  const rest = candidates.map((c, i) => (i === shadow ? { distance: Infinity, range: 0 } : c));
  const on = chooseLights(rest, plainSlots);
  const plain = on.flatMap((v, i) => (v ? [i] : [])).sort((a, b) => candidates[a].distance - candidates[b].distance);
  return { shadow, plain };
}
