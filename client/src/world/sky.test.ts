import { describe, expect, it } from "vitest";
import { dot, normalize, type Vec3 } from "../math/vec";
import type { SkyInfo, SpheroidComponent } from "../net/protocol";
import { blackbodyColour } from "./blackbody";
import { evenDirections, glowBrightness, plainStars, skyGlow, skyStars, spheroidColumn } from "./sky";
import { saturate } from "./random";

/** ∫ (1 + s²)^−5/2 ds = s(2s² + 3) / 3(1 + s²)^3/2: the column of a round Plummer sphere through its centre. */
const plummer = (s: number) => (s * (2 * s * s + 3)) / (3 * (1 + s * s) ** 1.5);

/** ∫₀^∞ (1 + m²)^−5/2 dt by Simpson's rule (t = τ/(1 − τ)), for checking the closed form. */
function numericColumn(s: Pick<SpheroidComponent, "centre" | "pole" | "axisRatio">, u: Vec3): number {
  const n = normalize(s.pole);
  const steps = 20000;
  let sum = 0;
  for (let i = 0; i <= steps; i++) {
    const tau = Math.min(i / steps, 1 - 1e-9);
    const t = tau / (1 - tau);
    const x: Vec3 = [u[0] * t - s.centre[0], u[1] * t - s.centre[1], u[2] * t - s.centre[2]];
    const z = dot(x, n);
    const m2 = dot(x, x) - z * z + (z / s.axisRatio) ** 2;
    const f = (1 + m2) ** -2.5 / (1 - tau) ** 2;
    sum += f * (i === 0 || i === steps ? 1 : i % 2 ? 4 : 2);
  }
  return (sum / (3 * steps));
}

const spheroid = (centre: Vec3, pole: Vec3 = [0, 0, 1], axisRatio = 1): SpheroidComponent => ({
  type: "spheroid",
  centre,
  pole,
  axisRatio,
  brightness: 0.1,
  temperature: 4600,
});

describe("spheroidColumn", () => {
  it("matches the round Plummer sphere's column towards, away from and across the centre", () => {
    const d = 1.5;
    const s = spheroid([d, 0, 0]);
    expect(spheroidColumn(s, [1, 0, 0])).toBeCloseTo(plummer(d) + 2 / 3, 10);
    expect(spheroidColumn(s, [-1, 0, 0])).toBeCloseTo(2 / 3 - plummer(d), 10);
    // Across: impact parameter d, so 2 / 3K⁴ with K² = 1 + d².
    expect(spheroidColumn(s, [0, 1, 0])).toBeCloseTo(2 / (3 * (1 + d * d) ** 2), 10);
  });

  it("is the full axis's half-column from the centre: 2/3 across, 2q/3 along the pole", () => {
    const s = spheroid([0, 0, 0], [0, 0, 1], 0.6);
    expect(spheroidColumn(s, [1, 0, 0])).toBeCloseTo(2 / 3, 10);
    expect(spheroidColumn(s, [0, 0, 1])).toBeCloseTo((2 * 0.6) / 3, 10);
  });

  it("matches numerical integration for a flattened, tilted spheroid in any direction", () => {
    const s = spheroid([-0.5, 0.7, 0.4], [0.3, -0.2, 0.9], 0.55);
    for (const u of evenDirections(24)) {
      expect(spheroidColumn(s, u)).toBeCloseTo(numericColumn(s, u), 6);
    }
  });

  it("stays accurate looking away from a distant galaxy, where the closed form would cancel", () => {
    const d = 1e4;
    // ∫_d^∞ s⁻⁵ ds = 1 / 4d⁴ to leading order.
    expect(spheroidColumn(spheroid([d, 0, 0]), [-1, 0, 0]) * 4 * d ** 4).toBeCloseTo(1, 6);
  });
});

describe("skyGlow", () => {
  it("is the component's brightness, in its colour, straight at the centre, and fainter elsewhere", () => {
    const s = spheroid([-0.4, 0.5, 0.6], [0, 0, 1], 0.7);
    const toward = normalize(s.centre);
    const colour = blackbodyColour(s.temperature);
    skyGlow([s], toward).forEach((c, i) => expect(c).toBeCloseTo(s.brightness * colour[i], 12));
    // A flattened spheroid peaks a little off its centre, towards its long axes.
    for (const u of evenDirections(200)) expect(glowBrightness([s], u)).toBeLessThanOrEqual(s.brightness * 1.02);
    expect(glowBrightness([s], [-toward[0], -toward[1], -toward[2]])).toBeLessThan(s.brightness / 5);
  });

  it("adds components, and is dark with none", () => {
    const a = spheroid([1, 0, 0]);
    const b = spheroid([0, 1, 0]);
    expect(glowBrightness([a, b], [0, 0, 1])).toBeCloseTo(glowBrightness([a], [0, 0, 1]) + glowBrightness([b], [0, 0, 1]), 12);
    expect(skyGlow([], [1, 0, 0])).toEqual([0, 0, 0]);
  });
});

describe("skyStars", () => {
  const sky: SkyInfo = { stars: 4000, starTemperature: [3900, 6000], clustered: 1, saturation: 1, galaxy: [spheroid([1, 0, 0])] };
  const towardCentre = (field: { directions: Float32Array }) => {
    let n = 0;
    for (let i = 0; i < field.directions.length; i += 3) if (field.directions[i] > 0) n++;
    return n / (field.directions.length / 3);
  };

  it("draws unit directions, the same for the same seed", () => {
    const field = skyStars(sky);
    expect(field.directions.length).toBe(sky.stars * 3);
    for (let i = 0; i < field.directions.length; i += 3) {
      expect(Math.hypot(field.directions[i], field.directions[i + 1], field.directions[i + 2])).toBeCloseTo(1, 5);
    }
    expect(skyStars(sky)).toEqual(field);
  });

  it("crowds clustered stars towards the centre and spreads the rest evenly", () => {
    expect(towardCentre(skyStars(sky))).toBeGreaterThan(0.75); // one core radius out: ~79% of the glow is that side
    expect(towardCentre(skyStars({ ...sky, clustered: 0 }))).toBeCloseTo(0.5, 1);
    expect(towardCentre(skyStars({ ...sky, galaxy: [] }))).toBeCloseTo(0.5, 1);
  });

  it("colours each star as a black body in the range, scaled by its brightness", () => {
    const field = skyStars(sky);
    const [rc, gc] = blackbodyColour(sky.starTemperature[0]);
    const [rh, gh] = blackbodyColour(sky.starTemperature[1]);
    for (let i = 0; i < field.colours.length; i += 3) {
      const [r, g] = [field.colours[i], field.colours[i + 1]];
      expect(r).toBeGreaterThan(0);
      const ratio = g / r; // brightness cancels
      expect(ratio).toBeGreaterThanOrEqual(gc / rc - 1e-6);
      expect(ratio).toBeLessThanOrEqual(gh / rh + 1e-6);
    }
  });
});

describe("saturate", () => {
  it("keeps the colour at 1, greys it at 0 and deepens it above 1, keeping its luminance", () => {
    const c: Vec3 = [1, 0.85, 0.73];
    const lum = (v: Vec3) => 0.2126 * v[0] + 0.7152 * v[1] + 0.0722 * v[2];
    expect(saturate(c, 1)).toEqual(c);
    const grey = saturate(c, 0);
    expect(grey[0]).toBeCloseTo(grey[2], 12);
    const deep = saturate(c, 2);
    expect(lum(deep)).toBeCloseTo(lum(c), 12);
    expect(deep[0] - deep[2]).toBeCloseTo(2 * (c[0] - c[2]), 12);
    expect(Math.min(...saturate([1, 0.2, 0], 5))).toBe(0); // never negative
  });
});

describe("plainStars", () => {
  it("spreads white stars evenly", () => {
    const field = plainStars(3000);
    expect(field.directions.length).toBe(9000);
    let up = 0;
    for (let i = 2; i < field.directions.length; i += 3) if (field.directions[i] > 0) up++;
    expect(up / 3000).toBeCloseTo(0.5, 1);
  });
});
