import { describe, expect, it } from "vitest";
import { cross, dot, quatFromBasis, rotate, rotateAbout, slerp, type Vec3 } from "./vec";
import { applyLook, cameraRotation, freeLook, transportView } from "../world/look";

const close = (a: readonly number[], b: readonly number[], eps = 1e-9) =>
  a.forEach((v, i) => expect(v).toBeCloseTo(b[i], -Math.log10(eps)));

describe("vec", () => {
  it("rotates x to y a quarter turn about z", () => {
    close(rotateAbout([1, 0, 0], [0, 0, 1], Math.PI / 2), [0, 1, 0]);
  });

  it("builds a quaternion from a basis that maps the axes", () => {
    const x: Vec3 = [0, 0, -1];
    const y: Vec3 = [-1, 0, 0];
    const z = cross(x, y);
    const q = quatFromBasis(x, y, z);
    close(rotate(q, [1, 0, 0]), x);
    close(rotate(q, [0, 1, 0]), y);
    close(rotate(q, [0, 0, 1]), z);
  });

  it("slerps halfway", () => {
    const a = quatFromBasis([1, 0, 0], [0, 1, 0], [0, 0, 1]);
    const b = quatFromBasis([0, 1, 0], [-1, 0, 0], [0, 0, 1]);
    close(rotate(slerp(a, b, 0.5), [1, 0, 0]), [Math.SQRT1_2, Math.SQRT1_2, 0]);
  });
});

describe("look", () => {
  const up: Vec3 = [-1, 0, 0]; // on the ring at +x, up points to the axis

  it("camera looks down −Z along the view, with +Y toward up", () => {
    const view: Vec3 = [0, 1, 0];
    const q = cameraRotation(view, up);
    close(rotate(q, [0, 0, -1]), view);
    close(rotate(q, [0, 1, 0]), up);
  });

  it("yaw turns about up and pitch is clamped short of vertical", () => {
    const turned = applyLook([0, 1, 0], up, Math.PI / 2, 0);
    expect(dot(turned, up)).toBeCloseTo(0, 9);
    close(turned, [0, 0, 1]);
    const steep = applyLook([0, 1, 0], up, 0, -10);
    expect(dot(steep, up)).toBeLessThan(1);
    expect(dot(steep, up)).toBeGreaterThan(0.99);
  });

  it("carries the view round with up, keeping its pitch", () => {
    // Walking spinward round the hub: up turns about the spin axis, the view turns with it.
    const angle = 0.3;
    const up2 = rotateAbout(up, [0, 0, 1], angle);
    const view: Vec3 = [0, 1, 0];
    const carried = transportView(view, up, up2);
    close(carried, rotateAbout(view, [0, 0, 1], angle));
    expect(dot(carried, up2)).toBeCloseTo(dot(view, up), 9);
  });

  it("free look rolls clockwise about the view and pitches without a clamp", () => {
    const view: Vec3 = [0, 0, -1];
    const camUp: Vec3 = [0, 1, 0];
    const [v1, u1] = freeLook(view, camUp, 0, 0, Math.PI / 2);
    close(v1, view);
    close(u1, [1, 0, 0]); // looking down −Z, clockwise roll tips the top of the view to the right (+X)
    const [v2, u2] = freeLook(view, camUp, 0, -Math.PI, 0); // pitch up a half turn: upside down
    close(v2, [0, 0, 1]);
    close(u2, [0, -1, 0]);
  });
});
