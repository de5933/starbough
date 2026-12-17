import type { Camera } from "@babylonjs/core/Cameras/camera";
import { UniversalCamera } from "@babylonjs/core/Cameras/universalCamera";
import type { Engine } from "@babylonjs/core/Engines/engine";
import { HemisphericLight } from "@babylonjs/core/Lights/hemisphericLight";
import { PointLight } from "@babylonjs/core/Lights/pointLight";
import { ImportMeshAsync } from "@babylonjs/core/Loading/sceneLoader";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { Color3, Color4 } from "@babylonjs/core/Maths/math.color";
import { Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { CreateBox } from "@babylonjs/core/Meshes/Builders/boxBuilder";
import { CreateCapsule } from "@babylonjs/core/Meshes/Builders/capsuleBuilder";
import { CreateCylinder } from "@babylonjs/core/Meshes/Builders/cylinderBuilder";
import { Mesh } from "@babylonjs/core/Meshes/mesh";
import { VertexData } from "@babylonjs/core/Meshes/mesh.vertexData";
import { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import { Scene } from "@babylonjs/core/scene";
import "@babylonjs/loaders/glTF";
import { anyPerpendicular, cross, normalize, quatFromBasis, type Quat, type Vec3 } from "../math/vec";
import type { EntityState } from "../net/protocol";

const v3 = (v: Vec3) => new Vector3(v[0], v[1], v[2]);
const q4 = (q: Quat) => new Quaternion(q[0], q[1], q[2], q[3]);

/**
 * The rendered world, in the coordinates of the player's frame (right-handed, same as the server).
 * The habitat is static here; the stars wheel round instead, at minus the frame's spin.
 */
export class WorldView {
  readonly scene: Scene;
  readonly camera: UniversalCamera;
  private readonly stars: Mesh;
  private readonly entities = new Map<string, TransformNode>();
  private readonly plumbs = new Map<string, Mesh>();
  private readonly crateMaterial: StandardMaterial;
  private readonly plumbMaterial: StandardMaterial;
  private readonly avatarMaterial: StandardMaterial;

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
    this.camera.maxZ = 5000;
    this.camera.fov = 1.2;

    // Light from the axis lights every deck surface from "above", wherever you stand.
    const axial = new PointLight("axis-light", Vector3.Zero(), scene);
    axial.intensity = 1.0;
    axial.falloffType = PointLight.FALLOFF_STANDARD;
    axial.range = 1000;
    const fill = new HemisphericLight("fill", new Vector3(0, 0, 1), scene);
    fill.intensity = 0.35;
    fill.groundColor = new Color3(0.3, 0.3, 0.35);

    this.stars = createStars(scene, 3000, 1500);
    this.crateMaterial = material(scene, "crate", new Color3(0.85, 0.5, 0.15));
    this.plumbMaterial = material(scene, "plumb", new Color3(0.9, 0.1, 0.1), true);
    this.avatarMaterial = material(scene, "avatar", new Color3(0.2, 0.6, 0.9));
  }

  async loadModel(url: string): Promise<void> {
    const { meshes } = await ImportMeshAsync(url, this.scene);
    for (const mesh of meshes) {
      if (mesh.name.endsWith("-colonly") || mesh.name.endsWith("-ladder")) mesh.isVisible = false;
    }
  }

  /** Rotates the star field: in a frame spinning at ω, inertial space turns at −ω. */
  setFrameSpin(angularVelocity: Vec3, time: number): void {
    const rate = Math.hypot(...angularVelocity);
    const axis = rate > 0 ? normalize(angularVelocity) : ([0, 0, 1] as Vec3);
    this.stars.rotationQuaternion = Quaternion.RotationAxis(v3(axis), -rate * time);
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

      node.position.copyFrom(v3(e.position));
      if (e.kind === "player" && e.up) {
        const facing = e.id === selfId && selfFacing ? selfFacing : null;
        node.rotationQuaternion = q4(avatarRotation(e.up, facing));
        node.scaling.y = (e.height ?? height) / height; // crouching squashes the avatar
        node.setEnabled(e.id !== selfId || showSelf);
      } else {
        node.rotationQuaternion = q4(e.orientation);
      }

      this.syncPlumb(e);
    }

    for (const [id, node] of this.entities) {
      if (!seen.has(id)) {
        node.dispose();
        this.entities.delete(id);
        this.plumbs.get(id)?.dispose();
        this.plumbs.delete(id);
      }
    }
  }

  /** Keeps a crate's plumb disc in step: none while carried, a new one each time it is let go. */
  private syncPlumb(e: EntityState): void {
    const existing = this.plumbs.get(e.id);
    const at = e.plumb;
    if (existing && (!at || Vector3.Distance(existing.metadata as Vector3, v3(at)) > 1e-6)) {
      existing.dispose();
      this.plumbs.delete(e.id);
    }
    if (at && !this.plumbs.has(e.id)) {
      const disc = this.createPlumb(e.id, at);
      disc.metadata = v3(at);
      this.plumbs.set(e.id, disc);
    }
  }

  private createAvatar(id: string, height: number, radius: number): TransformNode {
    const root = new TransformNode(`avatar-${id}`, this.scene);
    const body = CreateCapsule(`avatar-body-${id}`, { height, radius }, this.scene);
    body.material = this.avatarMaterial;
    body.parent = root;
    const visor = CreateBox(`avatar-visor-${id}`, { width: 0.35, height: 0.12, depth: 0.1 }, this.scene);
    visor.material = this.plumbMaterial;
    visor.position = new Vector3(0, height / 2 - 0.25, -radius);
    visor.parent = root;
    return root;
  }

  private createCrate(e: EntityState): TransformNode {
    const [w, h, d] = e.size ?? [0.2, 0.2, 0.2];
    const box = CreateBox(`crate-${e.id}`, { width: w, height: h, depth: d }, this.scene);
    box.material = this.crateMaterial;
    return box;
  }

  /** A thin red disc on the deck directly "below" where a crate was released. */
  private createPlumb(id: string, at: Vec3): Mesh {
    const disc = CreateCylinder(`plumb-${id}`, { height: 0.01, diameter: 0.18, tessellation: 24 }, this.scene);
    disc.material = this.plumbMaterial;
    // Spin-axis frames: the disc's normal points from the deck toward the axis.
    const inward = normalize([-at[0], -at[1], 0]);
    disc.position = v3(at).add(v3(inward).scale(0.006));
    const side = normalize(cross(inward, [0, 0, 1]));
    disc.rotationQuaternion = q4(quatFromBasis(side, inward, cross(side, inward)));
    return disc;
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
  return m;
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
