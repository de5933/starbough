import { describe, expect, it } from "vitest";
import { blackbodyColour, SOLAR_TEMPERATURE } from "./blackbody";

describe("blackbodyColour", () => {
  it("is white at the daylight white point (about 6,600 K)", () => {
    const [r, g, b] = blackbodyColour(6600);
    expect(r).toBeCloseTo(1, 2);
    expect(g).toBeGreaterThan(0.97);
    expect(b).toBeCloseTo(1, 2);
  });

  it("makes the Sun a faintly warm white", () => {
    const [r, g, b] = blackbodyColour(SOLAR_TEMPERATURE);
    expect(r).toBe(1);
    expect(g).toBeGreaterThan(0.93);
    expect(b).toBeGreaterThan(0.85);
    expect(b).toBeLessThan(g);
  });

  it("makes an M dwarf orange and a white dwarf blue-white", () => {
    const [mr, mg, mb] = blackbodyColour(3170); // Danu B, M4V
    expect(mr).toBe(1);
    expect(mg).toBeGreaterThan(0.6);
    expect(mg).toBeLessThan(0.8);
    expect(mb).toBeLessThan(0.55);
    const [wr, wg, wb] = blackbodyColour(15140); // Enlil A, DA4
    expect(wb).toBe(1);
    expect(wr).toBeLessThan(wg);
    expect(wg).toBeLessThan(wb);
    expect(wr).toBeGreaterThan(0.6);
  });

  it("gets steadily bluer as the star gets hotter", () => {
    let last = -Infinity;
    for (let k = 2000; k <= 30000; k += 500) {
      const [r, , b] = blackbodyColour(k);
      expect(b - r).toBeGreaterThanOrEqual(last);
      last = b - r;
    }
  });

  it("stays in range at the extremes and for nonsense", () => {
    for (const k of [0, -5, 500, 1e6, NaN, Infinity]) {
      for (const c of blackbodyColour(k)) {
        expect(c).toBeGreaterThanOrEqual(0);
        expect(c).toBeLessThanOrEqual(1);
      }
    }
  });
});
