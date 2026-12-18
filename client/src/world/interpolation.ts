import { lerp, normalize, slerp, type Vec3 } from "../math/vec";
import type { AutopilotState, DoorState, EntityState, FramePose, SnapshotMessage } from "../net/protocol";

/** The world at one render instant: server time, frame poses, entities and doors. */
export interface WorldSample {
  time: number;
  frames: FramePose[];
  entities: EntityState[];
  doors: DoorState[];
  /** Self-flying ships' autopilots, from the later snapshot. */
  autopilots: AutopilotState[];
}

const EMPTY: WorldSample = { time: 0, frames: [], entities: [], doors: [], autopilots: [] };

export function interpolateFrame(a: FramePose, b: FramePose, t: number): FramePose {
  return { id: b.id, position: lerp(a.position, b.position, t), orientation: slerp(a.orientation, b.orientation, t) };
}

const whole = (s: SnapshotMessage): WorldSample => ({ time: s.time, frames: s.frames, entities: s.entities, doors: s.doors, autopilots: s.autopilots });

/** A door's key in a snapshot: its frame and id. */
const doorKey = (d: DoorState): string => `${d.frame}/${d.id}`;

/** Blends two states of one entity. Discrete fields come from the later state. */
export function interpolateEntity(a: EntityState, b: EntityState, t: number): EntityState {
  if (a.frame !== b.frame) return t < 0.5 ? a : b;
  const out: EntityState = {
    ...b,
    position: lerp(a.position, b.position, t),
    velocity: lerp(a.velocity, b.velocity, t),
    orientation: slerp(a.orientation, b.orientation, t),
  };
  if (a.up && b.up) out.up = blendDirection(a.up, b.up, t);
  if (a.facing && b.facing) out.facing = blendDirection(a.facing, b.facing, t);
  if (a.look && b.look) out.look = blendDirection(a.look, b.look, t);
  return out;
}

/** Unit vectors blended (normalised lerp); the later one when they are (nearly) opposite. */
function blendDirection(a: Vec3, b: Vec3, t: number): Vec3 {
  const mixed = lerp(a, b, t);
  return Math.hypot(...mixed) > 1e-6 ? normalize(mixed) : b;
}

/**
 * Keeps recent snapshots and renders slightly in the past, blending between the two that
 * straddle the render time. The timeline is the server's real clock (tick / tick rate), not world
 * time, so that under time warp (world time running faster than real time) playback stays smooth;
 * world time is interpolated along with everything else. Server clock is mapped to local time with
 * a smoothed offset.
 */
export class SnapshotBuffer {
  private readonly snapshots: SnapshotMessage[] = [];
  private offset: number | null = null;

  constructor(
    /** How far behind the newest snapshot to render, in seconds. */
    private readonly delay = 0.07,
    private readonly capacity = 32,
    /** Server ticks per second (from the hello). */
    public tickRate = 60,
  ) {}

  /** A snapshot's place on the server's real clock, in seconds. */
  private clock(s: SnapshotMessage): number {
    return s.tick / this.tickRate;
  }

  push(snapshot: SnapshotMessage, localTimeSeconds: number): void {
    const last = this.snapshots[this.snapshots.length - 1];
    if (last && snapshot.tick <= last.tick) return;
    this.snapshots.push(snapshot);
    if (this.snapshots.length > this.capacity) this.snapshots.shift();

    const sample = this.clock(snapshot) - localTimeSeconds;
    // Follow quickly if we fall behind (sample larger), drift slowly otherwise to absorb jitter.
    this.offset = this.offset === null || sample > this.offset ? sample : this.offset + (sample - this.offset) * 0.05;
  }

  /** Forgets every snapshot and the clock offset (a new world: its ticks start afresh). */
  clear(): void {
    this.snapshots.length = 0;
    this.offset = null;
  }

  get latest(): SnapshotMessage | undefined {
    return this.snapshots[this.snapshots.length - 1];
  }

  /** The world as of local time, interpolated. Empty until the first snapshot arrives. */
  sample(localTimeSeconds: number): WorldSample {
    const n = this.snapshots.length;
    if (n === 0 || this.offset === null) return EMPTY;
    const renderTime = localTimeSeconds + this.offset - this.delay;

    let i = n - 1;
    while (i > 0 && this.clock(this.snapshots[i - 1]) > renderTime) i--;
    const b = this.snapshots[i];
    const a = i > 0 ? this.snapshots[i - 1] : b;
    if (a === b || renderTime >= this.clock(b)) return whole(b);
    if (renderTime <= this.clock(a)) return whole(a);

    const t = (renderTime - this.clock(a)) / (this.clock(b) - this.clock(a));
    const previous = new Map(a.entities.map((e) => [e.id, e]));
    const previousFrames = new Map(a.frames.map((f) => [f.id, f]));
    const previousDoors = new Map(a.doors.map((d) => [doorKey(d), d]));
    return {
      time: a.time + (b.time - a.time) * t,
      frames: b.frames.map((f) => {
        const p = previousFrames.get(f.id);
        return p ? interpolateFrame(p, f, t) : f;
      }),
      entities: b.entities.map((e) => {
        const p = previous.get(e.id);
        return p ? interpolateEntity(p, e, t) : e;
      }),
      autopilots: b.autopilots,
      doors: b.doors.map((d) => {
        const p = previousDoors.get(doorKey(d));
        return p ? { ...d, open: p.open + (d.open - p.open) * t } : d;
      }),
    };
  }
}
