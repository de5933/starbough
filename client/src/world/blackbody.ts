// The colour of a star's light from its effective temperature. Pure functions; no rendering.

import type { Vec3 } from "../math/vec";

/** The Sun's effective temperature (K): the colour of a light source that does not give one. */
export const SOLAR_TEMPERATURE = 5772;

/**
 * Colour (RGB, 0–1, display values as the materials take them) of a black body at `kelvin`, white-balanced to
 * daylight at about 6,600 K: an M dwarf is orange, the Sun a faintly warm white, a white dwarf blue-white.
 * Tanner Helland's fit to the CIE 1964 10° blackbody locus (good to a few percent from 1,000 K to 40,000 K);
 * temperatures outside that range are clamped to it.
 */
export function blackbodyColour(kelvin: number): Vec3 {
  const t = Math.min(400, Math.max(10, Number.isFinite(kelvin) ? kelvin / 100 : SOLAR_TEMPERATURE / 100));
  const channel = (v: number) => Math.min(255, Math.max(0, v)) / 255;
  const red = t <= 66 ? 255 : 329.698727446 * (t - 60) ** -0.1332047592;
  const green = t <= 66 ? 99.4708025861 * Math.log(t) - 161.1195681661 : 288.1221695283 * (t - 60) ** -0.0755148492;
  const blue = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.log(t - 10) - 305.0447927307;
  return [channel(red), channel(green), channel(blue)];
}
