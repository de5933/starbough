import { describe, expect, it } from "vitest";
import { IDENTITY, type Quat, type Vec3 } from "../math/vec";
import { cameraRotation } from "../world/look";
import { systemAxesInView } from "./axes";

const H = Math.SQRT1_2;

function close(actual: Vec3, expected: Vec3): void {
  actual.forEach((x, i) => expect(x).toBeCloseTo(expected[i]!, 9));
}

describe("systemAxesInView", () => {
  it("with everything aligned, shows X right, Y up and Z toward the viewer", () => {
    const [x, y, z] = systemAxesInView(IDENTITY, IDENTITY);
    close(x, [1, 0, 0]);
    close(y, [0, 1, 0]);
    close(z, [0, 0, 1]);
  });

  it("looking along +X with +Z up puts Z up and Y to the left", () => {
    const [x, y, z] = systemAxesInView(IDENTITY, cameraRotation([1, 0, 0], [0, 0, 1]));
    close(x, [0, 0, -1]); // straight ahead, away from the viewer
    close(y, [-1, 0, 0]);
    close(z, [0, 1, 0]);
  });

  it("follows the player's frame: in a frame turned 90° about X, its −Z is the system's +Y", () => {
    const frameToRoot: Quat = [H, 0, 0, H]; // frame +Y → root +Z, frame +Z → root −Y
    const [, y, z] = systemAxesInView(frameToRoot, IDENTITY);
    close(z, [0, 1, 0]); // system north is the frame's +Y: up on screen
    close(y, [0, 0, -1]); // system +Y is the frame's −Z: straight ahead
  });

  it("combines the frame and the camera", () => {
    // Frame turned 90° about X (as the docked ship); camera looking along the frame's +Y (its fore).
    const frameToRoot: Quat = [H, 0, 0, H];
    const [, , z] = systemAxesInView(frameToRoot, cameraRotation([0, 1, 0], [0, 0, 1]));
    close(z, [0, 0, -1]); // looking fore is looking north
  });
});
