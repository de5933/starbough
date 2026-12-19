import { describe, expect, it } from "vitest";
import type { Vec3 } from "../math/vec";
import {
  AVATAR_CLIPS,
  blendWeights,
  chooseClip,
  CLIMB_SPEED,
  CROSS_FADE,
  CROUCH_WALK_SPEED,
  HEAD_PITCH_LIMIT,
  HEAD_YAW_LIMIT,
  headTurn,
  onlyClip,
  WALK_SPEED,
} from "./avatarAnimation";

const up: Vec3 = [0, 1, 0];

describe("chooseClip", () => {
  it("walks at the speed along the floor, ignoring motion along up", () => {
    expect(chooseClip({ mode: "walking", grounded: true, velocity: [3, 5, 4], up })).toEqual({ clip: "Walk", rate: 5 / WALK_SPEED });
    expect(chooseClip({ mode: "walking", grounded: true, velocity: [0.1, 2, 0], up })).toEqual({ clip: "Idle", rate: 1 });
  });

  it("crouches still or crouch-walks", () => {
    expect(chooseClip({ mode: "walking", grounded: true, crouching: true, velocity: [0, 0, 0], up }).clip).toBe("Crouch");
    expect(chooseClip({ mode: "walking", grounded: true, crouching: true, velocity: [1.8, 0, 0], up })).toEqual({
      clip: "CrouchWalk",
      rate: 1.8 / CROUCH_WALK_SPEED,
    });
  });

  it("stands in the air under gravity, floats weightless, sits seated", () => {
    expect(chooseClip({ mode: "walking", grounded: false, velocity: [3, 0, 0], up }).clip).toBe("Idle");
    expect(chooseClip({ mode: "floating", velocity: [3, 0, 0], up }).clip).toBe("Float");
    expect(chooseClip({ mode: "seated", crouching: true, velocity: [0, 0, 0], up }).clip).toBe("Sit");
  });

  it("climbs at the speed along the ladder either way, and holds still on it", () => {
    expect(chooseClip({ mode: "climbing", velocity: [0, 1.4, 0], up })).toEqual({ clip: "Climb", rate: 1.4 / CLIMB_SPEED });
    expect(chooseClip({ mode: "climbing", velocity: [0, -1.4, 0], up }).rate).toBeCloseTo(1.4 / CLIMB_SPEED, 12);
    expect(chooseClip({ mode: "climbing", velocity: [0, 0, 0], up })).toEqual({ clip: "Climb", rate: 0 });
  });
});

describe("blendWeights", () => {
  const sum = (w: Record<string, number>) => Object.values(w).reduce((a, b) => a + b, 0);

  it("cross-fades linearly over CROSS_FADE, always summing to 1", () => {
    let w = onlyClip("Idle");
    w = blendWeights(w, "Walk", CROSS_FADE / 4);
    expect(w.Walk).toBeCloseTo(0.25, 12);
    expect(w.Idle).toBeCloseTo(0.75, 12);
    expect(sum(w)).toBeCloseTo(1, 12);
    w = blendWeights(w, "Walk", CROSS_FADE);
    expect(w).toEqual(onlyClip("Walk"));
  });

  it("carries an interrupted fade on smoothly to the new target", () => {
    let w = blendWeights(onlyClip("Idle"), "Walk", CROSS_FADE / 2);
    w = blendWeights(w, "Sit", CROSS_FADE / 4);
    expect(w.Sit).toBeGreaterThan(0);
    expect(w.Walk).toBeLessThan(0.5);
    expect(sum(w)).toBeCloseTo(1, 12);
    for (const c of AVATAR_CLIPS) expect(w[c]).toBeGreaterThanOrEqual(0);
  });

  it("snaps with no fade, and stays put with no time", () => {
    expect(blendWeights(onlyClip("Idle"), "Float", 0.01, 0)).toEqual(onlyClip("Float"));
    expect(blendWeights(onlyClip("Idle"), "Float", 0)).toEqual(onlyClip("Idle"));
  });
});

describe("headTurn", () => {
  const facing: Vec3 = [0, 0, -1];

  it("is straight ahead looking along the facing", () => {
    const { yaw, pitch } = headTurn(facing, facing, up);
    expect(yaw).toBeCloseTo(0, 12);
    expect(pitch).toBeCloseTo(0, 12);
  });

  it("turns left positive, right negative, and tips up positive", () => {
    expect(headTurn(facing, [-Math.SQRT1_2, 0, -Math.SQRT1_2], up).yaw).toBeCloseTo(Math.PI / 4, 12); // left is −X
    expect(headTurn(facing, [Math.SQRT1_2, 0, -Math.SQRT1_2], up).yaw).toBeCloseTo(-Math.PI / 4, 12);
    expect(headTurn(facing, [0, 0.5, -Math.sqrt(0.75)], up).pitch).toBeCloseTo(Math.PI / 6, 12);
  });

  it("stops where a neck would, and does not spin looking straight up", () => {
    expect(headTurn(facing, [0, 0, 1], up).yaw).toBe(HEAD_YAW_LIMIT);
    expect(headTurn(facing, [0, -1, 0], up)).toEqual({ yaw: 0, pitch: -HEAD_PITCH_LIMIT });
  });
});
