// Small helpers the sky generators share. Pure functions.

import type { Vec3 } from "../math/vec";

/**
 * `colour` with its saturation scaled by `s` about its luminance (Rec. 709 weights): 1 leaves it, 0 makes it grey;
 * above 1 a channel may pass 1 (the emissive then blooms) and none goes below 0.
 */
export function saturate(colour: Vec3, s: number): Vec3 {
  const l = 0.2126 * colour[0] + 0.7152 * colour[1] + 0.0722 * colour[2];
  return [Math.max(0, l + s * (colour[0] - l)), Math.max(0, l + s * (colour[1] - l)), Math.max(0, l + s * (colour[2] - l))];
}

/** A seeded Park–Miller generator: uniform in (0, 1). */
export function seededRandom(seed: number): () => number {
  let state = seed;
  return () => ((state = (state * 16807) % 2147483647) - 1) / 2147483646;
}
