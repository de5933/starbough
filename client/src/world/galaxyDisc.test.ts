import { describe, expect, it } from "vitest";
import { dot, length, normalize, type Vec3 } from "../math/vec";
import type { DiscComponent, SkyInfo } from "../net/protocol";
import { armPhase, discAxes, discDirection, discGlow, discPoint, discSampler, paintDisc, type DiscMap } from "./galaxyDisc";
import { seededRandom } from "./random";
import { evenDirections, skyStars } from "./sky";

const disc: DiscComponent = {
  type: "disc", centre: [0.3, 0.4, -0.8], pole: [0.2, -0.1, 1], axis: [1, 0, 0], scaleLength: 0.3, brightness: 0.5,
  temperature: 4600, arms: 2, pitch: 17, armTemperature: 10000, bar: 0.3, dust: 0.7, knots: 50, hii: 0.2,
};

/** A uniformly bright disc, for checking against analytic results. */
function uniform(component: DiscComponent, size: number): DiscMap {
  const texels = new Float32Array(size * size * 3);
  for (let j = 0; j < size; j++) {
    for (let i = 0; i < size; i++) {
      if (Math.hypot((2 * (i + 0.5)) / size - 1, (2 * (j + 0.5)) / size - 1) < 1) texels.fill(1, (j * size + i) * 3, (j * size + i) * 3 + 3);
    }
  }
  return { disc: component, size, texels };
}

describe("the disc's plane", () => {
  it("has square, right-handed axes", () => {
    const { x, y, pole } = discAxes(disc);
    expect(dot(x, y)).toBeCloseTo(0, 12);
    expect(dot(x, pole)).toBeCloseTo(0, 12);
    expect(length(y)).toBeCloseTo(1, 12);
  });

  it("maps a point to the direction it is seen in and back", () => {
    for (const [px, py] of [[0, 0], [0.5, -0.3], [-0.9, 0.1]] as const) {
      const p = discPoint(disc, discDirection(disc, px, py))!;
      expect(p[0]).toBeCloseTo(px, 10);
      expect(p[1]).toBeCloseTo(py, 10);
    }
    expect(discDirection(disc, 0, 0)).toEqual(normalize(disc.centre));
  });

  it("is never met looking away from it", () => {
    const c = normalize(disc.centre);
    expect(discPoint(disc, [-c[0], -c[1], -c[2]])).toBeNull();
    expect(discGlow(uniform(disc, 8), [-c[0], -c[1], -c[2]])).toEqual([0, 0, 0]);
  });
});

describe("armPhase", () => {
  it("is 0 along a logarithmic spiral of the given pitch from the bar's end", () => {
    const k = Math.tan((disc.pitch * Math.PI) / 180);
    for (const theta of [0, 1, 3, 5]) expect(armPhase(disc, disc.bar * Math.exp(k * theta), theta)).toBeCloseTo(0, 10);
  });
});

describe("paintDisc", () => {
  it("is the same each time, peaks at 1 and is dark outside the disc", () => {
    const map = paintDisc(disc, 1.5, 96);
    expect(paintDisc(disc, 1.5, 96).texels).toEqual(map.texels);
    expect(map.texels.reduce((a, b) => Math.max(a, b), 0)).toBeCloseTo(1, 6);
    expect(map.texels.every((v) => v >= 0)).toBe(true);
    expect([...map.texels.slice(0, 3)]).toEqual([0, 0, 0]);
  });

  it("is smooth and round with no arms or bar", () => {
    const size = 64;
    const { texels } = paintDisc({ ...disc, arms: 0, bar: 0, dust: 0, knots: 0 }, 1, size);
    const at = (i: number, j: number) => texels[(j * size + i) * 3];
    expect(at(40, 32)).toBeCloseTo(at(32, 40), 6);
    expect(at(40, 32)).toBeCloseTo(at(23, 31), 6);
    expect(at(36, 32)).toBeGreaterThan(at(46, 32));
  });
});

describe("discSampler", () => {
  it("totals the disc's solid angle: 2π(1 − h / √(h² + 1)) for a uniform one seen from its axis", () => {
    const h = 0.7;
    const faceOn: DiscComponent = { ...disc, centre: [0, 0, -h], pole: [0, 0, 1], brightness: 1 };
    const sampler = discSampler(uniform(faceOn, 400));
    expect(sampler.total).toBeCloseTo(2 * Math.PI * (1 - h / Math.hypot(h, 1)), 2);
    const random = seededRandom(5);
    for (let i = 0; i < 200; i++) {
      const { direction } = sampler.sample(random);
      expect(length(direction)).toBeCloseTo(1, 10);
      expect(Math.hypot(...discPoint(faceOn, direction)!)).toBeLessThan(1.01);
    }
  });
});

describe("a sky with a disc", () => {
  it("puts its clustered stars on the disc", () => {
    const sky: SkyInfo = { stars: 500, starTemperature: [4000, 9000], clustered: 1, saturation: 1, galaxy: [disc] };
    const field = skyStars(sky, [paintDisc(disc, 1, 128)]);
    for (let i = 0; i < field.directions.length; i += 3) {
      const u: Vec3 = [field.directions[i], field.directions[i + 1], field.directions[i + 2]];
      expect(Math.hypot(...discPoint(disc, u)!)).toBeLessThan(1.02);
    }
  });

  it("is no band: most of the sky is clear of it", () => {
    const directions = evenDirections(2000);
    const covered = directions.filter((u) => discGlow(uniform(disc, 64), u)[0] > 0).length / directions.length;
    expect(covered).toBeGreaterThan(0.05);
    expect(covered).toBeLessThan(0.4);
  });
});
