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
import { blackbodyColour } from "../world/blackbody";
import type { Starlight } from "../world/sunlight";
import { flareStrength } from "./lighting";

/** Film grain strength, in Babylon's units (±intensity/255 of brightness at the midtones; its default is 30). */
export const GRAIN_INTENSITY = 7;

/** Distance at which the suns' discs are drawn: just inside the star sphere, so they draw in front of the stars. */
export const SUN_DISTANCE = 1400;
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
 * How much brighter than white a star's disc is drawn. The pipeline renders in high dynamic range, so the excess is
 * what the bloom spreads into a glow round the disc; with effects off (P) the disc is plain white.
 */
export const STAR_GLOW = 128;

/**
 * Smallest angular radius a star's disc is drawn at (rad): about two pixels across on a 1080-line screen. A distant
 * companion star, far smaller than that, still shows as a bright point (and carries its lens flare).
 */
export const DISC_MIN_ANGULAR_RADIUS = 0.0012;

/**
 * How often a lens flare re-tests whether something hides its star (ms). The test is a ray pick through every opaque
 * model, triangle by triangle where the ray crosses it: each frame, it was a tenth of the frame's work, more on a
 * planet's 200,000-triangle terrain. Between tests the flare keeps its last answer; at this rate a flare passing
 * behind a pillar lags it by a few frames.
 */
export const FLARE_OCCLUSION_INTERVAL_MS = 80;

/**
 * Wraps `test` so that it runs at most once per `interval` ms (by `clock`), returning its last answer in between.
 */
export function throttled(test: () => boolean, interval: number, clock: () => number = () => performance.now()): () => boolean {
  let last = -Infinity;
  let answer = false;
  return () => {
    const now = clock();
    if (now - last >= interval) {
      answer = test();
      last = now;
    }
    return answer;
  };
}

/** A star on the sky: its disc, the disc's material and its lens flare, with the flare's untinted colours. */
interface StarView {
  disc: Mesh;
  material: StandardMaterial;
  flares: LensFlareSystem;
  baseColours: Color3[];
  visible: boolean;
}

/**
 * The post-processing and lens flares, switched on and off together (P): bloom on bright things only,
 * subtle chromatic aberration, vignette and film grain, and a disc and a lens flare for each star when nothing hides it.
 */
export class Effects {
  private readonly pipeline: DefaultRenderingPipeline;
  private readonly sprites: { glow: RawTexture; ghost: RawTexture; halo: RawTexture };
  private readonly stars: StarView[] = [];
  private enabled = true;

  /** `sky` is the star field: the suns hang off it to share its infinite distance (it follows the camera). */
  constructor(
    private readonly scene: Scene,
    private readonly camera: Camera,
    private readonly sky: TransformNode,
  ) {
    const pipeline = new DefaultRenderingPipeline("effects", true, scene, [camera]);
    pipeline.samples = 4; // MSAA: the canvas's own antialiasing no longer applies once rendering goes through post-processes
    pipeline.bloomEnabled = true;
    pipeline.bloomThreshold = 0.85; // only near-white: the suns (far brighter than white), the brightest stars, glare
    pipeline.bloomWeight = 0.7;
    pipeline.bloomKernel = 96; // wide: a sun's glow spreads well past its disc
    pipeline.bloomScale = 0.5;
    pipeline.chromaticAberrationEnabled = true;
    // A hint of colour fringing at the edges of the view, none at the centre: enough to read as a lens, not a blur.
    pipeline.chromaticAberration.aberrationAmount = 2.5;
    pipeline.chromaticAberration.radialIntensity = 1.5;
    pipeline.imageProcessingEnabled = true;
    pipeline.imageProcessing.vignetteEnabled = true;
    // Corners about a quarter darker, fading in from well off the centre (stretch widens the bright middle).
    pipeline.imageProcessing.vignetteWeight = 0.6;
    pipeline.imageProcessing.vignetteStretch = 0.3;
    // Fine film grain, strongest in the midtones and changing every frame: flat surfaces read as having texture,
    // and smooth gradients (the fill on a bare wall) stop banding.
    pipeline.grainEnabled = true;
    pipeline.grain.intensity = GRAIN_INTENSITY;
    pipeline.grain.animated = true;
    this.pipeline = pipeline;

    this.sprites = {
      glow: sprite(scene, "flare-glow", (r) => glowProfile(r, 2.5)),
      ghost: sprite(scene, "flare-ghost", (r) => 0.6 * glowProfile(r, 0.6)),
      halo: sprite(scene, "flare-halo", (r) => ringProfile(r, 0.8, 0.08)),
    };
  }

  /**
   * Places a disc and a lens flare on each star (see world/sunlight.ts: directions in the player's frame axes), at its
   * true angular size (at least DISC_MIN_ANGULAR_RADIUS) and in its colour temperature's colour. The flare's strength
   * follows the star's unobstructed brightness on a log scale (flareStrength); disc and flare both dim with the
   * visible fraction of the disc (eclipses) and vanish when it is fully hidden. The disc's surface brightness does
   * not change with distance, so distance does not dim it.
   */
  setSuns(lights: readonly Starlight[]): void {
    while (this.stars.length < lights.length) this.stars.push(this.createStar(this.stars.length));
    this.stars.forEach((star, i) => {
      const light = lights[i];
      const disc = light ? sunDisc(light.direction, Math.max(light.angularRadius, DISC_MIN_ANGULAR_RADIUS)) : null;
      const v = light ? Math.min(1, Math.max(0, light.visibleFraction)) : 0;
      star.visible = disc !== null && v > 0;
      star.disc.setEnabled(star.visible);
      star.flares.isEnabled = this.enabled && star.visible;
      if (!disc || !star.visible) return;
      // The suns hang off the sky, which turns with the root frame: bring the direction into the sky's axes.
      const position = new Vector3(...disc.position);
      const sky = this.sky.rotationQuaternion;
      if (sky) position.rotateByQuaternionToRef(Quaternion.Inverse(sky), position);
      star.disc.position.copyFrom(position);
      star.disc.scaling.setAll(Math.max(disc.radius, 1e-3));
      const colour = new Color3(...blackbodyColour(light.temperature));
      star.material.emissiveColor = colour.scale(v * STAR_GLOW);
      const flare = flareStrength(light.intensity / v) * v; // light.intensity already includes the eclipse
      star.flares.lensFlares.forEach((f, j) => (f.color = star.baseColours[j].multiply(colour).scale(flare)));
    });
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
    for (const star of this.stars) star.flares.isEnabled = on && star.visible;
  }

  /** A star's disc, an unlit unit sphere on the sky (setSuns places, sizes and colours it), and its lens flare. */
  private createStar(index: number): StarView {
    const disc = CreateSphere(`sun-${index}`, { diameter: 2, segments: 16 }, this.scene);
    const material = new StandardMaterial(`sun-${index}`, this.scene);
    material.disableLighting = true;
    disc.material = material;
    disc.isPickable = false;
    disc.parent = this.sky;
    disc.setEnabled(false);
    const flares = createFlares(this.scene, disc, `sun-flares-${index}`, this.sprites);
    flares.isEnabled = false;
    return { disc, material, flares, baseColours: flares.lensFlares.map((f) => f.color.clone()), visible: false };
  }
}

function sprite(scene: Scene, name: string, profile: (r: number) => number): RawTexture {
  const size = 128;
  const texture = RawTexture.CreateRGBATexture(radialSprite(size, profile), size, size, scene, true);
  texture.name = name;
  return texture;
}

/**
 * A glow around a star, then a short chain of faint ghosts and a halo along the line through the screen centre.
 * The colours are the lens's own (the ghosts' coatings tint them); setSuns multiplies them by the star's colour.
 */
function createFlares(
  scene: Scene,
  emitter: Mesh,
  name: string,
  sprites: { glow: RawTexture; ghost: RawTexture; halo: RawTexture },
): LensFlareSystem {
  const system = new LensFlareSystem(name, emitter, scene);
  system.borderLimit = 200; // fade out as the star nears the edge of the view
  const flares: [number, number, Color3, RawTexture][] = [
    [0.45, 0, new Color3(0.8, 0.8, 0.8), sprites.glow],
    [0.05, 0.35, new Color3(0.12, 0.16, 0.22), sprites.ghost],
    [0.03, 0.55, new Color3(0.2, 0.13, 0.07), sprites.ghost],
    [0.09, -0.4, new Color3(0.08, 0.12, 0.08), sprites.ghost],
    [0.2, -0.8, new Color3(0.07, 0.07, 0.1), sprites.halo],
    [0.06, -1.1, new Color3(0.12, 0.08, 0.14), sprites.ghost],
  ];
  for (const [size, position, color, texture] of flares) new LensFlare(size, position, color, "", system).texture = texture;
  system._isVisible = throttled(system._isVisible.bind(system), FLARE_OCCLUSION_INTERVAL_MS);
  return system;
}
