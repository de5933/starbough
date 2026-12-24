// How a body's surface is turned, and what it looks like from too far off to see it. Pure functions; no rendering.

import { anyPerpendicular, cross, dot, length, normalize, quatFromBasis, rotateAbout, scale, sub, type Quat, type Vec3 } from "../math/vec";
import type { SurfaceInfo } from "../net/protocol";

/** Altitude, in radii, under which a body is drawn plain: there its map is only blur, and its site's ground has its own. */
export const PLAIN_ALTITUDE = 0.02;

/**
 * The root-frame orientation of a body's surface (its pole local +Z) at world time `time` (s): turning once a `day`
 * clockwise seen from +Z, as the planets orbit, or `locked` with local +X toward the parent, `toParent` away (root axes).
 */
export function surfaceOrientation(surface: Pick<SurfaceInfo, "tilt" | "day" | "locked">, toParent: Vec3, time: number): Quat {
  const tilt = (surface.tilt * Math.PI) / 180;
  const pole: Vec3 = [0, -Math.sin(tilt), Math.cos(tilt)];
  let x: Vec3 = [1, 0, 0]; // square to the pole, which tilts about it
  if (surface.locked) {
    const across = sub(toParent, scale(pole, dot(toParent, pole)));
    x = length(across) > 1e-9 * length(toParent) ? normalize(across) : anyPerpendicular(pole);
  } else if (surface.day) {
    x = rotateAbout(x, pole, (-2 * Math.PI * (time % surface.day)) / surface.day);
  }
  return quatFromBasis(x, cross(pole, x), pole);
}

/** A surface's overall colour (linear RGB), for a body too small on the sky to show its map. */
export function surfaceMeanColour(surface: SurfaceInfo): Vec3 {
  const [a, b] = surface.colours;
  return [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2, (a[2] + b[2]) / 2];
}
