// Orbit lines for the system's bodies, as seen from the camera. Bodies are fixed frames for now (no orbits until M3),
// so each line is the circle a body would follow about its parent: centred on the parent, in the parent's XY (orbital)
// plane, through the body. Pure functions; no rendering.

import { add, conjugate, rotate, sub, type Vec3 } from "../math/vec";
import type { FrameInfo } from "../net/protocol";
import { relativePose, type Pose } from "./frames";

/** Straight segments per orbit line: smooth at any zoom a window allows. */
export const ORBIT_SEGMENTS = 128;
/** An orbit smaller than this (radius, m) is not drawn: a body at its parent's centre, such as a system's main star. */
export const ORBIT_MIN_RADIUS = 1;

/**
 * One closed polyline per body that orbits a parent: ORBIT_SEGMENTS + 1 points (the first repeated at the end), each
 * relative to the eye and in the player's frame axes. `camera` is a point in the player's frame, whose root pose is
 * `here`; `poses` are root poses.
 */
export function orbitPaths(
  frames: readonly FrameInfo[],
  poses: ReadonlyMap<string, Pose>,
  here: Pose,
  camera: Vec3,
  segments = ORBIT_SEGMENTS,
): Vec3[][] {
  // Root coordinates, in doubles: every point is a difference from the eye before it shrinks to a direction.
  const eye = add(here.position, rotate(here.orientation, camera));
  const toPlayer = conjugate(here.orientation);
  const paths: Vec3[][] = [];
  for (const f of frames) {
    if (!f.body || !f.parent) continue;
    const pose = poses.get(f.id);
    const parent = poses.get(f.parent);
    if (!pose || !parent) continue;
    const [x, y, z] = relativePose(pose, parent).position;
    const radius = Math.hypot(x, y);
    if (!(radius >= ORBIT_MIN_RADIUS)) continue;
    const phase = Math.atan2(y, x);
    const path: Vec3[] = [];
    for (let i = 0; i <= segments; i++) {
      // Start at the body, so the line passes exactly through it.
      const a = phase + (2 * Math.PI * (i % segments)) / segments;
      const local: Vec3 = [radius * Math.cos(a), radius * Math.sin(a), z];
      const root = add(parent.position, rotate(parent.orientation, local));
      path.push(rotate(toPlayer, sub(root, eye)));
    }
    paths.push(path);
  }
  return paths;
}
