// Wire protocol. Keep in sync with server/src/Starbough.Server/Networking/Messages.cs.
// Vectors are [x, y, z] and quaternions [x, y, z, w], relative to the entity's frame. Units: m, s, kg.

import type { Quat, Vec3 } from "../math/vec";

export const PROTOCOL_VERSION = 7;

/** A sphere on a frame's origin: it occludes light, and shines if it has a luminosity. */
export interface BodyInfo {
  /** Metres. */
  radius: number;
  /** Watts; absent for bodies that only occlude. */
  luminosity?: number;
}

export interface FrameInfo {
  id: string;
  parent: string | null;
  /** Spin relative to the parent frame, in its axes (rad/s). */
  angularVelocity: Vec3;
  model: string | null;
  body?: BodyInfo;
}

export interface PlayerInfo {
  frame: string;
  height: number;
  radius: number;
  /** Eye position above the body centre, along up. */
  eyeOffset: number;
  facing: Vec3;
}

export interface HelloMessage {
  type: "hello";
  clientId: string;
  tickRate: number;
  protocolVersion: number;
  playerId: string;
  system: { name: string; frames: FrameInfo[] };
  player: PlayerInfo;
}

export type CharacterMode = "walking" | "climbing" | "floating";

/** Apparent gravity split into terms (m/s², frame axes). `translational` is the frame's thrust (−a); `euler` is −ω̇ × r. */
export interface GravityInfo {
  total: Vec3;
  centrifugal: Vec3;
  coriolis: Vec3;
  gravitational: Vec3;
  translational: Vec3;
  euler: Vec3;
}

export interface EntityState {
  id: string;
  kind: "player" | "crate";
  frame: string;
  position: Vec3;
  velocity: Vec3;
  orientation: Quat;
  // Players
  up?: Vec3;
  mode?: CharacterMode;
  grounded?: boolean;
  /** What the interact key would do right now, e.g. "Climb ladder". Absent when nothing. */
  interaction?: string;
  crouching?: boolean;
  /** Current body height and eye offset above the body centre (they shrink when crouching). */
  height?: number;
  eyeOffset?: number;
  gravity?: GravityInfo;
  // Crates
  size?: Vec3;
  /** Where the crate would have landed without Coriolis, and the surface normal there. */
  plumb?: Vec3;
  plumbNormal?: Vec3;
}

/** A frame's pose relative to its parent, in the parent's axes. */
export interface FramePose {
  id: string;
  position: Vec3;
  orientation: Quat;
}

/**
 * `tick` counts real server ticks (at the hello's `tickRate`); `time` is world time, which runs `warp`
 * times faster. `warpRequested` is the warp players asked for (higher than `warp` when the server caps it to keep up).
 */
export interface SnapshotMessage {
  type: "snapshot";
  tick: number;
  time: number;
  warp: number;
  warpRequested: number;
  frames: FramePose[];
  entities: EntityState[];
}

export interface PongMessage {
  type: "pong";
  clientTime: number;
  serverTime: number;
}

export type ServerMessage = HelloMessage | SnapshotMessage | PongMessage;

export interface PingMessage {
  type: "ping";
  clientTime: number;
}

/**
 * Player intent. Axes in [-1, 1]; `up` fires the RCS thrusters (or climbs on a ladder).
 * Actions are one-shot: true once per press. `viewUp` is the camera's up (it matters when rolled while
 * floating); `thrust` is the RCS strength in m/s² (the server clamps it). `view` and `viewUp` are in the
 * axes of `frame`: the player's frame as this client renders it, which can lag the server's after a reparent.
 */
export interface InputMessage {
  type: "input";
  forward: number;
  right: number;
  up: number;
  jump: boolean;
  interact: boolean;
  drop: boolean;
  view: Vec3;
  viewUp: Vec3;
  thrust: number;
  /** Held state: the client toggles it with C. */
  crouch: boolean;
  /** Held (X): the RCS works against the player's motion instead of along the axes. */
  brake: boolean;
  /** One-shot (left mouse button): throw what the player is holding along the view. */
  throw: boolean;
  frame: string;
}

/** Moves the world-wide time warp one rung along the server's ladder: `step` > 0 faster, < 0 slower. */
export interface TimeWarpMessage {
  type: "timeWarp";
  step: number;
}

export type ClientMessage = PingMessage | InputMessage | TimeWarpMessage;

type Obj = Record<string, unknown>;
const isObject = (v: unknown): v is Obj => typeof v === "object" && v !== null && !Array.isArray(v);
const isNumber = (v: unknown): v is number => typeof v === "number" && Number.isFinite(v);
const isString = (v: unknown): v is string => typeof v === "string";
const isTuple = (v: unknown, n: number): boolean => Array.isArray(v) && v.length === n && v.every(isNumber);
const isVec3 = (v: unknown): v is Vec3 => isTuple(v, 3);
const isQuat = (v: unknown): v is Quat => isTuple(v, 4);
const MODES: readonly string[] = ["walking", "climbing", "floating"];

function parseBody(v: unknown): BodyInfo | null {
  if (!isObject(v) || !isNumber(v.radius) || v.radius <= 0) return null;
  if (v.luminosity === undefined || v.luminosity === null) return { radius: v.radius };
  return isNumber(v.luminosity) && v.luminosity >= 0 ? { radius: v.radius, luminosity: v.luminosity } : null;
}

function parseFrame(v: unknown): FrameInfo | null {
  if (!isObject(v) || !isString(v.id) || !isVec3(v.angularVelocity)) return null;
  const frame: FrameInfo = {
    id: v.id,
    parent: isString(v.parent) ? v.parent : null,
    angularVelocity: v.angularVelocity,
    model: isString(v.model) ? v.model : null,
  };
  if (v.body !== undefined && v.body !== null) {
    const body = parseBody(v.body);
    if (!body) return null;
    frame.body = body;
  }
  return frame;
}

function parsePlayerInfo(v: unknown): PlayerInfo | null {
  if (!isObject(v)) return null;
  const { frame, height, radius, eyeOffset, facing } = v;
  return isString(frame) && isNumber(height) && isNumber(radius) && isNumber(eyeOffset) && isVec3(facing)
    ? { frame, height, radius, eyeOffset, facing }
    : null;
}

function parseGravity(v: unknown): GravityInfo | null {
  if (!isObject(v)) return null;
  const { total, centrifugal, coriolis, gravitational, translational, euler } = v;
  return isVec3(total) && isVec3(centrifugal) && isVec3(coriolis) && isVec3(gravitational) && isVec3(translational) && isVec3(euler)
    ? { total, centrifugal, coriolis, gravitational, translational, euler }
    : null;
}

function parseFramePose(v: unknown): FramePose | null {
  if (!isObject(v)) return null;
  const { id, position, orientation } = v;
  return isString(id) && isVec3(position) && isQuat(orientation) ? { id, position, orientation } : null;
}

function parseEntity(v: unknown): EntityState | null {
  if (!isObject(v)) return null;
  const { id, kind, frame, position, velocity, orientation } = v;
  if (!isString(id) || (kind !== "player" && kind !== "crate") || !isString(frame)) return null;
  if (!isVec3(position) || !isVec3(velocity) || !isQuat(orientation)) return null;
  const entity: EntityState = { id, kind, frame, position, velocity, orientation };
  if (isVec3(v.up)) entity.up = v.up;
  if (isString(v.mode) && MODES.includes(v.mode)) entity.mode = v.mode as CharacterMode;
  if (typeof v.grounded === "boolean") entity.grounded = v.grounded;
  if (isString(v.interaction)) entity.interaction = v.interaction;
  if (typeof v.crouching === "boolean") entity.crouching = v.crouching;
  if (isNumber(v.height)) entity.height = v.height;
  if (isNumber(v.eyeOffset)) entity.eyeOffset = v.eyeOffset;
  const gravity = parseGravity(v.gravity);
  if (gravity) entity.gravity = gravity;
  if (isVec3(v.size)) entity.size = v.size;
  if (isVec3(v.plumb)) entity.plumb = v.plumb;
  if (isVec3(v.plumbNormal)) entity.plumbNormal = v.plumbNormal;
  return entity;
}

/** Parses and validates a server message. Returns null for anything malformed or unknown. */
export function parseServerMessage(raw: string): ServerMessage | null {
  let data: unknown;
  try {
    data = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!isObject(data)) return null;

  switch (data.type) {
    case "hello": {
      const { clientId, tickRate, protocolVersion, playerId, system } = data;
      const player = parsePlayerInfo(data.player);
      if (!isString(clientId) || !isNumber(tickRate) || !isNumber(protocolVersion) || !isString(playerId)) return null;
      if (!player || !isObject(system) || !isString(system.name) || !Array.isArray(system.frames)) return null;
      const frames = system.frames.map(parseFrame);
      if (frames.some((f) => f === null)) return null;
      return {
        type: "hello",
        clientId,
        tickRate,
        protocolVersion,
        playerId,
        system: { name: system.name, frames: frames as FrameInfo[] },
        player,
      };
    }
    case "snapshot": {
      if (!isNumber(data.tick) || !isNumber(data.time) || !Array.isArray(data.entities) || !Array.isArray(data.frames)) return null;
      if (!isNumber(data.warp) || !isNumber(data.warpRequested)) return null;
      const entities = data.entities.map(parseEntity);
      const frames = data.frames.map(parseFramePose);
      if (entities.some((e) => e === null) || frames.some((f) => f === null)) return null;
      return {
        type: "snapshot",
        tick: data.tick,
        time: data.time,
        warp: data.warp,
        warpRequested: data.warpRequested,
        frames: frames as FramePose[],
        entities: entities as EntityState[],
      };
    }
    case "pong":
      return isNumber(data.clientTime) && isNumber(data.serverTime)
        ? { type: "pong", clientTime: data.clientTime, serverTime: data.serverTime }
        : null;
    default:
      return null;
  }
}

/**
 * If <paramref name="raw"/> is a hello from a server speaking another protocol version, returns that
 * version (or 0 when it has none). Lets the client say "restart the server" instead of showing nothing.
 */
export function incompatibleServerVersion(raw: string): number | null {
  try {
    const data: unknown = JSON.parse(raw);
    if (!isObject(data) || data.type !== "hello") return null;
    const version = isNumber(data.protocolVersion) ? data.protocolVersion : 0;
    return version === PROTOCOL_VERSION ? null : version;
  } catch {
    return null;
  }
}

export function serializeClientMessage(message: ClientMessage): string {
  return JSON.stringify(message);
}
