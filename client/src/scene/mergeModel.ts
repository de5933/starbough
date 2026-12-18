import type { Material } from "@babylonjs/core/Materials/material";
import { Matrix, Vector3 } from "@babylonjs/core/Maths/math.vector";
import type { AbstractMesh } from "@babylonjs/core/Meshes/abstractMesh";
import { VertexBuffer } from "@babylonjs/core/Buffers/buffer";
import { InstancedMesh } from "@babylonjs/core/Meshes/instancedMesh";
import { Mesh } from "@babylonjs/core/Meshes/mesh";
import { VertexData } from "@babylonjs/core/Meshes/mesh.vertexData";
import type { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import type { Scene } from "@babylonjs/core/scene";

/**
 * Triangles per submesh of a merged mesh. Each submesh is a draw call in every pass (the view and each shadow cascade),
 * so pieces are large: enough to skip far parts of a station when culling, few enough that a station is a few dozen
 * draws. (Smaller pieces made ray picks cheaper; the lens flares now pick only a few times a second.)
 */
export const TRIANGLES_PER_CHUNK = 48000;

/**
 * Bakes a model's drawn meshes into one mesh per material under `parent`, and disposes the originals (their
 * materials stay, now the merged meshes'; hidden meshes are only disposed). A generated model is thousands of boxes,
 * each its own node: drawn one by one, every box's world matrix is recomputed each frame the (rotating) frame moves, and every box is a separate
 * shadow caster. Merged, a whole station is a handful of draws. Empty nodes (markers, lamps) are left alone.
 *
 * Texture coordinates: a piece with its own UVs and a textured material keeps them; every other piece gets box UVs in
 * metres (boxUv), so procedural detail (surfaces.ts) is the same size everywhere and runs on across coplanar boxes.
 */
export function mergeModel(scene: Scene, name: string, parent: TransformNode, meshes: readonly AbstractMesh[]): Mesh[] {
  parent.computeWorldMatrix(true);
  const toParent = parent.getWorldMatrix().clone().invert();
  const groups = new Map<Material, AbstractMesh[]>();
  for (const mesh of meshes) {
    if (!mesh.material || !mesh.getTotalVertices() || !mesh.isVisible) continue; // hidden: colliders, ladders, bounds
    const group = groups.get(mesh.material);
    if (group) group.push(mesh);
    else groups.set(mesh.material, [mesh]);
  }

  const merged: Mesh[] = [];
  const relative = new Matrix();
  const inverse = new Matrix();
  const normalMatrix = new Matrix();
  const p = new Vector3();
  const n = new Vector3();
  const axes = [new Vector3(), new Vector3(), new Vector3()];
  for (const [material, group] of groups) {
    let vertexCount = 0;
    let indexCount = 0;
    for (const mesh of group) {
      vertexCount += mesh.getTotalVertices();
      indexCount += mesh.getTotalIndices();
    }
    const positions = new Float32Array(vertexCount * 3);
    const normals = new Float32Array(vertexCount * 3);
    const uvs = new Float32Array(vertexCount * 2);
    const textured = material.getActiveTextures().length > 0;
    const indices = new Uint32Array(indexCount);
    let v = 0;
    let i = 0;
    // The merged mesh takes the first piece's winding convention (the glTF loader marks its meshes counter-clockwise
    // in a right-handed scene; a new Mesh defaults to clockwise, which would cull every face from the wrong side).
    const sourceOf = (m: AbstractMesh) => (m instanceof InstancedMesh ? m.sourceMesh : (m as Mesh));
    const orientation = sourceOf(group[0]).sideOrientation;
    for (const mesh of group) {
      const source = sourceOf(mesh);
      const sp = source.getVerticesData(VertexBuffer.PositionKind);
      const sn = source.getVerticesData(VertexBuffer.NormalKind);
      const si = source.getIndices();
      if (!sp || !si) continue;
      const su = textured ? source.getVerticesData(VertexBuffer.UVKind) : null;
      mesh.computeWorldMatrix(true).multiplyToRef(toParent, relative);
      // The piece's own axes in the merged mesh, unit length: box UVs run along them.
      for (let k = 0; k < 3; k++) Vector3.TransformNormalFromFloatsToRef(k === 0 ? 1 : 0, k === 1 ? 1 : 0, k === 2 ? 1 : 0, relative, axes[k]).normalize();
      relative.invertToRef(inverse);
      inverse.transposeToRef(normalMatrix); // normals of a non-uniformly scaled box need the inverse transpose
      const base = v;
      for (let k = 0; k < sp.length; k += 3, v++) {
        Vector3.TransformCoordinatesFromFloatsToRef(sp[k], sp[k + 1], sp[k + 2], relative, p);
        positions[v * 3] = p.x;
        positions[v * 3 + 1] = p.y;
        positions[v * 3 + 2] = p.z;
        if (sn) {
          Vector3.TransformNormalFromFloatsToRef(sn[k], sn[k + 1], sn[k + 2], normalMatrix, n);
          n.normalize();
          normals[v * 3] = n.x;
          normals[v * 3 + 1] = n.y;
          normals[v * 3 + 2] = n.z;
        }
        if (su) {
          const j = (k / 3) * 2;
          uvs[v * 2] = su[j];
          uvs[v * 2 + 1] = su[j + 1];
        } else {
          const [u, w] = boxUv(p, axes, sn ? [sn[k], sn[k + 1], sn[k + 2]] : [0, 1, 0]);
          uvs[v * 2] = u;
          uvs[v * 2 + 1] = w;
        }
      }
      // Reverse a piece's triangles where it would otherwise face the other way in the merged mesh: a mirroring
      // transform (Babylon draws such a mesh with its culling flipped, a baked one cannot be) or the other winding
      // convention. Left as is, each box shows the inside of its far faces, which no light inside it reaches.
      if (relative.determinant() < 0 !== (source.sideOrientation !== orientation)) {
        for (let k = 0; k + 2 < si.length; k += 3) {
          indices[i++] = base + si[k];
          indices[i++] = base + si[k + 2];
          indices[i++] = base + si[k + 1];
        }
      } else {
        for (const index of si) indices[i++] = base + index;
      }
    }

    const mesh = new Mesh(`${name}-${material.name}`, scene);
    const data = new VertexData();
    data.positions = positions.subarray(0, v * 3);
    data.normals = normals.subarray(0, v * 3);
    data.uvs = uvs.subarray(0, v * 2);
    data.indices = indices.subarray(0, i);
    data.applyToMesh(mesh, false);
    mesh.sideOrientation = orientation;
    mesh.material = material;
    mesh.parent = parent;
    // Boxes come in layout order (round the ring, deck by deck), so index ranges are compact pieces of the model:
    // ray picks (the lens flares' occlusion test) and frustum culling skip the pieces whose bounds they miss.
    const chunks = Math.ceil(i / 3 / TRIANGLES_PER_CHUNK);
    if (chunks > 1) mesh.subdivide(chunks);
    merged.push(mesh);
  }

  for (const mesh of meshes) if (mesh.getTotalVertices() > 0 && !mesh.isDisposed()) mesh.dispose(true, false);
  return merged;
}

/**
 * Box-projected texture coordinates (m) for a vertex at `p` (merged-mesh coordinates) whose normal in its piece's own
 * space is `localNormal`: the face's two in-plane axes of the piece (`axes`, unit, in merged coordinates), measured
 * from the merged mesh's origin. A box's faces get coordinates along its edges, and boxes in one plane line up.
 */
export function boxUv(p: { x: number; y: number; z: number }, axes: readonly { x: number; y: number; z: number }[], localNormal: readonly number[]): [number, number] {
  const ax = Math.abs(localNormal[0]);
  const ay = Math.abs(localNormal[1]);
  const az = Math.abs(localNormal[2]);
  const k = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;
  const a = axes[(k + 1) % 3];
  const b = axes[(k + 2) % 3];
  return [p.x * a.x + p.y * a.y + p.z * a.z, p.x * b.x + p.y * b.y + p.z * b.z];
}
