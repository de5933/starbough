import { describe, expect, it } from "vitest";
import type { EntityState, SnapshotMessage } from "../net/protocol";
import { SnapshotBuffer } from "./interpolation";

const entity = (x: number): EntityState => ({
  id: "p",
  kind: "player",
  frame: "ring",
  position: [x, 0, 0],
  velocity: [0, 0, 0],
  orientation: [0, 0, 0, 1],
  up: [0, 1, 0],
});
const snap = (time: number, x: number): SnapshotMessage => ({ type: "snapshot", tick: time * 60, time, entities: [entity(x)] });

describe("SnapshotBuffer", () => {
  it("renders between the two snapshots that straddle the delayed render time", () => {
    const buffer = new SnapshotBuffer(0.1);
    buffer.push(snap(1.0, 0), 50.0);
    buffer.push(snap(1.1, 10), 50.1);
    // Local 50.15 → server 1.15 → render 1.05: halfway between.
    expect(buffer.sample(50.15)[0].position[0]).toBeCloseTo(5, 9);
  });

  it("holds the newest state when render time passes it", () => {
    const buffer = new SnapshotBuffer(0.1);
    buffer.push(snap(1.0, 0), 50.0);
    buffer.push(snap(1.1, 10), 50.1);
    expect(buffer.sample(60)[0].position[0]).toBe(10);
  });

  it("ignores out-of-order snapshots", () => {
    const buffer = new SnapshotBuffer(0.1);
    buffer.push(snap(1.1, 10), 50.1);
    buffer.push(snap(1.0, 0), 50.2);
    expect(buffer.latest?.time).toBe(1.1);
  });
});
