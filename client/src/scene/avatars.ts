import type { AnimationGroup } from "@babylonjs/core/Animations/animationGroup";
import type { Skeleton } from "@babylonjs/core/Bones/skeleton";
import type { AssetContainer } from "@babylonjs/core/assetContainer";
import { LoadAssetContainerAsync } from "@babylonjs/core/Loading/sceneLoader";
import { Color3 } from "@babylonjs/core/Maths/math.color";
import { Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import type { AbstractMesh } from "@babylonjs/core/Meshes/abstractMesh";
import { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import type { Scene } from "@babylonjs/core/scene";
import "@babylonjs/loaders/glTF";
import type { Vec3 } from "../math/vec";
import { AVATAR_CLIPS, blendWeights, chooseClip, headTurn, onlyClip, type AvatarClip, type AvatarMotion, type ClipWeights } from "./avatarAnimation";

/** The player model (content/README.md): a rigged figure, origin between the feet, up +Y, facing −Z. */
export const AVATAR_URL = `${import.meta.env.BASE_URL}models/avatar.glb`;

/** What a placed avatar needs each frame: its motion, and the body's heading and gaze (unit, the player's frame axes). */
export interface AvatarState extends AvatarMotion {
  facing: Vec3;
  look: Vec3 | null;
}

/**
 * One player's avatar: a copy of the model with its own skeleton and clips, cross-fading between clips as the player's
 * state changes (avatarAnimation.ts), with the head turned toward where they look. Hang `root` off the player's node,
 * whose origin is the body centre (local +Y up, −Z facing); `place` puts the feet at the bottom of the body.
 */
export class Avatar {
  private weights: ClipWeights = onlyClip("Idle");
  private head = { yaw: 0, pitch: 0 };

  constructor(
    readonly root: TransformNode,
    readonly meshes: AbstractMesh[],
    private readonly groups: Map<AvatarClip, AnimationGroup>,
    private readonly headNode: TransformNode | null,
    private readonly skeletons: Skeleton[],
  ) {
    for (const [clip, group] of groups) {
      group.start(true);
      group.weight = this.weights[clip];
    }
  }

  /** Feet at the bottom of a body `height` tall whose centre is the parent's origin. */
  place(height: number): void {
    this.root.position.set(0, -height / 2, 0);
  }

  /** Advances the cross-fade by `dt` seconds toward the clip the state calls for, at its speed, and aims the head. */
  update(state: AvatarState, dt: number): void {
    const { clip, rate } = chooseClip(state);
    this.weights = blendWeights(this.weights, clip, dt);
    for (const [name, group] of this.groups) {
      group.weight = this.weights[name];
      if (name === clip) group.speedRatio = rate;
    }
    this.head = state.look ? headTurn(state.facing, state.look, state.up) : { yaw: 0, pitch: 0 };
  }

  /** After the clips have posed the skeleton this frame: turn the head on top of whatever the clips did to it. */
  applyHead(): void {
    const node = this.headNode;
    if (!node?.rotationQuaternion || (this.head.yaw === 0 && this.head.pitch === 0)) return;
    const turn = Quaternion.RotationAxis(Vector3.UpReadOnly, this.head.yaw).multiply(Quaternion.RotationAxis(Vector3.RightReadOnly, this.head.pitch));
    turn.multiplyToRef(node.rotationQuaternion, node.rotationQuaternion);
  }

  dispose(): void {
    for (const group of this.groups.values()) group.dispose();
    for (const skeleton of this.skeletons) skeleton.dispose();
    this.root.dispose(false, false); // the meshes; materials are shared with every other avatar
  }
}

/**
 * Loads the avatar model once and makes a copy per player. Until it has loaded, `create` returns null: try again on a
 * later frame. The visor glows; every material gets room for the scene's lights (`prepareMaterial`).
 */
export class AvatarFactory {
  private container: AssetContainer | null = null;
  private readonly avatars = new Set<Avatar>();

  constructor(
    private readonly scene: Scene,
    prepareMaterial: (material: AbstractMesh["material"]) => void,
  ) {
    LoadAssetContainerAsync(AVATAR_URL, scene)
      .then((container) => {
        for (const material of container.materials) {
          prepareMaterial(material);
          if (material.name === "Visor" && "emissiveColor" in material) (material as { emissiveColor: Color3 }).emissiveColor = new Color3(0.55, 0.06, 0.06);
        }
        this.container = container;
      })
      .catch((error: unknown) => console.warn(`Could not load ${AVATAR_URL}`, error));
    scene.onAfterAnimationsObservable.add(() => {
      for (const avatar of this.avatars) avatar.applyHead();
    });
  }

  create(id: string): Avatar | null {
    const container = this.container;
    if (!container) return null;
    const entries = container.instantiateModelsToScene((name) => `${name}-${id}`, false, { doNotInstantiate: true });
    const root = new TransformNode(`avatar-model-${id}`, this.scene);
    for (const node of entries.rootNodes) node.parent = root;
    const groups = new Map<AvatarClip, AnimationGroup>();
    entries.animationGroups.forEach((group, i) => {
      const name = container.animationGroups[i]?.name as AvatarClip | undefined;
      if (name && (AVATAR_CLIPS as readonly string[]).includes(name)) groups.set(name, group);
      else group.dispose();
    });
    const meshes = root.getChildMeshes(false);
    const headNode = root.getDescendants(false).find((n): n is TransformNode => n instanceof TransformNode && n.name === `Head-${id}`) ?? null;
    if (headNode && !headNode.rotationQuaternion) headNode.rotationQuaternion = Quaternion.Identity();
    const avatar = new Avatar(root, meshes, groups, headNode, entries.skeletons);
    this.avatars.add(avatar);
    const dispose = avatar.dispose.bind(avatar);
    avatar.dispose = () => {
      this.avatars.delete(avatar);
      dispose();
    };
    return avatar;
  }
}
