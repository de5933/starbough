import { describe, expect, it } from "vitest";
import { IDENTITY, type Quat, type Vec3 } from "../math/vec";
import { cameraRotation } from "../world/look";
import { formatGees, inView, localAxesInView, systemAxesInView } from "./axes";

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

describe("localAxesInView", () => {
  it("ignores the frame's orientation: looking along the frame's +X with +Z up puts its Z up", () => {
    const [x, , z] = localAxesInView(cameraRotation([1, 0, 0], [0, 0, 1]));
    close(x, [0, 0, -1]);
    close(z, [0, 1, 0]);
  });
});

describe("inView", () => {
  it("shows gravity pointing down the screen when looking level", () => {
    // Standing on the ring deck at +y: gravity is outward (+y), up is −y; looking spinward (−x).
    const camera = cameraRotation([-1, 0, 0], [0, -1, 0]);
    close(inView(camera, [0, 9.8, 0]), [0, -9.8, 0]);
  });
});

describe("formatGees", () => {
  it("labels in gees, with two decimals below 1 g", () => {
    expect(formatGees(9.80665 * 1.2)).toBe("1.2g");
    expect(formatGees(9.80665)).toBe("1.0g");
    expect(formatGees(1.18)).toBe("0.12g");
    expect(formatGees(0)).toBe("0.00g");
  });

  it("gives a pull too weak to show in g, like an asteroid's, in mm/s²", () => {
    expect(formatGees(7.1e-4)).toBe("0.71 mm/s²");
    expect(formatGees(0.0123)).toBe("12 mm/s²");
    expect(formatGees(1e-6)).toBe("0.00g"); // below WEIGHTLESS: weightless
  });
});
