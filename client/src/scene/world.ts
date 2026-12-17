import type { Camera } from "@babylonjs/core/Cameras/camera";
import { UniversalCamera } from "@babylonjs/core/Cameras/universalCamera";
import type { Engine } from "@babylonjs/core/Engines/engine";
import { DirectionalLight } from "@babylonjs/core/Lights/directionalLight";
import { HemisphericLight } from "@babylonjs/core/Lights/hemisphericLight";
import { PointLight } from "@babylonjs/core/Lights/pointLight";
import { CascadedShadowGenerator } from "@babylonjs/core/Lights/Shadows/cascadedShadowGenerator";
import { ShadowGenerator } from "@babylonjs/core/Lights/Shadows/shadowGenerator";
import { ImportMeshAsync } from "@babylonjs/core/Loading/sceneLoader";
import type { Material } from "@babylonjs/core/Materials/material";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { Color3, Color4 } from "@babylonjs/core/Maths/math.color";
import { Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { CreateBox } from "@babylonjs/core/Meshes/Builders/boxBuilder";
import { CreateCapsule } from "@babylonjs/core/Meshes/Builders/capsuleBuilder";
import type { AbstractMesh } from "@babylonjs/core/Meshes/abstractMesh";
import { Mesh } from "@babylonjs/core/Meshes/mesh";
import { VertexData } from "@babylonjs/core/Meshes/mesh.vertexData";
import { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import { Scene } from "@babylonjs/core/scene";
import "@babylonjs/loaders/glTF";
import { anyPerpendicular, cross, normalize, quatFromBasis, type Quat, type Vec3 } from "../math/vec";
import type { EntityState } from "../net/protocol";
import type { Pose } from "../world/frames";
import { Effects } from "./effects";
import {
  pointShadowRange,
  shadowedFrameLights,
  SUN_CASCADE_LAMBDA,
  SUN_CASCADES,
  SUN_SHADOW_MAX_Z,
  sunLightIntensity,
  type FrameLight,
} from "./lighting";

const v3 = (v: Vec3) => new Vector3(v[0], v[1], v[2]);
const q4 = (q: Quat) => new Quaternion(q[0], q[1], q[2], q[3]);

/** Node names with these suffixes are volumes the simulation reads, never drawn (see content/README.md). */
const HIDDEN_SUFFIXES = ["-colonly", "-ladder", "-bounds"];

/**
 * The rendered world, in the coordinates of the player's frame (right-handed, same as the server).
 * Every frame has a node posed relative to the player's frame; its model, lights and entities hang off it.
 * The player's own frame is static here, so the stars turn instead.
 */
export class WorldView {
  readonly scene: Scene;
  readonly camera: UniversalCamera;
  private readonly stars: Mesh;
  private readonly frames = new Map<string, TransformNode>();
  private readonly loading = new Set<string>();
  private readonly entities = new Map<string, TransformNode>();
  private readonly crateMaterial: StandardMaterial;
  private readonly visorMaterial: StandardMaterial;
  private readonly avatarMaterial: StandardMaterial;
  /** Bloom, chromatic aberration, vignette and the sun's lens flare (P toggles them). */
  readonly effects: Effects;
  /** Sunlight, in the player's frame's axes; off when the star is hidden or too far. */
  private readonly sun: DirectionalLight;
  private readonly sunShadows: CascadedShadowGenerator;
  /** Each loaded frame's interior light at its origin, and the cube shadow generators made for some of them. */
  private readonly frameLights = new Map<string, PointLight>();
  private readonly frameShadows = new Map<string, ShadowGenerator>();
  /** Avatar and crate meshes: they cast in every shadow map, the frame lights' included. */
  private entityCasters: AbstractMesh[] = [];

  constructor(engine: Engine) {
    const scene = new Scene(engine);
    scene.useRightHandedSystem = true;
    scene.clearColor = new Color4(0.005, 0.005, 0.02, 1);
    scene.ambientColor = new Color3(0.25, 0.25, 0.3);
    this.scene = scene;

    this.camera = new UniversalCamera("camera", Vector3.Zero(), scene);
    this.camera.inputs.clear(); // view is driven by the player controller
    this.camera.rotationQuaternion = Quaternion.Identity();
    this.camera.minZ = 0.05;
    this.camera.maxZ = 10000; // the ship's round trip reaches ~3 km; logarithmic depth comes with M3
    this.camera.fov = 1.2;

    // A low ambient fill, so what the sun and the frame lights leave in shadow is dark but readable.
    const fill = new HemisphericLight("fill", new Vector3(0, 0, 1), scene);
    fill.intensity = 0.1;
    fill.groundColor = new Color3(0.25, 0.25, 0.3);
    fill.specular = Color3.Black(); // a fill has no highlight

    this.sun = new DirectionalLight("sun", new Vector3(0, 0, -1), scene);
    this.sun.diffuse = new Color3(1, 0.97, 0.92);
    this.sun.intensity = 0;
    this.sun.setEnabled(false); // until setSun says where it is
    this.sunShadows = createSunShadows(this.sun, this.camera);

    this.stars = createStars(scene, 3000, 1500);
    this.stars.infiniteDistance = true; // always behind everything, however far the ship flies
    this.effects = new Effects(scene, this.camera, this.stars); // the sun sits on the sky with the stars
    this.crateMaterial = material(scene, "crate", new Color3(0.85, 0.5, 0.15));
    this.visorMaterial = material(scene, "visor", new Color3(0.9, 0.1, 0.1), true);
    this.avatarMaterial = material(scene, "avatar", new Color3(0.2, 0.6, 0.9));
  }

  /** The scene node for a frame (created on first use, at the player's origin until posed). */
  private frameNode(id: string): TransformNode {
    let node = this.frames.get(id);
    if (!node) {
      node = new TransformNode(`frame-${id}`, this.scene);
      node.rotationQuaternion = Quaternion.Identity();
      this.frames.set(id, node);
    }
    return node;
  }

  /** Loads a frame's model under its node, with a light at the frame's origin (the ring's axis, the ship's core). */
  async loadModel(frameId: string, url: string): Promise<void> {
    if (this.loading.has(frameId)) return;
    this.loading.add(frameId);
    const parent = this.frameNode(frameId);
    const light = new PointLight(`light-${frameId}`, Vector3.Zero(), this.scene);
    light.intensity = 1.0;
    light.falloffType = PointLight.FALLOFF_STANDARD;
    light.range = 1000;
    light.parent = parent;
    light.shadowEnabled = false; // only the nearest frame lights get (cube-mapped) shadows: see updateFrameShadows
    this.frameLights.set(frameId, light);

    const { meshes } = await ImportMeshAsync(url, this.scene);
    for (const mesh of meshes) {
      if (!mesh.parent) mesh.parent = parent; // the loader's __root__
      if (HIDDEN_SUFFIXES.some((suffix) => mesh.name.endsWith(suffix))) {
        mesh.isVisible = false;
        continue;
      }
      allowLights(mesh.material);
      if (!mesh.getTotalVertices()) continue; // the loader's empty root and marker nodes
      // Glass (alpha-blended) neither casts nor takes shadows, nor hides the sun's lens flare: sunlight
      // falls through the windows and canopies, and you can see the sun through them.
      if (mesh.material?.needAlphaBlendingForMesh(mesh)) continue;
      mesh.isBlocker = true; // opaque: hides the sun's lens flare
      mesh.receiveShadows = true;
      this.sunShadows.addShadowCaster(mesh, false);
    }

    // The cube shadow map reaches the model's farthest corner and no further, for depth precision.
    light.computeWorldMatrix(true);
    const { min, max } = parent.getHierarchyBoundingVectors(true, (m) => m.isVisible);
    const at = light.getAbsolutePosition();
    light.shadowMinZ = 0.1;
    light.shadowMaxZ = pointShadowRange([at.x, at.y, at.z], [min.x, min.y, min.z], [max.x, max.y, max.z]);
  }

  /**
   * Sunlight: `direction` is a unit vector toward the sun in the player's frame's axes, `intensity` the
   * irradiance (1 = full sunlight at 1 AU). Null or (near) zero switches the light and its shadows off.
   */
  setSun(direction: Vec3 | null, intensity: number): void {
    const power = direction && Math.hypot(...direction) > 1e-9 ? sunLightIntensity(intensity) : 0;
    const on = power > 0;
    if (direction && on) {
      const toSun = normalize(direction);
      this.sun.direction.set(-toSun[0], -toSun[1], -toSun[2]); // the way the light travels
      this.sun.intensity = power;
    }
    if (this.sun.isEnabled(false) !== on) this.sun.setEnabled(on);
  }

  /**
   * Gives cube shadow maps to the frame lights nearest the player (their own frame's first), and takes
   * them from the rest. A generator, once made, is kept for when the player comes back.
   */
  private updateFrameShadows(playerFrame: string, playerPosition: Vec3): void {
    const candidates: FrameLight[] = [];
    for (const frame of this.frameLights.keys()) {
      const at = this.frameNode(frame).position; // the light sits at its frame's origin
      candidates.push({ frame, distance: Math.hypot(at.x - playerPosition[0], at.y - playerPosition[1], at.z - playerPosition[2]) });
    }
    const wanted = new Set(shadowedFrameLights(candidates, playerFrame));
    for (const [frame, light] of this.frameLights) {
      const on = wanted.has(frame);
      if (on && !this.frameShadows.has(frame)) this.frameShadows.set(frame, this.createFrameShadows(light));
      if (light.shadowEnabled !== on) light.shadowEnabled = on;
    }
  }

  /**
   * A frame light's cube shadow map. Only avatars and crates cast in it: the light sits inside the
   * model (in the ring's hub drum, on the ship's mid floor), so the model's own walls would black out
   * everything it lights. Few casters also keep the six renders a frame cheap.
   */
  private createFrameShadows(light: PointLight): ShadowGenerator {
    const shadows = new ShadowGenerator(1024, light, true, this.camera);
    shadows.usePoissonSampling = true; // PCF has no cube-map path; Poisson softens the 0.1–0.2 m texels at the ring's deck
    shadows.bias = 0.0003; // of the light's depth range: about 4 cm at the ring's 143 m, a few mm in the ship
    shadows.normalBias = 0.02;
    this.entityCasters = this.entityCasters.filter((m) => !m.isDisposed());
    for (const mesh of this.entityCasters) shadows.addShadowCaster(mesh, false);
    return shadows;
  }

  /** An avatar or crate mesh: casts in every shadow map and receives them. */
  private castAndReceive(mesh: AbstractMesh): void {
    mesh.receiveShadows = true;
    this.sunShadows.addShadowCaster(mesh, false);
    for (const shadows of this.frameShadows.values()) shadows.addShadowCaster(mesh, false);
    this.entityCasters.push(mesh);
  }

  /** Places every frame, given its pose relative to the player's frame. */
  setFramePoses(poses: ReadonlyMap<string, Pose>): void {
    for (const [id, pose] of poses) {
      const node = this.frameNode(id);
      node.position.copyFrom(v3(pose.position));
      node.rotationQuaternion!.copyFrom(q4(pose.orientation));
    }
  }

  /** Orients the star field: the inertial root's orientation as seen from the player's frame. */
  setStars(orientation: Quat): void {
    this.stars.rotationQuaternion = q4(orientation);
  }

  setCamera(position: Vec3, rotation: Quat): void {
    this.camera.position.copyFrom(v3(position));
    this.camera.rotationQuaternion!.copyFrom(q4(rotation));
  }

  /** Syncs meshes with the entity list. The local player's avatar is shown only when <paramref name="showSelf"/>. */
  sync(entities: EntityState[], selfId: string, showSelf: boolean, selfFacing: Vec3 | null, height: number, radius: number): void {
    const seen = new Set<string>();
    for (const e of entities) {
      seen.add(e.id);
      let node = this.entities.get(e.id);
      if (!node) {
        node = e.kind === "player" ? this.createAvatar(e.id, height, radius) : this.createCrate(e);
        this.entities.set(e.id, node);
      }

      const frame = this.frameNode(e.frame);
      if (node.parent !== frame) node.parent = frame;
      node.position.copyFrom(v3(e.position));
      if (e.kind === "player" && e.up) {
        const facing = e.id === selfId && selfFacing ? selfFacing : null;
        node.rotationQuaternion = q4(avatarRotation(e.up, facing));
        node.scaling.y = (e.height ?? height) / height; // crouching squashes the avatar
        node.setEnabled(e.id !== selfId || showSelf);
      } else {
        node.rotationQuaternion = q4(e.orientation);
      }

      if (e.id === selfId) this.updateFrameShadows(e.frame, e.position);
    }

    for (const [id, node] of this.entities) {
      if (!seen.has(id)) {
        node.dispose();
        this.entities.delete(id);
      }
    }
  }

  private createAvatar(id: string, height: number, radius: number): TransformNode {
    const root = new TransformNode(`avatar-${id}`, this.scene);
    const body = CreateCapsule(`avatar-body-${id}`, { height, radius }, this.scene);
    body.material = this.avatarMaterial;
    body.isBlocker = true;
    body.parent = root;
    const visor = CreateBox(`avatar-visor-${id}`, { width: 0.35, height: 0.12, depth: 0.1 }, this.scene);
    visor.material = this.visorMaterial;
    visor.position = new Vector3(0, height / 2 - 0.25, -radius);
    visor.parent = root;
    this.castAndReceive(body);
    this.castAndReceive(visor);
    return root;
  }

  private createCrate(e: EntityState): TransformNode {
    const [w, h, d] = e.size ?? [0.2, 0.2, 0.2];
    const box = CreateBox(`crate-${e.id}`, { width: w, height: h, depth: d }, this.scene);
    box.material = this.crateMaterial;
    box.isBlocker = true;
    this.castAndReceive(box);
    return box;
  }

  get activeCamera(): Camera {
    return this.camera;
  }
}

/** Avatar orientation: local +Y along up, local −Z along facing (if given). */
function avatarRotation(up: Vec3, facing: Vec3 | null): Quat {
  let f = facing ?? anyPerpendicular(up);
  if (Math.hypot(...cross(f, up)) < 1e-6) f = anyPerpendicular(up);
  const right = normalize(cross(f, up));
  const back = cross(right, up);
  return quatFromBasis(right, up, back);
}

function material(scene: Scene, name: string, colour: Color3, emissive = false): StandardMaterial {
  const m = new StandardMaterial(name, scene);
  m.diffuseColor = colour;
  m.specularColor = new Color3(0.1, 0.1, 0.1);
  if (emissive) m.emissiveColor = colour.scale(0.6);
  allowLights(m);
  return m;
}

/** Room for the fill, the sun and a few frame lights (Babylon's default of 4 would drop some). */
const MAX_LIGHTS = 6;

function allowLights(m: Material | null): void {
  if (m && "maxSimultaneousLights" in m && typeof m.maxSimultaneousLights === "number" && m.maxSimultaneousLights < MAX_LIGHTS) {
    m.maxSimultaneousLights = MAX_LIGHTS;
  }
}

/**
 * The sun's cascaded shadow map, tuned for the ring (100 m radius) and the ship around the player: four
 * 2048² cascades out to 250 m (about 10 / 22 / 53 / 250 m), stabilised so they do not shimmer as you walk,
 * PCF filtered. Depth bias is small because the cascades' depth range is clamped to the casters; the
 * normal bias (2 cm, well under the 0.3 m walls) takes care of acne on surfaces grazed by the light.
 */
function createSunShadows(sun: DirectionalLight, camera: Camera): CascadedShadowGenerator {
  const shadows = new CascadedShadowGenerator(2048, sun, true, camera);
  shadows.numCascades = SUN_CASCADES;
  shadows.lambda = SUN_CASCADE_LAMBDA;
  shadows.shadowMaxZ = SUN_SHADOW_MAX_Z;
  shadows.stabilizeCascades = true;
  shadows.depthClamp = true;
  shadows.cascadeBlendPercentage = 0.08;
  shadows.usePercentageCloserFiltering = true;
  shadows.filteringQuality = ShadowGenerator.QUALITY_MEDIUM;
  shadows.bias = 0.0002;
  shadows.normalBias = 0.02;
  shadows.darkness = 0; // the sun's shadow is fully dark: the fill and the frame lights light it
  return shadows;
}

/** A point cloud of stars on a large sphere, with a deterministic pseudo-random spread. */
function createStars(scene: Scene, count: number, radius: number): Mesh {
  let seed = 1234567;
  const random = () => ((seed = (seed * 16807) % 2147483647) - 1) / 2147483646;
  const positions: number[] = [];
  const colors: number[] = [];
  for (let i = 0; i < count; i++) {
    const z = random() * 2 - 1;
    const a = random() * Math.PI * 2;
    const r = Math.sqrt(1 - z * z);
    positions.push(Math.cos(a) * r * radius, Math.sin(a) * r * radius, z * radius);
    const b = 0.5 + random() * 0.5;
    colors.push(b, b, b * (0.85 + random() * 0.15), 1);
  }

  const mesh = new Mesh("stars", scene);
  const data = new VertexData();
  data.positions = positions;
  data.colors = colors;
  data.applyToMesh(mesh);
  const m = new StandardMaterial("stars", scene);
  m.emissiveColor = new Color3(1, 1, 1);
  m.disableLighting = true;
  m.pointsCloud = true;
  m.pointSize = 2;
  mesh.material = m;
  mesh.hasVertexAlpha = false;
  mesh.useVertexColors = true;
  mesh.isPickable = false;
  return mesh;
}
