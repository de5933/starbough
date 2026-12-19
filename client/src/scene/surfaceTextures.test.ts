import { Vector3 } from "@babylonjs/core/Maths/math.vector";
import { describe, expect, it } from "vitest";
import { environmentMatrix } from "./surfaceTextures";

describe("environmentMatrix", () => {
  it("turns the player's up to the environment's +Y, and keeps lengths (Babylon matrices are single precision)", () => {
    for (const up of [[0, 0, 1], [1, 0, 0], [0, -1, 0], [0, 1, 0], [0.3, -0.5, 2]] as const) {
      const m = environmentMatrix([...up]);
      const turned = Vector3.TransformNormal(new Vector3(...up).normalize(), m);
      expect(turned.x).toBeCloseTo(0, 6);
      expect(turned.y).toBeCloseTo(1, 6);
      expect(turned.z).toBeCloseTo(0, 6);
      expect(Vector3.TransformNormal(new Vector3(0.6, 0, 0.8), m).length()).toBeCloseTo(1, 6);
    }
  });

  it("leaves the environment unturned for a zero up", () => {
    expect(environmentMatrix([0, 0, 0]).isIdentity()).toBe(true);
  });
});
