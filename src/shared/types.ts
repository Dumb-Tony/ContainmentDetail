/**
 * Core domain types.
 *
 * Positions are 3D from the start even though the Milestone 0 debug renderer
 * draws a top-down XZ plane. The target game is first-person (GDD 20.1), and
 * widening the wire format later would mean touching every message; carrying an
 * unused Y now costs one number per entity.
 */

export type EntityId = string;

export interface Vec3 {
  x: number;
  /** Up. Unused while movement is planar, kept so the format survives 3D. */
  y: number;
  z: number;
}

export interface PlayerState {
  id: EntityId;
  name: string;
  pos: Vec3;
  /** Radians. Facing direction, used to place a carried crate. */
  yaw: number;
  /** Crate this player is carrying, or null. */
  carrying: EntityId | null;
}

export interface CrateState {
  id: EntityId;
  pos: Vec3;
  /** Player carrying this crate, or null if it is resting in the world. */
  heldBy: EntityId | null;
}

/**
 * The full replicated world. Milestone 0 sends complete state every snapshot —
 * there is no delta encoding and no interest management yet. GDD 20.2 is
 * explicit that this is the right order: "Debug first; optimize measured
 * bottlenecks."
 */
export interface WorldSnapshot {
  tick: number;
  serverTimeMs: number;
  players: PlayerState[];
  crates: CrateState[];
}
