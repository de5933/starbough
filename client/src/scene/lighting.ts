/** Pure choices behind the renderer's lights and shadows (WorldView applies them). */

/** Light intensity of full sunlight at 1 AU: harsh enough that a lit hull blooms a little, as in space. */
export const SUN_LIGHT_AT_1AU = 2;
/** Brightest the sun light gets (close to the star), so near-star scenes do not white out. */
export const SUN_LIGHT_MAX = 4;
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
