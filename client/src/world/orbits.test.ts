import { describe, expect, it } from "vitest";
import { IDENTITY, length, sub, type Quat, type Vec3 } from "../math/vec";
import type { FrameInfo } from "../net/protocol";
import type { Pose } from "./frames";
import { ORBIT_SEGMENTS, orbitPaths } from "./orbits";

const frame = (id: string, parent: string | null, radius?: number): FrameInfo => ({
  id,
  parent,
  angularVelocity: [0, 0, 0],
  model: null,
  ...(radius ? { body: { radius } } : {}),
});
const at = (position: Vec3, orientation: Quat = IDENTITY): Pose => ({ position, orientation });

describe("orbitPaths", () => {
  const frames = [frame("system", null), frame("star", "system", 7e8), frame("planet", "star", 6e6), frame("station", "planet")];
  const poses = new Map<string, Pose>([
    ["system", at([0, 0, 0])],
    ["star", at([0, 0, 0])],
    ["planet", at([3e10, 4e10, 1e9])],
    ["station", at([3e10, 4e10 + 1e7, 1e9])],
  ]);

  it("draws a closed circle about the parent, through the body, in the parent's XY plane", () => {
    const paths = orbitPaths(frames, poses, at([0, 0, 0]), [0, 0, 0]);
    expect(paths).toHaveLength(1); // the star sits at its parent's centre; the station has no body
    const [path] = paths;
    expect(path).toHaveLength(ORBIT_SEGMENTS + 1);
    expect(path[0]).toEqual(path[ORBIT_SEGMENTS]);
    expect(length(sub(path[0], [3e10, 4e10, 1e9]))).toBeLessThan(1e-3);
    for (const p of path) {
      expect(Math.hypot(p[0], p[1])).toBeCloseTo(5e10, -1);
      expect(p[2]).toBeCloseTo(1e9, -1);
    }
  });

  it("gives points relative to the eye, in the player's frame axes", () => {
    // The player's frame sits at the planet, turned 90° about +Z: root +X is its −Y.
    const s = Math.SQRT1_2;
    const here = at([3e10, 4e10, 1e9], [0, 0, s, s]);
    const [path] = orbitPaths(frames, poses, here, [0, 0, 10]);
    expect(length(sub(path[0], [0, 0, -10]))).toBeLessThan(1e-3); // the body, 10 m below the eye
    // A quarter turn on, the point is at root (−4e10, 3e10, 1e9): relative (−7e10, −1e10, −10) in root axes.
    const quarter = path[ORBIT_SEGMENTS / 4];
    expect(quarter[0]).toBeCloseTo(-1e10, -2);
    expect(quarter[1]).toBeCloseTo(7e10, -2);
    expect(quarter[2]).toBeCloseTo(-10, 2);
  });

  it("follows a turned parent's orbital plane", () => {
    // A parent turned 90° about +X: its XY plane is root XZ.
    const s = Math.SQRT1_2;
    const turned = new Map(poses);
    turned.set("star", at([0, 0, 0], [s, 0, 0, s]));
    turned.set("planet", at([5e10, 0, 0]));
    const [path] = orbitPaths(frames, turned, at([0, 0, 0]), [0, 0, 0]);
    for (const p of path) expect(Math.abs(p[1])).toBeLessThan(1);
  });
});
