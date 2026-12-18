// The player's session, saved in a browser cookie every second: where they are (world, frame, position, body
// orientation, facing and view) and the client's toggles. The toggles are restored on load.

import type { Quat, Vec3 } from "../math/vec";

export const SESSION_COOKIE = "starbough-session";
/** How often the session is saved (ms). */
export const SESSION_SAVE_INTERVAL = 1000;
/** How long the cookie lasts (s): a year. */
const MAX_AGE = 365 * 24 * 3600;

/** The client's on/off settings and dials. */
export interface Toggles {
  labels: boolean;
  orbits: boolean;
  flashlight: boolean;
  effects: boolean;
  /** Axis gizmo: the star system's axes (true) or the local frame's. */
  systemAxes: boolean;
  /** Camera distance behind the eye (m); 0 is first person. */
  zoom: number;
  /** RCS strength (m/s²). */
  thrust: number;
}

/** Where the player is, in their frame's coordinates and axes. */
export interface Place {
  world: string;
  frame: string;
  position: Vec3;
  /** The body's orientation. */
  orientation: Quat;
  /** The body's heading (unit, perpendicular to up). */
  facing: Vec3;
  /** Where the camera looks (unit) and its up. */
  view: Vec3;
  viewUp: Vec3;
}

export interface Session {
  version: 1;
  /** When it was saved (ms since the epoch). */
  saved: number;
  place?: Place;
  toggles: Toggles;
}

const isNumber = (v: unknown): v is number => typeof v === "number" && Number.isFinite(v);
const isBool = (v: unknown): v is boolean => typeof v === "boolean";
const isString = (v: unknown): v is string => typeof v === "string" && v.length > 0 && v.length <= 64;
const isTuple = (v: unknown, n: number): boolean => Array.isArray(v) && v.length === n && v.every(isNumber);

/** The cookie's value for a session: URI-encoded JSON. */
export function encodeSession(session: Session): string {
  return encodeURIComponent(JSON.stringify(session));
}

/** A session from a cookie's value, or null if it is missing, malformed or from another version. */
export function decodeSession(value: string | null | undefined): Session | null {
  if (!value) return null;
  let data: unknown;
  try {
    data = JSON.parse(decodeURIComponent(value));
  } catch {
    return null;
  }
  if (typeof data !== "object" || data === null) return null;
  const s = data as Record<string, unknown>;
  const t = s.toggles as Record<string, unknown> | undefined;
  if (s.version !== 1 || !isNumber(s.saved) || typeof t !== "object" || t === null) return null;
  if (!isBool(t.labels) || !isBool(t.orbits) || !isBool(t.flashlight) || !isBool(t.effects) || !isBool(t.systemAxes)) return null;
  if (!isNumber(t.zoom) || !isNumber(t.thrust)) return null;
  const toggles: Toggles = {
    labels: t.labels,
    orbits: t.orbits,
    flashlight: t.flashlight,
    effects: t.effects,
    systemAxes: t.systemAxes,
    zoom: t.zoom,
    thrust: t.thrust,
  };
  const session: Session = { version: 1, saved: s.saved, toggles };
  const p = s.place as Record<string, unknown> | undefined;
  if (
    typeof p === "object" && p !== null &&
    isString(p.world) && isString(p.frame) && isTuple(p.position, 3) && isTuple(p.orientation, 4) &&
    isTuple(p.facing, 3) && isTuple(p.view, 3) && isTuple(p.viewUp, 3)
  ) {
    session.place = {
      world: p.world,
      frame: p.frame,
      position: p.position as Vec3,
      orientation: p.orientation as Quat,
      facing: p.facing as Vec3,
      view: p.view as Vec3,
      viewUp: p.viewUp as Vec3,
    };
  }
  return session;
}

/** The value of cookie `name` in a `document.cookie` string, or null. */
export function cookieValue(cookies: string, name: string): string | null {
  for (const part of cookies.split(";")) {
    const at = part.indexOf("=");
    if (at > 0 && part.slice(0, at).trim() === name) return part.slice(at + 1).trim();
  }
  return null;
}

/** Writes the session cookie (a year's lifetime, this site only). */
export function saveSession(session: Session): void {
  document.cookie = `${SESSION_COOKIE}=${encodeSession(session)}; max-age=${MAX_AGE}; path=/; SameSite=Lax`;
}

/** The saved session, if there is a valid one. */
export function loadSession(): Session | null {
  return decodeSession(cookieValue(document.cookie, SESSION_COOKIE));
}
