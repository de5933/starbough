// Wire protocol. Keep in sync with server/src/Starbough.Server/Networking/Messages.cs.
// Vectors are [x, y, z] and quaternions [x, y, z, w], relative to the entity's frame. Units: m, s, kg.

import type { Quat, Vec3 } from "../math/vec";

export const PROTOCOL_VERSION = 17;

/** A sphere on a frame's origin: it occludes light, and shines if it has a luminosity. */
export interface BodyInfo {
  /** Metres. */
  radius: number;
  /** Watts; absent for bodies that only occlude. */
  luminosity?: number;
  /** Effective temperature (K), the colour of a light source's light; absent: Sun-like. */
  temperature?: number;
  /** What to label it with; absent: the frame's id. */
  name?: string;
  /** Its surface's base colour (linear RGB, 0–1), matching its surface models' ground; absent: a default by kind. */
  colour?: Vec3;
}

export interface FrameInfo {
  id: string;
  parent: string | null;
  /** Spin relative to the parent frame, in its axes (rad/s). */
  angularVelocity: Vec3;
  model: string | null;
  body?: BodyInfo;
  /** A ship that flies itself between these stations, ordered from its pilot's seat. */
  autopilot?: StationInfo[];
}

/** A station a self-flying ship serves: its frame and the name the pilot sees. */
export interface StationInfo {
  frame: string;
  name: string;
}

/**
 * A self-flying ship's autopilot: `phase` (docked, undocking, waiting, turning, burning, coasting, approaching,
 * docking), the `station` it is docked at or bound for, and in flight when the phase ends and when it docks (world time).
 */
export interface AutopilotState {
  frame: string;
  phase: string;
  station: string;
  phaseEnds?: number;
  arrival?: number;
}

export interface PlayerInfo {
  frame: string;
  height: number;
  radius: number;
  /** Eye position above the body centre, along up. */
  eyeOffset: number;
  facing: Vec3;
}

/** A world the server hosts (one star system), as listed in the world menu. */
export interface WorldInfo {
  id: string;
  name: string;
}

/** A fast travel point in the current world: `travel` with its id puts the player there. */
export interface TravelPointInfo {
  id: string;
  name: string;
  /** The frame the point is in. */
  frame: string;
}

/**
 * Sent on connect and again on every world change (joinWorld): the client resets everything on each one.
 * `world` is the current world's id; `worlds` every world in menu order; `travelPoints` the current world's.
 */
export interface HelloMessage {
  type: "hello";
  clientId: string;
  tickRate: number;
  protocolVersion: number;
  playerId: string;
  world: string;
  worlds: WorldInfo[];
  travelPoints: TravelPointInfo[];
  system: { name: string; frames: FrameInfo[] };
  player: PlayerInfo;
}

export type CharacterMode = "walking" | "climbing" | "floating" | "seated";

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
  /**
   * The last time the server set the player's view (fast travel, sitting down): `seq` counts those times in this
   * world (absent before the first), `facing` is the look direction it set, in the axes of `frame`. A new `seq` means
   * "snap the view to `facing`": a teleport is a jump, not a reparent, and a seat turns you to face its way.
   */
  teleport?: TeleportInfo;
  /** The body's heading (unit, perpendicular to `up`; seated, the seat's way), in the axes of `frame`. */
  facing?: Vec3;
  /** Where the player looks (unit), in the axes of `frame`: the avatar's head turns to it. */
  look?: Vec3;
  /** In a self-flying ship's pilot's seat: the ship's frame. */
  piloting?: string;
  // Crates
  size?: Vec3;
  /** Where the crate would have landed without Coriolis, and the surface normal there. */
  plumb?: Vec3;
  plumbNormal?: Vec3;
}

export interface TeleportInfo {
  seq: number;
  facing: Vec3;
}

/** A frame's pose relative to its parent, in the parent's axes. */
export interface FramePose {
  id: string;
  position: Vec3;
  orientation: Quat;
}

/** A sliding door (a `-door` node of its frame's model, named without the suffix): `open` runs 0 (shut) to 1. */
export interface DoorState {
  id: string;
  frame: string;
  open: number;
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
  doors: DoorState[];
  autopilots: AutopilotState[];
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
  /** Held (Shift): walk at sprint speed (v13). */
  sprint: boolean;
  /** One-shot (left mouse button): throw what the player is holding along the view. */
  throw: boolean;
  frame: string;
  /**
   * The last teleport `seq` this client has applied (0 before any). While it is behind the server's, the server
   * ignores `view` and `viewUp` (they predate the teleport) and keeps the facing it set.
   */
  teleport?: number;
}

/** Moves the world-wide time warp one rung along the server's ladder: `step` > 0 faster, < 0 slower. */
export interface TimeWarpMessage {
  type: "timeWarp";
  step: number;
}

/** Leaves the current world for another (by id): the server answers with a fresh hello. Unknown ids are ignored. */
export interface JoinWorldMessage {
  type: "joinWorld";
  world: string;
}

/** Teleports the player to a fast travel point (by id) in the current world. Unknown ids are ignored. */
export interface TravelMessage {
  type: "travel";
  point: string;
}

/** From a self-flying ship's pilot's seat: fly to `station` (a frame id among the ship's stations). */
export interface SetCourseMessage {
  type: "setCourse";
  station: string;
}

/**
 * Puts the player back where the client last saved it (ui/session.ts): body centre `position` in `frame` (the current
 * world's), body `orientation` and `facing` in its axes. The server refuses unsafe spots, leaving the player put.
 */
export interface ResumeMessage {
  type: "resume";
  frame: string;
  position: Vec3;
  orientation: Quat;
  facing: Vec3;
}

export type ClientMessage = PingMessage | InputMessage | TimeWarpMessage | JoinWorldMessage | TravelMessage | SetCourseMessage | ResumeMessage;

type Obj = Record<string, unknown>;
const isObject = (v: unknown): v is Obj => typeof v === "object" && v !== null && !Array.isArray(v);
const isNumber = (v: unknown): v is number => typeof v === "number" && Number.isFinite(v);
const isString = (v: unknown): v is string => typeof v === "string";
const isTuple = (v: unknown, n: number): boolean => Array.isArray(v) && v.length === n && v.every(isNumber);
const isVec3 = (v: unknown): v is Vec3 => isTuple(v, 3);
const isQuat = (v: unknown): v is Quat => isTuple(v, 4);
const MODES: readonly string[] = ["walking", "climbing", "floating", "seated"];

function parseBody(v: unknown): BodyInfo | null {
  if (!isObject(v) || !isNumber(v.radius) || v.radius <= 0) return null;
  const body: BodyInfo = { radius: v.radius };
  if (v.luminosity !== undefined && v.luminosity !== null) {
    if (!isNumber(v.luminosity) || v.luminosity < 0) return null;
    body.luminosity = v.luminosity;
  }
  if (v.temperature !== undefined && v.temperature !== null) {
    if (!isNumber(v.temperature) || v.temperature <= 0) return null;
    body.temperature = v.temperature;
  }
  if (isString(v.name)) body.name = v.name;
  if (v.colour !== undefined && v.colour !== null) {
    if (!isVec3(v.colour) || v.colour.some((c) => c < 0 || c > 1)) return null;
    body.colour = v.colour;
  }
  return body;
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
  if (v.autopilot !== undefined && v.autopilot !== null) {
    const stations = parseAll(v.autopilot, parseStation);
    if (!stations) return null;
    frame.autopilot = stations;
  }
  return frame;
}

function parseStation(v: unknown): StationInfo | null {
  return isObject(v) && isString(v.frame) && isString(v.name) ? { frame: v.frame, name: v.name } : null;
}

function parseAutopilot(v: unknown): AutopilotState | null {
  if (!isObject(v) || !isString(v.frame) || !isString(v.phase) || !isString(v.station)) return null;
  const state: AutopilotState = { frame: v.frame, phase: v.phase, station: v.station };
  if (isNumber(v.phaseEnds)) state.phaseEnds = v.phaseEnds;
  if (isNumber(v.arrival)) state.arrival = v.arrival;
  return state;
}

function parseWorldInfo(v: unknown): WorldInfo | null {
  return isObject(v) && isString(v.id) && isString(v.name) ? { id: v.id, name: v.name } : null;
}

function parseTravelPoint(v: unknown): TravelPointInfo | null {
  return isObject(v) && isString(v.id) && isString(v.name) && isString(v.frame) ? { id: v.id, name: v.name, frame: v.frame } : null;
}

/** Parses every element of an array, or returns null if it is not an array or any element is malformed. */
function parseAll<T>(v: unknown, parse: (x: unknown) => T | null): T[] | null {
  if (!Array.isArray(v)) return null;
  const out = v.map(parse);
  return out.some((x) => x === null) ? null : (out as T[]);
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

function parseDoor(v: unknown): DoorState | null {
  if (!isObject(v)) return null;
  const { id, frame, open } = v;
  return isString(id) && isString(frame) && isNumber(open) ? { id, frame, open } : null;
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
  if (isObject(v.teleport) && isNumber(v.teleport.seq) && isVec3(v.teleport.facing)) {
    entity.teleport = { seq: v.teleport.seq, facing: v.teleport.facing };
  }
  if (isVec3(v.facing)) entity.facing = v.facing;
  if (isVec3(v.look)) entity.look = v.look;
  if (isString(v.piloting)) entity.piloting = v.piloting;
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
      const { clientId, tickRate, protocolVersion, playerId, world, system } = data;
      const player = parsePlayerInfo(data.player);
      if (!isString(clientId) || !isNumber(tickRate) || !isNumber(protocolVersion) || !isString(playerId) || !isString(world)) return null;
      if (!player || !isObject(system) || !isString(system.name)) return null;
      const frames = parseAll(system.frames, parseFrame);
      const worlds = parseAll(data.worlds, parseWorldInfo);
      const travelPoints = parseAll(data.travelPoints, parseTravelPoint);
      if (!frames || !worlds || !travelPoints) return null;
      return {
        type: "hello",
        clientId,
        tickRate,
        protocolVersion,
        playerId,
        world,
        worlds,
        travelPoints,
        system: { name: system.name, frames },
        player,
      };
    }
    case "snapshot": {
      if (!isNumber(data.tick) || !isNumber(data.time) || !Array.isArray(data.entities) || !Array.isArray(data.frames)) return null;
      if (!isNumber(data.warp) || !isNumber(data.warpRequested)) return null;
      const entities = data.entities.map(parseEntity);
      const frames = data.frames.map(parseFramePose);
      const doors = parseAll(data.doors, parseDoor);
      const autopilots = parseAll(data.autopilots, parseAutopilot);
      if (entities.some((e) => e === null) || frames.some((f) => f === null) || !doors || !autopilots) return null;
      return {
        type: "snapshot",
        tick: data.tick,
        time: data.time,
        warp: data.warp,
        warpRequested: data.warpRequested,
        frames: frames as FramePose[],
        entities: entities as EntityState[],
        doors,
        autopilots,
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
