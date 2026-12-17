// Sunlight at the player: where the system's star is, how bright it is there, and how much of its disc the
// system's spherical bodies hide (eclipses). Pure functions on frame data; no rendering.

import { add, conjugate, cross, dot, length, rotate, scale, sub, type Vec3 } from "../math/vec";
import type { FrameInfo } from "../net/protocol";
import type { Pose } from "./frames";

/** One astronomical unit (m). */
export const AU = 1.496e11;
/** The Sun's luminosity (W): with AU it sets the flux that counts as intensity 1. */
export const SOLAR_LUMINOSITY = 3.828e26;
/** Flux of a solar-luminosity star at 1 AU (W/m², about 1361): intensity 1. */
export const SOLAR_FLUX_1AU = SOLAR_LUMINOSITY / (4 * Math.PI * AU * AU);

export interface Sunlight {
  direction: Vec3;
  intensity: number;
  /** Angular radius of the light's disc as seen by the player (rad). */
  angularRadius: number;
  /** Fraction of the disc not hidden by other bodies (0–1); `intensity` already includes it. */
  visibleFraction: number;
}

/**
 * Light from the system's luminous bodies at the player: `direction` is a unit vector toward the light, in the
 * player's frame axes; `intensity` is 1 for unobstructed sunlight at 1 AU, scaling with inverse square and
 * multiplied by the visible fraction of the star's disc. Null if there is no light source.
 *
 * With several stars, `direction`, `angularRadius` and `visibleFraction` are the brightest one's as it reaches
 * the player, and `intensity` sums them all.
 */
export function sunlight(frames: FrameInfo[], poses: Map<string, Pose>, playerFrame: string, playerPosition: Vec3): Sunlight | null {
  const frame = poses.get(playerFrame);
  if (!frame) return null;
  // Root coordinates: positions run to ~1e11 m, fine in doubles; every direction below is a difference first.
  const eye = add(frame.position, rotate(frame.orientation, playerPosition));
  const spheres = frames.flatMap((f) => {
    const pose = poses.get(f.id);
    return f.body && pose ? [{ id: f.id, centre: pose.position, radius: f.body.radius, luminosity: f.body.luminosity ?? 0 }] : [];
  });

  let best: Sunlight | null = null;
  let total = 0;
  for (const star of spheres) {
    if (star.luminosity <= 0) continue;
    const toStar = sub(star.centre, eye);
    const distance = length(toStar);
    if (distance <= star.radius) continue; // inside the star: no sensible direction
    const occluders = spheres.filter((s) => s.id !== star.id);
    const visible = occluders.reduce((v, o) => v * visibleFractionPast(eye, star.centre, star.radius, o.centre, o.radius), 1);
    const intensity = (star.luminosity / (4 * Math.PI * distance * distance) / SOLAR_FLUX_1AU) * visible;
    total += intensity;
    const light: Sunlight = {
      direction: rotate(conjugate(frame.orientation), scale(toStar, 1 / distance)),
      intensity,
      angularRadius: Math.asin(star.radius / distance),
      visibleFraction: visible,
    };
    if (!best || intensity > best.intensity || (best.intensity === 0 && intensity === 0 && visible > best.visibleFraction)) best = light;
  }
  return best && { ...best, intensity: total };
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
