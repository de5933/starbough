import { Material } from "@babylonjs/core/Materials/material";
import { PBRMaterial } from "@babylonjs/core/Materials/PBR/pbrMaterial";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { Color3 } from "@babylonjs/core/Maths/math.color";
import { Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { Mesh } from "@babylonjs/core/Meshes/mesh";
import type { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import type { Scene } from "@babylonjs/core/scene";
import type { Vec3 } from "../math/vec";
import type { SurfaceInfo } from "../net/protocol";
import { bodyColour, type BodyImpostor } from "../world/bodies";
import { PLAIN_ALTITUDE } from "../world/planetSurface";
import { bodyExposure } from "./lighting";
import { createAir, createRing, globe, type Shell } from "./planetShells";
import { surfaceMaterial } from "./planetTextures";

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

/** Angular radius (rad) from which a body's surface is painted: about three pixels; under it, only its colour shows. */
const PAINT_ANGULAR_RADIUS = 0.003;
/** Angular radius (rad) from which its ring and air are drawn. */
const SHELL_ANGULAR_RADIUS = 0.001;

/**
 * A body's unit sphere in its plain colour, the same with its surface painted on (made once it is seen large enough,
 * shown from when its maps are done), its air and ring; the last three are children of the first. The painted one is a
 * mesh of its own, not a second material for the first: Babylon keeps a material's shader state on the mesh, so asking
 * whether one material is ready on a mesh that wears another upsets both, and the body flickers.
 */
interface View {
  mesh: Mesh;
  plain: StandardMaterial | PBRMaterial;
  painted: { mesh: Mesh; material: PBRMaterial; ready: boolean } | null;
  shells: Shell[];
}

/**
 * The system's planets, moons and other stars, drawn on the sky (see world/bodies.ts). The impostors hang off the
 * star field, which follows the camera, and render in the scene's first rendering group with the stars and the
 * sun disc; the world itself draws in a later group, over all of them. Among themselves they are drawn far to
 * near (alpha index), without writing depth, so a nearer body covers a farther one wherever they overlap.
 * They neither cast nor receive shadow maps: eclipses are worked out analytically (world/sunlight.ts).
 */
export class BodyView {
  private readonly views = new Map<string, View>();
  private sunDirection = new Vector3(0, 0, 1);
  private sunLight = Color3.Black();
  private exposure = 1;

  constructor(
    private readonly scene: Scene,
    private readonly sky: TransformNode,
  ) {}

  /**
   * The brightest star's light, for the rings and air (the surfaces take the scene's lights): toward it, in the
   * player's frame axes, its colour and intensity; and `total`, the intensity of all the stars' light.
   */
  setSun(direction: Vec3, colour: Color3, intensity: number, total: number): void {
    this.sunDirection = new Vector3(...direction);
    this.exposure = bodyExposure(total);
    this.sunLight = colour.scale(intensity * this.exposure);
  }

  /**
   * Shows exactly these impostors (positions in the player's frame axes, relative to the camera), in their order;
   * those in `underfoot` (bodies the player is on) also on GROUND_LAYER.
   */
  update(impostors: readonly BodyImpostor[], underfoot: ReadonlySet<string> = new Set()): void {
    const shown = new Set<string>();
    const sky = this.sky.rotationQuaternion ? Quaternion.Inverse(this.sky.rotationQuaternion) : Quaternion.Identity();
    const sun = this.sunDirection.applyRotationQuaternion(sky);
    impostors.forEach((b, order) => {
      shown.add(b.id);
      let view = this.views.get(b.id);
      if (!view) {
        view = this.create(b);
        this.views.set(b.id, view);
      }
      const { mesh, shells } = view;
      // The sky turns with the root frame: bring the position into its axes.
      mesh.position.copyFrom(new Vector3(...b.position).applyRotationQuaternion(sky));
      mesh.rotationQuaternion!.set(...b.orientation);
      const radius = Math.max(b.radius, 1e-3);
      mesh.scaling.setAll(radius);
      mesh.alphaIndex = order * 3; // then its air, then its ring
      mesh.layerMask = underfoot.has(b.id) ? BODY_LAYER | GROUND_LAYER : BODY_LAYER;
      mesh.setEnabled(true);

      const near = b.distance < b.body.radius * (1 + PLAIN_ALTITUDE);
      if (b.body.surface && !view.painted && !near && b.angularRadius > PAINT_ANGULAR_RADIUS) {
        view.painted = this.paint(b.id, b.body.surface, mesh);
      }
      // Plain until its maps are painted (a few frames), and near the ground.
      const { painted } = view;
      if (painted && !painted.ready) painted.ready = painted.material.isReady(painted.mesh);
      const showPainted = !near && painted !== null && painted.ready;
      mesh.isVisible = !showPainted;
      if (view.plain instanceof PBRMaterial) view.plain.directIntensity = near ? 1 : this.exposure;
      if (painted) {
        painted.mesh.isVisible = showPainted;
        painted.mesh.alphaIndex = mesh.alphaIndex;
        painted.mesh.layerMask = mesh.layerMask;
        painted.material.directIntensity = this.exposure;
      }

      if (shells.length === 0) return;
      const toBody = Quaternion.Inverse(mesh.rotationQuaternion!);
      const seen = {
        eye: mesh.position.scale(-1 / radius).applyRotationQuaternion(toBody),
        sun: sun.applyRotationQuaternion(toBody),
        light: this.sunLight,
      };
      shells.forEach((shell, i) => {
        shell.mesh.alphaIndex = order * 3 + 1 + i;
        shell.mesh.setEnabled(b.angularRadius > SHELL_ANGULAR_RADIUS && !near);
        shell.view(seen);
      });
    });
    for (const [id, { mesh }] of this.views) if (!shown.has(id)) mesh.setEnabled(false);
  }

  /** Removes every impostor (a new world has other bodies). */
  reset(): void {
    for (const { mesh, shells, painted } of this.views.values()) {
      for (const shell of shells) shell.mesh.dispose(false, true);
      painted?.mesh.dispose(false, true);
      mesh.dispose(false, true);
    }
    this.views.clear();
  }

  /** The sphere with a surface painted on, hidden until it is ready. */
  private paint(id: string, surface: SurfaceInfo, parent: Mesh): NonNullable<View["painted"]> {
    const mesh = new Mesh(`surface-${id}`, this.scene);
    globe().applyToMesh(mesh);
    const material = asImpostor(surfaceMaterial(`surface-${id}`, surface, this.scene));
    mesh.material = material;
    mesh.isPickable = false;
    mesh.receiveShadows = false;
    mesh.isVisible = false;
    mesh.parent = parent;
    return { mesh, material, ready: false };
  }

  private create(b: BodyImpostor): View {
    const mesh = new Mesh(`body-${b.id}`, this.scene);
    globe().applyToMesh(mesh);
    const colour = new Color3(...bodyColour(b.body));
    let plain: StandardMaterial | PBRMaterial;
    if ((b.body.luminosity ?? 0) > 0) {
      plain = new StandardMaterial(`body-${b.id}`, this.scene);
      plain.disableLighting = true;
      plain.emissiveColor = colour;
    } else {
      // Shaded as the models' ground is (the content tool's materials): the same light gives the same look.
      plain = new PBRMaterial(`body-${b.id}`, this.scene);
      plain.albedoColor = colour;
      plain.metallic = 0.1;
      plain.roughness = 0.8;
    }
    mesh.material = asImpostor(plain);
    mesh.rotationQuaternion = Quaternion.Identity();
    mesh.isPickable = false;
    mesh.receiveShadows = false;
    mesh.parent = this.sky;

    const shells: Shell[] = [];
    if (b.body.surface?.atmosphere) shells.push(createAir(`air-${b.id}`, b.body.surface.atmosphere, this.scene));
    if (b.body.ring) shells.push(createRing(`ring-${b.id}`, b.body.ring, b.body, this.scene));
    for (const shell of shells) {
      shell.mesh.parent = mesh;
      shell.mesh.layerMask = BODY_LAYER;
    }
    return { mesh, plain, painted: null, shells };
  }
}

/** Blended (at full opacity) so the alpha index orders them, and without depth writes so order alone decides. */
function asImpostor<M extends Material>(m: M): M {
  m.transparencyMode = Material.MATERIAL_ALPHABLEND;
  m.disableDepthWrite = true;
  return m;
}
