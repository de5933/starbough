import { describe, expect, it } from "vitest";
import { glowProfile, radialSprite, ringProfile, SUN_DISTANCE, sunDisc, throttled } from "./effects";

describe("glowProfile", () => {
  it("is full at the centre, zero at and beyond the edge", () => {
    expect(glowProfile(0, 2)).toBe(1);
    expect(glowProfile(1, 2)).toBe(0);
    expect(glowProfile(1.5, 2)).toBe(0);
  });

  it("falls off as (1 − r)^power", () => {
    expect(glowProfile(0.5, 2)).toBeCloseTo(0.25, 12);
    expect(glowProfile(0.75, 1)).toBeCloseTo(0.25, 12);
  });
});

describe("ringProfile", () => {
  it("peaks at its radius and is e⁻¹ one width away", () => {
    expect(ringProfile(0.8, 0.8, 0.1)).toBe(1);
    expect(ringProfile(0.7, 0.8, 0.1)).toBeCloseTo(Math.exp(-1), 12);
    expect(ringProfile(0.9, 0.8, 0.1)).toBeCloseTo(Math.exp(-1), 12);
  });

  it("is zero outside the sprite", () => {
    expect(ringProfile(1, 1, 0.1)).toBe(0);
  });
});

describe("radialSprite", () => {
  const size = 16;
  const pixels = radialSprite(size, (r) => glowProfile(r, 1));
  const at = (x: number, y: number) => Array.from(pixels.slice((y * size + x) * 4, (y * size + x) * 4 + 4));

  it("is size × size RGBA", () => {
    expect(pixels.length).toBe(size * size * 4);
  });

  it("is white, premultiplied: every channel carries the brightness", () => {
    const [r, g, b, a] = at(8, 8);
    expect(r).toBeGreaterThan(200);
    expect([g, b, a]).toEqual([r, r, r]);
  });

  it("is dark in the corners and radially symmetric", () => {
    expect(at(0, 0)).toEqual([0, 0, 0, 0]);
    expect(at(3, 8)).toEqual(at(12, 8));
    expect(at(8, 3)).toEqual(at(8, 12));
    expect(at(3, 8)).toEqual(at(8, 3));
  });

  it("clamps profiles outside [0, 1]", () => {
    const loud = radialSprite(2, () => 3);
    const negative = radialSprite(2, () => -1);
    expect(Array.from(loud)).toEqual(new Array(16).fill(255));
    expect(Array.from(negative)).toEqual(new Array(16).fill(0));
  });
});

describe("sunDisc", () => {
  it("sits SUN_DISTANCE along the (normalised) direction", () => {
    const disc = sunDisc([0, 3, 4], 0.01)!;
    expect(disc.position[0]).toBe(0);
    expect(disc.position[1]).toBeCloseTo(0.6 * SUN_DISTANCE, 9);
    expect(disc.position[2]).toBeCloseTo(0.8 * SUN_DISTANCE, 9);
  });

  it("keeps the star's true angular size: the Sun from 1 AU is about 0.53° across", () => {
    const disc = sunDisc([1, 0, 0], Math.asin(6.957e8 / 1.496e11))!;
    expect(2 * Math.atan(disc.radius / SUN_DISTANCE) * (180 / Math.PI)).toBeCloseTo(0.533, 3);
  });

  it("is null without a direction", () => {
    expect(sunDisc(null, 0.01)).toBeNull();
    expect(sunDisc([0, 0, 0], 0.01)).toBeNull();
  });
});

describe("throttled", () => {
  it("runs the test at most once per interval and repeats its last answer in between", () => {
    let now = 0;
    let calls = 0;
    let truth = true;
    const test = throttled(() => (calls++, truth), 80, () => now);
    expect(test()).toBe(true);
    truth = false;
    now = 79;
    expect(test()).toBe(true); // cached
    expect(calls).toBe(1);
    now = 80;
    expect(test()).toBe(false);
    expect(calls).toBe(2);
  });
});
