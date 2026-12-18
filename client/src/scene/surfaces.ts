/**
 * Procedural surface detail for the generated models, which carry flat colours only: tileable greyscale detail
 * (multiplied into a material's colour) and a matching normal map, per kind of surface. Pure functions over
 * heightfields (row-major, size × size, values 0–1) that wrap at the edges, so every texture tiles seamlessly.
 */

/** Kinds of surface, by the look of their detail. */
export type SurfaceKind = "deck" | "panel" | "concrete" | "rock" | "fins" | "fabric" | "grime";

/** Material name (content tool's palette) → kind of detail; materials not listed get none (glass, glow, bounds). */
const KINDS: Record<string, SurfaceKind> = {
  DeckA: "deck",
  DeckB: "deck",
  ShipDeck: "deck",
  HallFloor: "deck",
  Pad: "concrete",
  Wall: "panel",
  Hull: "panel",
  Hub: "panel",
  Spoke: "panel",
  Gate: "panel",
  HallWall: "panel",
  Pier: "panel",
  Raft: "panel",
  Engine: "grime",
  Cargo: "panel",
  Door: "panel",
  Ballast: "rock",
  Concrete: "concrete",
  Regolith: "rock",
  Rock: "rock",
  Radiator: "fins",
  Chair: "fabric",
  Console: "grime",
  Ladder: "grime",
};

/** The detail a material gets, by its name: null for materials without (glass, glowing, unknown). */
export function surfaceKind(materialName: string): SurfaceKind | null {
  if (materialName.endsWith("Glow") || materialName.endsWith("Outside")) return null;
  return KINDS[materialName] ?? null;
}

/** How each kind is drawn: metres one texture tile covers, how far the detail darkens, and bump strength. */
export const SURFACE_STYLE: Record<SurfaceKind, { tile: number; contrast: number; bump: number }> = {
  deck: { tile: 4, contrast: 0.22, bump: 0.6 },
  panel: { tile: 4, contrast: 0.18, bump: 0.5 },
  concrete: { tile: 3, contrast: 0.2, bump: 0.35 },
  rock: { tile: 6, contrast: 0.35, bump: 0.8 },
  fins: { tile: 2, contrast: 0.25, bump: 0.7 },
  fabric: { tile: 0.5, contrast: 0.2, bump: 0.3 },
  grime: { tile: 2, contrast: 0.15, bump: 0.2 },
};

/** A small, fast, seeded pseudo-random generator (mulberry32): 0 ≤ x < 1. */
export function random(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** Tileable value noise: `cells` random values a side, smoothly interpolated over size × size samples (0–1). */
export function valueNoise(size: number, cells: number, seed: number): Float32Array {
  const next = random(seed);
  const lattice = new Float32Array(cells * cells).map(() => next());
  const out = new Float32Array(size * size);
  const smooth = (t: number) => t * t * (3 - 2 * t);
  for (let y = 0; y < size; y++) {
    const gy = (y / size) * cells;
    const y0 = Math.floor(gy);
    const ty = smooth(gy - y0);
    for (let x = 0; x < size; x++) {
      const gx = (x / size) * cells;
      const x0 = Math.floor(gx);
      const tx = smooth(gx - x0);
      const at = (i: number, j: number) => lattice[((j % cells) * cells + (i % cells)) >>> 0];
      const a = at(x0, y0) + (at(x0 + 1, y0) - at(x0, y0)) * tx;
      const b = at(x0, y0 + 1) + (at(x0 + 1, y0 + 1) - at(x0, y0 + 1)) * tx;
      out[y * size + x] = a + (b - a) * ty;
    }
  }
  return out;
}

/** Fractal noise: octaves of value noise, each twice as fine and half as strong, normalised to 0–1. */
export function fractalNoise(size: number, baseCells: number, octaves: number, seed: number): Float32Array {
  const out = new Float32Array(size * size);
  let amplitude = 1;
  let total = 0;
  for (let o = 0; o < octaves; o++) {
    const layer = valueNoise(size, baseCells << o, seed + 101 * o);
    for (let i = 0; i < out.length; i++) out[i] += layer[i] * amplitude;
    total += amplitude;
    amplitude /= 2;
  }
  for (let i = 0; i < out.length; i++) out[i] /= total;
  return out;
}

/** Distance (in samples, wrapping) from `v` to the nearest multiple of `period`. */
function toGrid(v: number, period: number): number {
  const m = ((v % period) + period) % period;
  return Math.min(m, period - m);
}

/**
 * A surface kind's heightfield (0 low – 1 high), size × size, tileable. Decks: square plates with sunken seams and
 * a raised tread; panels: wide panels with seams and rivets at their corners; concrete: fine speckle and pits;
 * rock: lumpy fractal noise with small pebbles; fins: parallel ribs; fabric: a fine weave; grime: soft blotches.
 */
export function heightField(kind: SurfaceKind, size: number, seed = 1): Float32Array {
  const noise = fractalNoise(size, 4, 5, seed);
  const fine = valueNoise(size, size / 4, seed + 7);
  const out = new Float32Array(size * size);
  const seam = size / 128; // groove half-width
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const i = y * size + x;
      let h: number;
      switch (kind) {
        case "deck": {
          // Four 1 m plates a tile (4 m), tread bumps in a staggered grid, seams between plates.
          const plate = size / 4;
          const edge = Math.min(toGrid(x, plate), toGrid(y, plate));
          // Round tread bumps every 1/8 plate, alternate rows shifted half a step.
          const step = plate / 8;
          const row = Math.floor((y + step / 2) / step);
          const bump = Math.hypot(toGrid(x + (row % 2) * (step / 2), step), toGrid(y, step));
          const tread = Math.max(0, 1 - bump / (step * 0.3));
          h = 0.55 + 0.1 * noise[i] + 0.15 * tread;
          if (edge < seam) h = 0.1;
          break;
        }
        case "panel": {
          // Panels 2 m × 1 m, seams, and a rivet near each corner.
          const w = size / 2;
          const hgt = size / 4;
          const ex = toGrid(x, w);
          const ey = toGrid(y, hgt);
          const rivet = Math.max(0, 1 - Math.hypot(ex - size / 48, ey - size / 48) / (size / 200));
          h = 0.55 + 0.15 * noise[i] + 0.3 * rivet;
          if (Math.min(ex, ey) < seam) h = 0.12;
          break;
        }
        case "concrete":
          h = 0.5 + 0.25 * (noise[i] - 0.5) + 0.25 * (fine[i] - 0.5) - (fine[i] > 0.93 ? 0.3 : 0);
          break;
        case "rock": {
          const pebble = fine[i] > 0.8 ? (fine[i] - 0.8) * 2.5 : 0;
          h = 0.15 + 0.7 * noise[i] + 0.15 * pebble;
          break;
        }
        case "fins": {
          const rib = 0.5 + 0.5 * Math.cos((2 * Math.PI * x) / (size / 16));
          h = 0.2 + 0.7 * rib + 0.1 * noise[i];
          break;
        }
        case "fabric": {
          const weave = 0.5 + 0.25 * Math.sin((2 * Math.PI * x) / (size / 64)) * Math.sin((2 * Math.PI * y) / (size / 64));
          h = 0.7 * weave + 0.3 * fine[i];
          break;
        }
        case "grime":
          h = 0.3 + 0.7 * noise[i];
          break;
      }
      out[i] = Math.min(1, Math.max(0, h));
    }
  }
  return out;
}

/**
 * Greyscale detail (RGBA bytes) to multiply into a material's colour: 1 at the heightfield's top, down to
 * 1 − contrast at its bottom, plus a little blotchy wear from `noise`, so seams, pits and grime read darker.
 */
export function detailPixels(height: Float32Array, contrast: number, noise?: Float32Array): Uint8Array {
  const out = new Uint8Array(height.length * 4);
  for (let i = 0; i < height.length; i++) {
    const wear = noise ? 0.06 * (noise[i] - 0.5) : 0;
    const v = Math.round(255 * Math.min(1, Math.max(0, 1 - contrast * (1 - height[i]) + wear)));
    out[4 * i] = out[4 * i + 1] = out[4 * i + 2] = v;
    out[4 * i + 3] = 255;
  }
  return out;
}

/**
 * A tangent-space normal map (RGBA bytes, +Y up as OpenGL and glTF expect) of a heightfield, by central differences
 * wrapping at the edges; `strength` scales the slopes (heights are in units of the tile's width / `size`).
 */
export function normalPixels(height: Float32Array, size: number, strength: number): Uint8Array {
  const out = new Uint8Array(height.length * 4);
  const h = (x: number, y: number) => height[((y + size) % size) * size + ((x + size) % size)];
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const dx = (h(x + 1, y) - h(x - 1, y)) * strength;
      const dy = (h(x, y + 1) - h(x, y - 1)) * strength;
      // Image rows run down; the normal map's +Y (green) is up the image, against increasing y.
      const n = [-dx, dy, 1];
      const len = Math.hypot(n[0], n[1], n[2]);
      const i = 4 * (y * size + x);
      out[i] = Math.round(((n[0] / len) * 0.5 + 0.5) * 255);
      out[i + 1] = Math.round(((n[1] / len) * 0.5 + 0.5) * 255);
      out[i + 2] = Math.round(((n[2] / len) * 0.5 + 0.5) * 255);
      out[i + 3] = 255;
    }
  }
  return out;
}
