import { describe, expect, it } from "vitest";
import type { Quat, Vec3 } from "../math/vec";
import { cameraRotation } from "../world/look";
import { projectDirection } from "./velocity";

const IDENTITY: Quat = [0, 0, 0, 1];
const FOV = Math.PI / 2; // tan(fov/2) = 1
const W = 800;
const H = 400;

describe("projectDirection", () => {
  it("puts the view direction at the centre of the screen", () => {
    expect(projectDirection([0, 0, -1], IDENTITY, FOV, W, H)).toEqual([400, 200]);
  });

  it("is null for directions behind or edge-on to the camera", () => {
    expect(projectDirection([0, 0, 1], IDENTITY, FOV, W, H)).toBeNull();
    expect(projectDirection([1, 0, 0], IDENTITY, FOV, W, H)).toBeNull();
    expect(projectDirection([0.3, -0.2, 0.9], IDENTITY, FOV, W, H)).toBeNull();
  });

  it("puts 45° up at the top edge for a 90° vertical field of view", () => {
    const p = projectDirection([0, 1, -1], IDENTITY, FOV, W, H)!;
    expect(p[0]).toBeCloseTo(400, 9);
    expect(p[1]).toBeCloseTo(0, 9);
  });

  it("scales horizontal offsets by the aspect ratio", () => {
    // tan(angle) = 2 with a 2:1 aspect and tan(fov/2) = 1 is exactly the right edge.
    const p = projectDirection([2, 0, -1], IDENTITY, FOV, W, H)!;
    expect(p[0]).toBeCloseTo(800, 9);
    expect(p[1]).toBeCloseTo(200, 9);
    const q = projectDirection([-1, 0, -1], IDENTITY, FOV, W, H)!;
    expect(q[0]).toBeCloseTo(200, 9); // tan 45° = 1: halfway to the left edge
  });

  it("follows the camera's rotation", () => {
    // Looking along +X with +Z up: +X is the centre, +Z is up and +Y is to the left.
    const camera = cameraRotation([1, 0, 0], [0, 0, 1]);
    const centre = projectDirection([1, 0, 0], camera, FOV, W, H)!;
    expect(centre[0]).toBeCloseTo(400, 9);
    expect(centre[1]).toBeCloseTo(200, 9);
    const up = projectDirection([1, 0, Math.tan(Math.PI / 8)], camera, FOV, W, H)!;
    expect(up[0]).toBeCloseTo(400, 9);
    expect(up[1]).toBeCloseTo(200 * (1 - Math.tan(Math.PI / 8)), 9);
    const left = projectDirection([1, 1, 0] as Vec3, camera, FOV, W, H)!;
    expect(left[0]).toBeCloseTo(200, 9);
    expect(projectDirection([-1, 0, 0], camera, FOV, W, H)).toBeNull();
  });
});
