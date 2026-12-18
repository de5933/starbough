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
import type { Material } from "@babylonjs/core/Materials/material";
import { PBRMaterial } from "@babylonjs/core/Materials/PBR/pbrMaterial";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { Color3, Color4 } from "@babylonjs/core/Maths/math.color";
import { Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { CreateBox } from "@babylonjs/core/Meshes/Builders/boxBuilder";
import type { AbstractMesh } from "@babylonjs/core/Meshes/abstractMesh";
import { Mesh } from "@babylonjs/core/Meshes/mesh";
import { VertexData } from "@babylonjs/core/Meshes/mesh.vertexData";
import { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import { Scene } from "@babylonjs/core/scene";
import "@babylonjs/loaders/glTF";
import { anyPerpendicular, cross, normalize, quatFromBasis, type Quat, type Vec3 } from "../math/vec";
import type { EntityState } from "../net/protocol";
import { blackbodyColour } from "../world/blackbody";
import type { BodyImpostor } from "../world/bodies";
import type { Pose } from "../world/frames";
import type { Starlight } from "../world/sunlight";
import { BodyView, GROUND_LAYER, NON_BODY_LAYERS } from "./bodies";
import { Avatar, AvatarFactory } from "./avatars";
import { Effects } from "./effects";
import { mergeModel } from "./mergeModel";
import {
  chooseLights,
  LAMP_RANGE,
  MAX_SHADOWED_SUNS,
  MAX_SUN_LIGHTS,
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
  /** Players' rigged avatars (content/models/avatar.glb), by entity id: made once the model has loaded. */
  private readonly avatarFactory: AvatarFactory;
  private readonly avatars = new Map<string, Avatar>();
  /** Bloom, chromatic aberration, vignette and the suns' lens flares (P toggles them). */
  readonly effects: Effects;
  /**
   * One directional light per star (the brightest MAX_SUN_LIGHTS), in the player's frame's axes, each in its star's
   * colour; off when the star is hidden or too faint. The first MAX_SHADOWED_SUNS get a cascaded shadow map, made on
   * first use (a one-star system never pays for a second).
   */
  private readonly suns: { light: DirectionalLight; shadows: CascadedShadowGenerator | null }[] = [];
  /** Model meshes, avatars and crates: they cast in every sun's shadow map. */
  private sunCasters: AbstractMesh[] = [];
  /** Each loaded frame's interior light at its origin, and the cube shadow generators made for some of them. */
  private readonly frameLights = new Map<string, PointLight>();
  /** Every point light: frame lights and models' lamps. Only the nearest few in range are on (updateLights). */
  private pointLights: PointLight[] = [];
  private readonly fill: HemisphericLight;
  /** The player's flashlight (H): follows the camera, off until switched on. Kept across worlds. */
  private readonly flashlight: SpotLight;
  private readonly frameShadows = new Map<string, ShadowGenerator>();
  /** Avatar and crate meshes: they cast in every shadow map, the frame lights' included. */
  private entityCasters: AbstractMesh[] = [];
  /** Planets, moons and other stars, on the sky. */
  private readonly bodies: BodyView;
  /** Bumped by reset(), so a model still loading for the previous world is thrown away when it arrives. */
  private generation = 0;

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
    this.fill = fill;
    fill.intensity = 0.1;
    fill.groundColor = new Color3(0.25, 0.25, 0.3);
    fill.specular = Color3.Black(); // a fill has no highlight
    // Planets' night sides stay dark, but for the one underfoot: it gets the same fill as the ground it continues.
    fill.includeOnlyWithLayerMask = NON_BODY_LAYERS | GROUND_LAYER;

    // A torch beam: warm-white, bright in the middle and fading smoothly (cos^16: half strength ~17° off the axis, all
    // but gone by the 90° cone's edge, so no rim), reaching ~40 m.
    // No shadows (it shines from beside the eye).
    this.flashlight = new SpotLight("flashlight", Vector3.Zero(), new Vector3(0, 0, -1), FLASHLIGHT_ANGLE, 16, scene);
    this.flashlight.diffuse = new Color3(1, 0.96, 0.88);
    this.flashlight.specular = new Color3(0.4, 0.38, 0.35);
    this.flashlight.intensity = 4;
    this.flashlight.range = 40;
    this.flashlight.falloffType = PointLight.FALLOFF_STANDARD;
    this.flashlight.includeOnlyWithLayerMask = NON_BODY_LAYERS;
    this.flashlight.setEnabled(false);

    for (let i = 0; i < MAX_SUN_LIGHTS; i++) {
      const light = new DirectionalLight(`sun-${i}`, new Vector3(0, 0, -1), scene);
      light.intensity = 0;
      light.shadowEnabled = i < MAX_SHADOWED_SUNS;
      light.setEnabled(false); // until setSuns says where it is
      this.suns.push({ light, shadows: null });
    }

    this.stars = createStars(scene, 3000, 1500);
    this.stars.infiniteDistance = true; // always behind everything, however far the ship flies
    this.effects = new Effects(scene, this.camera, this.stars); // the sun sits on the sky with the stars
    this.bodies = new BodyView(scene, this.stars);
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
    const light = lampNodes.length > 0 ? null : this.addFrameLight(frameId, parent);
    for (const node of lampNodes) this.addLamp(frameId, node);
    for (const mesh of meshes) {
      if (!mesh.parent) mesh.parent = parent; // the loader's __root__
      if (HIDDEN_SUFFIXES.some((suffix) => mesh.name.endsWith(suffix))) mesh.isVisible = false;
    }
    // One mesh per material: a station is tens of thousands of boxes (see mergeModel).
    for (const mesh of mergeModel(this.scene, `model-${frameId}`, parent, meshes)) {
      mesh.renderingGroupId = WORLD_GROUP;
      allowLights(mesh.material);
      if (mesh.material instanceof PBRMaterial && mesh.material.name.endsWith("Glow")) {
        // Lamp heads and beacons: lit from within, bright enough to bloom.
        mesh.material.emissiveColor = mesh.material.albedoColor.scale(2);
        continue;
      }
      // Glass (alpha-blended) neither casts nor takes shadows, nor hides the sun's lens flare: sunlight
      // falls through the windows and canopies, and you can see the sun through them. A pane's opaque outer
      // face (`*Outside`) takes shadows but likewise lets the sun through.
      if (mesh.material?.needAlphaBlendingForMesh(mesh)) continue;
      mesh.receiveShadows = true;
      if (mesh.material?.name.endsWith("Outside")) continue;
      mesh.isBlocker = true; // opaque: hides the sun's lens flare
      this.addSunCaster(mesh);
    }

    if (!light) return;
    // The cube shadow map reaches the model's farthest corner and no further, for depth precision.
    light.computeWorldMatrix(true);
    const { min, max } = parent.getHierarchyBoundingVectors(true, (m) => m.isVisible);
    const at = light.getAbsolutePosition();
    light.shadowMinZ = 0.1;
    light.shadowMaxZ = pointShadowRange([at.x, at.y, at.z], [min.x, min.y, min.z], [max.x, max.y, max.z]);
  }

  /** A frame's light at its origin, which may get a cube shadow map (updateFrameShadows). */
  private addFrameLight(frameId: string, parent: TransformNode): PointLight {
    const light = new PointLight(`light-${frameId}`, Vector3.Zero(), this.scene);
    light.includeOnlyWithLayerMask = NON_BODY_LAYERS;
    light.intensity = 1.0;
    light.falloffType = PointLight.FALLOFF_STANDARD;
    light.range = 1000;
    light.parent = parent;
    light.shadowEnabled = false; // only the nearest frame lights get (cube-mapped) shadows: see updateFrameShadows
    this.frameLights.set(frameId, light);
    this.pointLights.push(light);
    return light;
  }

  /** A warm lamp at a model's `Lamp*` marker: no shadows, LAMP_RANGE reach. */
  private addLamp(frameId: string, node: TransformNode): void {
    const light = new PointLight(`lamp-${frameId}-${node.name}`, Vector3.Zero(), this.scene);
    light.includeOnlyWithLayerMask = NON_BODY_LAYERS;
    light.intensity = 1.4;
    light.diffuse = new Color3(1, 0.93, 0.82);
    light.specular = new Color3(0.3, 0.28, 0.25);
    light.falloffType = PointLight.FALLOFF_STANDARD;
    light.range = LAMP_RANGE;
    light.parent = node;
    light.shadowEnabled = false;
    this.pointLights.push(light);
  }

  /**
   * Switches on the point lights nearest the camera, within their reach, as many as materials have room for beside
   * the fill and the suns that are on (chooseLights).
   */
  private updateLights(): void {
    const suns = this.suns.filter((s) => s.light.isEnabled(false)).length;
    const camera = this.camera.position;
    const on = chooseLights(
      this.pointLights.map((l) => ({ distance: Vector3.Distance(lightPosition(l), camera), range: l.range })),
      MAX_LIGHTS - 1 - suns - (this.flashlight.isEnabled(false) ? 1 : 0),
    );
    this.pointLights.forEach((light, i) => {
      if (light.isEnabled(false) !== on[i]) light.setEnabled(on[i]);
    });
  }

  /** Points the ambient fill's sky along the player's up, so the ground is under it wherever "down" is. */
  setFillUp(up: Vec3): void {
    this.fill.direction.set(up[0], up[1], up[2]);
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
        if (sun.light.shadowEnabled && !sun.shadows) sun.shadows = this.createSunShadows(sun.light);
      }
      if (sun.light.isEnabled(false) !== on) sun.light.setEnabled(on);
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
    this.addSunCaster(mesh);
    for (const shadows of this.frameShadows.values()) shadows.addShadowCaster(mesh, false);
    this.entityCasters.push(mesh);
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
    this.entityCasters = [];
    for (const shadows of this.frameShadows.values()) shadows.dispose();
    this.frameShadows.clear();
    for (const light of this.pointLights) light.dispose();
    this.pointLights = [];
    this.frameLights.clear();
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
  }

  /** Orients the star field: the inertial root's orientation as seen from the player's frame. */
  setStars(orientation: Quat): void {
    this.stars.rotationQuaternion = q4(orientation);
  }

  setCamera(position: Vec3, rotation: Quat): void {
    this.camera.position.copyFrom(v3(position));
    this.camera.rotationQuaternion!.copyFrom(q4(rotation));
    if (this.flashlight.isEnabled(false)) {
      // Held a little below and to the right of the eye, so the beam reads as a torch's rather than a disc on the view.
      const right = this.camera.getDirection(Vector3.Right());
      const up = this.camera.getDirection(Vector3.Up());
      this.flashlight.position.copyFrom(this.camera.position).addInPlace(right.scaleInPlace(FLASHLIGHT_OFFSET[0])).addInPlace(up.scaleInPlace(FLASHLIGHT_OFFSET[1]));
      this.camera.getDirectionToRef(Vector3.Forward(this.scene.useRightHandedSystem), this.flashlight.direction);
    }
    this.updateLights();
  }

  /** Switches the player's flashlight, a spotlight from the eye along the view, on or off. */
  setFlashlight(on: boolean): void {
    if (this.flashlight.isEnabled(false) !== on) this.flashlight.setEnabled(on);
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

  /** A player's node: its origin the body centre, local +Y up and −Z facing. The avatar hangs off it once loaded. */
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

/** Room for the fill, the suns and a few frame lights (Babylon's default of 4 would drop some). */
const MAX_LIGHTS = 4 + MAX_SUN_LIGHTS;
/** The flashlight's cone, full angle (rad). */
const FLASHLIGHT_ANGLE = (90 * Math.PI) / 180;
/** Where the flashlight is held, from the eye along the view's right and up (m). */
const FLASHLIGHT_OFFSET = [0.2, -0.25] as const;

/**
 * Where a point light is in the scene now. Its own getAbsolutePosition is only brought up to date while the light is
 * on (when it is bound for drawing), so a lamp switched off would stay wherever it was last lit, or at the origin, and
 * never be chosen again. Lamps and frame lights sit at their parent node's origin, whose position is always current.
 */
function lightPosition(light: PointLight): Vector3 {
  const parent = light.parent;
  if (!(parent instanceof TransformNode)) return light.position;
  return Vector3.TransformCoordinates(light.position, parent.computeWorldMatrix());
}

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
  shadows.darkness = 0; // fully dark in this sun's shadow: the fill, the frame lights and any other sun light it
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
    const b = 0.4 + 0.6 * random() ** 3; // mostly faint, a few bright: those pass the bloom threshold and glow
    colors.push(b, b, b * (0.85 + random() * 0.15), 1);
  }

  const mesh = new Mesh("stars", scene);
  const data = new VertexData();
  data.positions = positions;
  data.colors = colors;
  data.applyToMesh(mesh);
  const m = new StandardMaterial("stars", scene);
  m.emissiveColor = new Color3(1.5, 1.5, 1.5); // over white for the brightest third of the stars, which glow
  m.disableLighting = true;
  m.pointsCloud = true;
  m.pointSize = 2;
  mesh.material = m;
  mesh.hasVertexAlpha = false;
  mesh.useVertexColors = true;
  mesh.isPickable = false;
  return mesh;
}
