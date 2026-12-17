import { describe, expect, it } from "vitest";
import { rotate, type Quat, type Vec3 } from "../math/vec";
import type { FrameInfo } from "../net/protocol";
import { relativePose, rootPoses, rotationBetween } from "./frames";

const tree: FrameInfo[] = [
  { id: "system", parent: null, angularVelocity: [0, 0, 0], model: null },
  { id: "station", parent: "system", angularVelocity: [0, 0, 0], model: null },
  { id: "ring", parent: "station", angularVelocity: [0, 0, 0.3], model: "models/ring.glb" },
  { id: "ship", parent: "station", angularVelocity: [0, 0, 0], model: "models/ship.glb" },
];

const about = (axis: Vec3, angle: number): Quat => {
  const s = Math.sin(angle / 2);
  return [axis[0] * s, axis[1] * s, axis[2] * s, Math.cos(angle / 2)];
};
const close = (a: readonly number[], b: readonly number[]) => a.forEach((x, i) => expect(x).toBeCloseTo(b[i], 9));

// The ring has turned a quarter turn; the docked ship sits 12.6 m up the axis with its +Y along +Z.
const poses = rootPoses(tree, [
  { id: "station", position: [5, 0, 0], orientation: [0, 0, 0, 1] },
  { id: "ring", position: [0, 0, 0], orientation: about([0, 0, 1], Math.PI / 2) },
  { id: "ship", position: [0, 0, 12.6], orientation: about([1, 0, 0], Math.PI / 2) },
]);

describe("frame poses", () => {
  it("compose parent-relative poses up to the root", () => {
    close(poses.get("ship")!.position, [5, 0, 12.6]);
    close(rotate(poses.get("ring")!.orientation, [1, 0, 0]), [0, 1, 0]);
    close(poses.get("system")!.position, [0, 0, 0]);
  });

  it("place one frame in another's coordinates", () => {
    const shipInRing = relativePose(poses.get("ship")!, poses.get("ring")!);
    close(shipInRing.position, [0, 0, 12.6]); // on the axis, so the ring's turn does not move it
    close(rotate(shipInRing.orientation, [0, 1, 0]), [0, 0, 1]);
    close(rotate(shipInRing.orientation, [0, 0, 1]), [-1, 0, 0]); // ship +Z: station −Y, which the turned ring sees as −X
  });

  it("turn vectors between frames' axes", () => {
    const r = rotationBetween(poses.get("ring")!, poses.get("ship")!);
    close(rotate(r, [0, 0, 1]), [0, 1, 0]); // the spin axis is the ship's fore axis
  });
});
