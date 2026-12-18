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
  for (const [material, group] of groups) {
    let vertexCount = 0;
    let indexCount = 0;
    for (const mesh of group) {
      vertexCount += mesh.getTotalVertices();
      indexCount += mesh.getTotalIndices();
    }
    const positions = new Float32Array(vertexCount * 3);
    const normals = new Float32Array(vertexCount * 3);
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
      mesh.computeWorldMatrix(true).multiplyToRef(toParent, relative);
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
