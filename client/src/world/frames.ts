import { add, conjugate, IDENTITY, quatMul, rotate, sub, type Quat, type Vec3 } from "../math/vec";
import type { FrameInfo, FramePose } from "../net/protocol";

/** Where a frame is: its origin and the rotation from its axes into the reference's axes. */
export interface Pose {
  position: Vec3;
  orientation: Quat;
}

export const ORIGIN: Pose = { position: [0, 0, 0], orientation: IDENTITY };

/**
 * Composes parent-relative frame poses (from a snapshot) into poses relative to the root.
 * Frames with no pose in the snapshot sit at their parent's origin.
 */
export function rootPoses(tree: readonly FrameInfo[], poses: readonly FramePose[]): Map<string, Pose> {
  const local = new Map(poses.map((p) => [p.id, p]));
  const byId = new Map(tree.map((f) => [f.id, f]));
  const out = new Map<string, Pose>();
  const resolve = (id: string, depth = 0): Pose => {
    const known = out.get(id);
    if (known) return known;
    const info = byId.get(id);
    const parent = info?.parent && depth < 64 ? resolve(info.parent, depth + 1) : ORIGIN;
    const own = local.get(id);
    const pose: Pose = own
      ? { position: add(parent.position, rotate(parent.orientation, own.position)), orientation: quatMul(parent.orientation, own.orientation) }
      : parent;
    out.set(id, pose);
    return pose;
  };
  for (const f of tree) resolve(f.id);
  return out;
}

/** The pose of `frame` expressed in `reference`'s coordinates (both given relative to the same root). */
export function relativePose(frame: Pose, reference: Pose): Pose {
  const inverse = conjugate(reference.orientation);
  return {
    position: rotate(inverse, sub(frame.position, reference.position)),
    orientation: quatMul(inverse, frame.orientation),
  };
}

/** Rotation that turns vectors in `from`'s axes into `to`'s axes. */
export function rotationBetween(from: Pose, to: Pose): Quat {
  return quatMul(conjugate(to.orientation), from.orientation);
}
