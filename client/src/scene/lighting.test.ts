import { describe, expect, it } from "vitest";
import {
  cascadeBreaks,
  pointShadowRange,
  shadowedFrameLights,
  SUN_CASCADE_LAMBDA,
  SUN_CASCADES,
  SUN_LIGHT_AT_1AU,
  SUN_LIGHT_MAX,
  SUN_SHADOW_MAX_Z,
  sunLightIntensity,
} from "./lighting";

describe("sunLightIntensity", () => {
  it("is the 1 AU light at full sunlight", () => {
    expect(sunLightIntensity(1)).toBeCloseTo(SUN_LIGHT_AT_1AU, 12);
  });

  it("is off with no sunlight, in eclipse or for nonsense", () => {
    expect(sunLightIntensity(0)).toBe(0);
    expect(sunLightIntensity(-1)).toBe(0);
    expect(sunLightIntensity(Number.NaN)).toBe(0);
    expect(sunLightIntensity(1e-6)).toBe(0);
  });

  it("compresses the inverse-square law with a square root", () => {
    // Twice as far: a quarter of the irradiance, half the light.
    expect(sunLightIntensity(0.25)).toBeCloseTo(SUN_LIGHT_AT_1AU / 2, 12);
  });

  it("rises monotonically and is capped near the star", () => {
    let last = 0;
    for (const i of [0.001, 0.01, 0.1, 0.5, 1, 2, 4, 10, 100]) {
      const v = sunLightIntensity(i);
      expect(v).toBeGreaterThanOrEqual(last);
      last = v;
    }
    expect(sunLightIntensity(100)).toBe(SUN_LIGHT_MAX);
  });
});

describe("cascadeBreaks", () => {
  it("is uniform with lambda 0 and logarithmic with lambda 1", () => {
    expect(cascadeBreaks(1, 100, 2, 0)).toEqual([50.5, 100]);
    const log = cascadeBreaks(1, 100, 2, 1);
    expect(log[0]).toBeCloseTo(10, 12);
    expect(log[1]).toBeCloseTo(100, 12);
  });

  it("ends at the far distance and increases", () => {
    const breaks = cascadeBreaks(0.05, SUN_SHADOW_MAX_Z, SUN_CASCADES, SUN_CASCADE_LAMBDA);
    expect(breaks).toHaveLength(SUN_CASCADES);
    expect(breaks.at(-1)).toBeCloseTo(SUN_SHADOW_MAX_Z, 9);
    for (let i = 1; i < breaks.length; i++) expect(breaks[i]).toBeGreaterThan(breaks[i - 1]);
  });

  it("gives a first cascade the size of a room, with the camera's near plane", () => {
    const [first, second] = cascadeBreaks(0.05, SUN_SHADOW_MAX_Z, SUN_CASCADES, SUN_CASCADE_LAMBDA);
    expect(first).toBeGreaterThan(5);
    expect(first).toBeLessThan(15);
    expect(second).toBeLessThan(40);
  });

  it("reaches across the 100 m ring", () => {
    expect(SUN_SHADOW_MAX_Z).toBeGreaterThanOrEqual(200);
  });
});

describe("shadowedFrameLights", () => {
  const lights = [
    { frame: "ring", distance: 100 },
    { frame: "ship", distance: 20 },
    { frame: "far", distance: 5000 },
  ];

  it("prefers the player's own frame, even when another light is nearer", () => {
    expect(shadowedFrameLights(lights, "ring", 1)).toEqual(["ring"]);
  });

  it("then takes the nearest lights within reach", () => {
    expect(shadowedFrameLights(lights, "ring", 2)).toEqual(["ring", "ship"]);
    expect(shadowedFrameLights(lights, "station", 2)).toEqual(["ship", "ring"]);
    expect(shadowedFrameLights(lights, "station", 5)).toEqual(["ship", "ring"]);
  });

  it("gives none when nothing is in reach, or none are allowed", () => {
    expect(shadowedFrameLights([{ frame: "far", distance: 5000 }], "station")).toEqual([]);
    expect(shadowedFrameLights(lights, "ring", 0)).toEqual([]);
    expect(shadowedFrameLights([], null)).toEqual([]);
  });

  it("keeps the player's own light however far away it is", () => {
    expect(shadowedFrameLights(lights, "far", 1)).toEqual(["far"]);
  });
});

describe("pointShadowRange", () => {
  it("reaches the farthest corner of the box, plus the margin", () => {
    // Ring-like box centred on the light: corner at (101, 101, 7).
    expect(pointShadowRange([0, 0, 0], [-101, -101, -7], [101, 101, 7], 0)).toBeCloseTo(Math.hypot(101, 101, 7), 9);
    expect(pointShadowRange([0, 0, 0], [-1, -2, -2], [1, 2, 2])).toBeCloseTo(4, 12);
  });

  it("measures from the light, not the box's centre", () => {
    expect(pointShadowRange([10, 0, 0], [0, 0, 0], [4, 3, 0], 0)).toBeCloseTo(Math.hypot(10, 3), 12);
  });
});
