// Which of the avatar's clips (content/models/avatar.glb) a player's state plays, how fast, how clips cross-fade, and
// how far the head turns to where the player looks. Pure functions; AvatarView (avatars.ts) applies them.

import { cross, dot, length, scale, sub, type Vec3 } from "../math/vec";
import type { CharacterMode } from "../net/protocol";

/** The avatar's animation clips, by the names in avatar.glb (server/tools/Starbough.ContentTool AvatarLayout). */
export const AVATAR_CLIPS = ["Idle", "Walk", "Crouch", "CrouchWalk", "Climb", "Sit", "Float"] as const;
export type AvatarClip = (typeof AVATAR_CLIPS)[number];

/** Speed (m/s) at which each moving clip plays at rate 1: the ground its feet cover in one cycle per second. */
export const WALK_SPEED = 2;
export const CROUCH_WALK_SPEED = 1;
export const CLIMB_SPEED = 0.7;

/** Below these speeds (m/s) a walking or climbing player is standing still. */
export const WALK_THRESHOLD = 0.3;
export const CLIMB_THRESHOLD = 0.05;

/** Seconds a cross-fade from one clip to another takes. */
export const CROSS_FADE = 0.2;

export interface AvatarMotion {
  mode?: CharacterMode;
  crouching?: boolean;
  grounded?: boolean;
  /** Velocity in the player's frame. */
  velocity: Vec3;
  /** The player's up (unit). */
  up: Vec3;
}

/**
 * The clip a player's state plays and its playback rate: seated, Sit; on a ladder, Climb at the climbing speed (held
 * still when not climbing); weightless, Float; walking on the ground, Walk or CrouchWalk at the speed along the floor,
 * or Idle or Crouch when still. In the air under gravity (a jump, a fall) they stand as in Idle.
 */
export function chooseClip(m: AvatarMotion): { clip: AvatarClip; rate: number } {
  switch (m.mode) {
    case "seated":
      return { clip: "Sit", rate: 1 };
    case "climbing": {
      const along = Math.abs(dot(m.velocity, m.up));
      return { clip: "Climb", rate: along > CLIMB_THRESHOLD ? along / CLIMB_SPEED : 0 };
    }
    case "floating":
      return { clip: "Float", rate: 1 };
  }
  const level = length(sub(m.velocity, scale(m.up, dot(m.velocity, m.up))));
  const moving = m.grounded !== false && level > WALK_THRESHOLD;
  if (m.crouching) return moving ? { clip: "CrouchWalk", rate: level / CROUCH_WALK_SPEED } : { clip: "Crouch", rate: 1 };
  return moving ? { clip: "Walk", rate: level / WALK_SPEED } : { clip: "Idle", rate: 1 };
}

export type ClipWeights = Record<AvatarClip, number>;

/** All weight on `clip`. */
export function onlyClip(clip: AvatarClip): ClipWeights {
  return Object.fromEntries(AVATAR_CLIPS.map((c) => [c, c === clip ? 1 : 0])) as ClipWeights;
}

/**
 * The clip weights `dt` seconds on, fading toward `target`: its weight rises and every other falls by dt / `fade`,
 * then they are scaled to sum to 1, so a cross-fade is linear and an interrupted one carries on smoothly.
 */
export function blendWeights(weights: ClipWeights, target: AvatarClip, dt: number, fade = CROSS_FADE): ClipWeights {
  const step = fade > 0 ? Math.max(0, dt) / fade : Infinity;
  const next = Object.fromEntries(
    AVATAR_CLIPS.map((c) => [c, c === target ? Math.min(1, weights[c] + step) : Math.max(0, weights[c] - step)]),
  ) as ClipWeights;
  const total = AVATAR_CLIPS.reduce((sum, c) => sum + next[c], 0);
  if (!(total > 0)) return onlyClip(target);
  for (const c of AVATAR_CLIPS) next[c] /= total;
  return next;
}

/** Furthest the head turns from the body's heading (rad), and tips up or down. */
export const HEAD_YAW_LIMIT = 1.2;
export const HEAD_PITCH_LIMIT = 1.0;

/**
 * How the head turns to look along `look` from a body facing `facing` (both unit, perpendicular `up` for facing):
 * `yaw` about up, positive to the left (the avatar faces its local −Z, so left is −X: a positive turn about +Y);
 * `pitch` above the horizontal, positive up. Both clamped to what a neck allows.
 */
export function headTurn(facing: Vec3, look: Vec3, up: Vec3): { yaw: number; pitch: number } {
  const clamp = (v: number, limit: number) => Math.max(-limit, Math.min(limit, v));
  const pitch = Math.asin(Math.max(-1, Math.min(1, dot(look, up))));
  const level = sub(look, scale(up, dot(look, up)));
  const yaw = length(level) < 1e-6 ? 0 : Math.atan2(dot(cross(facing, level), up), dot(facing, level));
  return { yaw: clamp(yaw, HEAD_YAW_LIMIT), pitch: clamp(pitch, HEAD_PITCH_LIMIT) };
}
