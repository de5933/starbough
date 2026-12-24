import { describe, expect, it } from "vitest";
import {
  bodyExposure,
  cascadeBreaks,
  FLARE_FAINTEST,
  FLARE_MIN,
  flareStrength,
  pointShadowRange,
  shadowedFrameLights,
  SUN_CASCADE_LAMBDA,
  SUN_CASCADES,
  SUN_LIGHT_AT_1AU,
  SUN_LIGHT_FLOOR,
  SUN_LIGHT_MAX,
  SUN_SHADOW_MAX_Z,
  sunLightIntensities,
  sunLightIntensity, chooseLights, assignLightSlots } from "./lighting";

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

describe("sunLightIntensities", () => {
  it("is sunLightIntensity for a single star", () => {
    for (const i of [1, 0.25, 30, 1e-3]) expect(sunLightIntensities([i])[0]).toBeCloseTo(sunLightIntensity(i), 12);
  });

  it("keeps each star's share of the light, compressing only the total", () => {
    const [a, b] = sunLightIntensities([1, 0.5]);
    expect(a + b).toBeCloseTo(sunLightIntensity(1.5), 12);
    expect(b / a).toBeCloseTo(0.5, 12);
  });

  it("switches off a star too faint beside the other to matter, and handles nonsense", () => {
    const [dwarf, companion] = sunLightIntensities([17, 1.9e-4]); // Enlil A and B from Ereshkigal's day side
    expect(dwarf).toBeCloseTo(SUN_LIGHT_MAX, 3);
    expect(companion).toBe(0);
    expect(sunLightIntensities([0, 1.9e-4])[1]).toBeGreaterThan(SUN_LIGHT_FLOOR); // ... and alone on its night side
    expect(sunLightIntensities([NaN, -1, 0])).toEqual([0, 0, 0]);
    expect(sunLightIntensities([])).toEqual([]);
  });
});

describe("flareStrength", () => {
  it("is full from 1 AU sunlight up and fades a decade at a time to the faintest", () => {
    expect(flareStrength(1)).toBe(1);
    expect(flareStrength(40)).toBe(1);
    expect(flareStrength(FLARE_FAINTEST)).toBeCloseTo(FLARE_MIN, 12);
    expect(flareStrength(FLARE_FAINTEST / 10)).toBe(0);
    expect(flareStrength(NaN)).toBe(0);
    const decade = (1 - FLARE_MIN) / 10;
    expect(flareStrength(0.1)).toBeCloseTo(1 - decade, 12);
    expect(flareStrength(1e-5)).toBeCloseTo(1 - 5 * decade, 12);
  });

  it("still flares for a companion hundreds of AU away", () => {
    expect(flareStrength(2e-8)).toBeGreaterThan(FLARE_MIN); // Danu B from Danu A's planets
  });
});

describe("chooseLights", () => {
  it("switches on the nearest lights in range, up to the budget", () => {
    const lights = [
      { distance: 50, range: 60 },
      { distance: 10, range: 60 },
      { distance: 70, range: 60 }, // out of range
      { distance: 30, range: 1000 },
      { distance: 40, range: 60 },
    ];
    expect(chooseLights(lights, 3)).toEqual([false, true, false, true, true]);
    expect(chooseLights(lights, 10)).toEqual([true, true, false, true, true]);
    expect(chooseLights(lights, 0)).toEqual([false, false, false, false, false]);
  });
});

describe("assignLightSlots", () => {
  const lamps = [
    { distance: 5, range: 60 },
    { distance: 70, range: 60 }, // out of reach
    { distance: 2, range: 60 },
    { distance: 30, range: 1000 }, // a frame light
    { distance: 10, range: 60 },
  ];

  it("gives the shadow slot the shadowed lamp and the plain slots the nearest others in reach", () => {
    expect(assignLightSlots(lamps, 3, 2)).toEqual({ shadow: 3, plain: [2, 0] });
    expect(assignLightSlots(lamps, null, 3)).toEqual({ shadow: null, plain: [2, 0, 4] });
  });

  it("leaves the shadow slot empty when the shadowed lamp is out of reach", () => {
    expect(assignLightSlots(lamps, 1, 2)).toEqual({ shadow: null, plain: [2, 0] });
  });
});

describe("bodyExposure", () => {
  it("shows near and far worlds alike, the far ones a little dimmer", () => {
    const shown = (power: number) => power * bodyExposure(power);
    expect(shown(10)).toBeCloseTo(shown(5), 9); // a world in its star's glare is no white disc
    expect(shown(0.04)).toBeLessThan(shown(1));
    expect(shown(0.04) / shown(1)).toBeGreaterThan(0.4); // 25 times less light, well over a 25th as bright
  });

  it("is dark without light", () => {
    expect(1e-6 * bodyExposure(1e-6)).toBeLessThan(0.1);
    expect(bodyExposure(0)).toBe(1);
  });
});
