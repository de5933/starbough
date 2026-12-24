import { ProceduralTexture } from "@babylonjs/core/Materials/Textures/Procedurals/proceduralTexture";
import "@babylonjs/core/Materials/Textures/Procedurals/proceduralTextureSceneComponent";
import { PBRMaterial } from "@babylonjs/core/Materials/PBR/pbrMaterial";
import { Constants } from "@babylonjs/core/Engines/constants";
import { ShaderStore } from "@babylonjs/core/Engines/shaderStore";
import { Color3 } from "@babylonjs/core/Maths/math.color";
import type { Scene } from "@babylonjs/core/scene";
import type { SurfaceInfo } from "../net/protocol";

/** Texels round a body's equator. */
const MAP_WIDTH = 2048;

const NOISE = /* glsl */ `
vec3 hash3(vec3 p) {
  p = fract((p + seed * 7.13) * vec3(0.1031, 0.1030, 0.0973));
  p += dot(p, p.yxz + 33.33);
  return fract((p.xxy + p.yxx) * p.zyx);
}
/** Three noises at once, each 0 to 1. */
vec3 noise3(vec3 p) {
  vec3 i = floor(p), f = fract(p);
  f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
  return mix(
    mix(mix(hash3(i), hash3(i + vec3(1, 0, 0)), f.x), mix(hash3(i + vec3(0, 1, 0)), hash3(i + vec3(1, 1, 0)), f.x), f.y),
    mix(mix(hash3(i + vec3(0, 0, 1)), hash3(i + vec3(1, 0, 1)), f.x), mix(hash3(i + vec3(0, 1, 1)), hash3(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}
float noise(vec3 p) { return noise3(p).x; }
/** Fractal noise about 0, mostly within ±0.5. */
float fbm(vec3 p) {
  float v = 0.0, a = 0.5;
  for (int i = 0; i < 6; i++) { v += a * (noise(p) - 0.5); p = p.yzx * 2.03 + 19.1; a *= 0.5; }
  return v * 1.6;
}
/** p pushed about by fractal noise: one loop for all three axes, as compilers copy this into every place it is used. */
vec3 warped(vec3 p, float by) {
  vec3 q = p + 3.1, v = vec3(0.0);
  float a = 0.8;
  for (int i = 0; i < 5; i++) { v += a * (noise3(q) - 0.5); q = q.yzx * 2.03 + 19.1; a *= 0.5; }
  return p + by * v;
}
/** 1 on thin, wandering lines, 0 off them. */
float crack(vec3 p, float width) { return 1.0 - smoothstep(0.0, width, abs(noise(p) - 0.5)); }`;

const CRATERS = /* glsl */ `
/** Craters of one size: x their relief (radii), y the bright ejecta of the fresh ones. */
vec2 craterField(vec3 n, float size, float density) {
  vec3 p = n * size, cell = floor(p);
  vec2 sum = vec2(0.0);
  float patchy = 0.4 + 0.6 * noise(p * 3.0); // once, not per crater: the loops below are unrolled by some compilers
  for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++) {
    vec3 c = cell + vec3(float(x), float(y), float(z));
    vec3 h = hash3(c + size), k = hash3(c.zxy - size);
    vec3 centre = c + h;
    float away = length(centre);
    if (k.x > density || abs(away - size) > 0.5) continue; // only those whose centres lie near the surface
    float radius = 0.1 + 0.3 * k.y * k.y;
    float d = distance(p, centre * size / away) / radius;
    float bowl = d < 1.0 ? max(d * d - 1.0, -0.75) : 0.0;
    float rim = 0.3 * exp(-18.0 * (d - 1.0) * (d - 1.0));
    sum.x += (bowl + rim) * radius / size * 0.22;
    if (k.z > 0.86) sum.y += smoothstep(2.6, 0.6, d) * patchy;
  }
  return sum;
}
vec2 allCraters(vec3 n, float amount) {
  if (amount <= 0.0) return vec2(0.0);
  vec2 sum = vec2(0.0);
  float size = 3.0;
  for (int i = 0; i < 6; i++) { sum += craterField(n, size, amount * 0.75); size *= 2.07; }
  return sum;
}`;

/** What paints each type: its function of the point n on the unit sphere, and how `main` calls it. */
const PAINTERS: Record<SurfaceInfo["type"], { source: string; call: string }> = {
  banded: {
    call: "banded(n)",
    source: /* glsl */ `
vec3 banded(vec3 n) {
  float swirl = fbm(vec3(n.xy * 5.0, n.z * 16.0)) + 0.5 * fbm(vec3(n.xy * 13.0, n.z * 40.0));
  // Lanes shear past each other: eddies show where neighbouring bands meet.
  float lat = n.z + 0.035 * detail * swirl + 0.01 * fbm(n * 3.0);
  float band = noise(vec3(3.7, 8.1, lat * 9.0 + 40.0)) * 0.65 + noise(vec3(1.2, 5.5, lat * 24.0 + 80.0)) * 0.35;
  float streak = fbm(vec3(n.xy * 2.5, lat * 70.0));
  float t = smoothstep(0.32, 0.68, band + 0.25 * detail * streak);
  vec3 c = mix(mix(colourA, colourB, 0.5), mix(colourA, colourB, t), 0.35 + 0.65 * detail);
  c *= 1.0 + 0.35 * detail * streak;
  c = mix(c, colourC, smoothstep(0.72, 0.97, abs(n.z) + 0.05 * swirl) * 0.8);
  // One great oval storm.
  vec3 s = hash3(vec3(5.0, 6.0, 7.0));
  float lon = 6.2832 * s.x, at = -0.36 + 0.1 * s.y;
  vec2 q = vec2(dot(n.xy, vec2(-sin(lon), cos(lon))) / 0.13, (n.z - at) / 0.055);
  if (dot(n.xy, vec2(cos(lon), sin(lon))) > 0.0) {
    float r = length(q) + 0.25 * swirl;
    c = mix(c, mix(colourC, colourB, 0.5 + 0.5 * sin(9.0 * r)), smoothstep(1.1, 0.75, r) * detail * 0.8);
  }
  return c;
}`,
  },
  rocky: {
    call: "rocky(n, height)",
    source: CRATERS + /* glsl */ `
vec3 rocky(vec3 n, out float height) {
  float broad = fbm(warped(n * 1.7, 0.9)), fine = fbm(n * 14.0);
  vec2 pits = allCraters(n, craters);
  vec3 c = mix(colourB, colourA, smoothstep(-0.16, 0.16, broad + 0.25 * fine) * detail + 0.5 * (1.0 - detail));
  c *= 1.0 + 0.5 * detail * fine + 14.0 * clamp(pits.x, -0.02, 0.02);
  c = mix(c, colourC, clamp(pits.y, 0.0, 1.0) * 0.55);
  if (caps > 0.0) c = mix(c, colourC, smoothstep(1.0 - 0.45 * caps, 1.02 - 0.4 * caps, abs(n.z) + 0.16 * broad + 0.05 * fine));
  height = 0.014 * broad + 0.006 * fine + pits.x;
  if (scar > 0.0) { // quarries strung along a mass driver's track, on the face toward the star
    vec3 across = normalize(vec3(0.16, -0.42, 1.0)), along = normalize(cross(across, vec3(1.0, 0.0, 0.0)));
    float off = dot(n, across) - 0.12, run = dot(n, along);
    float facing = step(0.0, n.x), within = facing * smoothstep(0.52, 0.5, abs(run));
    float track = within * smoothstep(0.0045, 0.002, abs(off));
    float bank = within * smoothstep(0.009, 0.005, abs(off)) * smoothstep(0.0045, 0.006, abs(off));
    vec2 plot = vec2(run, off) * 34.0;
    vec3 pick = hash3(vec3(floor(plot), 4.0));
    vec2 edge = abs(fract(plot) - 0.5);
    float pit = facing * step(abs(off), 0.16 * (1.0 - abs(run) / 0.5)) * step(pick.x, 0.3) * step(max(edge.x, edge.y), 0.22 + 0.2 * pick.y);
    c = mix(c, c * 0.42, scar * max(track, 0.75 * pit));
    c = mix(c, colourC, scar * 0.5 * bank);
    height -= scar * (0.0025 * pit + 0.002 * track);
  }
  return c;
}`,
  },
  ice: {
    call: "icy(n, height)",
    source: CRATERS + /* glsl */ `
vec3 icy(vec3 n, out float height) {
  vec3 p = warped(n * 2.2, 0.5);
  float broad = fbm(p), fine = fbm(n * 18.0);
  float great = max(crack(p * 1.6 + 9.0, 0.022), crack(p.zxy * 2.3 + 31.0, 0.02));
  float small = max(crack(warped(n * 7.0, 0.35), 0.035), crack(warped(n.yzx * 13.0, 0.3) + 5.0, 0.04));
  float stain = smoothstep(-0.05, 0.2, fbm(n * 2.6 + 70.0));
  vec2 pits = allCraters(n, craters);
  vec3 c = mix(colourA, colourB, smoothstep(-0.05, 0.3, broad) * detail);
  c *= 1.0 + 0.25 * fine;
  c = mix(c, colourB, 0.5 * small * detail);
  c = mix(c, colourC, great * detail * (0.3 + 0.6 * stain));
  c = mix(c, colourA * 1.1, clamp(pits.y, 0.0, 1.0) * 0.5);
  height = 0.004 * broad + 0.002 * fine - 0.0022 * great * detail - 0.0009 * small * detail + pits.x * 0.8;
  return c;
}`,
  },
  eyeball: {
    call: "eyeball(n, height, glow)",
    source: /* glsl */ `
vec3 eyeball(vec3 n, out float height, out vec3 glow) { // local +X faces the star
  float sun = n.x;
  float broad = fbm(warped(n * 2.0, 0.8)), fine = fbm(n * 16.0);
  float flows = smoothstep(0.02, 0.16, fbm(warped(n * 4.5 + 20.0, 1.1)));
  vec3 c = colourA * (1.0 + 0.9 * detail * broad + 0.5 * fine);
  c = mix(c, colourA * vec3(0.5, 0.56, 0.42), flows * detail * 0.75); // glassy young lava
  c = mix(c, colourA * vec3(1.25, 1.2, 1.35), smoothstep(0.12, 0.2, fbm(n * 5.0 + 60.0)) * 0.6); // dry lakebeds
  c = mix(c, colourB * (1.0 + fine), smoothstep(0.62, 0.9, sun + 0.35 * broad) * 0.85);
  // Rain clouds wheel over the hottest ground; dust blows in streaks toward the dark.
  float turn = 1.4 * sun;
  vec3 wheel = vec3(sun * 3.0, (n.y * cos(turn) - n.z * sin(turn)) * 3.4, (n.y * sin(turn) + n.z * cos(turn)) * 3.4);
  float cloud = smoothstep(0.0, 0.42, fbm(warped(wheel, 1.2)) + 0.6 * fbm(warped(wheel * 3.1 + 9.0, 1.0)) + 0.36 * smoothstep(0.35, 1.0, sun) - 0.14);
  float dust = smoothstep(0.1, 0.34, fbm(vec3(sun * 2.0, normalize(n.yz + 1e-5) * 9.0) + 33.0)) * smoothstep(-0.1, 0.1, sun) * smoothstep(0.6, 0.25, sun);
  float ice = smoothstep(-0.17, -0.24, sun + 0.28 * broad + 0.06 * fine);
  c = mix(c, colourC * (1.0 + 0.35 * fine + 0.25 * broad), ice);
  c = mix(c, vec3(0.74, 0.7, 0.55), dust * 0.4);
  c = mix(c, vec3(0.8, 0.83, 0.85), cloud * 0.85);
  c = mix(c, vec3(0.72, 0.78, 0.8), 0.2 * smoothstep(0.0, 0.8, sun)); // the bright haze of thick air
  height = (0.012 * broad + 0.004 * fine) * (1.0 - cloud) * (1.0 - 0.7 * ice);
  // Settlements' lights along the dusk line.
  vec3 q = n * 150.0, h = hash3(floor(q));
  float belt = smoothstep(-0.15, -0.07, sun) * smoothstep(0.05, 0.0, sun);
  float town = smoothstep(0.0, 0.16, fbm(n * 9.0 + 12.0));
  float spot = smoothstep(0.42, 0.0, distance(fract(q), 0.3 + 0.4 * h.yzx)) * step(h.x, 0.1 + 0.35 * town);
  glow = lights * belt * spot * (0.25 + town) * vec3(1.0, 0.72, 0.4);
  return c;
}`,
  },
  veiled: {
    call: "veiled(n)",
    source: /* glsl */ `
vec3 veiled(vec3 n) {
  float wisp = fbm(vec3(n.xy * 2.2, n.z * 9.0));
  float band = noise(vec3(2.0, 9.0, n.z * 7.0 + 0.8 * wisp + 30.0));
  float under = smoothstep(0.1, 0.24, fbm(warped(n * 1.6 + 50.0, 0.6)));
  vec3 c = mix(colourA, colourB, smoothstep(0.25, 0.75, band) * detail);
  c = mix(c, colourC, under * 0.45 * detail);
  return c * (1.0 + 0.22 * detail * wisp);
}`,
  },
  molten: {
    call: "molten(n, height, glow)",
    source: CRATERS + /* glsl */ `
vec3 molten(vec3 n, out float height, out vec3 glow) { // local +X faces the star
  float broad = fbm(warped(n * 2.2, 0.9)), fine = fbm(n * 15.0);
  vec3 p = warped(n * 3.2, 0.8);
  float heat = smoothstep(-0.55, 0.9, n.x);
  float rift = max(crack(p, 0.015 + 0.06 * heat), crack(p.yzx * 2.4 + 7.0, 0.01 + 0.07 * heat));
  float sea = smoothstep(0.5, 0.62, n.x + 0.75 * broad + 0.12 * fine);
  float plates = crack(warped(n * 11.0, 0.5), 0.16);
  vec2 pits = allCraters(n, craters);
  float lava = clamp(max(rift * (0.25 + 0.75 * heat), sea * (0.3 + 0.7 * plates)), 0.0, 1.0);
  vec3 c = mix(colourB, colourA, smoothstep(-0.2, 0.2, broad + 0.3 * fine)) * (1.0 + 0.6 * fine);
  glow = lava * colourC * mix(vec3(0.7, 0.45, 0.3), vec3(1.0, 1.35, 1.6), lava * lava); // hotter is yellower
  height = (0.012 * broad + 0.005 * fine + pits.x) * (1.0 - sea) - 0.002 * rift;
  return mix(c, colourB, lava);
}`,
  },
};

/**
 * What a map holds: a surface's colour (display values), its relief (a normal map) or its own light (display values).
 * Each type's each map is a shader of its own. One shader for all of them took a real graphics driver, which inlines
 * every function and unrolls the loops, most of a minute to compile.
 */
type MapKind = "colour" | "relief" | "glow";

const FINISH: Record<MapKind, string> = {
  colour: /* glsl */ `
  vec3 c = surface(n);
  c = pow(clamp(c, 0.0, 1.0), vec3(1.0 / 2.2));`,
  relief: /* glsl */ `
  vec3 east = normalize(vec3(-n.y, n.x, 1e-6)), north = cross(n, east);
  const float s = 0.0022;
  vec3 h;
  for (int i = 0; i < 3; i++) {
    surface(normalize(n + s * (i == 1 ? east : i == 2 ? north : vec3(0.0))));
    if (i == 0) h.x = height; else if (i == 1) h.y = height; else h.z = height;
  }
  vec3 c = 0.5 + 0.5 * normalize(vec3((h.x - h.y) / s, (h.x - h.z) / s, 1.0));`,
  glow: /* glsl */ `
  surface(n);
  vec3 c = pow(clamp(glow, 0.0, 1.0), vec3(1.0 / 2.2));`,
};

/**
 * The name of the shader that paints one of a type's maps, longitude across (eastward from local +X) and latitude up,
 * from its SurfaceInfo. Everything is a function of the point on the unit sphere, so there is no seam and no pinch at
 * the poles.
 */
function mapShader(type: SurfaceInfo["type"], map: MapKind): string {
  const name = `planetSurface-${type}-${map}`;
  const { source, call } = PAINTERS[type];
  ShaderStore.ShadersStore[`${name}PixelShader`] ??= /* glsl */ `
precision highp float;
varying vec2 vUV;
uniform float seed, detail, craters, caps, scar, lights;
uniform vec3 colourA, colourB, colourC;
${NOISE}
${source}
float height = 0.0; // relief, in radii
vec3 glow = vec3(0.0);
vec3 surface(vec3 n) { return ${call}; }
void main(void) {
  float lon = 6.2831853 * vUV.x, lat = 3.1415927 * (vUV.y - 0.5);
  vec3 n = vec3(cos(lat) * cos(lon), cos(lat) * sin(lon), sin(lat));
  ${FINISH[map]}
  gl_FragColor = vec4(c, 1.0);
}`;
  return name;
}

function paint(name: string, surface: SurfaceInfo, map: MapKind, scene: Scene): ProceduralTexture {
  const texture = new ProceduralTexture(name, { width: MAP_WIDTH, height: MAP_WIDTH / 2 }, mapShader(surface.type, map), scene, null, true);
  texture.refreshRate = 0; // painted once
  texture.wrapU = Constants.TEXTURE_WRAP_ADDRESSMODE;
  texture.wrapV = Constants.TEXTURE_CLAMP_ADDRESSMODE;
  texture.anisotropicFilteringLevel = 8; // the limb is seen at a slant
  texture.setFloat("seed", surface.seed % 97);
  for (const key of ["detail", "craters", "caps", "scar", "lights"] as const) texture.setFloat(key, surface[key]);
  (["colourA", "colourB", "colourC"] as const).forEach((key, i) => texture.setColor3(key, new Color3(...surface.colours[i])));
  return texture;
}

/** A material with a body's painted surface: its colour, relief where it has ground to show, and light where it has its own. */
export function surfaceMaterial(name: string, surface: SurfaceInfo, scene: Scene): PBRMaterial {
  const m = new PBRMaterial(name, scene);
  m.metallic = 0;
  m.roughness = 1;
  m.albedoTexture = paint(`${name}-colour`, surface, "colour", scene);
  if (surface.type !== "banded" && surface.type !== "veiled") m.bumpTexture = paint(`${name}-relief`, surface, "relief", scene);
  if (surface.type === "molten" || surface.lights > 0) {
    m.emissiveTexture = paint(`${name}-glow`, surface, "glow", scene);
    m.emissiveColor = Color3.White();
  }
  return m;
}
