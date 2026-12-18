// Where to draw the system's bodies (planets, moons, other stars) as seen from the camera. They are up to AU
// away, far beyond the camera's far plane and single precision, so each is an impostor: a sphere at a fixed
// render distance along its true direction, scaled so it subtends its true angle. Pure functions; no rendering.

import { add, conjugate, length, rotate, scale, sub, type Vec3 } from "../math/vec";
import type { BodyInfo, FrameInfo } from "../net/protocol";
import { blackbodyColour, SOLAR_TEMPERATURE } from "./blackbody";
import type { Pose } from "./frames";
import { visibleFractionPast } from "./sunlight";

/** Distance from the camera at which body impostors are drawn (m): inside the sun disc (1400) and the stars (1500). */
export const BODY_DISTANCE = 1200;
/**
 * A body whose frame has a model (an asteroid with a station on it) is drawn as that model when nearer than this (m),
 * not as an impostor: inside the camera's far plane (10 km), less the model's own size.
 */
export const MODEL_RANGE = 6000;

export interface BodyImpostor {
  /** The body's frame. */
  id: string;
  body: BodyInfo;
  /** Unit vector from the camera toward the body's centre, in the player's frame axes. */
  direction: Vec3;
  /** True distance from the camera to the body's centre (m). */
  distance: number;
  /** Angular radius as seen from the camera (rad). */
  angularRadius: number;
  /** Where to draw the impostor's centre, relative to the camera, in the player's frame axes. */
  position: Vec3;
  /** The impostor sphere's radius: subtends `angularRadius` from `BODY_DISTANCE`. */
  radius: number;
}

/**
 * A sphere of true radius `radius` at true distance `distance`, scaled to sit `renderDistance` away. Scaling the
 * distance and the radius by the same factor keeps the sphere's outline exactly: sin(angular radius) = r / d.
 */
export function impostorRadius(radius: number, distance: number, renderDistance = BODY_DISTANCE): number {
  return renderDistance * Math.min(1, radius / distance);
}

/**
 * Impostors for every frame with a body, seen from `camera` (a point in the player's frame, whose root pose is
 * `here`), sorted far to near: draw them in this order so nearer bodies cover farther ones. Skipped: `exclude`
 * (the stars the sun discs already draw), bodies the camera is inside, bodies with a model within MODEL_RANGE (the
 * model is drawn instead), and bodies wholly hidden behind a star
 * (impostors are drawn over the sun disc, so one behind it would wrongly show).
 */
export function bodyImpostors(
  frames: readonly FrameInfo[],
  poses: ReadonlyMap<string, Pose>,
  here: Pose,
  camera: Vec3,
  exclude: Iterable<string> = [],
  renderDistance = BODY_DISTANCE,
): BodyImpostor[] {
  // Root coordinates, in doubles: positions run to ~1e11 m; every direction is a difference first.
  const eye = add(here.position, rotate(here.orientation, camera));
  const toPlayer = conjugate(here.orientation);
  const spheres = frames.flatMap((f) => {
    const pose = poses.get(f.id);
    return f.body && pose ? [{ id: f.id, body: f.body, centre: pose.position, model: f.model !== null }] : [];
  });
  const stars = spheres.filter((s) => (s.body.luminosity ?? 0) > 0);

  const excluded = new Set(exclude);
  const out: BodyImpostor[] = [];
  for (const s of spheres) {
    if (excluded.has(s.id)) continue;
    const offset = sub(s.centre, eye);
    const distance = length(offset);
    if (!(distance > s.body.radius)) continue; // inside it (or at its centre): no outline to draw
    if (s.model && distance < MODEL_RANGE) continue; // near enough to see the real thing
    const hidden = stars.some(
      (star) => star.id !== s.id && visibleFractionPast(eye, s.centre, s.body.radius, star.centre, star.body.radius) === 0,
    );
    if (hidden) continue;
    const direction = rotate(toPlayer, scale(offset, 1 / distance));
    out.push({
      id: s.id,
      body: s.body,
      direction,
      distance,
      angularRadius: Math.asin(s.body.radius / distance),
      position: scale(direction, renderDistance),
      radius: impostorRadius(s.body.radius, distance, renderDistance),
    });
  }
  return out.sort((a, b) => b.distance - a.distance);
}

/**
 * The bodies `frame` is on: those on it or its ancestors (a site hangs off a planet's surface frame, which hangs off
 * the planet's), nearest first.
 */
export function bodiesUnderfoot(frames: readonly FrameInfo[], frame: string): Set<string> {
  const byId = new Map(frames.map((f) => [f.id, f]));
  const out = new Set<string>();
  for (let f = byId.get(frame); f && !out.has(f.id); f = f.parent === null ? undefined : byId.get(f.parent)) {
    if (f.body) out.add(f.id);
  }
  return out;
}

/** Radius above which a body without light of its own is taken for a gas giant (m): well above any rocky world. */
export const GAS_GIANT_RADIUS = 1.5e7;

/**
 * A body's colour (RGB, 0–1): stars their colour temperature's (Sun-like when not given); others their own `colour`
 * if they carry one, else gas giants a hazy deep blue (canon for Goibniu, the only one named so far), rocky planets
 * and moons a grey-brown.
 */
export function bodyColour(body: BodyInfo): Vec3 {
  if ((body.luminosity ?? 0) > 0) return blackbodyColour(body.temperature ?? SOLAR_TEMPERATURE);
  if (body.colour) return body.colour;
  if (body.radius >= GAS_GIANT_RADIUS) return [0.35, 0.5, 0.85];
  return [0.55, 0.5, 0.45];
}
