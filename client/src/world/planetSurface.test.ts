import { describe, expect, it } from "vitest";
import { dot, normalize, rotate, type Vec3 } from "../math/vec";
import type { SurfaceInfo } from "../net/protocol";
import { surfaceMeanColour, surfaceOrientation } from "./planetSurface";

const close = (a: Vec3, b: Vec3) => a.forEach((v, i) => expect(v).toBeCloseTo(b[i], 9));

describe("surfaceOrientation", () => {
  it("keeps a locked body's +X on its parent, whatever the time, its pole up", () => {
    for (const toParent of [[3e9, 0, 0], [0, -4e8, 0], [-1e11, 2e11, 0]] as Vec3[]) {
      const q = surfaceOrientation({ locked: true, tilt: 0 }, toParent, 12345);
      close(rotate(q, [1, 0, 0]), normalize(toParent));
      close(rotate(q, [0, 0, 1]), [0, 0, 1]);
    }
  });

  it("faces a locked, tilted body's meridian to its parent as nearly as its pole lets it", () => {
    const q = surfaceOrientation({ locked: true, tilt: 20 }, [0, 1e9, 0], 0);
    expect(dot(rotate(q, [1, 0, 0]), [0, 1, 0])).toBeCloseTo(Math.cos((20 * Math.PI) / 180), 9);
    expect(dot(rotate(q, [0, 1, 0]), [0, 1, 0])).toBeCloseTo(0, 9);
  });

  it("turns once a day, clockwise seen from the pole", () => {
    const surface = { locked: false, tilt: 0, day: 108000 };
    const meridian = (t: number) => rotate(surfaceOrientation(surface, [1, 0, 0], t), [1, 0, 0]);
    close(meridian(0), [1, 0, 0]);
    close(meridian(27000), [0, -1, 0]);
    close(meridian(54000), [-1, 0, 0]);
    close(meridian(108000), [1, 0, 0]);
  });

  it("tilts the pole off +Z, and holds it there as the body turns", () => {
    for (const t of [0, 10, 70]) {
      const q = surfaceOrientation({ locked: false, tilt: 22, day: 100 }, [1, 0, 0], t);
      const pole = rotate(q, [0, 0, 1]);
      expect(pole[2]).toBeCloseTo(Math.cos((22 * Math.PI) / 180), 9);
      close(pole, [0, -Math.sin((22 * Math.PI) / 180), pole[2]]);
    }
  });

  it("does not turn a body without a day", () => {
    close(rotate(surfaceOrientation({ locked: false, tilt: 0 }, [0, 1, 0], 5e6), [1, 0, 0]), [1, 0, 0]);
  });
});

describe("surfaceMeanColour", () => {
  it("is halfway between the surface's two main colours", () => {
    close(surfaceMeanColour({ colours: [[0.2, 0.4, 0.6], [0.4, 0.2, 0], [1, 1, 1]] } as unknown as SurfaceInfo), [0.3, 0.3, 0.3]);
  });
});
