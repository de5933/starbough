// Sunlight at the player: where the system's star is, how bright it is there, and how much of its disc the
// system's spherical bodies hide (eclipses). Pure functions on frame data; no rendering.

import { add, conjugate, cross, dot, length, rotate, scale, sub, type Vec3 } from "../math/vec";
import type { FrameInfo } from "../net/protocol";
import { SOLAR_TEMPERATURE } from "./blackbody";
import type { Pose } from "./frames";

/** One astronomical unit (m). */
export const AU = 1.496e11;
/** The Sun's luminosity (W): with AU it sets the flux that counts as intensity 1. */
export const SOLAR_LUMINOSITY = 3.828e26;
/** Flux of a solar-luminosity star at 1 AU (W/m², about 1361): intensity 1. */
export const SOLAR_FLUX_1AU = SOLAR_LUMINOSITY / (4 * Math.PI * AU * AU);

export interface Sunlight {
  /** The frame of the star this is (the brightest one's, with several). */
  frame: string;
  direction: Vec3;
  intensity: number;
  /** Angular radius of the light's disc as seen by the player (rad). */
  angularRadius: number;
  /** Fraction of the disc not hidden by other bodies (0–1); `intensity` already includes it. */
  visibleFraction: number;
}

/** One star's light at the player (see starlight). */
export interface Starlight extends Sunlight {
  /** The star's effective temperature (K): its light's colour. */
  temperature: number;
}

/**
 * Light from each of the system's luminous bodies at the player, brightest first (ties keep the frames' order):
 * `direction` is a unit vector toward the star, in the player's frame axes; `intensity` is 1 for unobstructed
 * sunlight at 1 AU, scaling with inverse square and multiplied by the visible fraction of the star's disc. Stars
 * the player is inside are left out. Each star is eclipsed by every other body, stars included.
 */
export function starlight(frames: readonly FrameInfo[], poses: ReadonlyMap<string, Pose>, playerFrame: string, playerPosition: Vec3): Starlight[] {
  const frame = poses.get(playerFrame);
  if (!frame) return [];
  // Root coordinates: positions run to ~1e11 m, fine in doubles; every direction below is a difference first.
  const eye = add(frame.position, rotate(frame.orientation, playerPosition));
  const spheres = frames.flatMap((f) => {
    const pose = poses.get(f.id);
    return f.body && pose ? [{ id: f.id, centre: pose.position, body: f.body }] : [];
  });

  const lights: Starlight[] = [];
  for (const star of spheres) {
    const luminosity = star.body.luminosity ?? 0;
    if (luminosity <= 0) continue;
    const toStar = sub(star.centre, eye);
    const distance = length(toStar);
    if (distance <= star.body.radius) continue; // inside the star: no sensible direction
    const visible = spheres
      .filter((s) => s.id !== star.id)
      .reduce((v, o) => v * visibleFractionPast(eye, star.centre, star.body.radius, o.centre, o.body.radius), 1);
    lights.push({
      frame: star.id,
      direction: rotate(conjugate(frame.orientation), scale(toStar, 1 / distance)),
      intensity: (luminosity / (4 * Math.PI * distance * distance) / SOLAR_FLUX_1AU) * visible,
      angularRadius: Math.asin(star.body.radius / distance),
      visibleFraction: visible,
      temperature: star.body.temperature ?? SOLAR_TEMPERATURE,
    });
  }
  // Brightest first; among stars wholly eclipsed, the least hidden one first.
  return lights.sort((a, b) => b.intensity - a.intensity || b.visibleFraction - a.visibleFraction);
}

/**
 * All the light at the player as one: `intensity` sums every star's; `frame`, `direction`, `angularRadius` and
 * `visibleFraction` are the brightest one's as it reaches the player. Null if there is no light source.
 */
export function sunlight(frames: readonly FrameInfo[], poses: ReadonlyMap<string, Pose>, playerFrame: string, playerPosition: Vec3): Sunlight | null {
  return summarise(starlight(frames, poses, playerFrame, playerPosition));
}

/** The brightest of `lights` (brightest first, as starlight gives them), with the intensity of them all. */
export function summarise(lights: readonly Starlight[]): Sunlight | null {
  if (lights.length === 0) return null;
  const { frame, direction, angularRadius, visibleFraction } = lights[0];
  return { frame, direction, angularRadius, visibleFraction, intensity: lights.reduce((sum, l) => sum + l.intensity, 0) };
}

/**
 * Visible fraction of a star's disc of angular radius `a`, seen past an occluding disc of angular radius `b`
 * whose centre is `c` away on the sky (all in radians). Small-angle: the discs are treated as flat circles,
 * so this is 1 − (overlap area) / (π a²). Handles no overlap, partial, annular and total eclipses.
 */
export function visibleDiscFraction(a: number, b: number, c: number): number {
  if (a <= 0) return 1;
  const d = Math.abs(c);
  if (b <= 0 || d >= a + b) return 1;
  if (d <= b - a) return 0; // the occluder covers the whole disc
  if (d <= a - b) return 1 - (b * b) / (a * a); // annular: the occluder sits wholly inside the disc
  const overlap = circleOverlap(a, b, d);
  return Math.min(1, Math.max(0, 1 - overlap / (Math.PI * a * a)));
}

/** Area shared by circles of radii r1 and r2 whose centres are d apart, when they partly overlap. */
function circleOverlap(r1: number, r2: number, d: number): number {
  const clamp = (x: number) => Math.min(1, Math.max(-1, x));
  const alpha = Math.acos(clamp((d * d + r1 * r1 - r2 * r2) / (2 * d * r1)));
  const beta = Math.acos(clamp((d * d + r2 * r2 - r1 * r1) / (2 * d * r2)));
  const kite = Math.sqrt(Math.max(0, (-d + r1 + r2) * (d + r1 - r2) * (d - r1 + r2) * (d + r1 + r2)));
  return r1 * r1 * alpha + r2 * r2 * beta - kite / 2;
}

/**
 * Visible fraction of a star (centre, radius) from `eye`, past one occluding sphere. Only an occluder nearer than
 * the star counts. An eye inside the occluder (standing on it, say) sees it as covering half the sky: the star
 * shows only above its horizon.
 */
export function visibleFractionPast(eye: Vec3, starCentre: Vec3, starRadius: number, occluderCentre: Vec3, occluderRadius: number): number {
  const toStar = sub(starCentre, eye);
  const toOccluder = sub(occluderCentre, eye);
  const starDistance = length(toStar);
  const occluderDistance = length(toOccluder);
  if (occluderDistance - occluderRadius >= starDistance) return 1; // behind the star
  const a = Math.asin(Math.min(1, starRadius / starDistance));
  const b = occluderDistance <= occluderRadius ? Math.PI / 2 : Math.asin(occluderRadius / occluderDistance);
  const c = Math.atan2(length(cross(toStar, toOccluder)), dot(toStar, toOccluder));
  return visibleDiscFraction(a, b, c);
}
