import type { Camera } from "@babylonjs/core/Cameras/camera";
import { UniversalCamera } from "@babylonjs/core/Cameras/universalCamera";
import type { Engine } from "@babylonjs/core/Engines/engine";
import { DirectionalLight } from "@babylonjs/core/Lights/directionalLight";
import { HemisphericLight } from "@babylonjs/core/Lights/hemisphericLight";
import { PointLight } from "@babylonjs/core/Lights/pointLight";
import { SpotLight } from "@babylonjs/core/Lights/spotLight";
import { CascadedShadowGenerator } from "@babylonjs/core/Lights/Shadows/cascadedShadowGenerator";
import { ShadowGenerator } from "@babylonjs/core/Lights/Shadows/shadowGenerator";
import { ImportMeshAsync } from "@babylonjs/core/Loading/sceneLoader";
import { Material } from "@babylonjs/core/Materials/material";
import { PBRMaterial } from "@babylonjs/core/Materials/PBR/pbrMaterial";
import { Constants } from "@babylonjs/core/Engines/constants";
import { RawTexture } from "@babylonjs/core/Materials/Textures/rawTexture";
import { RenderTargetTexture } from "@babylonjs/core/Materials/Textures/renderTargetTexture";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { Color3, Color4 } from "@babylonjs/core/Maths/math.color";
import { Matrix, Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { VertexBuffer } from "@babylonjs/core/Buffers/buffer";
import { CreateBox } from "@babylonjs/core/Meshes/Builders/boxBuilder";
import { CreateIcoSphere } from "@babylonjs/core/Meshes/Builders/icoSphereBuilder";
import type { AbstractMesh } from "@babylonjs/core/Meshes/abstractMesh";
import { Mesh } from "@babylonjs/core/Meshes/mesh";
import { VertexData } from "@babylonjs/core/Meshes/mesh.vertexData";
import { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import { Scene } from "@babylonjs/core/scene";
import "@babylonjs/loaders/glTF";
import { anyPerpendicular, cross, normalize, quatFromBasis, type Quat, type Vec3 } from "../math/vec";
import type { DoorState, EntityState, SkyInfo, SpheroidComponent } from "../net/protocol";
import { blackbodyColour } from "../world/blackbody";
import type { BodyImpostor } from "../world/bodies";
import { discAxes, discReach, type DiscMap } from "../world/galaxyDisc";
import { paintDiscs, plainStars, skyGlow, skyLight, skyStars, spheroidsOf, type StarField } from "../world/sky";
import type { Pose } from "../world/frames";
import type { Starlight } from "../world/sunlight";
import { BodyView, GROUND_LAYER, NON_BODY_LAYERS } from "./bodies";
import { Avatar, AvatarFactory } from "./avatars";
import { Effects } from "./effects";
import { mergeModel } from "./mergeModel";
import { SurfaceTextures } from "./surfaceTextures";
import {
  assignLightSlots,
  LAMP_RANGE,
  MAX_SHADOWED_SUNS,
  MAX_SUN_LIGHTS,
  PLAIN_LIGHT_SLOTS,
  pointShadowRange,
  shadowedFrameLights,
  SUN_CASCADE_LAMBDA,
  SUN_CASCADES,
  SUN_SHADOW_MAX_Z,
  sunLightIntensities,
  type FrameLight,
} from "./lighting";

const v3 = (v: Vec3) => new Vector3(v[0], v[1], v[2]);
const q4 = (q: Quat) => new Quaternion(q[0], q[1], q[2], q[3]);

/**
 * Rendering group of everything in the world (models, avatars, crates). The sky (stars, the sun disc, the body
 * impostors) is group 0, drawn first; the depth buffer is cleared between groups, so the world always draws over
 * the sky, however large a nearby planet's impostor is.
 */
const WORLD_GROUP = 1;

/** Stars in the plain field of a system with no sky. */
const PLAIN_STARS = 3000;

/** Node names with these suffixes are volumes the simulation reads, never drawn (see content/README.md). */
const HIDDEN_SUFFIXES = ["-colonly", "-ladder", "-bounds"];
/** Sliding doors: drawn, each its own mesh, slid along its local +X by its width as it opens (see content/README.md). */
const DOOR_SUFFIX = "-door";

/** A door's leaf and how it moves: `slide` (frame coordinates) takes it from shut to open. */
interface DoorLeaf {
  mesh: Mesh;
  slide: Vector3;
}

/**
 * The rendered world, in the coordinates of the player's frame (right-handed, same as the server).
 * Every frame has a node posed relative to the player's frame; its model, lights and entities hang off it.
 * The player's own frame is static here, so the stars turn instead.
 */
export class WorldView {
  readonly scene: Scene;
  readonly camera: UniversalCamera;
  private readonly stars: Mesh;
  /** The galaxy's glow and its discs, behind the stars, if the system's sky has them. */
  private galaxy: Mesh[] = [];
  /** The sky drawn now, as setSky last had it (JSON). */
  private skyKey = "null";
  private readonly frames = new Map<string, TransformNode>();
  private readonly loading = new Set<string>();
  private readonly entities = new Map<string, TransformNode>();
  private readonly crateMaterial: StandardMaterial;
  /** Players' rigged avatars (content/models/avatar.glb), by entity id: made once the model has loaded. */
  private readonly avatarFactory: AvatarFactory;
  private readonly avatars = new Map<string, Avatar>();
  /** Bloom, chromatic aberration, vignette and the suns' lens flares (P toggles them). */
  readonly effects: Effects;
  /**
   * One directional light per star (the brightest MAX_SUN_LIGHTS), in the player's frame's axes, each in its star's
   * colour; dark (zero intensity) when the star is hidden or too faint. The first MAX_SHADOWED_SUNS have a cascaded
   * shadow map, rendered only while their sun is lit.
   */
  private readonly suns: { light: DirectionalLight; shadows: CascadedShadowGenerator | null }[] = [];
  /** Model meshes, avatars and crates: they cast in every sun's shadow map. */
  private sunCasters: AbstractMesh[] = [];
  /**
   * Every lamp: each loaded frame's interior light at its origin (models without `Lamp*` markers) and each marker's
   * lamp. Data only: the light slots below light the nearest few (updateLights).
   */
  private lamps: Lamp[] = [];
  /** The frame lights among `lamps`, by frame. */
  private readonly frameLights = new Map<string, Lamp>();
  /** The frame light that casts shadows now (the shadow slot's), chosen by updateFrameShadows. */
  private shadowedFrame: string | null = null;
  /** Point lights for the nearest lamps, always on (dark when unused; see PLAIN_LIGHT_SLOTS). */
  private readonly lampSlots: PointLight[] = [];
  /** The point light for the shadowed frame light, with its cube shadow map. */
  private readonly shadowSlot: PointLight;
  private readonly frameShadows: ShadowGenerator;
  private readonly fill: HemisphericLight;
  /** The player's flashlight (H): follows the camera; always on, dark until switched on. Kept across worlds. */
  private readonly flashlight: SpotLight;
  private flashlightOn = false;
  /** Planets, moons and other stars, on the sky. */
  private readonly bodies: BodyView;
  /** Procedural detail for the models' flat-coloured materials, shared across models and worlds. */
  private readonly surfaces: SurfaceTextures;
  /** Bumped by reset(), so a model still loading for the previous world is thrown away when it arrives. */
  private generation = 0;
  /** Every loaded model's doors, by frame and name ("frame/Airlock.Ship.Outer"). */
  private readonly doors = new Map<string, DoorLeaf>();

  constructor(engine: Engine) {
    const scene = new Scene(engine);
    scene.useRightHandedSystem = true;
    // Pure black: the effects pipeline treats the clear colour as linear and lifts any non-zero value into a visible tint.
    scene.clearColor = new Color4(0, 0, 0, 1);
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
    this.fill = fill;
    fill.intensity = 0.1;
    fill.groundColor = new Color3(0.25, 0.25, 0.3);
    fill.specular = Color3.Black(); // a fill has no highlight
    // Planets' night sides stay dark, but for the one underfoot: it gets the same fill as the ground it continues.
    fill.includeOnlyWithLayerMask = NON_BODY_LAYERS | GROUND_LAYER;

    // A torch beam: warm-white, bright in the middle and fading smoothly (cos^16: half strength ~17Â° off the axis, all
    // but gone by the 90Â° cone's edge, so no rim), reaching ~40 m.
    // No shadows (it shines from beside the eye).
    this.flashlight = new SpotLight("flashlight", Vector3.Zero(), new Vector3(0, 0, -1), FLASHLIGHT_ANGLE, 16, scene);
    this.flashlight.diffuse = new Color3(1, 0.96, 0.88);
    this.flashlight.specular = new Color3(0.4, 0.38, 0.35);
    this.flashlight.range = 40;
    this.flashlight.falloffType = PointLight.FALLOFF_STANDARD;
    this.flashlight.includeOnlyWithLayerMask = NON_BODY_LAYERS;
    this.flashlight.intensity = 0; // dark until switched on (setFlashlight)

    for (let i = 0; i < PLAIN_LIGHT_SLOTS; i++) this.lampSlots.push(createLampSlot(`lamp-slot-${i}`, scene));
    this.shadowSlot = createLampSlot("lamp-slot-shadow", scene);
    this.shadowSlot.shadowEnabled = true;
    this.frameShadows = createFrameShadows(this.shadowSlot, this.camera);

    for (let i = 0; i < MAX_SUN_LIGHTS; i++) {
      const light = new DirectionalLight(`sun-${i}`, new Vector3(0, 0, -1), scene);
      light.intensity = 0; // dark until setSuns says where it is
      light.shadowEnabled = i < MAX_SHADOWED_SUNS;
      const sun = { light, shadows: null as CascadedShadowGenerator | null };
      this.suns.push(sun);
      if (light.shadowEnabled) {
        sun.shadows = this.createSunShadows(light);
        sun.shadows.getShadowMap()!.refreshRate = RenderTargetTexture.REFRESHRATE_RENDER_ONCE;
      }
    }

    this.stars = createStars(scene);
    applyStars(this.stars, plainStars(PLAIN_STARS));
    this.stars.infiniteDistance = true; // always behind everything, however far the ship flies
    this.effects = new Effects(scene, this.camera, this.stars); // the sun sits on the sky with the stars
    this.bodies = new BodyView(scene, this.stars);
    this.surfaces = new SurfaceTextures(scene);
    this.crateMaterial = material(scene, "crate", new Color3(0.85, 0.5, 0.15));
    this.avatarFactory = new AvatarFactory(scene, allowLights);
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

  /**
   * Loads a frame's model under its node, lit by a lamp at each of its `Lamp*` markers (a settlement's floodlights)
   * or, with none, by one light at the frame's origin (the ring's axis, the ship's core).
   */
  async loadModel(frameId: string, url: string): Promise<void> {
    if (this.loading.has(frameId)) return;
    this.loading.add(frameId);
    const generation = this.generation;
    const parent = this.frameNode(frameId);

    const { meshes, transformNodes } = await ImportMeshAsync(url, this.scene);
    if (generation !== this.generation) {
      // The world changed while this loaded (reset() already disposed the node).
      for (const mesh of meshes) if (!mesh.parent) mesh.dispose(false, true);
      return;
    }
    const lampNodes = [...transformNodes, ...meshes].filter((n) => n.name.startsWith("Lamp") && !(n instanceof Mesh && n.getTotalVertices() > 0));
    for (const mesh of meshes) {
      if (!mesh.parent) mesh.parent = parent; // the loader's __root__
      if (HIDDEN_SUFFIXES.some((suffix) => mesh.name.endsWith(suffix))) mesh.isVisible = false;
    }
    // Lamps as positions in the frame (their marker nodes are not needed after this).
    const toFrame = parent.computeWorldMatrix(true).clone().invert();
    for (const node of lampNodes) {
      const local = Vector3.TransformCoordinates(node.computeWorldMatrix(true).getTranslation(), toFrame);
      this.lamps.push({ frame: frameId, local, range: LAMP_RANGE, intensity: 1.4, diffuse: LAMP_DIFFUSE, specular: LAMP_SPECULAR, shadowMaxZ: 0 });
    }
    // Doors: each leaf baked on its own (so it can move), slid by its width along its local +X as it opens.
    const leaves = meshes.filter((m) => m.name.endsWith(DOOR_SUFFIX) && m.getTotalVertices() > 0);
    for (const leaf of leaves) {
      const { minimum, maximum } = leaf.getBoundingInfo().boundingBox;
      const width = new Vector3(maximum.x - minimum.x, 0, 0);
      const slide = Vector3.TransformNormal(Vector3.TransformNormal(width, leaf.computeWorldMatrix(true)), toFrame);
      const id = leaf.name.slice(0, -DOOR_SUFFIX.length);
      for (const mesh of mergeModel(this.scene, `door-${frameId}-${id}`, parent, [leaf])) {
        this.dress(mesh);
        this.doors.set(`${frameId}/${id}`, { mesh, slide });
      }
    }
    // One mesh per material for the rest: a station is tens of thousands of boxes (see mergeModel).
    const fixed = meshes.filter((m) => !leaves.includes(m));
    for (const mesh of mergeModel(this.scene, `model-${frameId}`, parent, fixed)) this.dress(mesh);

    if (lampNodes.length > 0) return;
    // No lamps: one light at the frame's origin, whose cube shadow map (when it has the shadow slot) reaches the
    // model's farthest corner and no further, for depth precision.
    const { min, max } = parent.getHierarchyBoundingVectors(true, (m) => m.isVisible);
    const at = parent.getAbsolutePosition();
    const lamp: Lamp = {
      frame: frameId,
      local: Vector3.Zero(),
      range: 1000,
      intensity: 1,
      diffuse: Color3.White(),
      specular: Color3.White(),
      shadowMaxZ: pointShadowRange([at.x, at.y, at.z], [min.x, min.y, min.z], [max.x, max.y, max.z]),
    };
    this.lamps.push(lamp);
    this.frameLights.set(frameId, lamp);
  }

  /** Readies a model's merged mesh for drawing: lights, surface detail, glow, shadows and lens-flare blocking. */
  private dress(mesh: Mesh): void {
    mesh.renderingGroupId = WORLD_GROUP;
    allowLights(mesh.material);
    this.surfaces.apply(mesh.material);
    if (mesh.material instanceof PBRMaterial && mesh.material.name.endsWith("Glow")) {
      // Lamp heads and beacons: lit from within, bright enough to bloom.
      mesh.material.emissiveColor = mesh.material.albedoColor.scale(2);
      return;
    }
    // Glass (alpha-blended) neither casts nor takes shadows, nor hides the sun's lens flare: sunlight
    // falls through the windows and canopies, and you can see the sun through them. A pane's opaque outer
    // face (`*Outside`) takes shadows but likewise lets the sun through.
    if (mesh.material?.needAlphaBlendingForMesh(mesh)) return;
    mesh.receiveShadows = true;
    if (mesh.material?.name.endsWith("Outside")) return;
    mesh.isBlocker = true; // opaque: hides the sun's lens flare
    this.addSunCaster(mesh);
  }

  /** Slides each door's leaf to how far open it is (0 shut to 1 open). Doors of models not yet loaded wait. */
  setDoors(doors: readonly DoorState[]): void {
    for (const door of doors) {
      const leaf = this.doors.get(`${door.frame}/${door.id}`);
      if (leaf) leaf.mesh.position.copyFrom(leaf.slide).scaleInPlace(door.open);
    }
  }

  /**
   * Points the light slots at the lamps nearest the camera, within their reach: the shadow slot at the shadowed frame
   * light, the plain slots at the nearest others (assignLightSlots). Unused slots go dark. Call once frames are posed.
   */
  private updateLights(): void {
    const camera = this.camera.position;
    const matrices = new Map<string, Matrix>();
    const at = this.lamps.map((lamp) => {
      let m = matrices.get(lamp.frame);
      if (!m) matrices.set(lamp.frame, (m = this.frameNode(lamp.frame).computeWorldMatrix(true)));
      return Vector3.TransformCoordinates(lamp.local, m);
    });
    const shadowed = this.shadowedFrame === null ? -1 : this.lamps.indexOf(this.frameLights.get(this.shadowedFrame)!);
    const { shadow, plain } = assignLightSlots(
      this.lamps.map((lamp, i) => ({ distance: Vector3.Distance(at[i], camera), range: lamp.range })),
      shadowed >= 0 ? shadowed : null,
      this.lampSlots.length,
    );
    this.lampSlots.forEach((slot, k) => this.aim(slot, plain[k] === undefined ? null : this.lamps[plain[k]]));
    const lamp = shadow === null ? null : this.lamps[shadow];
    this.aim(this.shadowSlot, lamp);
    const map = this.frameShadows.getShadowMap()!;
    map.refreshRate = lamp ? 1 : RenderTargetTexture.REFRESHRATE_RENDER_ONCE; // no renders while dark
    if (lamp && this.shadowSlot.shadowMaxZ !== lamp.shadowMaxZ) {
      this.shadowSlot.shadowMinZ = 0.1;
      this.shadowSlot.shadowMaxZ = lamp.shadowMaxZ;
    }
  }

  /** Puts a light slot on a lamp (in its frame, with its colour and reach), or darkens it. */
  private aim(slot: PointLight, lamp: Lamp | null): void {
    if (!lamp) {
      slot.intensity = 0;
      return;
    }
    const node = this.frameNode(lamp.frame);
    if (slot.parent !== node) slot.parent = node;
    slot.position.copyFrom(lamp.local);
    slot.intensity = lamp.intensity;
    slot.range = lamp.range;
    slot.diffuse = lamp.diffuse;
    slot.specular = lamp.specular;
  }

  /**
   * Points the ambient fill's sky, and the sky of the surroundings metal reflects, along the player's up, so the ground
   * is under them wherever "down" is.
   */
  setFillUp(up: Vec3): void {
    this.fill.direction.set(up[0], up[1], up[2]);
    this.surfaces.setUp(up);
  }

  /**
   * Starlight (world/sunlight.ts, brightest first): each star's direction in the player's frame axes, irradiance (1 =
   * full sunlight at 1 AU) and colour temperature. Each of the brightest lights a directional light in its colour, the
   * eye adapting to them all together (sunLightIntensities); the brightest two cast shadows, so everything casts one
   * shadow per sun. A star hidden or too faint is off, and its shadows with it.
   */
  setSuns(lights: readonly Starlight[]): void {
    const powers = sunLightIntensities(lights.map((l) => l.intensity));
    this.suns.forEach((sun, i) => {
      const star = lights[i];
      const power = star && Math.hypot(...star.direction) > 1e-9 ? powers[i] : 0;
      const on = power > 0;
      if (star && on) {
        const toSun = normalize(star.direction);
        sun.light.direction.set(-toSun[0], -toSun[1], -toSun[2]); // the way the light travels
        sun.light.intensity = power;
        const colour = new Color3(...blackbodyColour(star.temperature));
        sun.light.diffuse = colour;
        sun.light.specular = colour;
      }
      if (i === 0) this.bodies.setSun(star && on ? normalize(star.direction) : [0, 0, 1], sun.light.diffuse, on ? power : 0, powers.reduce((a, b) => a + b, 0));
      if (!on) sun.light.intensity = 0; // dark rather than off: see PLAIN_LIGHT_SLOTS
      const map = sun.shadows?.getShadowMap();
      if (map) map.refreshRate = on ? 1 : RenderTargetTexture.REFRESHRATE_RENDER_ONCE; // no shadow renders for a dark sun
    });
  }

  /** A mesh that casts in every sun's shadow map, those made later included. */
  private addSunCaster(mesh: AbstractMesh): void {
    this.sunCasters.push(mesh);
    for (const sun of this.suns) sun.shadows?.addShadowCaster(mesh, false);
  }

  /** A sun's cascaded shadow map, with every caster so far. */
  private createSunShadows(light: DirectionalLight): CascadedShadowGenerator {
    const shadows = createSunShadows(light, this.camera);
    this.sunCasters = this.sunCasters.filter((m) => !m.isDisposed());
    for (const mesh of this.sunCasters) shadows.addShadowCaster(mesh, false);
    return shadows;
  }

  /**
   * Picks the frame light that casts shadows (the shadow slot's): the player's own frame's first, then the nearest
   * within reach (shadowedFrameLights). updateLights aims the slot.
   */
  private updateFrameShadows(playerFrame: string, playerPosition: Vec3): void {
    const candidates: FrameLight[] = [];
    for (const frame of this.frameLights.keys()) {
      const at = this.frameNode(frame).position; // the light sits at its frame's origin
      candidates.push({ frame, distance: Math.hypot(at.x - playerPosition[0], at.y - playerPosition[1], at.z - playerPosition[2]) });
    }
    this.shadowedFrame = shadowedFrameLights(candidates, playerFrame)[0] ?? null;
  }

  /** An avatar or crate mesh: casts in every shadow map and receives them. */
  private castAndReceive(mesh: AbstractMesh): void {
    mesh.receiveShadows = true;
    this.addSunCaster(mesh);
    this.frameShadows.addShadowCaster(mesh, false);
  }

  /**
   * Forgets the world: frame nodes with their models, lights and shadow maps, entities and body impostors. The
   * camera, sky, sun lights and effects stay. Call before loading another world's models (every hello).
   */
  reset(): void {
    this.generation++;
    for (const avatar of this.avatars.values()) avatar.dispose();
    this.avatars.clear();
    for (const node of this.entities.values()) node.dispose(); // first: they hang off frame nodes, and share materials
    this.entities.clear();
    const casters = this.frameShadows.getShadowMap()?.renderList;
    if (casters) casters.length = 0;
    // The light slots hang off frame nodes: take them off before the nodes go, and darken them.
    for (const slot of [...this.lampSlots, this.shadowSlot]) {
      slot.parent = null;
      slot.intensity = 0;
    }
    this.lamps = [];
    this.frameLights.clear();
    this.doors.clear(); // their meshes go with the frame nodes
    this.shadowedFrame = null;
    this.surfaces.releaseAll(); // the shared detail textures outlive the models' materials
    for (const node of this.frames.values()) node.dispose(false, true); // with the models' own materials and textures
    this.frames.clear();
    this.loading.clear();
    this.sunCasters = [];
    for (const sun of this.suns) {
      const casters = sun.shadows?.getShadowMap()?.renderList;
      if (casters) casters.length = 0;
    }
    this.bodies.reset();
    this.setSuns([]);
    this.effects.setSuns([]);
  }

  /** Shows the system's bodies (see world/bodies.ts), in the order given (far to near); `underfoot`: see BodyView. */
  setBodies(impostors: readonly BodyImpostor[], underfoot?: ReadonlySet<string>): void {
    this.bodies.update(impostors, underfoot);
  }

  /** Places every frame, given its pose relative to the player's frame. */
  setFramePoses(poses: ReadonlyMap<string, Pose>): void {
    for (const [id, pose] of poses) {
      const node = this.frameNode(id);
      node.position.copyFrom(v3(pose.position));
      node.rotationQuaternion!.copyFrom(q4(pose.orientation));
    }
    this.updateLights(); // the lamps move with their frames
  }

  /**
   * Draws a system's background sky (see world/sky.ts): its galaxy's glow and resolved stars, or with none a plain field
   * of white stars. Kept across worlds until the sky changes.
   */
  setSky(sky: SkyInfo | undefined): void {
    const key = JSON.stringify(sky ?? null);
    if (key === this.skyKey) return;
    this.skyKey = key;
    for (const mesh of this.galaxy) mesh.dispose(false, true);
    this.galaxy = [];
    if (!sky) return applyStars(this.stars, plainStars(PLAIN_STARS));
    const discs = paintDiscs(sky);
    applyStars(this.stars, overGlow(skyStars(sky, discs), sky, discs));
    const spheroids = spheroidsOf(sky.galaxy);
    if (spheroids.length > 0) this.galaxy.push(createGlow(this.scene, this.stars, spheroids, sky.saturation));
    for (const disc of discs) this.galaxy.push(createDisc(this.scene, this.stars, disc));
  }

  /** Orients the star field: the inertial root's orientation as seen from the player's frame. */
  setStars(orientation: Quat): void {
    this.stars.rotationQuaternion = q4(orientation);
  }

  setCamera(position: Vec3, rotation: Quat): void {
    this.camera.position.copyFrom(v3(position));
    this.camera.rotationQuaternion!.copyFrom(q4(rotation));
    if (this.flashlightOn) {
      // Held a little below and to the right of the eye, so the beam reads as a torch's rather than a disc on the view.
      const right = this.camera.getDirection(Vector3.Right());
      const up = this.camera.getDirection(Vector3.Up());
      this.flashlight.position.copyFrom(this.camera.position).addInPlace(right.scaleInPlace(FLASHLIGHT_OFFSET[0])).addInPlace(up.scaleInPlace(FLASHLIGHT_OFFSET[1]));
      this.camera.getDirectionToRef(Vector3.Forward(this.scene.useRightHandedSystem), this.flashlight.direction);
    }
  }

  /**
   * Switches the player's flashlight, a spotlight from the eye along the view, on or off: by its intensity, never by
   * enabling the light, which would rebuild every material's shaders (see PLAIN_LIGHT_SLOTS).
   */
  setFlashlight(on: boolean): void {
    this.flashlightOn = on;
    this.flashlight.intensity = on ? FLASHLIGHT_INTENSITY : 0;
  }

  /**
   * Syncs meshes with the entity list. The local player's avatar is shown only when <paramref name="showSelf"/>; it
   * faces <paramref name="selfFacing"/> and looks along <paramref name="selfLook"/> (the local view, ahead of the
   * server's echo of it), except seated, when the body faces the seat's way. Other players face and look as the server
   * says. Avatars play the clip their state calls for.
   */
  sync(entities: EntityState[], selfId: string, showSelf: boolean, selfFacing: Vec3 | null, selfLook: Vec3 | null, height: number): void {
    const dt = Math.min(0.1, this.scene.getEngine().getDeltaTime() / 1000);
    const seen = new Set<string>();
    for (const e of entities) {
      seen.add(e.id);
      let node = this.entities.get(e.id);
      if (!node) {
        node = e.kind === "player" ? this.createPlayer(e.id) : this.createCrate(e);
        this.entities.set(e.id, node);
      }

      const frame = this.frameNode(e.frame);
      if (node.parent !== frame) node.parent = frame;
      node.position.copyFrom(v3(e.position));
      if (e.kind === "player" && e.up) {
        const self = e.id === selfId;
        const facing = (self && e.mode !== "seated" ? selfFacing : null) ?? e.facing ?? selfFacing ?? anyPerpendicular(e.up);
        node.rotationQuaternion = q4(avatarRotation(e.up, facing));
        node.setEnabled(!self || showSelf);
        const avatar = this.avatarFor(e.id, node);
        if (avatar) {
          avatar.place(e.height ?? height);
          avatar.update({ ...e, up: e.up, facing, look: (self ? selfLook : null) ?? e.look ?? null }, dt);
        }
      } else {
        node.rotationQuaternion = q4(e.orientation);
      }

      if (e.id === selfId) this.updateFrameShadows(e.frame, e.position);
    }

    for (const [id, node] of this.entities) {
      if (!seen.has(id)) {
        this.avatars.get(id)?.dispose();
        this.avatars.delete(id);
        node.dispose();
        this.entities.delete(id);
      }
    }
  }

  /** A player's node: its origin the body centre, local +Y up and âˆ’Z facing. The avatar hangs off it once loaded. */
  private createPlayer(id: string): TransformNode {
    return new TransformNode(`player-${id}`, this.scene);
  }

  /** The player's avatar, made (and hung off its node) as soon as the model has loaded. */
  private avatarFor(id: string, node: TransformNode): Avatar | null {
    let avatar = this.avatars.get(id) ?? null;
    if (avatar) return avatar;
    avatar = this.avatarFactory.create(id);
    if (!avatar) return null;
    avatar.root.parent = node;
    for (const mesh of avatar.meshes) {
      mesh.renderingGroupId = WORLD_GROUP;
      mesh.isBlocker = true;
      mesh.isPickable = false;
      mesh.alwaysSelectAsActiveMesh = true; // a skinned mesh's bounds are its rest pose's: never cull it when posed
      this.castAndReceive(mesh);
    }
    this.avatars.set(id, avatar);
    return avatar;
  }

  private createCrate(e: EntityState): TransformNode {
    const [w, h, d] = e.size ?? [0.2, 0.2, 0.2];
    const box = CreateBox(`crate-${e.id}`, { width: w, height: h, depth: d }, this.scene);
    box.material = this.crateMaterial;
    box.isBlocker = true;
    box.renderingGroupId = WORLD_GROUP;
    this.castAndReceive(box);
    return box;
  }

  get activeCamera(): Camera {
    return this.camera;
  }
}

/** Avatar orientation: local +Y along up, local âˆ’Z along facing (if given). */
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

/** Every light, always on: the fill, the suns, the flashlight, the shadow slot and the plain lamp slots. */
const MAX_LIGHTS = 1 + MAX_SUN_LIGHTS + 1 + 1 + PLAIN_LIGHT_SLOTS;
/** The flashlight's intensity while switched on. */
const FLASHLIGHT_INTENSITY = 4;
/** `Lamp*` marker lamps' warm colour and highlight. */
const LAMP_DIFFUSE = new Color3(1, 0.93, 0.82);
const LAMP_SPECULAR = new Color3(0.3, 0.28, 0.25);

/** A light in a model, as data: where it sits in its frame, its reach, brightness and colour (see updateLights). */
interface Lamp {
  frame: string;
  local: Vector3;
  range: number;
  intensity: number;
  diffuse: Color3;
  specular: Color3;
  /** Far plane of its cube shadow map, when it has the shadow slot (frame lights only; 0 for marker lamps). */
  shadowMaxZ: number;
}

/** A point light for the light slots: always on, dark until aimed at a lamp (WorldView.updateLights). */
function createLampSlot(name: string, scene: Scene): PointLight {
  const light = new PointLight(name, Vector3.Zero(), scene);
  light.includeOnlyWithLayerMask = NON_BODY_LAYERS;
  light.intensity = 0;
  light.falloffType = PointLight.FALLOFF_STANDARD;
  light.shadowEnabled = false;
  return light;
}

/**
 * The shadow slot's cube shadow map. Only avatars and crates cast in it: the light sits inside the model (in the
 * ring's hub drum, on the ship's mid floor), so the model's own walls would black out everything it lights. Few
 * casters also keep the six renders a frame cheap.
 */
function createFrameShadows(light: PointLight, camera: Camera): ShadowGenerator {
  const shadows = new ShadowGenerator(1024, light, true, camera);
  shadows.usePoissonSampling = true; // PCF has no cube-map path; Poisson softens the 0.1â€“0.2 m texels at the ring's deck
  shadows.bias = 0.0003; // of the light's depth range: about 4 cm at the ring's 143 m, a few mm in the ship
  shadows.normalBias = 0.02;
  shadows.getShadowMap()!.refreshRate = RenderTargetTexture.REFRESHRATE_RENDER_ONCE; // until a frame light has the slot
  return shadows;
}
/** The flashlight's cone, full angle (rad). */
const FLASHLIGHT_ANGLE = (90 * Math.PI) / 180;
/** Where the flashlight is held, from the eye along the view's right and up (m). */
const FLASHLIGHT_OFFSET = [0.2, -0.25] as const;

function allowLights(m: Material | null): void {
  if (m && "maxSimultaneousLights" in m && typeof m.maxSimultaneousLights === "number" && m.maxSimultaneousLights < MAX_LIGHTS) {
    m.maxSimultaneousLights = MAX_LIGHTS;
  }
}

/**
 * The sun's cascaded shadow map, tuned for the ring (100 m radius) and the ship around the player: four
 * 2048Â² cascades out to 250 m (about 10 / 22 / 53 / 250 m), stabilised so they do not shimmer as you walk,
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
  shadows.darkness = 0; // fully dark in this sun's shadow: the fill, the frame lights and any other sun light it
  return shadows;
}

/** Radius of the star sphere: inside the camera's far plane, outside the sun discs (SUN_DISTANCE). */
const STAR_RADIUS = 1500;
/** Radius of the galaxy's glow: behind everything else on the sky, its discs included, within the far plane. */
const GLOW_RADIUS = 9500;
/** How far off a galaxy disc's farthest corner is drawn: inside the glow, which is opaque. */
const DISC_REACH = 9000;
/** The glow sphere's icosphere subdivisions: smooth enough that its gradient shows no facets. */
const GLOW_SUBDIVISIONS = 48;

/** The stars' emissive scale: over white for the brightest stars, which glow. */
const STAR_EMISSIVE = 1.5;

/**
 * `field` with the galaxy's glow behind each star added to it: a star hides the glow where it is drawn, so without it
 * the faintest stars would show as dark specks on the brightest glow.
 */
function overGlow(field: StarField, sky: SkyInfo, discs: readonly DiscMap[]): StarField {
  const colours = field.colours.slice();
  for (let i = 0; i < colours.length; i += 3) {
    const glow = skyLight(sky, discs, [field.directions[i], field.directions[i + 1], field.directions[i + 2]]);
    for (let j = 0; j < 3; j++) colours[i + j] += glow[j] / STAR_EMISSIVE;
  }
  return { directions: field.directions, colours };
}

/** The star field's mesh, a point cloud on a large sphere (applyStars gives it its stars); it carries the sky. */
function createStars(scene: Scene): Mesh {
  const mesh = new Mesh("stars", scene);
  const m = new StandardMaterial("stars", scene);
  m.emissiveColor = new Color3(STAR_EMISSIVE, STAR_EMISSIVE, STAR_EMISSIVE);
  m.disableLighting = true;
  m.pointsCloud = true;
  m.pointSize = 2;
  mesh.material = m;
  mesh.hasVertexAlpha = false;
  mesh.useVertexColors = true;
  mesh.isPickable = false;
  return mesh;
}

/** Replaces the star field's stars. */
function applyStars(mesh: Mesh, field: StarField): void {
  const count = field.directions.length / 3;
  const positions = new Float32Array(count * 3);
  const colors = new Float32Array(count * 4);
  for (let i = 0; i < count; i++) {
    for (let j = 0; j < 3; j++) {
      positions[i * 3 + j] = field.directions[i * 3 + j] * STAR_RADIUS;
      colors[i * 4 + j] = field.colours[i * 3 + j];
    }
    colors[i * 4 + 3] = 1;
  }
  const data = new VertexData();
  data.positions = positions;
  data.colors = colors;
  data.applyToMesh(mesh);
}

/**
 * The galaxy's unresolved glow (see world/sky.ts), as an unlit sphere behind the stars coloured vertex by vertex, under
 * `sky` (the star field, so it turns with the root frame and follows the camera).
 */
function createGlow(scene: Scene, sky: Mesh, galaxy: readonly SpheroidComponent[], saturation: number): Mesh {
  const mesh = CreateIcoSphere("galaxy-glow", { radius: GLOW_RADIUS, subdivisions: GLOW_SUBDIVISIONS }, scene);
  const positions = mesh.getVerticesData(VertexBuffer.PositionKind)!;
  const colors = new Float32Array((positions.length / 3) * 4);
  for (let i = 0; i < positions.length / 3; i++) {
    const glow = skyGlow(galaxy, normalize([positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]]), saturation);
    colors.set([glow[0], glow[1], glow[2], 1], i * 4);
  }
  mesh.setVerticesData(VertexBuffer.ColorKind, colors);
  const m = new StandardMaterial("galaxy-glow", scene);
  m.emissiveColor = Color3.White();
  m.disableLighting = true;
  m.backFaceCulling = false; // seen from inside
  mesh.material = m;
  mesh.hasVertexAlpha = false;
  mesh.useVertexColors = true;
  mesh.isPickable = false;
  mesh.parent = sky;
  return mesh;
}

/**
 * A galaxy's disc (see world/galaxyDisc.ts): its painted map on a flat square where the disc's plane is, so perspective
 * foreshortens it as it would the real one. Its light adds to the glow behind it.
 */
function createDisc(scene: Scene, sky: Mesh, map: DiscMap): Mesh {
  const { disc, size, texels } = map;
  const unit = DISC_REACH / discReach(disc); // scene metres per disc radius
  const { x, y } = discAxes(disc);
  const data = new VertexData();
  data.positions = [[-1, -1], [1, -1], [1, 1], [-1, 1]].flatMap(([a, b]) => [0, 1, 2].map((i) => unit * (disc.centre[i] + a * x[i] + b * y[i])));
  data.uvs = [0, 0, 1, 0, 1, 1, 0, 1];
  data.indices = [0, 1, 2, 0, 2, 3];
  const mesh = new Mesh("galaxy-disc", scene);
  data.applyToMesh(mesh);

  const pixels = new Uint8Array(size * size * 4);
  for (let t = 0; t < size * size; t++) {
    for (let c = 0; c < 3; c++) pixels[t * 4 + c] = Math.round(255 * texels[t * 3 + c]);
    pixels[t * 4 + 3] = 255;
  }
  const texture = RawTexture.CreateRGBATexture(pixels, size, size, scene, true, false, Constants.TEXTURE_TRILINEAR_SAMPLINGMODE);
  texture.wrapU = texture.wrapV = Constants.TEXTURE_CLAMP_ADDRESSMODE;
  texture.anisotropicFilteringLevel = 16; // seen at a slant
  texture.level = disc.brightness;
  const m = new StandardMaterial("galaxy-disc", scene);
  m.emissiveTexture = texture;
  m.disableLighting = true;
  m.backFaceCulling = false;
  m.transparencyMode = Material.MATERIAL_ALPHABLEND;
  m.alphaMode = Constants.ALPHA_ADD;
  m.disableDepthWrite = true;
  mesh.material = m;
  mesh.alphaIndex = -1; // before the body impostors, which cover it
  mesh.isPickable = false;
  mesh.parent = sky;
  return mesh;
}
