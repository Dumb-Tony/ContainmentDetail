/**
 * Movement math, shared by the server simulation and client prediction.
 *
 * This module exists because GDD 20.4 asks for local prediction with correction
 * smoothing, and prediction only works if both ends compute the same result
 * from the same input. Two copies of this arithmetic would drift apart the
 * first time either was tuned, and the symptom — constant small corrections —
 * looks like a network problem rather than a code duplication problem.
 */

import { PLAYER_RADIUS, PLAYER_SPEED, WORLD_HALF_EXTENT } from "./config";
import type { Vec3 } from "./types";

/** Players are held one radius clear of the arena wall. */
export const PLAYER_LIMIT = WORLD_HALF_EXTENT - PLAYER_RADIUS;

export function clamp(value: number, min: number, max: number): number {
  return value < min ? min : value > max ? max : value;
}

/**
 * Applies one movement intent and returns the resulting position.
 *
 * The intent is normalised before scaling, so a diagonal cannot outrun an axis
 * and a client sending (1, 1) gains nothing over one sending a unit vector.
 */
export function applyMoveIntent(
  pos: Vec3,
  moveX: number,
  moveZ: number,
  deltaSeconds: number,
): Vec3 {
  const magnitude = Math.hypot(moveX, moveZ);
  if (magnitude <= 0) return { x: pos.x, y: pos.y, z: pos.z };

  const scale =
    (magnitude > 1 ? 1 / magnitude : 1) * PLAYER_SPEED * deltaSeconds;

  return {
    x: clamp(pos.x + moveX * scale, -PLAYER_LIMIT, PLAYER_LIMIT),
    y: pos.y,
    z: clamp(pos.z + moveZ * scale, -PLAYER_LIMIT, PLAYER_LIMIT),
  };
}

/** Facing direction for a yaw. World forward at yaw 0 is +Z. */
export function forwardFromYaw(yaw: number): { x: number; z: number } {
  return { x: Math.sin(yaw), z: Math.cos(yaw) };
}
