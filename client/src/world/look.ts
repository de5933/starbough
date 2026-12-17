import {
  anyPerpendicular,
  cross,
  dot,
  normalize,
  projectOnPlane,
  quatFromBasis,
  rotateAbout,
  scale,
  type Quat,
  type Vec3,
} from "../math/vec";

/** Largest pitch away from the horizon, so the view never flips over the up axis. */
const MAX_PITCH = (85 * Math.PI) / 180;

/**
 * Applies mouse yaw/pitch (radians) to a view direction relative to the current up.
 * Yaw turns about up; pitch tilts toward up, clamped short of straight up or down.
 */
export function applyLook(view: Vec3, up: Vec3, yaw: number, pitch: number): Vec3 {
  let heading = normalize(projectOnPlane(view, up));
  if (heading[0] === 0 && heading[1] === 0 && heading[2] === 0) heading = anyPerpendicular(up);
  const currentPitch = Math.asin(Math.max(-1, Math.min(1, dot(normalize(view), up))));
  heading = normalize(rotateAbout(heading, up, -yaw));
  const p = Math.max(-MAX_PITCH, Math.min(MAX_PITCH, currentPitch - pitch));
  const right = normalize(cross(heading, up));
  return normalize(rotateAbout(heading, right, p));
}

/**
 * Carries the view along when up turns (walking round the ring or hub): rotate it by the same
 * minimal rotation that takes the old up to the new one, so looking ahead stays looking ahead.
 */
export function transportView(view: Vec3, fromUp: Vec3, toUp: Vec3): Vec3 {
  const axis = cross(fromUp, toUp);
  const s = Math.hypot(...axis);
  if (s < 1e-9) return view;
  const angle = Math.atan2(s, dot(fromUp, toUp));
  return normalize(rotateAbout(view, scale(axis, 1 / s), angle));
}

/**
 * Keeps the view sensible when up changes (walking round the ring, climbing the spoke):
 * the same pitch relative to the new up, heading carried over.
 */
export function reorientView(view: Vec3, up: Vec3): Vec3 {
  return applyLook(view, up, 0, 0);
}

/** Camera orientation (right-handed: camera looks down local −Z, local +Y is up). */
export function cameraRotation(view: Vec3, up: Vec3): Quat {
  const back = normalize([-view[0], -view[1], -view[2]]);
  const right = normalize(cross(up, back));
  const trueUp = cross(back, right);
  return quatFromBasis(right, trueUp, back);
}

/** Heading on the floor plane, for the avatar's facing. */
export function headingOf(view: Vec3, up: Vec3): Vec3 {
  const h = normalize(projectOnPlane(view, up));
  return h[0] === 0 && h[1] === 0 && h[2] === 0 ? anyPerpendicular(up) : h;
}

/**
 * Six-degree-of-freedom look for zero g: yaw about the camera's own up, pitch about its right (no clamp),
 * roll about the view (positive = clockwise as seen by the player). Returns the new view and camera up.
 */
export function freeLook(view: Vec3, up: Vec3, yaw: number, pitch: number, roll: number): [Vec3, Vec3] {
  let v = normalize(view);
  let u = normalize(projectOnPlane(up, v));
  if (u[0] === 0 && u[1] === 0 && u[2] === 0) u = anyPerpendicular(v);
  v = rotateAbout(v, u, -yaw);
  const right = normalize(cross(v, u));
  v = normalize(rotateAbout(v, right, -pitch));
  u = normalize(rotateAbout(u, right, -pitch));
  u = normalize(rotateAbout(u, v, roll));
  return [v, u];
}

/** Camera up for walking: gravity's up, rolled by <paramref name="roll"/> radians about the view. */
export function rolledUp(view: Vec3, up: Vec3, roll: number): Vec3 {
  return normalize(rotateAbout(up, normalize(view), roll));
}
