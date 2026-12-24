// A galaxy's disc, seen from off its plane: its light painted as a map of the plane. Pure functions; no rendering.

import { cross, dot, length, normalize, projectOnPlane, type Vec3 } from "../math/vec";
import type { DiscComponent } from "../net/protocol";
import { blackbodyColour } from "./blackbody";
import { saturate, seededRandom } from "./random";

/** A painted disc: `size`² RGB texels (brightest channel 1) over the square ±1 disc radius, x along `axis`, row 0 at y = −1. */
export interface DiscMap {
  disc: DiscComponent;
  size: number;
  texels: Float32Array;
}

/** Texels across a disc's map. */
export const DISC_MAP_SIZE = 1536;

/** The disc's own axes in the root frame: x along `axis` (made square to the pole), y, and the pole. */
export function discAxes(disc: Pick<DiscComponent, "pole" | "axis">): { x: Vec3; y: Vec3; pole: Vec3 } {
  const pole = normalize(disc.pole);
  const x = normalize(projectOnPlane(disc.axis, pole));
  return { x, y: cross(pole, x), pole };
}

/** Where the line of sight along unit `u` meets the disc's plane (disc radii, the disc's axes); null if it never does. */
export function discPoint(disc: DiscComponent, u: Vec3): readonly [number, number] | null {
  const { x, y, pole } = discAxes(disc);
  const t = dot(disc.centre, pole) / dot(u, pole);
  if (!(t > 0) || !Number.isFinite(t)) return null;
  return [t * dot(u, x) - dot(disc.centre, x), t * dot(u, y) - dot(disc.centre, y)];
}

/** The unit direction in which point (px, py) of the disc is seen: the inverse of discPoint. */
export function discDirection(disc: DiscComponent, px: number, py: number): Vec3 {
  const { x, y } = discAxes(disc);
  const c = disc.centre;
  return normalize([c[0] + px * x[0] + py * y[0], c[1] + px * x[1] + py * y[1], c[2] + px * x[2] + py * y[2]]);
}

const clamp01 = (v: number) => Math.min(1, Math.max(0, v));
const smoothstep = (a: number, b: number, v: number) => {
  const t = clamp01((v - a) / (b - a));
  return t * t * (3 - 2 * t);
};

/**
 * Where (r, θ) lies across the spiral arms (rad): 0 on an arm's ridge, ±π midway between two, growing towards the
 * galaxy's centre for a positive pitch. The arms are logarithmic spirals, crossing every circle at `pitch`, and start
 * on the axis at the bar's ends.
 */
export function armPhase(disc: Pick<DiscComponent, "arms" | "pitch" | "bar">, r: number, theta: number): number {
  const start = disc.bar > 0 ? disc.bar : 0.1;
  const phase = disc.arms * (theta - Math.log(r / start) / Math.tan((disc.pitch * Math.PI) / 180));
  return phase - 2 * Math.PI * Math.round(phase / (2 * Math.PI));
}

/** Smooth value noise in 0–1 on a unit lattice, from a table of random values. */
function valueNoise(random: () => number): (x: number, y: number) => number {
  const table = Float32Array.from({ length: 4096 }, random); // 64 × 64, repeating
  return (x, y) => {
    const ix = Math.floor(x);
    const iy = Math.floor(y);
    const fx = x - ix;
    const fy = y - iy;
    const sx = fx * fx * (3 - 2 * fx);
    const sy = fy * fy * (3 - 2 * fy);
    const x0 = ix & 63;
    const x1 = (ix + 1) & 63;
    const y0 = (iy & 63) << 6;
    const y1 = ((iy + 1) & 63) << 6;
    const a = table[y0 + x0] + (table[y0 + x1] - table[y0 + x0]) * sx;
    const b = table[y1 + x0] + (table[y1 + x1] - table[y1 + x0]) * sx;
    return a + (b - a) * sy;
  };
}

/** The pink of glowing hydrogen (Hα with a little Hβ), as it is drawn. */
const HII_COLOUR: Vec3 = [1, 0.32, 0.45];

/**
 * Paints a disc: an exponential disc of old stars (with a bar, if it has one), young arms along logarithmic spirals,
 * dust lanes on the arms' inner edges and along the bar, and star-forming knots strung along the arms, some of them
 * pink with glowing gas. With no arms it is only the smooth disc. The same disc always paints the same map.
 */
export function paintDisc(disc: DiscComponent, saturation = 1, size = DISC_MAP_SIZE): DiscMap {
  const random = seededRandom(7654321);
  const noise = valueNoise(random);
  const fractal = (x: number, y: number) => 0.55 * noise(x, y) + 0.3 * noise(2.1 * x + 17, 2.1 * y + 5) + 0.15 * noise(4.3 * x + 9, 4.3 * y + 31);
  const old = saturate(blackbodyColour(disc.temperature), saturation);
  const young = saturate(blackbodyColour(disc.armTemperature), saturation);
  const { arms, bar, dust, knots, scaleLength } = disc;
  const armStart = bar > 0 ? bar : 0.08;
  const texels = new Float32Array(size * size * 3);

  /** Arm light (0–1) at a point: the ridge, frayed by noise, from where the arms start. */
  const ridge = (phase: number, r: number) => (0.5 + 0.5 * Math.cos(phase)) ** 3 * smoothstep(0.92 * armStart, 1.15 * armStart, r);

  for (let j = 0; j < size; j++) {
    const y = (2 * (j + 0.5)) / size - 1;
    for (let i = 0; i < size; i++) {
      const x = (2 * (i + 0.5)) / size - 1;
      const r = Math.hypot(x, y);
      if (r >= 1) continue;
      const edge = 1 - smoothstep(0.65, 1, r);
      let smooth = Math.exp(-r / scaleLength);
      let blue = 0;
      let clear = 1;
      if (bar > 0) {
        const across = y / (0.2 * bar);
        smooth += 0.9 * Math.exp(-((x / (0.85 * bar)) ** 4) - across * across);
      }
      if (arms > 0) {
        const fray = fractal(x * 6 + 20, y * 6 + 20) - 0.5;
        const phase = armPhase(disc, Math.max(r, 1e-4), Math.atan2(y, x)) + 2.4 * fray;
        const arm = ridge(phase, r);
        // The noise is most of the work: only where there is an arm or a lane for it to show in.
        const clumps = arm > 0.002 ? fractal(x * 22 + 40, y * 22 + 40) : 0;
        blue = 1.5 * arm * Math.exp(-r / (1.7 * scaleLength)) * (0.25 + 1.5 * clumps * clumps);
        if (dust > 0) {
          const edgeOfArm = ridge(phase - 0.95, r) ** 2;
          const inBar = bar > 0 && r < 1.2 * bar;
          const filaments = edgeOfArm > 0.002 || inBar ? smoothstep(0.3, 0.65, fractal(x * 26 + 3, y * 26 + 11)) : 0;
          let lane = edgeOfArm * (0.35 + 0.65 * filaments);
          // Along a bar, a ragged lane down each half's leading side, bowing out from the centre.
          if (inBar) {
            const along = Math.min(1, Math.abs(x) / bar);
            const middle = Math.sign(x * disc.pitch) * bar * (0.03 + 0.12 * Math.sin(Math.PI * along)) + 0.08 * bar * fray;
            const across = (y - middle) / (0.06 * bar);
            lane = Math.max(lane, (0.25 + 0.5 * filaments) * Math.exp(-across * across) * smoothstep(0.1, 0.35, along) * (1 - smoothstep(0.8, 1, along)));
          }
          clear = 1 - dust * clamp01(lane);
        }
      }
      const t = (j * size + i) * 3;
      for (let c = 0; c < 3; c++) {
        // Dust reddens what it dims: blue is absorbed most.
        texels[t + c] = edge * (smooth * old[c] + blue * young[c]) * clear ** (0.8 + 0.3 * c);
      }
    }
  }

  // Knots: young clusters and the gas they light, each a small soft spot, thickest where the arms are.
  for (let placed = 0, tries = 0; arms > 0 && placed < knots && tries < knots * 200; tries++) {
    const r = Math.sqrt(random());
    const theta = random() * 2 * Math.PI;
    const x = r * Math.cos(theta);
    const y = r * Math.sin(theta);
    const phase = armPhase(disc, Math.max(r, 1e-4), theta) + 2.4 * (fractal(x * 6 + 20, y * 6 + 20) - 0.5);
    const light = ridge(phase, r) * Math.exp(-r / (2 * scaleLength)) * (1 - smoothstep(0.7, 0.95, r));
    if (random() > light) continue;
    placed++;
    const colour = random() < disc.hii ? HII_COLOUR : young;
    const radius = (0.003 + 0.008 * random() ** 3) * size * 0.5;
    const strength = (0.3 + 0.7 * random()) * Math.exp(-r / (4 * scaleLength));
    const ci = ((x + 1) / 2) * size;
    const cj = ((y + 1) / 2) * size;
    const reach = Math.ceil(2.5 * radius);
    for (let j = Math.max(0, Math.floor(cj) - reach); j <= Math.min(size - 1, cj + reach); j++) {
      for (let i = Math.max(0, Math.floor(ci) - reach); i <= Math.min(size - 1, ci + reach); i++) {
        const v = strength * Math.exp(-((i + 0.5 - ci) ** 2 + (j + 0.5 - cj) ** 2) / (radius * radius));
        for (let c = 0; c < 3; c++) texels[(j * size + i) * 3 + c] += v * colour[c];
      }
    }
  }

  let peak = 0;
  for (const v of texels) if (v > peak) peak = v;
  if (peak > 0) for (let t = 0; t < texels.length; t++) texels[t] /= peak;
  return { disc, size, texels };
}

/** The disc's glow along unit `u`: emissive RGB, black off the disc. */
export function discGlow(map: DiscMap, u: Vec3): Vec3 {
  const p = discPoint(map.disc, u);
  if (!p || Math.hypot(p[0], p[1]) >= 1) return [0, 0, 0];
  const texel = (v: number) => Math.min(map.size - 1, Math.floor(((v + 1) / 2) * map.size));
  const t = (texel(p[1]) * map.size + texel(p[0])) * 3;
  const b = map.disc.brightness;
  return [b * map.texels[t], b * map.texels[t + 1], b * map.texels[t + 2]];
}

/** Draws stars from a disc as it is seen: as thick on the sky as the disc is bright there. */
export interface DiscSampler {
  /** The disc's light over the whole sky: its brightness integrated over solid angle. */
  total: number;
  /** A star's direction, and the hue of the light there (its brightest channel 1). */
  sample(random: () => number): { direction: Vec3; hue: Vec3 };
}

export function discSampler(map: DiscMap): DiscSampler {
  const { disc, size, texels } = map;
  const { x: ax, y: ay, pole } = discAxes(disc);
  const height = Math.abs(dot(disc.centre, pole));
  const cx = dot(disc.centre, ax);
  const cy = dot(disc.centre, ay);
  const area = (2 / size) ** 2;
  const cumulative = new Float64Array(size * size);
  let sum = 0;
  for (let j = 0; j < size; j++) {
    const y = cy + (2 * (j + 0.5)) / size - 1;
    for (let i = 0; i < size; i++) {
      const x = cx + (2 * (i + 0.5)) / size - 1;
      const t = (j * size + i) * 3;
      const light = (texels[t] + texels[t + 1] + texels[t + 2]) / 3;
      sum += (light * area * height) / (x * x + y * y + height * height) ** 1.5; // the texel's solid angle
      cumulative[j * size + i] = sum;
    }
  }
  return {
    total: sum * disc.brightness,
    sample(random) {
      const target = random() * sum;
      let low = 0;
      let high = cumulative.length - 1;
      while (low < high) {
        const mid = (low + high) >> 1;
        if (cumulative[mid] > target) high = mid;
        else low = mid + 1;
      }
      const px = (2 * ((low % size) + random())) / size - 1;
      const py = (2 * (Math.floor(low / size) + random())) / size - 1;
      const rgb: Vec3 = [texels[low * 3], texels[low * 3 + 1], texels[low * 3 + 2]];
      const top = Math.max(...rgb) || 1;
      return { direction: discDirection(disc, px, py), hue: [rgb[0] / top, rgb[1] / top, rgb[2] / top] };
    },
  };
}

/** How far the disc's farthest point is from the system (disc radii): what a plane drawing it must fit within. */
export const discReach = (disc: DiscComponent): number => length(disc.centre) + Math.SQRT2;
