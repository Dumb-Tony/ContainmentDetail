/**
 * Authoritative world simulation.
 *
 * Deliberately free of any transport concern — no sockets, no JSON, no timers.
 * The server owns anomaly state, inventory transfers and containment conditions
 * (GDD 20.3), and keeping that logic in a plain class is what makes the
 * deterministic simulation tests in GDD 21.4 possible at all.
 *
 * Milestone 0 scope: players move, and a crate can be picked up and put down.
 * That is the whole exit criterion — "one client can connect to a server and
 * manipulate a replicated object" — and the shape here is meant to grow into
 * the entity/service split in GDD 20.5 rather than be thrown away.
 */

import { CARRY_OFFSET, INTERACT_RANGE } from "../shared/config";
import { applyMoveIntent, forwardFromYaw } from "../shared/movement";
import type {
  CrateState,
  EntityId,
  PlayerState,
  Vec3,
  WorldSnapshot,
} from "../shared/types";

export interface InputCommand {
  seq: number;
  moveX: number;
  moveZ: number;
  yaw: number;
}

export interface InteractResult {
  ok: boolean;
  reason: string;
}

/** Crates are seeded at fixed positions so two clients always agree on setup. */
const INITIAL_CRATE_POSITIONS: readonly Vec3[] = [
  { x: 3, y: 0, z: 2 },
  { x: -4, y: 0, z: -3 },
  { x: 0, y: 0, z: 6 },
];

/**
 * Roughly a third of a second of banked movement at 30 Hz. Deep enough to ride
 * out ordinary jitter, shallow enough that a client cannot save up a burst.
 */
const MAX_QUEUED_INPUTS = 10;

function distanceXZ(a: Vec3, b: Vec3): number {
  const dx = a.x - b.x;
  const dz = a.z - b.z;
  return Math.sqrt(dx * dx + dz * dz);
}

export class World {
  private readonly players = new Map<EntityId, PlayerState>();
  private readonly crates = new Map<EntityId, CrateState>();

  /**
   * Queued inputs per player, consumed one per tick.
   *
   * A queue rather than a "latest wins" slot because the client predicts each
   * input as exactly one tick of movement. If the server dropped an input that
   * arrived in the same gap as another, the client's replay would include
   * movement the server never applied, and every burst would end in a
   * correction.
   *
   * Consuming — rather than repeating — the input also means a client that
   * stops sending stops moving. The alternative fails badly: a backgrounded
   * tab has its timers throttled, and a repeating input would send that player
   * sliding across the map unattended.
   */
  private readonly inputQueue = new Map<EntityId, InputCommand[]>();
  private readonly ackSeq = new Map<EntityId, number>();

  private currentTick = 0;

  constructor() {
    INITIAL_CRATE_POSITIONS.forEach((position, index) => {
      const id = `crate-${index + 1}`;
      this.crates.set(id, {
        id,
        pos: { ...position },
        heldBy: null,
      });
    });
  }

  get tick(): number {
    return this.currentTick;
  }

  get playerCount(): number {
    return this.players.size;
  }

  addPlayer(id: EntityId, name: string): PlayerState {
    const player: PlayerState = {
      id,
      name,
      pos: { x: 0, y: 0, z: 0 },
      yaw: 0,
      carrying: null,
    };
    this.players.set(id, player);
    this.ackSeq.set(id, 0);
    this.inputQueue.set(id, []);
    return player;
  }

  /**
   * Renames without disturbing position or carry state.
   *
   * Separate from addPlayer on purpose: reusing addPlayer here would reset
   * `carrying` to null while the crate kept `heldBy` pointing at this player,
   * stranding the crate permanently.
   */
  renamePlayer(id: EntityId, name: string): boolean {
    const player = this.players.get(id);
    if (!player) return false;
    player.name = name;
    return true;
  }

  /** Drops anything the player was carrying rather than deleting it with them. */
  removePlayer(id: EntityId): void {
    const player = this.players.get(id);
    if (player?.carrying != null) {
      const crate = this.crates.get(player.carrying);
      if (crate) {
        crate.heldBy = null;
        crate.pos.y = 0;
      }
    }
    this.players.delete(id);
    this.inputQueue.delete(id);
    this.ackSeq.delete(id);
  }

  hasPlayer(id: EntityId): boolean {
    return this.players.has(id);
  }

  setInput(id: EntityId, command: InputCommand): void {
    if (!this.players.has(id)) return;

    const queue = this.inputQueue.get(id);
    if (!queue) return;

    // Out-of-order or replayed input is discarded. Without this a client could
    // resend an old seq and drag its own acknowledgement backwards.
    const newest = queue.at(-1);
    const lastSeq = newest ? newest.seq : (this.ackSeq.get(id) ?? 0);
    if (command.seq <= lastSeq) return;

    queue.push(command);

    // A client cannot bank movement by going quiet and then flooding. Oldest
    // inputs are dropped, so the excess is discarded rather than replayed.
    while (queue.length > MAX_QUEUED_INPUTS) queue.shift();
  }

  /**
   * Toggles carry state for the nearest eligible crate.
   *
   * Range is checked here, against the server's position for the player, never
   * against a position the client supplied (GDD 20.9: validate distance, item
   * ownership, and state prerequisites).
   */
  interact(id: EntityId): InteractResult {
    const player = this.players.get(id);
    if (!player) return { ok: false, reason: "unknown player" };

    if (player.carrying != null) {
      const held = this.crates.get(player.carrying);
      player.carrying = null;
      if (!held) return { ok: false, reason: "carried crate no longer exists" };
      held.heldBy = null;
      held.pos.y = 0;
      return { ok: true, reason: "released" };
    }

    let nearest: CrateState | null = null;
    let nearestDistance = Number.POSITIVE_INFINITY;

    for (const crate of this.crates.values()) {
      if (crate.heldBy !== null) continue;
      const distance = distanceXZ(player.pos, crate.pos);
      if (distance < nearestDistance) {
        nearestDistance = distance;
        nearest = crate;
      }
    }

    if (!nearest) return { ok: false, reason: "no free crate" };
    if (nearestDistance > INTERACT_RANGE) {
      return { ok: false, reason: "out of range" };
    }

    nearest.heldBy = id;
    player.carrying = nearest.id;
    return { ok: true, reason: "grabbed" };
  }

  /** Advances the simulation by one fixed step. */
  step(deltaSeconds: number): void {
    this.currentTick += 1;

    for (const [id, player] of this.players) {
      const queue = this.inputQueue.get(id);
      const input = queue?.shift();
      if (input) {
        this.applyMovement(player, input, deltaSeconds);
        this.ackSeq.set(id, input.seq);
      }
    }

    // Carried crates follow their carrier. Done after all movement so a crate
    // never lags a tick behind the player holding it.
    for (const crate of this.crates.values()) {
      if (crate.heldBy === null) continue;
      const carrier = this.players.get(crate.heldBy);
      if (!carrier) {
        // Carrier vanished without a clean removal; drop the crate in place.
        crate.heldBy = null;
        crate.pos.y = 0;
        continue;
      }
      const forward = forwardFromYaw(carrier.yaw);
      crate.pos.x = carrier.pos.x + forward.x * CARRY_OFFSET;
      crate.pos.z = carrier.pos.z + forward.z * CARRY_OFFSET;
      crate.pos.y = 0.6;
    }
  }

  /**
   * Applies one movement intent using the shared math, so the client's
   * prediction of this step produces an identical result.
   */
  private applyMovement(
    player: PlayerState,
    input: InputCommand,
    deltaSeconds: number,
  ): void {
    player.yaw = input.yaw;
    player.pos = applyMoveIntent(
      player.pos,
      input.moveX,
      input.moveZ,
      deltaSeconds,
    );
  }

  ackFor(id: EntityId): number {
    return this.ackSeq.get(id) ?? 0;
  }

  /**
   * Full world state. Milestone 0 has no delta encoding and no interest
   * management; both are listed in GDD 20.4 as things that arrive when maps
   * grow, and neither can be tuned before there is something to measure.
   */
  snapshot(serverTimeMs: number): WorldSnapshot {
    return {
      tick: this.currentTick,
      serverTimeMs,
      players: [...this.players.values()].map((player) => ({
        id: player.id,
        name: player.name,
        pos: { ...player.pos },
        yaw: player.yaw,
        carrying: player.carrying,
      })),
      crates: [...this.crates.values()].map((crate) => ({
        id: crate.id,
        pos: { ...crate.pos },
        heldBy: crate.heldBy,
      })),
    };
  }
}
