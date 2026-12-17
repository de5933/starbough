import type { Camera } from "@babylonjs/core/Cameras/camera";
import "@babylonjs/core/Culling/ray"; // scene.pickWithRay, which the lens flares use to test occlusion
import { LensFlare } from "@babylonjs/core/LensFlares/lensFlare";
import { LensFlareSystem } from "@babylonjs/core/LensFlares/lensFlareSystem";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { RawTexture } from "@babylonjs/core/Materials/Textures/rawTexture";
import { Color3 } from "@babylonjs/core/Maths/math.color";
import { Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { CreateSphere } from "@babylonjs/core/Meshes/Builders/sphereBuilder";
import type { Mesh } from "@babylonjs/core/Meshes/mesh";
import type { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import { DefaultRenderingPipeline } from "@babylonjs/core/PostProcesses/RenderPipeline/Pipelines/defaultRenderingPipeline";
import "@babylonjs/core/PostProcesses/RenderPipeline/postProcessRenderPipelineManagerSceneComponent";
import type { Scene } from "@babylonjs/core/scene";
import { normalize, type Vec3 } from "../math/vec";

/** Distance at which the sun disc is drawn: just inside the star sphere, so it draws in front of the stars. */
export const SUN_DISTANCE = 1400;
/** The Sun's angular radius from 1 AU (rad): about 0.53° across. */
const SUN_ANGULAR_RADIUS_1AU = Math.asin(6.957e8 / 1.496e11);

/**
 * Where to draw the sun disc, in the player's frame axes relative to the camera: `direction` scaled to
 * SUN_DISTANCE, and the disc radius there that keeps the star's true angular size. Null with no direction.
 */
export function sunDisc(direction: Vec3 | null, angularRadius: number): { position: Vec3; radius: number } | null {
  if (!direction || Math.hypot(...direction) === 0) return null;
  const d = normalize(direction);
  return { position: [d[0] * SUN_DISTANCE, d[1] * SUN_DISTANCE, d[2] * SUN_DISTANCE], radius: SUN_DISTANCE * Math.tan(angularRadius) };
}

/** Brightness (0–1) of a soft glow at normalised radius r (0 centre, 1 edge): (1 − r)^power, 0 outside. */
export function glowProfile(r: number, power: number): number {
  return r >= 1 ? 0 : (1 - r) ** power;
}

/** Brightness (0–1) of a thin halo ring centred on `radius` with Gaussian half-width `width`, 0 outside r = 1. */
export function ringProfile(r: number, radius: number, width: number): number {
  return r >= 1 ? 0 : Math.exp(-(((r - radius) / width) ** 2));
}

/**
 * An RGBA image (size × size, row-major) of a radially symmetric white sprite whose brightness at
 * normalised radius r is profile(r). Colour is premultiplied by brightness, for additive blending.
 */
export function radialSprite(size: number, profile: (r: number) => number): Uint8Array {
  const pixels = new Uint8Array(size * size * 4);
  const half = size / 2;
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const r = Math.hypot(x + 0.5 - half, y + 0.5 - half) / half;
      const v = Math.round(255 * Math.min(1, Math.max(0, profile(r))));
      const i = (y * size + x) * 4;
      pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = v;
    }
  }
  return pixels;
}

/**
 * The post-processing and lens flares, switched on and off together (P): bloom on bright things only,
 * subtle chromatic aberration and vignette, and a lens flare from the sun when nothing hides it.
 */
export class Effects {
  private readonly pipeline: DefaultRenderingPipeline;
  private readonly flares: LensFlareSystem;
  private readonly sun: Mesh;
  private readonly sunMaterial: StandardMaterial;
  private readonly flareColours: Color3[];
  private enabled = true;
  private sunVisible = false;

  /** `sky` is the star field: the sun hangs off it to share its infinite distance (it follows the camera). */
  constructor(
    private readonly scene: Scene,
    private readonly camera: Camera,
    private readonly sky: TransformNode,
  ) {
    const sun = createSun(scene, sky);
    this.sun = sun;
    this.sunMaterial = sun.material as StandardMaterial;

    const pipeline = new DefaultRenderingPipeline("effects", true, scene, [camera]);
    pipeline.samples = 4; // MSAA: the canvas's own antialiasing no longer applies once rendering goes through post-processes
    pipeline.bloomEnabled = true;
    pipeline.bloomThreshold = 0.85; // only near-white: the sun, the brightest stars, glare
    pipeline.bloomWeight = 0.35;
    pipeline.bloomKernel = 48;
    pipeline.bloomScale = 0.5;
    pipeline.chromaticAberrationEnabled = true;
    pipeline.chromaticAberration.aberrationAmount = 6;
    pipeline.chromaticAberration.radialIntensity = 1; // none at the centre, growing towards the edges
    pipeline.imageProcessingEnabled = true;
    pipeline.imageProcessing.vignetteEnabled = true;
    pipeline.imageProcessing.vignetteWeight = 1; // corners about 40% darker, edges a little less
    this.pipeline = pipeline;

    this.flares = createFlares(scene, sun);
    this.flareColours = this.flares.lensFlares.map((f) => f.color.clone());
    this.setSun(null, 0);
  }

  /**
   * Places the star: `direction` toward it in the player's frame axes (null: no star), at its true
   * `angularRadius`. The disc and its flare dim with the `visibleFraction` of the disc (eclipses) and vanish
   * when it is fully hidden. `intensity` (1 at 1 AU) is accepted for symmetry with the scene light; the disc's
   * surface brightness does not change with distance, so it does not dim it.
   */
  setSun(direction: Vec3 | null, _intensity: number, angularRadius = SUN_ANGULAR_RADIUS_1AU, visibleFraction = 1): void {
    const disc = sunDisc(direction, angularRadius);
    this.sunVisible = disc !== null && visibleFraction > 0;
    this.sun.setEnabled(this.sunVisible);
    this.flares.isEnabled = this.enabled && this.sunVisible;
    if (!disc) return;
    // The sun hangs off the sky, which turns with the root frame: bring the direction into the sky's axes.
    const position = new Vector3(...disc.position);
    const sky = this.sky.rotationQuaternion;
    if (sky) position.rotateByQuaternionToRef(Quaternion.Inverse(sky), position);
    this.sun.position.copyFrom(position);
    this.sun.scaling.setAll(Math.max(disc.radius, 1e-3));
    const v = Math.min(1, Math.max(0, visibleFraction));
    this.sunMaterial.emissiveColor = SUN_COLOUR.scale(v);
    this.flares.lensFlares.forEach((f, i) => (f.color = this.flareColours[i].scale(v)));
  }

  get isEnabled(): boolean {
    return this.enabled;
  }

  setEnabled(on: boolean): void {
    if (on === this.enabled) return;
    this.enabled = on;
    const manager = this.scene.postProcessRenderPipelineManager;
    if (on) manager.attachCamerasToRenderPipeline(this.pipeline.name, this.camera);
    else manager.detachCamerasFromRenderPipeline(this.pipeline.name, this.camera);
    this.flares.isEnabled = on && this.sunVisible;
  }
}

const SUN_COLOUR = new Color3(1, 0.97, 0.9);

/** The star: an unlit, white-hot unit sphere on the sky (setSun places and sizes it). */
function createSun(scene: Scene, sky: TransformNode): Mesh {
  const sun = CreateSphere("sun", { diameter: 2, segments: 16 }, scene);
  const m = new StandardMaterial("sun", scene);
  m.disableLighting = true;
  m.emissiveColor = SUN_COLOUR.clone();
  sun.material = m;
  sun.isPickable = false;
  sun.parent = sky;
  return sun;
}

function sprite(scene: Scene, name: string, profile: (r: number) => number): RawTexture {
  const size = 128;
  const texture = RawTexture.CreateRGBATexture(radialSprite(size, profile), size, size, scene, true);
  texture.name = name;
  return texture;
}

/** A glow around the sun, then a short chain of faint ghosts and a halo along the line through the screen centre. */
function createFlares(scene: Scene, sun: Mesh): LensFlareSystem {
  const system = new LensFlareSystem("sun-flares", sun, scene);
  system.borderLimit = 200; // fade out as the sun nears the edge of the view
  const glow = sprite(scene, "flare-glow", (r) => glowProfile(r, 2.5));
  const ghost = sprite(scene, "flare-ghost", (r) => 0.6 * glowProfile(r, 0.6));
  const halo = sprite(scene, "flare-halo", (r) => ringProfile(r, 0.8, 0.08));
  const flares: [number, number, Color3, RawTexture][] = [
    [0.35, 0, new Color3(0.55, 0.5, 0.42), glow],
    [0.05, 0.35, new Color3(0.12, 0.16, 0.22), ghost],
    [0.03, 0.55, new Color3(0.2, 0.13, 0.07), ghost],
    [0.09, -0.4, new Color3(0.08, 0.12, 0.08), ghost],
    [0.2, -0.8, new Color3(0.07, 0.07, 0.1), halo],
    [0.06, -1.1, new Color3(0.12, 0.08, 0.14), ghost],
  ];
  for (const [size, position, color, texture] of flares) new LensFlare(size, position, color, "", system).texture = texture;
  return system;
}
