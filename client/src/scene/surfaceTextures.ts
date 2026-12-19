import type { Material } from "@babylonjs/core/Materials/material";
import { PBRMaterial } from "@babylonjs/core/Materials/PBR/pbrMaterial";
import { RawCubeTexture } from "@babylonjs/core/Materials/Textures/rawCubeTexture";
import { RawTexture } from "@babylonjs/core/Materials/Textures/rawTexture";
import { Matrix, Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { Constants } from "@babylonjs/core/Engines/constants";
import { Texture } from "@babylonjs/core/Materials/Textures/texture";
import type { Scene } from "@babylonjs/core/scene";
import type { Vec3 } from "../math/vec";
import {
  detailPixels,
  environmentFaces,
  fractalNoise,
  heightField,
  normalPixels,
  SURFACE_STYLE,
  surfaceFinish,
  surfaceKind,
  type SurfaceKind,
} from "./surfaces";

/** Texture size (pixels a side) of each procedural surface: 512 over a 4 m tile is under a centimetre a pixel. */
const SIZE = 512;
/** Normal-map slope scale per unit of a kind's `bump` (heights 0–1 over one pixel's width). */
const SLOPE = 3;
/** Cube face size (pixels) of the environment metal reflects: soft patches only, so small does. */
const ENVIRONMENT_SIZE = 64;
/**
 * How bright metal's reflected surroundings are. Kept near the ambient fill's level, so metal reads as metal in the
 * light (the lamps' and suns' highlights do most of that) without glowing in the dark.
 */
export const ENVIRONMENT_INTENSITY = 0.6;

/**
 * Procedural detail for the generated models' flat-coloured materials (surfaces.ts): a greyscale detail texture
 * multiplied into the colour, and a normal map. Made on first use, one pair per kind, shared by every material of
 * that kind; textures are in metres (the merged meshes' box UVs), each kind's tile size set on its textures.
 */
export class SurfaceTextures {
  private readonly made = new Map<SurfaceKind, { detail: RawTexture; normal: RawTexture }>();
  private readonly users = new Set<PBRMaterial>();
  private readonly metals = new Set<PBRMaterial>();
  private environment: RawCubeTexture | null = null;
  private up: Vec3 = [0, 0, 1];

  constructor(private readonly scene: Scene) {}

  /**
   * Gives a model's material its kind's detail, if it has a kind (by name) and no textures of its own. Returns
   * whether it did.
   */
  apply(material: Material | null): boolean {
    if (!(material instanceof PBRMaterial)) return false;
    const finish = surfaceFinish(material.name);
    if (finish) {
      // Bare metal: its finish, and surroundings to reflect (without them, metal is black but for its highlights).
      material.metallic = finish.metallic;
      material.roughness = finish.roughness;
      material.reflectionTexture = this.environmentTexture();
      material.environmentIntensity = ENVIRONMENT_INTENSITY;
      this.metals.add(material);
    }
    if (material.albedoTexture || material.bumpTexture) return false;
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
    for (const material of this.metals) material.reflectionTexture = null;
    this.metals.clear();
  }

  /** Turns the reflected surroundings so their sky is along the player's up, as the ambient fill's is. */
  setUp(up: Vec3): void {
    this.up = up;
    this.environment?.setReflectionTextureMatrix(environmentMatrix(up));
  }

  private environmentTexture(): RawCubeTexture {
    if (this.environment) return this.environment;
    const texture = new RawCubeTexture(
      this.scene,
      environmentFaces(ENVIRONMENT_SIZE),
      ENVIRONMENT_SIZE,
      Constants.TEXTUREFORMAT_RGBA,
      Constants.TEXTURETYPE_UNSIGNED_BYTE,
      true, // mipmaps: rough metal samples the blurrier levels
    );
    texture.name = "metal-environment";
    texture.gammaSpace = false;
    this.environment = texture;
    this.setUp(this.up);
    return texture;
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

/**
 * The reflection matrix that turns the player's up to the environment's +Y (Babylon turns each world direction by it
 * before looking up the cube). Ups that are not unit length are normalised; a zero up leaves the environment as it is.
 */
export function environmentMatrix(up: Vec3): Matrix {
  const u = new Vector3(...up);
  if (u.lengthSquared() < 1e-12) return Matrix.Identity();
  u.normalize();
  const q = Quaternion.FromUnitVectorsToRef(u, Vector3.Up(), new Quaternion());
  const m = new Matrix();
  Matrix.FromQuaternionToRef(q, m);
  return m;
}
