// Wire protocol. Keep in sync with server/src/Starbough.Hosting/Messages.cs.
// Vectors are [x, y, z] and quaternions [x, y, z, w], relative to the entity's frame. Units: m, s, kg.

import type { Quat, Vec3 } from "../math/vec";

export const PROTOCOL_VERSION = 20;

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
  /** What it looks like from space; absent: a plain sphere. */
  surface?: SurfaceInfo;
  ring?: RingInfo;
}

export const SURFACE_TYPES = ["banded", "rocky", "ice", "eyeball", "veiled", "molten"] as const;

/**
 * What a body looks like from space. What the three `colours` (linear RGB) are depends on the type: see the server's
 * SurfaceEntry. `detail` (contrast), `craters`, `caps` (polar frost), `scar` (quarries) and `lights` run 0–1. It turns
 * once every `day` seconds (absent: not at all) about a pole `tilt` degrees off the root's +Z, or, `locked`, keeps its
 * local +X toward its parent.
 */
export interface SurfaceInfo {
  type: (typeof SURFACE_TYPES)[number];
  colours: readonly [Vec3, Vec3, Vec3];
  seed: number;
  detail: number;
  craters: number;
  caps: number;
  scar: number;
  lights: number;
  day?: number;
  locked: boolean;
  tilt: number;
  atmosphere?: { colour: Vec3; density: number };
}

/** A ring in the body's equator plane, `inner` to `outer` metres from its centre. */
export interface RingInfo {
  inner: number;
  outer: number;
  colour: Vec3;
  opacity: number;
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

/**
 * A system's background sky: its host galaxy's unresolved glow, the sum of `galaxy`'s components, and `stars` resolved
 * stars, a `clustered` fraction of them spread as the glow is and the rest evenly (the nearest stars), at effective
 * temperatures from `starTemperature[0]` to `[1]` (K). Every colour's saturation is scaled by `saturation` (1: the true
 * black-body colours, pale at these temperatures; more: a photograph's colour).
 */
export interface SkyInfo {
  stars: number;
  starTemperature: readonly [number, number];
  clustered: number;
  saturation: number;
  galaxy: GalaxyComponent[];
}

/**
 * An ellipsoidal Plummer sphere of stars, density ∝ (1 + m²)^−5/2 with m² = x² + y² + (z / axisRatio)² in core radii,
 * z along `pole` (the root frame's axes). `centre` is its centre as seen from the system: root frame axes, in core
 * radii. Its glow is `brightness` (the sky's emissive value) looking straight at the centre, in the colour of a black
 * body at `temperature` (K).
 */
export interface SpheroidComponent {
  type: "spheroid";
  centre: Vec3;
  pole: Vec3;
  axisRatio: number;
  brightness: number;
  temperature: number;
}

/**
 * A galaxy's thin disc, seen from off its plane. `centre` is its centre as seen from the system: root frame axes, in
 * disc radii (where its light ends); `pole` is square to it, and `axis` (made square to the pole) is the line its bar
 * lies along and its arms start from. Its light falls off as exp(−r / scaleLength), old stars at `temperature` (K);
 * `arms` spiral arms of young ones at `armTemperature` cross every circle at `pitch` degrees (its sign is the way they
 * wind) from the ends of a bar `bar` disc radii long each way (0: none), with `dust` (0–1) the depth of the dust lanes,
 * `knots` star-forming knots, and `hii` (0–1) the share of those pink with glowing gas. `brightness` is the emissive
 * value of its brightest point.
 */
export interface DiscComponent {
  type: "disc";
  centre: Vec3;
  pole: Vec3;
  axis: Vec3;
  scaleLength: number;
  brightness: number;
  temperature: number;
  arms: number;
  pitch: number;
  armTemperature: number;
  bar: number;
  dust: number;
  knots: number;
  hii: number;
}

export type GalaxyComponent = SpheroidComponent | DiscComponent;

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
  /** `sky` absent: a plain field of white stars. */
  system: { name: string; frames: FrameInfo[]; sky?: SkyInfo };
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

const isFraction = (v: unknown): v is number => isNumber(v) && v >= 0 && v <= 1;
const isColour = (v: unknown): v is Vec3 => isVec3(v) && v.every(isFraction);

function parseSurface(v: unknown): SurfaceInfo | null {
  if (!isObject(v)) return null;
  const { colours, seed, detail, craters, caps, scar, lights, day, locked, tilt, atmosphere: air } = v;
  const type = SURFACE_TYPES.find((t) => t === v.type);
  if (!type || !Array.isArray(colours) || colours.length !== 3 || !colours.every(isColour)) return null;
  if (!isNumber(seed) || !isFraction(detail) || !isFraction(craters) || !isFraction(caps) || !isFraction(scar) || !isFraction(lights)) return null;
  if (typeof locked !== "boolean" || !isNumber(tilt)) return null;
  const surface: SurfaceInfo = { type, colours: [colours[0], colours[1], colours[2]], seed, detail, craters, caps, scar, lights, locked, tilt };
  if (day !== undefined && day !== null) {
    if (!isNumber(day) || day <= 0) return null;
    surface.day = day;
  }
  if (air !== undefined && air !== null) {
    if (!isObject(air) || !isColour(air.colour) || !isFraction(air.density)) return null;
    surface.atmosphere = { colour: air.colour, density: air.density };
  }
  return surface;
}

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
  if (v.surface !== undefined && v.surface !== null) {
    const surface = parseSurface(v.surface);
    if (!surface) return null;
    body.surface = surface;
  }
  if (v.ring !== undefined && v.ring !== null) {
    const r = v.ring;
    if (!isObject(r) || !isNumber(r.inner) || !isNumber(r.outer) || r.inner < v.radius || r.outer <= r.inner || !isColour(r.colour) || !isFraction(r.opacity)) return null;
    body.ring = { inner: r.inner, outer: r.outer, colour: r.colour, opacity: r.opacity };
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

function parseSky(v: unknown): SkyInfo | null {
  if (!isObject(v) || !isNumber(v.stars) || !Number.isInteger(v.stars) || v.stars < 0) return null;
  if (!isNumber(v.clustered) || v.clustered < 0 || v.clustered > 1) return null;
  if (!isNumber(v.saturation) || v.saturation < 0) return null;
  const t = v.starTemperature;
  if (!Array.isArray(t) || t.length !== 2 || !t.every(isNumber) || !(t[0] > 0) || t[1] < t[0]) return null;
  const galaxy = parseAll(v.galaxy, parseGalaxyComponent);
  if (!galaxy) return null;
  return { stars: v.stars, starTemperature: [t[0], t[1]], clustered: v.clustered, saturation: v.saturation, galaxy };
}

function parseGalaxyComponent(v: unknown): GalaxyComponent | null {
  if (!isObject(v)) return null;
  if (v.type === "disc") return parseDisc(v);
  if (v.type !== "spheroid") return null;
  const { centre, pole, axisRatio, brightness, temperature } = v;
  if (!isVec3(centre) || !isVec3(pole) || !pole.some((c) => c !== 0)) return null;
  if (!isNumber(axisRatio) || !(axisRatio > 0) || axisRatio > 1) return null;
  if (!isNumber(brightness) || brightness < 0 || !isNumber(temperature) || !(temperature > 0)) return null;
  return { type: "spheroid", centre, pole, axisRatio, brightness, temperature };
}

function parseDisc(v: Record<string, unknown>): GalaxyComponent | null {
  const { centre, pole, axis, scaleLength, brightness, temperature, arms, pitch, armTemperature, bar, dust, knots, hii } = v;
  if (!isVec3(centre) || !isVec3(pole) || !isVec3(axis)) return null;
  const fraction = (x: unknown): x is number => isNumber(x) && x >= 0 && x <= 1;
  const count = (x: unknown): x is number => isNumber(x) && Number.isInteger(x) && x >= 0;
  const positive = (x: unknown): x is number => isNumber(x) && x > 0;
  if (!positive(scaleLength) || !isNumber(brightness) || brightness < 0 || !positive(temperature) || !positive(armTemperature)) return null;
  if (!count(arms) || !count(knots) || !isNumber(pitch) || pitch === 0 || Math.abs(pitch) >= 90) return null;
  if (!fraction(bar) || !fraction(dust) || !fraction(hii)) return null;
  return { type: "disc", centre, pole, axis, scaleLength, brightness, temperature, arms, pitch, armTemperature, bar, dust, knots, hii };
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
      const sky = system.sky === undefined || system.sky === null ? undefined : parseSky(system.sky);
      if (sky === null) return null;
      return {
        type: "hello",
        clientId,
        tickRate,
        protocolVersion,
        playerId,
        world,
        worlds,
        travelPoints,
        system: sky ? { name: system.name, frames, sky } : { name: system.name, frames },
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
