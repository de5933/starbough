import { describe, expect, it } from "vitest";
import type { EntityState, SnapshotMessage } from "../net/protocol";
import { interpolateEntity, SnapshotBuffer } from "./interpolation";

const entity = (x: number): EntityState => ({
  id: "p",
  kind: "player",
  frame: "ring",
  position: [x, 0, 0],
  velocity: [0, 0, 0],
  orientation: [0, 0, 0, 1],
  up: [0, 1, 0],
});
const snap = (time: number, x: number, warp = 1): SnapshotMessage => ({
  type: "snapshot",
  tick: Math.round((time / warp) * 60),
  time,
  warp,
  warpRequested: warp,
  frames: [{ id: "ship", position: [0, 0, 10 * x], orientation: [0, 0, 0, 1] }],
  entities: [entity(x)],
  doors: [{ id: "Airlock.Ship.Outer", frame: "ship", open: Math.min(1, x / 10) }],
  autopilots: [],
});

describe("SnapshotBuffer", () => {
  it("renders between the two snapshots that straddle the delayed render time", () => {
    const buffer = new SnapshotBuffer(0.1);
    buffer.push(snap(1.0, 0), 50.0);
    buffer.push(snap(1.1, 10), 50.1);
    // Local 50.15 → server 1.15 → render 1.05: halfway between, for entities and frames alike.
    const sample = buffer.sample(50.15);
    expect(sample.entities[0].position[0]).toBeCloseTo(5, 9);
    expect(sample.frames[0].position[2]).toBeCloseTo(50, 9);
    expect(sample.doors[0].open).toBeCloseTo(0.5, 9); // doors slide smoothly too
    expect(sample.time).toBeCloseTo(1.05, 9);
  });

  it("holds the newest state when render time passes it", () => {
    const buffer = new SnapshotBuffer(0.1);
    buffer.push(snap(1.0, 0), 50.0);
    buffer.push(snap(1.1, 10), 50.1);
    expect(buffer.sample(60).entities[0].position[0]).toBe(10);
  });

  it("plays a warped world smoothly on the server's real clock, interpolating world time too", () => {
    // At 10× warp world time runs 1 s per 0.1 s of real time.
    const buffer = new SnapshotBuffer(0.1);
    buffer.push(snap(10, 0, 10), 50.0);
    buffer.push(snap(11, 10, 10), 50.1);
    buffer.push(snap(12, 20, 10), 50.2);
    // Local 50.25 → server clock 1.25 → render 1.15: halfway between the last two, in world time as well.
    const sample = buffer.sample(50.25);
    expect(sample.entities[0].position[0]).toBeCloseTo(15, 9);
    expect(sample.time).toBeCloseTo(11.5, 9);
    // Real time moves the world on steadily at 10×, rather than at 1× with a jump at each snapshot.
    expect(buffer.sample(50.275).entities[0].position[0]).toBeCloseTo(17.5, 9);
    expect(buffer.sample(50.275).time).toBeCloseTo(11.75, 9);
  });

  it("ignores out-of-order snapshots", () => {
    const buffer = new SnapshotBuffer(0.1);
    buffer.push(snap(1.1, 10), 50.1);
    buffer.push(snap(1.0, 0), 50.2);
    expect(buffer.latest?.time).toBe(1.1);
  });

  it("starts afresh after clear, taking a new world's lower ticks", () => {
    const buffer = new SnapshotBuffer(0.1);
    buffer.push(snap(100, 10), 50.0);
    buffer.clear();
    expect(buffer.latest).toBeUndefined();
    expect(buffer.sample(50.1).entities).toEqual([]);
    buffer.push(snap(1, 3), 51.0);
    expect(buffer.latest?.time).toBe(1);
    expect(buffer.sample(51.0).entities[0].position[0]).toBe(3);
  });
});

describe("interpolateEntity", () => {
  it("turns the facing and look smoothly, keeping them unit, and takes the later one when they flip round", () => {
    const a = { ...entity(0), facing: [1, 0, 0] as [number, number, number], look: [0, 0, -1] as [number, number, number] };
    const b = { ...entity(1), facing: [0, 0, -1] as [number, number, number], look: [0, 0, 1] as [number, number, number] };
    const mid = interpolateEntity(a, b, 0.5);
    expect(mid.facing![0]).toBeCloseTo(Math.SQRT1_2, 12);
    expect(mid.facing![2]).toBeCloseTo(-Math.SQRT1_2, 12);
    expect(mid.look).toEqual([0, 0, 1]); // opposite: no direction halfway
  });
});
