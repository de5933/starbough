import type { Material } from "@babylonjs/core/Materials/material";
import { PBRMaterial } from "@babylonjs/core/Materials/PBR/pbrMaterial";
import { RawTexture } from "@babylonjs/core/Materials/Textures/rawTexture";
import { Texture } from "@babylonjs/core/Materials/Textures/texture";
import type { Scene } from "@babylonjs/core/scene";
import { detailPixels, fractalNoise, heightField, normalPixels, SURFACE_STYLE, surfaceKind, type SurfaceKind } from "./surfaces";

/** Texture size (pixels a side) of each procedural surface: 512 over a 4 m tile is under a centimetre a pixel. */
const SIZE = 512;
/** Normal-map slope scale per unit of a kind's `bump` (heights 0–1 over one pixel's width). */
const SLOPE = 3;

/**
 * Procedural detail for the generated models' flat-coloured materials (surfaces.ts): a greyscale detail texture
 * multiplied into the colour, and a normal map. Made on first use, one pair per kind, shared by every material of
 * that kind; textures are in metres (the merged meshes' box UVs), each kind's tile size set on its textures.
 */
export class SurfaceTextures {
  private readonly made = new Map<SurfaceKind, { detail: RawTexture; normal: RawTexture }>();
  private readonly users = new Set<PBRMaterial>();

  constructor(private readonly scene: Scene) {}

  /**
   * Gives a model's material its kind's detail, if it has a kind (by name) and no textures of its own. Returns
   * whether it did.
   */
  apply(material: Material | null): boolean {
    if (!(material instanceof PBRMaterial) || material.albedoTexture || material.bumpTexture) return false;
    const kind = surfaceKind(material.name);
    if (!kind) return false;
    const { detail, normal } = this.texturesFor(kind);
    material.albedoTexture = detail;
    material.bumpTexture = normal;
    this.users.add(material);
    return true;
  }

  /**
   * Takes the shared textures off every material they were given to. Call before disposing those materials with
   * their textures (a world change), so the shared ones survive for the next world.
   */
  releaseAll(): void {
    for (const material of this.users) {
      material.albedoTexture = null;
      material.bumpTexture = null;
    }
    this.users.clear();
  }

  private texturesFor(kind: SurfaceKind): { detail: RawTexture; normal: RawTexture } {
    let pair = this.made.get(kind);
    if (pair) return pair;
    const style = SURFACE_STYLE[kind];
    const seed = 17 + kind.length * 31 + kind.charCodeAt(0);
    const height = heightField(kind, SIZE, seed);
    const wear = fractalNoise(SIZE, 2, 4, seed + 5);
    const detail = this.texture(`surface-${kind}`, detailPixels(height, style.contrast, wear), style.tile);
    const normal = this.texture(`surface-${kind}-normal`, normalPixels(height, SIZE, style.bump * SLOPE), style.tile);
    normal.level = 1;
    pair = { detail, normal };
    this.made.set(kind, pair);
    return pair;
  }

  private texture(name: string, pixels: Uint8Array, tile: number): RawTexture {
    const texture = RawTexture.CreateRGBATexture(pixels, SIZE, SIZE, this.scene, true, false, Texture.TRILINEAR_SAMPLINGMODE);
    texture.name = name;
    texture.wrapU = Texture.WRAP_ADDRESSMODE;
    texture.wrapV = Texture.WRAP_ADDRESSMODE;
    texture.uScale = 1 / tile; // UVs are in metres
    texture.vScale = 1 / tile;
    texture.anisotropicFilteringLevel = 8; // decks seen at a glancing angle stay sharp
    texture.gammaSpace = false; // multipliers and normals, not colours
    return texture;
  }
}
