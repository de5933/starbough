import { NullEngine } from "@babylonjs/core/Engines/nullEngine";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { Quaternion, Vector3 } from "@babylonjs/core/Maths/math.vector";
import { VertexBuffer } from "@babylonjs/core/Buffers/buffer";
import { CreateBox } from "@babylonjs/core/Meshes/Builders/boxBuilder";
import { TransformNode } from "@babylonjs/core/Meshes/transformNode";
import { Scene } from "@babylonjs/core/scene";
import { describe, expect, it } from "vitest";
import { boxUv, mergeModel, TRIANGLES_PER_CHUNK } from "./mergeModel";

function setup() {
  const scene = new Scene(new NullEngine());
  const frame = new TransformNode("frame", scene);
  frame.position.set(100, -20, 5); // the frame's pose must not leak into the merged geometry
  frame.rotationQuaternion = Quaternion.RotationAxis(Vector3.Up(), 0.7);
  return { scene, frame };
}

function bounds(positions: ArrayLike<number>) {
  const min = [Infinity, Infinity, Infinity];
  const max = [-Infinity, -Infinity, -Infinity];
  for (let i = 0; i < positions.length; i++) {
    min[i % 3] = Math.min(min[i % 3], positions[i]);
    max[i % 3] = Math.max(max[i % 3], positions[i]);
  }
  return { min, max };
}

describe("mergeModel", () => {
  it("bakes each box, scaled and placed, into one mesh per material in the frame's own coordinates", () => {
    const { scene, frame } = setup();
    const deck = new StandardMaterial("Deck", scene);
    const wall = new StandardMaterial("Wall", scene);
    const source = CreateBox("Floor.0", { size: 1 }, scene);
    source.sideOrientation = 1; // as the glTF loader leaves its meshes in a right-handed scene
    source.material = deck;
    source.parent = frame;
    source.position.set(0, 0, 0);
    source.scaling.set(4, 0.5, 2);
    const instance = source.createInstance("Floor.1");
    instance.parent = frame;
    instance.position.set(10, 0, 0);
    const side = CreateBox("Wall", { size: 1 }, scene);
    side.sideOrientation = 1;
    side.material = wall;
    side.parent = frame;
    side.position.set(0, 3, 0);
    const hidden = CreateBox("Hatch-ladder", { size: 1 }, scene);
    hidden.material = deck;
    hidden.parent = frame;
    hidden.isVisible = false;
    const marker = new TransformNode("Lamp.0", scene);
    marker.parent = frame;

    const merged = mergeModel(scene, "m", frame, [source, instance, side, hidden]);

    expect(merged.map((m) => m.material?.name).sort()).toEqual(["Deck", "Wall"]);
    // Each keeps its source's winding convention (the glTF loader's is counter-clockwise, unlike a new Mesh's).
    for (const m of merged) expect(m.sideOrientation).toBe(source.sideOrientation);
    const floors = merged.find((m) => m.material === deck)!;
    expect(floors.parent).toBe(frame);
    expect(floors.getTotalVertices()).toBe(48);
    const { min, max } = bounds(floors.getVerticesData(VertexBuffer.PositionKind)!);
    for (const [got, want] of [...min.map((v, i) => [v, [-2, -0.25, -1][i]]), ...max.map((v, i) => [v, [12, 0.25, 1][i]])]) {
      expect(got).toBeCloseTo(want, 5);
    }
    // Normals stay unit length and axis-aligned through the non-uniform scale.
    const normals = floors.getVerticesData(VertexBuffer.NormalKind)!;
    for (let i = 0; i < normals.length; i += 3) expect(Math.hypot(normals[i], normals[i + 1], normals[i + 2])).toBeCloseTo(1, 5);
    // The originals are gone (the hidden one too); markers and materials stay.
    for (const mesh of [source, instance, side, hidden]) expect(mesh.isDisposed()).toBe(true);
    expect(marker.isDisposed()).toBe(false);
    expect(deck.getScene()).toBe(scene);
    expect(scene.materials).toContain(deck);
  });

  it("keeps each face's winding outward when the baked transform mirrors (the glTF loader's handedness flip)", () => {
    const { scene, frame } = setup();
    const material = new StandardMaterial("Deck", scene);
    const mirror = new TransformNode("__root__", scene);
    mirror.parent = frame;
    mirror.scaling.set(1, 1, -1);
    const box = CreateBox("Floor", { size: 1 }, scene);
    box.material = material;
    box.parent = mirror;
    box.position.set(0, 0, 3);

    const [mesh] = mergeModel(scene, "m", frame, [box]);

    // Every triangle's winding normal (right-handed, as the scene is) agrees with its vertex normals.
    const p = mesh.getVerticesData(VertexBuffer.PositionKind)!;
    const n = mesh.getVerticesData(VertexBuffer.NormalKind)!;
    const idx = mesh.getIndices()!;
    const unmirrored = CreateBox("Ref", { size: 1 }, scene);
    const rp = unmirrored.getVerticesData(VertexBuffer.PositionKind)!;
    const rn = unmirrored.getVerticesData(VertexBuffer.NormalKind)!;
    const ri = unmirrored.getIndices()!;
    const sign = (pos: ArrayLike<number>, nor: ArrayLike<number>, ind: ArrayLike<number>, t: number) => {
      const [a, b, c] = [ind[t], ind[t + 1], ind[t + 2]];
      const e1 = [pos[b * 3] - pos[a * 3], pos[b * 3 + 1] - pos[a * 3 + 1], pos[b * 3 + 2] - pos[a * 3 + 2]];
      const e2 = [pos[c * 3] - pos[a * 3], pos[c * 3 + 1] - pos[a * 3 + 1], pos[c * 3 + 2] - pos[a * 3 + 2]];
      const w = [e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]];
      return Math.sign(w[0] * nor[a * 3] + w[1] * nor[a * 3 + 1] + w[2] * nor[a * 3 + 2]);
    };
    const reference = sign(rp, rn, ri, 0); // the builder's own convention for an outward face
    for (let t = 0; t < idx.length; t += 3) expect(sign(p, n, idx, t)).toBe(reference);
    // And the mirror really is baked in: the box sits at z = −3 in the frame.
    const z = Array.from({ length: p.length / 3 }, (_, k) => p[k * 3 + 2]);
    expect(Math.max(...z)).toBeCloseTo(-2.5, 5);
  });

  it("splits a big merged mesh into submeshes", () => {
    const { scene, frame } = setup();
    const material = new StandardMaterial("Deck", scene);
    const source = CreateBox("Floor", { size: 1 }, scene);
    source.material = material;
    source.parent = frame;
    const boxes = [source];
    const count = Math.ceil((2 * TRIANGLES_PER_CHUNK) / 12) + 1; // over two submeshes' worth of 12-triangle boxes
    for (let k = 1; k < count; k++) {
      const instance = source.createInstance(`Floor.${k}`);
      instance.parent = frame;
      instance.position.set(k, 0, 0);
      boxes.push(instance as never);
    }
    const [mesh] = mergeModel(scene, "m", frame, boxes);
    expect(mesh.getTotalIndices() / 3).toBe(count * 12);
    expect(mesh.subMeshes.length).toBe(3);
  });
});

describe("box UVs", () => {
  it("measures a face along the piece's two in-plane axes, in metres", () => {
    const axes = [new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1)];
    expect(boxUv({ x: 2, y: 3, z: 5 }, axes, [0, 1, 0])).toEqual([5, 2]); // top face: z, x
    expect(boxUv({ x: 2, y: 3, z: 5 }, axes, [-1, 0, 0])).toEqual([3, 5]); // side face: y, z
  });

  it("gives a merged, stretched box texture coordinates that span its size in metres", () => {
    const { scene, frame } = setup();
    const box = CreateBox("Plate", { size: 1 }, scene);
    box.material = new StandardMaterial("Deck", scene);
    box.parent = frame;
    box.scaling.set(4, 0.1, 2);
    const [mesh] = mergeModel(scene, "m", frame, [box]);
    const uv = mesh.getVerticesData(VertexBuffer.UVKind)!;
    const normals = mesh.getVerticesData(VertexBuffer.NormalKind)!;
    const top: number[][] = [];
    for (let i = 0; i < normals.length / 3; i++) if (normals[3 * i + 1] > 0.9) top.push([uv[2 * i], uv[2 * i + 1]]);
    const span = (k: number) => Math.max(...top.map((t) => t[k])) - Math.min(...top.map((t) => t[k]));
    expect(top).toHaveLength(4);
    const spans = [span(0), span(1)].sort((a, b) => a - b);
    expect(spans[0]).toBeCloseTo(2, 5);
    expect(spans[1]).toBeCloseTo(4, 5);
  });
});
