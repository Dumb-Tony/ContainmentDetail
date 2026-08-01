/**
 * Deterministic simulation tests (GDD 21.4).
 *
 * World has no sockets, no timers and no JSON, which is what makes these
 * possible at all. Uses the Node built-in test runner so this costs no
 * dependency.
 *
 * NOTE: like everything else in this commit, these have never been executed.
 */

import assert from "node:assert/strict";
import { describe, it } from "node:test";

import {
  CARRY_OFFSET,
  INTERACT_RANGE,
  PLAYER_RADIUS,
  PLAYER_SPEED,
  TICK_MS,
  WORLD_HALF_EXTENT,
} from "../shared/config";
import { World } from "./world";

const DT = TICK_MS / 1000;
const PLAYER = "player-1";

/**
 * Ticks needed to walk from the origin onto crate-1 at (3, 0, 2).
 *
 * Distance is sqrt(13) ≈ 3.606 m and a tick covers PLAYER_SPEED * DT = 0.14 m,
 * so 25.75 ticks lands exactly on it. 26 overshoots by 3 cm, comfortably inside
 * INTERACT_RANGE. Overshooting matters: 40 ticks would sail 2.0 m past and put
 * the crate back out of reach.
 */
const TICKS_TO_CRATE_1 = 26;

/** Feeds one input per tick, which is what the real client does. */
function advance(
  world: World,
  ticks: number,
  intent: { moveX: number; moveZ: number; yaw?: number },
  startSeq = 1,
): number {
  let seq = startSeq;
  for (let i = 0; i < ticks; i += 1) {
    world.setInput(PLAYER, {
      seq,
      moveX: intent.moveX,
      moveZ: intent.moveZ,
      yaw: intent.yaw ?? 0,
    });
    world.step(DT);
    seq += 1;
  }
  return seq;
}

function positionOf(world: World, id: string) {
  const player = world.snapshot(0).players.find((p) => p.id === id);
  assert.ok(player, `player ${id} missing from snapshot`);
  return player.pos;
}

function crateById(world: World, id: string) {
  const crate = world.snapshot(0).crates.find((c) => c.id === id);
  assert.ok(crate, `crate ${id} missing from snapshot`);
  return crate;
}

describe("World: movement", () => {
  it("spawns a player at the origin", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");
    const pos = positionOf(world, PLAYER);
    assert.equal(pos.x, 0);
    assert.equal(pos.z, 0);
  });

  it("moves at the configured speed", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");
    advance(world, 10, { moveX: 0, moveZ: 1 });

    const expected = PLAYER_SPEED * DT * 10;
    const pos = positionOf(world, PLAYER);
    assert.ok(
      Math.abs(pos.z - expected) < 1e-9,
      `expected z≈${expected}, got ${pos.z}`,
    );
    assert.equal(pos.x, 0);
  });

  it("does not let a diagonal outrun an axis", () => {
    const straight = new World();
    straight.addPlayer(PLAYER, "op");
    advance(straight, 20, { moveX: 0, moveZ: 1 });

    const diagonal = new World();
    diagonal.addPlayer(PLAYER, "op");
    advance(diagonal, 20, { moveX: 1, moveZ: 1 });

    const straightDistance = Math.hypot(
      positionOf(straight, PLAYER).x,
      positionOf(straight, PLAYER).z,
    );
    const diagonalDistance = Math.hypot(
      positionOf(diagonal, PLAYER).x,
      positionOf(diagonal, PLAYER).z,
    );

    assert.ok(
      Math.abs(straightDistance - diagonalDistance) < 1e-9,
      `diagonal travelled ${diagonalDistance}, straight ${straightDistance}`,
    );
  });

  it("clamps to the arena, held one radius clear of the wall", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");
    advance(world, 500, { moveX: 0, moveZ: 1 });

    const pos = positionOf(world, PLAYER);
    assert.equal(pos.z, WORLD_HALF_EXTENT - PLAYER_RADIUS);
  });

  it("consumes each input once rather than repeating it", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");

    world.setInput(PLAYER, { seq: 1, moveX: 0, moveZ: 1, yaw: 0 });
    world.step(DT);
    const afterFirst = positionOf(world, PLAYER).z;

    // No new input. A repeating implementation would keep moving.
    world.step(DT);
    world.step(DT);

    assert.equal(positionOf(world, PLAYER).z, afterFirst);
  });

  it("ignores replayed and out-of-order input", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");

    world.setInput(PLAYER, { seq: 5, moveX: 0, moveZ: 1, yaw: 0 });
    world.step(DT);
    const afterFive = positionOf(world, PLAYER).z;

    world.setInput(PLAYER, { seq: 3, moveX: 0, moveZ: 1, yaw: 0 });
    world.setInput(PLAYER, { seq: 5, moveX: 0, moveZ: 1, yaw: 0 });
    world.step(DT);

    assert.equal(positionOf(world, PLAYER).z, afterFive);
    assert.equal(world.ackFor(PLAYER), 5);
  });

  it("caps the input queue so movement cannot be banked", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");

    // Flood far beyond the cap without stepping.
    for (let seq = 1; seq <= 100; seq += 1) {
      world.setInput(PLAYER, { seq, moveX: 0, moveZ: 1, yaw: 0 });
    }

    // Drain generously; only the capped amount should have survived.
    for (let i = 0; i < 100; i += 1) world.step(DT);

    const travelled = positionOf(world, PLAYER).z;
    const cappedMax = PLAYER_SPEED * DT * 20;
    assert.ok(
      travelled < cappedMax,
      `travelled ${travelled}, which suggests the queue cap did not apply`,
    );
  });
});

describe("World: crate handling", () => {
  it("refuses a grab that is out of range", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");

    // Spawn is at the origin; the nearest crate is at (3, 0, 2).
    const result = world.interact(PLAYER);
    assert.equal(result.ok, false);
    assert.equal(result.reason, "out of range");
  });

  it("grabs a crate once within range", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");

    // Walk toward crate-1 at (3, 0, 2).
    const yaw = Math.atan2(3, 2);
    advance(world, TICKS_TO_CRATE_1, {
      moveX: Math.sin(yaw),
      moveZ: Math.cos(yaw),
      yaw,
    });

    const distance = Math.hypot(
      positionOf(world, PLAYER).x - 3,
      positionOf(world, PLAYER).z - 2,
    );
    assert.ok(
      distance <= INTERACT_RANGE,
      `walked to ${distance}m from the crate, needed <= ${INTERACT_RANGE}`,
    );

    const result = world.interact(PLAYER);
    assert.equal(result.ok, true);
    assert.equal(crateById(world, "crate-1").heldBy, PLAYER);
  });

  it("makes a held crate follow the carrier", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");

    const yaw = Math.atan2(3, 2);
    const seq = advance(world, TICKS_TO_CRATE_1, {
      moveX: Math.sin(yaw),
      moveZ: Math.cos(yaw),
      yaw,
    });
    assert.equal(world.interact(PLAYER).ok, true);

    advance(world, 10, { moveX: 0, moveZ: -1, yaw: Math.PI }, seq);

    const player = positionOf(world, PLAYER);
    const crate = crateById(world, "crate-1");
    const offset = Math.hypot(crate.pos.x - player.x, crate.pos.z - player.z);

    assert.ok(
      Math.abs(offset - CARRY_OFFSET) < 1e-9,
      `crate sat ${offset}m from the carrier, expected ${CARRY_OFFSET}`,
    );
  });

  it("releases a carried crate and leaves it behind", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");

    const yaw = Math.atan2(3, 2);
    advance(world, TICKS_TO_CRATE_1, {
      moveX: Math.sin(yaw),
      moveZ: Math.cos(yaw),
      yaw,
    });
    assert.equal(world.interact(PLAYER).ok, true);

    const released = world.interact(PLAYER);
    assert.equal(released.ok, true);
    assert.equal(released.reason, "released");
    assert.equal(crateById(world, "crate-1").heldBy, null);
    assert.equal(crateById(world, "crate-1").pos.y, 0);
  });

  it("drops a carried crate when the carrier disconnects", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");

    const yaw = Math.atan2(3, 2);
    advance(world, TICKS_TO_CRATE_1, {
      moveX: Math.sin(yaw),
      moveZ: Math.cos(yaw),
      yaw,
    });
    assert.equal(world.interact(PLAYER).ok, true);

    world.removePlayer(PLAYER);
    assert.equal(crateById(world, "crate-1").heldBy, null);
  });

  it("does not strand a crate when the carrier is renamed", () => {
    // Regression: an earlier join handler called addPlayer again, which reset
    // carrying to null while the crate kept heldBy, stranding it forever.
    const world = new World();
    world.addPlayer(PLAYER, "op");

    const yaw = Math.atan2(3, 2);
    advance(world, TICKS_TO_CRATE_1, {
      moveX: Math.sin(yaw),
      moveZ: Math.cos(yaw),
      yaw,
    });
    assert.equal(world.interact(PLAYER).ok, true);

    world.renamePlayer(PLAYER, "renamed");

    const snapshot = world.snapshot(0);
    const player = snapshot.players.find((p) => p.id === PLAYER);
    assert.ok(player);
    assert.equal(player.name, "renamed");
    assert.equal(player.carrying, "crate-1");

    const released = world.interact(PLAYER);
    assert.equal(released.ok, true);
    assert.equal(crateById(world, "crate-1").heldBy, null);
  });

  it("does not let two players hold the same crate", () => {
    const world = new World();
    world.addPlayer(PLAYER, "op");
    world.addPlayer("player-2", "op2");

    const yaw = Math.atan2(3, 2);
    for (let seq = 1; seq <= TICKS_TO_CRATE_1; seq += 1) {
      const intent = { moveX: Math.sin(yaw), moveZ: Math.cos(yaw), yaw };
      world.setInput(PLAYER, { seq, ...intent });
      world.setInput("player-2", { seq, ...intent });
      world.step(DT);
    }

    assert.equal(world.interact(PLAYER).ok, true);

    const second = world.interact("player-2");
    // player-2 is co-located, so the only free crates are the distant ones.
    assert.equal(second.ok, false);
    assert.equal(crateById(world, "crate-1").heldBy, PLAYER);
  });
});
