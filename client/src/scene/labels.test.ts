import { describe, expect, it } from "vitest";
import { IDENTITY } from "../math/vec";
import { LABEL_CENTRE_ABOVE, LABEL_GAP, placeLabels, projectPath } from "./labels";

// The identity camera looks down −Z with +Y up; a 90° vertical field of view on an 800 × 600 screen.
const fov = Math.PI / 2;
const place = (direction: [number, number, number], angularRadius: number, name = "Body") =>
  placeLabels([{ name, direction, angularRadius }], IDENTITY, fov, 800, 600);

describe("placeLabels", () => {
  it("puts a label just below its body's disc, centred under it", () => {
    const [label] = place([0, 0, -1], 0.01, "Goibniu");
    expect(label.text).toBe("Goibniu");
    expect(label.x).toBeCloseTo(400, 9);
    expect(label.y).toBeCloseTo(300 + Math.tan(0.01) * 300 + LABEL_GAP, 9); // 300 px per unit of tan at this fov
  });

  it("follows the body across the screen", () => {
    const [label] = place([Math.SQRT1_2, 0, -Math.SQRT1_2], 0); // 45° right: the edge of a square view, here 700 px
    expect(label.x).toBeCloseTo(400 + 300, 9);
  });

  it("labels a body that fills the view at its middle", () => {
    const [label] = place([0, 0, -1], 1.2);
    expect(Math.tan(1.2) * 300).toBeGreaterThan(LABEL_CENTRE_ABOVE);
    expect(label.y).toBeCloseTo(300, 9);
  });

  it("leaves out bodies behind the camera", () => {
    expect(place([0, 0, 1], 0.01)).toEqual([]);
  });
});

describe("projectPath", () => {
  it("projects a line wholly in front of the camera", () => {
    const lines = projectPath([[0, 0, -10], [10, 0, -10]], IDENTITY, fov, 800, 600);
    expect(lines).toHaveLength(1);
    expect(lines[0][0][0]).toBeCloseTo(400, 9);
    expect(lines[0][1][0]).toBeCloseTo(400 + 300, 9); // 45° right
  });

  it("leaves out a line wholly behind the camera", () => {
    expect(projectPath([[0, 0, 10], [10, 0, 10]], IDENTITY, fov, 800, 600)).toEqual([]);
  });

  it("cuts a line where it passes behind the camera, and starts again where it comes back", () => {
    const lines = projectPath(
      [
        [0, 0, -10],
        [0, 10, 10],
        [0, 0, 20],
        [0, -10, -10],
      ],
      IDENTITY,
      fov,
      800,
      600,
    );
    expect(lines).toHaveLength(2);
    expect(lines[0]).toHaveLength(2);
    expect(lines[0][1][1]).toBeLessThan(0); // went off the top of the screen on its way behind
    expect(lines[1]).toHaveLength(2);
    expect(lines[1][0][1]).toBeGreaterThan(600); // came back from below
    for (const line of lines) for (const [x, y] of line) expect(Number.isFinite(x) && Number.isFinite(y)).toBe(true);
  });
});
