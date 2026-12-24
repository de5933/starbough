import { Constants } from "@babylonjs/core/Engines/constants";
import { ShaderStore } from "@babylonjs/core/Engines/shaderStore";
import { Material } from "@babylonjs/core/Materials/material";
import { ShaderMaterial } from "@babylonjs/core/Materials/shaderMaterial";
import { Color3 } from "@babylonjs/core/Maths/math.color";
import type { Vector3 } from "@babylonjs/core/Maths/math.vector";
import { Mesh } from "@babylonjs/core/Meshes/mesh";
import { VertexData } from "@babylonjs/core/Meshes/mesh.vertexData";
import type { Scene } from "@babylonjs/core/scene";
import type { BodyInfo, RingInfo, SurfaceInfo } from "../net/protocol";

/** How far above the ground a body's air is drawn, in radii: thicker than life, so that it shows as a soft edge. */
const AIR_HEIGHT = 0.025;

// The shaders work in the body's own axes with its radius as the unit: `eye` is the camera there, `sun` points to the star.
ShaderStore.ShadersStore["planetShellVertexShader"] = /* glsl */ `
precision highp float;
attribute vec3 position;
uniform mat4 worldViewProjection;
varying vec3 vPoint;
void main(void) { vPoint = position; gl_Position = worldViewProjection * vec4(position, 1.0); }`;

const OUTPUT = /* glsl */ `
uniform float display; // 1 when nothing downstream turns linear light into display values
vec3 shown(vec3 c) { return display > 0.5 ? pow(c, vec3(1.0 / 2.2)) : c; }`;

ShaderStore.ShadersStore["planetAirFragmentShader"] = /* glsl */ `
precision highp float;
varying vec3 vPoint;
uniform vec3 eye, sun, light, colour;
uniform float density, top;
${OUTPUT}
void main(void) {
  vec3 ray = normalize(vPoint - eye);
  float along = -dot(eye, ray);
  float miss = length(eye + along * ray); // how close the line of sight passes to the centre
  vec3 n;
  float air;
  if (miss < 1.0) { // over the disc: thicker toward the limb
    float slant = sqrt(1.0 - miss * miss);
    n = eye + (along - slant) * ray;
    air = 0.1 + 0.9 * pow(1.0 - slant, 2.2);
  } else { // past the edge: fading out with height
    n = (eye + along * ray) / miss;
    float h = (miss - 1.0) / (top - 1.0);
    air = exp(-4.5 * h) * (1.0 - smoothstep(0.7, 1.0, h));
  }
  float up = dot(n, sun);
  float day = smoothstep(-0.18, 0.45, up);
  // Light that grazes the air is reddened, as at any sunset.
  vec3 tint = mix(colour * vec3(1.15, 0.75, 0.5), colour, smoothstep(-0.05, 0.35, up));
  gl_FragColor = vec4(shown(tint * light * day), density * air * mix(0.25, 1.0, day));
}`;

ShaderStore.ShadersStore["planetRingFragmentShader"] = /* glsl */ `
precision highp float;
varying vec3 vPoint;
uniform vec3 eye, sun, light, colour;
uniform float inner, outer, opacity;
${OUTPUT}
float hash(float x) { return fract(sin(x * 127.1) * 43758.5453); }
float noise(float x) { float i = floor(x), f = fract(x); return mix(hash(i), hash(i + 1.0), f * f * (3.0 - 2.0 * f)); }
/** Whether the line from p along unit d meets the body. */
bool blocked(vec3 p, vec3 d) { float b = dot(p, d); return b < 0.0 && dot(p, p) - b * b < 1.0; }
void main(void) {
  float r = length(vPoint.xy), width = outer - inner, t = (r - inner) / width;
  if (t < 0.0 || t > 1.0) discard;
  vec3 toEye = normalize(eye - vPoint);
  if (blocked(vPoint, toEye)) discard; // behind the planet
  float grain = 0.5 * noise(r * 38.0) + 0.3 * noise(r * 130.0) + 0.2 * noise(r * 420.0);
  // A broad ring has structure: a thin inner part, a dense middle, a dark division, a paler outer part.
  float parts = mix(0.22, 1.0, smoothstep(0.2, 0.3, t))
    * mix(1.0, 0.07, smoothstep(0.635, 0.645, t) * smoothstep(0.71, 0.7, t)) * mix(1.0, 0.65, step(0.7, t));
  float a = opacity * mix(1.0, parts, smoothstep(0.3, 0.7, width));
  a *= smoothstep(0.0, 0.02, t) * smoothstep(1.0, 0.985, t) * (0.45 + 0.75 * grain);
  // Seen at a slant there is more of it in the way.
  a = 1.0 - pow(1.0 - clamp(a, 0.0, 0.97), 1.0 / max(0.25, abs(toEye.z)));
  // From its unlit side only what leaks through shows; the body's shadow falls across it.
  float lit = blocked(vPoint, sun) ? 0.015 : sign(sun.z) == sign(eye.z) ? 1.0 : 0.45;
  gl_FragColor = vec4(shown(colour * (0.75 + 0.45 * grain) * light * lit), a);
}`;

/** The star's light on a body, and where the camera is, both in the body's own axes and radii. */
export interface ShellView {
  eye: Vector3;
  sun: Vector3;
  light: Color3;
}

/** Something drawn round a body: its mesh, a child of the body's unit sphere, told each frame where it is seen from. */
export interface Shell {
  mesh: Mesh;
  view(v: ShellView): void;
}

function shell(name: string, fragment: string, data: VertexData, uniforms: string[], scene: Scene, set: (m: ShaderMaterial) => void): Shell {
  const mesh = new Mesh(name, scene);
  data.applyToMesh(mesh);
  const m = new ShaderMaterial(name, scene, { vertex: "planetShell", fragment }, {
    attributes: ["position"],
    uniforms: ["worldViewProjection", "eye", "sun", "light", "colour", "display", ...uniforms],
    needAlphaBlending: true,
  });
  m.alphaMode = Constants.ALPHA_COMBINE;
  m.transparencyMode = Material.MATERIAL_ALPHABLEND;
  m.disableDepthWrite = true;
  m.depthFunction = Constants.ALWAYS; // drawn in order, as the bodies are
  m.backFaceCulling = false;
  set(m);
  mesh.material = m;
  mesh.isPickable = false;
  return {
    mesh,
    view(v) {
      m.setVector3("eye", v.eye);
      m.setVector3("sun", v.sun);
      m.setColor3("light", v.light);
      m.setFloat("display", scene.imageProcessingConfiguration.applyByPostProcess ? 0 : 1);
    },
  };
}

/** A sphere with its poles on ±Z, u eastward from +X and v northward: the map planetTextures.ts paints. */
export function globe(radius = 1, around = 128, up = 64): VertexData {
  const positions: number[] = [];
  const uvs: number[] = [];
  const indices: number[] = [];
  for (let j = 0; j <= up; j++) {
    const lat = Math.PI * (j / up - 0.5);
    for (let i = 0; i <= around; i++) {
      const lon = (2 * Math.PI * i) / around;
      positions.push(radius * Math.cos(lat) * Math.cos(lon), radius * Math.cos(lat) * Math.sin(lon), radius * Math.sin(lat));
      uvs.push(i / around, j / up);
      if (i === around || j === up) continue;
      const a = j * (around + 1) + i;
      const b = a + around + 1;
      indices.push(a, b, a + 1, a + 1, b, b + 1);
    }
  }
  const data = new VertexData();
  data.positions = positions;
  data.normals = positions.map((p) => p / radius);
  data.uvs = uvs;
  data.indices = indices;
  return data;
}

/** A body's air: a soft edge on its day side, and a haze that thickens toward the limb. */
export function createAir(name: string, air: NonNullable<SurfaceInfo["atmosphere"]>, scene: Scene): Shell {
  const top = 1 + AIR_HEIGHT;
  return shell(name, "planetAir", globe(top), ["density", "top"], scene, (m) => {
    m.setColor3("colour", new Color3(...air.colour));
    m.setFloat("density", air.density);
    m.setFloat("top", top);
    m.backFaceCulling = true; // the near side covers the whole disc, once
  });
}

/** A body's ring, in its equator plane. */
export function createRing(name: string, ring: RingInfo, body: BodyInfo, scene: Scene): Shell {
  const inner = ring.inner / body.radius;
  const outer = ring.outer / body.radius;
  const positions: number[] = [];
  const indices: number[] = [];
  const around = 256;
  const reach = outer / Math.cos(Math.PI / around); // the polygon's sides clear the true edge, which the shader cuts
  for (let i = 0; i <= around; i++) {
    const a = (2 * Math.PI * i) / around;
    positions.push(inner * Math.cos(a), inner * Math.sin(a), 0, reach * Math.cos(a), reach * Math.sin(a), 0);
    if (i < around) indices.push(2 * i, 2 * i + 1, 2 * i + 2, 2 * i + 2, 2 * i + 1, 2 * i + 3);
  }
  const data = new VertexData();
  data.positions = positions;
  data.indices = indices;
  return shell(name, "planetRing", data, ["inner", "outer", "opacity"], scene, (m) => {
    m.setColor3("colour", new Color3(...ring.colour));
    m.setFloat("inner", inner);
    m.setFloat("outer", outer);
    m.setFloat("opacity", ring.opacity);
  });
}
