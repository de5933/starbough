import { describe, expect, it } from "vitest";
import { IDENTITY, type Quat, type Vec3 } from "../math/vec";
import type { FrameInfo } from "../net/protocol";
import type { Pose } from "./frames";
import { AU, SOLAR_LUMINOSITY, starlight, sunlight, visibleDiscFraction, visibleFractionPast } from "./sunlight";

const SUN_RADIUS = 6.957e8;

describe("visibleDiscFraction", () => {
  it("is 1 when the discs do not overlap (or only touch)", () => {
    expect(visibleDiscFraction(1, 0.5, 2)).toBe(1);
    expect(visibleDiscFraction(1, 0.5, 1.5)).toBe(1);
  });

  it("is 0 when the occluder covers the whole disc", () => {
    expect(visibleDiscFraction(1, 2, 0)).toBe(0);
    expect(visibleDiscFraction(1, 2, 1)).toBe(0); // internally tangent
    expect(visibleDiscFraction(1, 1, 0)).toBe(0); // exactly the same size, centred
  });

  it("is 1 − (b/a)² in an annular eclipse, wherever the occluder sits inside the disc", () => {
    expect(visibleDiscFraction(1, 0.5, 0)).toBeCloseTo(0.75, 12);
    expect(visibleDiscFraction(1, 0.3, 0.6)).toBeCloseTo(1 - 0.09, 12);
  });

  it("hides the analytic lens when equal discs are one radius apart", () => {
    // Two unit circles whose centres are 1 apart share 2π/3 − √3/2.
    expect(visibleDiscFraction(1, 1, 1)).toBeCloseTo(1 - (2 * Math.PI / 3 - Math.sqrt(3) / 2) / Math.PI, 12);
  });

  it("is a half when a huge occluder's edge runs through the disc's centre", () => {
    // A straight edge through the centre: as b → ∞ with c = b, exactly half the disc shows. At finite b the
    // edge curves away from the disc, uncovering a sliver of about 1/(3πb) more.
    expect(visibleDiscFraction(1, 1e3, 1e3)).toBeCloseTo(0.5 + 1 / (3 * Math.PI * 1e3), 7);
  });

  it("falls steadily as the occluder slides across", () => {
    let last = 1;
    for (let c = 1.5; c >= 0; c -= 0.05) {
      const v = visibleDiscFraction(1, 0.5, c);
      expect(v).toBeLessThanOrEqual(last + 1e-12);
      last = v;
    }
    expect(last).toBeCloseTo(0.75, 12);
  });
});

describe("visibleFractionPast", () => {
  const sun: Vec3 = [0, 0, 0];

  it("is total when an Earth-sized planet sits close in front, on the line to the star", () => {
    const eye: Vec3 = [AU, 0, 0];
    const planet: Vec3 = [AU - 1e7, 0, 0]; // 10 000 km sunward, radius 6371 km: ~32° across vs the Sun's 0.53°
    expect(visibleFractionPast(eye, sun, SUN_RADIUS, planet, 6.371e6)).toBe(0);
  });

  it("matches the flat-disc fraction for a small body in transit", () => {
    const eye: Vec3 = [AU, 0, 0];
    const moon: Vec3 = [AU - 4e8, 1e5, 0];
    const a = Math.asin(SUN_RADIUS / AU);
    const b = Math.asin(1e6 / Math.hypot(4e8, 1e5));
    const c = Math.atan2(1e5, 4e8);
    expect(visibleFractionPast(eye, sun, SUN_RADIUS, moon, 1e6)).toBeCloseTo(visibleDiscFraction(a, b, c), 12);
    expect(visibleFractionPast(eye, sun, SUN_RADIUS, moon, 1e6)).toBeCloseTo(1 - (b / a) ** 2, 9);
  });

  it("ignores bodies behind the observer or beyond the star", () => {
    const eye: Vec3 = [AU, 0, 0];
    expect(visibleFractionPast(eye, sun, SUN_RADIUS, [AU + 1e7, 0, 0], 6.371e6)).toBe(1);
    expect(visibleFractionPast(eye, sun, SUN_RADIUS, [-1e10, 0, 0], 6.371e6)).toBe(1);
  });

  it("treats standing on a planet as a horizon: day side lit, night side dark", () => {
    const planet: Vec3 = [AU, 0, 0];
    const r = 6.371e6;
    expect(visibleFractionPast([AU - r, 0, 0], sun, SUN_RADIUS, planet, r)).toBe(1); // noon
    expect(visibleFractionPast([AU + r, 0, 0], sun, SUN_RADIUS, planet, r)).toBe(0); // midnight
  });
});

describe("sunlight", () => {
  const frames: FrameInfo[] = [
    { id: "system", parent: null, angularVelocity: [0, 0, 0], model: null },
    { id: "sun", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: SUN_RADIUS, luminosity: SOLAR_LUMINOSITY } },
    { id: "station", parent: "system", angularVelocity: [0, 0, 0], model: null },
  ];
  const quarterTurnZ: Quat = [0, 0, Math.SQRT1_2, Math.SQRT1_2]; // station +X is root +Y
  const poses = (station: Vec3, orientation: Quat = IDENTITY, extra: [string, Vec3][] = []) =>
    new Map<string, Pose>([
      ["system", { position: [0, 0, 0], orientation: IDENTITY }],
      ["sun", { position: [0, 0, 0], orientation: IDENTITY }],
      ["station", { position: station, orientation }],
      ...extra.map(([id, position]): [string, Pose] => [id, { position, orientation: IDENTITY }]),
    ]);

  it("is 1 at 1 AU, pointing at the sun, with the Sun's angular size", () => {
    const light = sunlight(frames, poses([AU, 0, 0]), "station", [0, 0, 0])!;
    expect(light.frame).toBe("sun");
    expect(light.intensity).toBeCloseTo(1, 12);
    expect(light.direction[0]).toBeCloseTo(-1, 12);
    expect(light.angularRadius * 2 * (180 / Math.PI)).toBeCloseTo(0.533, 3);
    expect(light.visibleFraction).toBe(1);
  });

  it("falls with the inverse square of distance", () => {
    expect(sunlight(frames, poses([2 * AU, 0, 0]), "station", [0, 0, 0])!.intensity).toBeCloseTo(0.25, 12);
  });

  it("gives the direction in the player's frame axes, from the player's own position", () => {
    const light = sunlight(frames, poses([0, AU, 0], quarterTurnZ), "station", [100, 0, 0])!;
    // Root −Y (toward the sun) is the station's −X.
    expect(light.direction[0]).toBeCloseTo(-1, 12);
    expect(Math.hypot(...light.direction)).toBeCloseTo(1, 12);
  });

  it("is dark when a planet sits directly between", () => {
    const withPlanet: FrameInfo[] = [...frames, { id: "planet", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: 6.371e6 } }];
    const light = sunlight(withPlanet, poses([AU, 0, 0], IDENTITY, [["planet", [AU - 1e7, 0, 0]]]), "station", [0, 0, 0])!;
    expect(light.intensity).toBe(0);
    expect(light.visibleFraction).toBe(0);
    expect(light.direction[0]).toBeCloseTo(-1, 12); // still says where the sun is
  });

  it("is null without a luminous body", () => {
    expect(sunlight(frames.filter((f) => f.id !== "sun"), poses([AU, 0, 0]), "station", [0, 0, 0])).toBeNull();
    expect(sunlight(frames, poses([AU, 0, 0]), "nowhere", [0, 0, 0])).toBeNull();
  });
});

describe("starlight", () => {
  // A binary: the Sun at the origin and a cooler companion a quarter as bright, both 1 AU from the station.
  const frames: FrameInfo[] = [
    { id: "system", parent: null, angularVelocity: [0, 0, 0], model: null },
    { id: "companion", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: 5e8, luminosity: SOLAR_LUMINOSITY / 4, temperature: 4400 } },
    { id: "sun", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: SUN_RADIUS, luminosity: SOLAR_LUMINOSITY } },
    { id: "station", parent: "system", angularVelocity: [0, 0, 0], model: null },
    { id: "planet", parent: "system", angularVelocity: [0, 0, 0], model: null, body: { radius: 6.371e6 } },
  ];
  const poses = (planet: Vec3) =>
    new Map<string, Pose>([
      ["system", { position: [0, 0, 0], orientation: IDENTITY }],
      ["sun", { position: [0, 0, 0], orientation: IDENTITY }],
      ["companion", { position: [AU, AU, 0], orientation: IDENTITY }],
      ["station", { position: [AU, 0, 0], orientation: IDENTITY }],
      ["planet", { position: planet, orientation: IDENTITY }],
    ]);
  const farAway: Vec3 = [0, 0, 5 * AU];

  it("gives each star its own direction, brightness and colour temperature, brightest first", () => {
    const [sun, companion, ...rest] = starlight(frames, poses(farAway), "station", [0, 0, 0]);
    expect(rest).toEqual([]);
    expect(sun.frame).toBe("sun");
    expect(sun.intensity).toBeCloseTo(1, 12);
    expect(sun.direction[0]).toBeCloseTo(-1, 12);
    expect(sun.temperature).toBe(5772); // none given: Sun-like
    expect(companion.frame).toBe("companion");
    expect(companion.intensity).toBeCloseTo(0.25, 12);
    expect(companion.direction[1]).toBeCloseTo(1, 12);
    expect(companion.temperature).toBe(4400);
  });

  it("eclipses one star while the other still shines", () => {
    const lights = starlight(frames, poses([AU, 1e7, 0]), "station", [0, 0, 0]); // the planet hides the companion
    expect(lights.map((l) => l.frame)).toEqual(["sun", "companion"]);
    expect(lights[0].intensity).toBeCloseTo(1, 12);
    expect(lights[1].intensity).toBe(0);
    expect(lights[1].visibleFraction).toBe(0);
  });

  it("puts a star the planet hides after one it does not, even when the hidden one is brighter", () => {
    const lights = starlight(frames, poses([AU - 1e7, 0, 0]), "station", [0, 0, 0]); // the planet hides the sun
    expect(lights.map((l) => l.frame)).toEqual(["companion", "sun"]);
    expect(sunlight(frames, poses([AU - 1e7, 0, 0]), "station", [0, 0, 0])!.intensity).toBeCloseTo(0.25, 12);
  });

  it("sums every star in the single-light summary", () => {
    const light = sunlight(frames, poses(farAway), "station", [0, 0, 0])!;
    expect(light.frame).toBe("sun");
    expect(light.intensity).toBeCloseTo(1.25, 12);
  });
});
