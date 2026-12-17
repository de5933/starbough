import { lerp, normalize, slerp } from "../math/vec";
import type { EntityState, FramePose, SnapshotMessage } from "../net/protocol";

/** The world at one render instant: server time, frame poses and entities. */
export interface WorldSample {
  time: number;
  frames: FramePose[];
  entities: EntityState[];
}

const EMPTY: WorldSample = { time: 0, frames: [], entities: [] };

export function interpolateFrame(a: FramePose, b: FramePose, t: number): FramePose {
  return { id: b.id, position: lerp(a.position, b.position, t), orientation: slerp(a.orientation, b.orientation, t) };
}

const whole = (s: SnapshotMessage): WorldSample => ({ time: s.time, frames: s.frames, entities: s.entities });

/** Blends two states of one entity. Discrete fields come from the later state. */
export function interpolateEntity(a: EntityState, b: EntityState, t: number): EntityState {
  if (a.frame !== b.frame) return t < 0.5 ? a : b;
  const out: EntityState = {
    ...b,
    position: lerp(a.position, b.position, t),
    velocity: lerp(a.velocity, b.velocity, t),
    orientation: slerp(a.orientation, b.orientation, t),
  };
  if (a.up && b.up) out.up = normalize(lerp(a.up, b.up, t));
  return out;
}

/**
 * Keeps recent snapshots and renders slightly in the past, blending between the two that
 * straddle the render time. Server time is mapped to local time with a smoothed offset.
 */
export class SnapshotBuffer {
  private readonly snapshots: SnapshotMessage[] = [];
  private offset: number | null = null;

  constructor(
    /** How far behind the newest snapshot to render, in seconds. */
    private readonly delay = 0.07,
    private readonly capacity = 32,
  ) {}

  push(snapshot: SnapshotMessage, localTimeSeconds: number): void {
    const last = this.snapshots[this.snapshots.length - 1];
    if (last && snapshot.time <= last.time) return;
    this.snapshots.push(snapshot);
    if (this.snapshots.length > this.capacity) this.snapshots.shift();

    const sample = snapshot.time - localTimeSeconds;
    // Follow quickly if we fall behind (sample larger), drift slowly otherwise to absorb jitter.
    this.offset = this.offset === null || sample > this.offset ? sample : this.offset + (sample - this.offset) * 0.05;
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
    while (i > 0 && this.snapshots[i - 1].time > renderTime) i--;
    const b = this.snapshots[i];
    const a = i > 0 ? this.snapshots[i - 1] : b;
    if (a === b || renderTime >= b.time) return whole(b);
    if (renderTime <= a.time) return whole(a);

    const t = (renderTime - a.time) / (b.time - a.time);
    const previous = new Map(a.entities.map((e) => [e.id, e]));
    const previousFrames = new Map(a.frames.map((f) => [f.id, f]));
    return {
      time: renderTime,
      frames: b.frames.map((f) => {
        const p = previousFrames.get(f.id);
        return p ? interpolateFrame(p, f, t) : f;
      }),
      entities: b.entities.map((e) => {
        const p = previous.get(e.id);
        return p ? interpolateEntity(p, e, t) : e;
      }),
    };
  }
}
