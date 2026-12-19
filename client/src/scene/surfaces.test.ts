import { describe, expect, it } from "vitest";
import { cubeDirection, detailPixels, environmentFaces, fractalNoise, heightField, normalPixels, surfaceFinish, surfaceKind, valueNoise, type SurfaceKind } from "./surfaces";

const KINDS: SurfaceKind[] = ["deck", "panel", "concrete", "rock", "fins", "fabric", "grime"];

describe("surfaceKind", () => {
  it("gives the content tool's opaque materials detail and leaves glass, glow and outer faces plain", () => {
    expect(surfaceKind("DeckA")).toBe("deck");
    expect(surfaceKind("Hull")).toBe("panel");
    expect(surfaceKind("Regolith")).toBe("rock");
    expect(surfaceKind("Glass")).toBeNull();
    expect(surfaceKind("GlassOutside")).toBeNull();
    expect(surfaceKind("LampGlow")).toBeNull();
    expect(surfaceKind("SomeBlenderMaterial")).toBeNull();
  });
});

describe("valueNoise", () => {
  it("stays in 0–1 and wraps: the last column runs on into the first", () => {
    const size = 64;
    const n = valueNoise(size, 8, 3);
    expect(Math.min(...n)).toBeGreaterThanOrEqual(0);
    expect(Math.max(...n)).toBeLessThanOrEqual(1);
    // Across the wrap, neighbours differ no more than neighbours elsewhere do.
    let inside = 0;
    let across = 0;
    for (let y = 0; y < size; y++) {
      inside = Math.max(inside, Math.abs(n[y * size + 1] - n[y * size]));
      across = Math.max(across, Math.abs(n[y * size] - n[y * size + size - 1]));
    }
    expect(across).toBeLessThan(inside * 2 + 1e-6);
  });

  it("is the same for the same seed and differs for another", () => {
    expect(valueNoise(16, 4, 1)).toEqual(valueNoise(16, 4, 1));
    expect(valueNoise(16, 4, 1)).not.toEqual(valueNoise(16, 4, 2));
  });
});

describe("heightField", () => {
  it.each(KINDS)("%s: in 0–1, not flat", (kind) => {
    const h = heightField(kind, 64);
    expect(Math.min(...h)).toBeGreaterThanOrEqual(0);
    expect(Math.max(...h)).toBeLessThanOrEqual(1);
    expect(Math.max(...h) - Math.min(...h)).toBeGreaterThan(0.1);
  });
});

describe("detailPixels", () => {
  it("is white at the top of the heightfield and 1 − contrast at the bottom", () => {
    const px = detailPixels(new Float32Array([1, 0]), 0.2);
    expect([...px.slice(0, 4)]).toEqual([255, 255, 255, 255]);
    expect(px[4]).toBe(Math.round(255 * 0.8));
  });
});

describe("normalPixels", () => {
  it("points straight out for a flat field", () => {
    const px = normalPixels(new Float32Array(16).fill(0.5), 4, 1);
    for (let i = 0; i < 16; i++) expect([px[4 * i], px[4 * i + 1], px[4 * i + 2]]).toEqual([128, 128, 255]);
  });

  it("tilts toward the low side of a slope (+X red when height falls along +x)", () => {
    const size = 8;
    // Height falling along +x in the middle columns (wrapping makes the ends rise again; look away from them).
    const h = new Float32Array(size * size).map((_, i) => 1 - (i % size) / size);
    const px = normalPixels(h, size, 4);
    const i = 4 * (3 * size + 3);
    expect(px[i]).toBeGreaterThan(128);
    expect(px[i + 1]).toBe(128);
  });
});

describe("fractalNoise", () => {
  it("stays in 0–1", () => {
    const n = fractalNoise(32, 2, 4, 9);
    expect(Math.min(...n)).toBeGreaterThanOrEqual(0);
    expect(Math.max(...n)).toBeLessThanOrEqual(1);
  });
});

describe("surfaceFinish", () => {
  it("makes bare metal metallic and smoother, and leaves paint, stone, cloth and glass to the models", () => {
    const hull = surfaceFinish("Hull")!;
    expect(hull.metallic).toBeGreaterThan(0.5);
    expect(hull.roughness).toBeLessThan(0.8);
    for (const name of ["Door", "Ladder", "Cargo", "Rock", "Concrete", "Chair", "Glass", "LampGlow"]) {
      expect(surfaceFinish(name)).toBeNull();
    }
  });
});

describe("cubeDirection", () => {
  it("points each face's centre along its axis and is unit length", () => {
    const axes = [[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]];
    axes.forEach((axis, face) => {
      const d = cubeDirection(face, 0, 0);
      d.forEach((c, i) => expect(c).toBeCloseTo(axis[i], 12));
      expect(Math.hypot(...cubeDirection(face, 0.7, -0.4))).toBeCloseTo(1, 12);
    });
  });

  it("meets the neighbouring face at a shared edge: +X's right edge is −Z's left", () => {
    const a = cubeDirection(0, 1, 0.3);
    const b = cubeDirection(5, -1, 0.3);
    a.forEach((c, i) => expect(c).toBeCloseTo(b[i], 12));
  });
});

describe("environmentFaces", () => {
  it("is brighter overhead than underfoot, and never black", () => {
    const size = 16;
    const faces = environmentFaces(size);
    expect(faces).toHaveLength(6);
    const mean = (f: Uint8Array) => f.reduce((sum, v, i) => (i % 4 === 0 ? sum + v : sum), 0) / (size * size);
    expect(mean(faces[2])).toBeGreaterThan(2 * mean(faces[3]));
    for (const f of faces) for (let i = 0; i < f.length; i += 4) expect(f[i]).toBeGreaterThan(0);
  });
});
