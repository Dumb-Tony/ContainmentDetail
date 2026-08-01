/**
 * Constants shared by client and server.
 *
 * These live in one place because the client predicts movement locally and the
 * server re-simulates it authoritatively (GDD 20.4). If the two disagree about
 * speed or bounds, every step produces a correction and prediction is useless.
 */

/** Fixed server simulation tick (GDD 20.4). */
export const TICK_HZ = 30;
export const TICK_MS = 1000 / TICK_HZ;

/** Snapshots are sent every N ticks, so 30 Hz sim / 15 Hz network. */
export const SNAPSHOT_EVERY_N_TICKS = 2;
export const SNAPSHOT_HZ = TICK_HZ / SNAPSHOT_EVERY_N_TICKS;

export const GAME_SERVER_PORT = 8787;

/** Square arena, metres from centre to edge. */
export const WORLD_HALF_EXTENT = 12;

export const PLAYER_SPEED = 4.2;
export const PLAYER_RADIUS = 0.35;

/** How close a player must be to grab a crate. Validated server-side. */
export const INTERACT_RANGE = 1.8;

/** How far in front of the carrier a held crate sits. */
export const CARRY_OFFSET = 0.9;

/**
 * Rate limiting (GDD 20.9). Generous enough that a fast client is never
 * punished for sending one input per rendered frame at high refresh rates,
 * tight enough that a flood is cut off.
 */
export const MAX_INPUTS_PER_SECOND = 240;
export const MAX_MESSAGE_BYTES = 4096;

/** A connection that sends nothing for this long is dropped. */
export const CLIENT_TIMEOUT_MS = 15_000;

/** How often the client measures round-trip time. */
export const PING_INTERVAL_MS = 2_000;
