import { Material } from "@babylonjs/core/Materials/material";
import { PBRMaterial } from "@babylonjs/core/Materials/PBR/pbrMaterial";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { Color3 } from "@babylonjs/core/Maths/math.color";
import { Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { CreateSphere } from "@babylonjs/core/Meshes/Builders/sphereBuilder";
import type { Mesh } from "@babylonjs/core/Meshes/mesh";
import type { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import type { Scene } from "@babylonjs/core/scene";
import { bodyColour, type BodyImpostor } from "../world/bodies";

/**
 * Layer of the body impostors. The scene's other lights (the fill, the frames' interior lights) include only the
 * other layers, so a planet is lit by its star alone and shows its phase; its night side stays dark.
 */
export const BODY_LAYER = 0x08000000;
/**
 * Layer added to the impostor of a body the player is on (a frame of theirs hangs off its frame): the ambient fill
 * lights it too, as it lights the ground under them, so the planet past a site's edge looks like the site's ground.
 */
export const GROUND_LAYER = 0x04000000;
/** Layers lit by the fill and frame lights: everything but the bodies (within the camera's default mask). */
export const NON_BODY_LAYERS = 0x0fffffff & ~BODY_LAYER & ~GROUND_LAYER;

/**
 * The system's planets, moons and other stars, drawn on the sky (see world/bodies.ts). The impostors hang off the
 * star field, which follows the camera, and render in the scene's first rendering group with the stars and the
 * sun disc; the world itself draws in a later group, over all of them. Among themselves they are drawn far to
 * near (alpha index), without writing depth, so a nearer body covers a farther one wherever they overlap.
 * They neither cast nor receive shadow maps: eclipses are worked out analytically (world/sunlight.ts).
 */
export class BodyView {
  private readonly meshes = new Map<string, Mesh>();

  constructor(
    private readonly scene: Scene,
    private readonly sky: TransformNode,
  ) {}

  /**
   * Shows exactly these impostors (positions in the player's frame axes, relative to the camera), in their order;
   * those in `underfoot` (bodies the player is on) also on GROUND_LAYER.
   */
  update(impostors: readonly BodyImpostor[], underfoot: ReadonlySet<string> = new Set()): void {
    const shown = new Set<string>();
    const sky = this.sky.rotationQuaternion ? Quaternion.Inverse(this.sky.rotationQuaternion) : null;
    impostors.forEach((b, order) => {
      shown.add(b.id);
      let mesh = this.meshes.get(b.id);
      if (!mesh) {
        mesh = this.create(b);
        this.meshes.set(b.id, mesh);
      }
      // The sky turns with the root frame: bring the position into its axes.
      const position = new Vector3(...b.position);
      if (sky) position.rotateByQuaternionToRef(sky, position);
      mesh.position.copyFrom(position);
      mesh.scaling.setAll(Math.max(b.radius, 1e-3));
      mesh.alphaIndex = order;
      mesh.layerMask = underfoot.has(b.id) ? BODY_LAYER | GROUND_LAYER : BODY_LAYER;
      mesh.setEnabled(true);
    });
    for (const [id, mesh] of this.meshes) if (!shown.has(id)) mesh.setEnabled(false);
  }

  /** Removes every impostor (a new world has other bodies). */
  reset(): void {
    for (const mesh of this.meshes.values()) mesh.dispose(false, true);
    this.meshes.clear();
  }

  private create(b: BodyImpostor): Mesh {
    const mesh = CreateSphere(`body-${b.id}`, { diameter: 2, segments: 48 }, this.scene);
    const colour = new Color3(...bodyColour(b.body));
    let m: StandardMaterial | PBRMaterial;
    if ((b.body.luminosity ?? 0) > 0) {
      m = new StandardMaterial(`body-${b.id}`, this.scene);
      m.disableLighting = true;
      m.emissiveColor = colour;
    } else {
      // Shaded as the models' ground is (the content tool's materials): the same light gives the same look.
      m = new PBRMaterial(`body-${b.id}`, this.scene);
      m.albedoColor = colour;
      m.metallic = 0.1;
      m.roughness = 0.8;
    }
    // Blended (at full opacity) so the alpha index orders them, and without depth writes so order alone decides.
    m.transparencyMode = Material.MATERIAL_ALPHABLEND;
    m.disableDepthWrite = true;
    mesh.material = m;
    mesh.layerMask = BODY_LAYER;
    mesh.isPickable = false;
    mesh.receiveShadows = false;
    mesh.parent = this.sky;
    return mesh;
  }
}
