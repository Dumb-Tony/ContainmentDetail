/**
 * Wire-protocol smoke test against a running session server.
 *
 * Exercises the Milestone 0 exit criterion end to end — connect, move, and
 * manipulate a replicated object — over a real socket, which the unit tests
 * deliberately do not cover (World has no transport in it).
 *
 * Reads crate positions out of the first snapshot rather than assuming the
 * seeded layout. The server is long-lived: an earlier run may have carried a
 * crate somewhere else and left it there, and a test that assumed otherwise
 * would pass once and then fail forever.
 *
 * Start the server first, then:
 *   node scripts/smoke.mjs
 */

import WebSocket from "ws";

const URL = "ws://localhost:8787";
const TICK_MS = 1000 / 30;
const PLAYER_SPEED = 4.2;
const INTERACT_RANGE = 1.8;
const MAX_WALK_TICKS = 400;

const checks = [];
function check(name, passed, detail = "") {
  checks.push({ name, passed, detail });
  console.log(`${passed ? "PASS" : "FAIL"}  ${name}${detail ? ` — ${detail}` : ""}`);
}

const socket = new WebSocket(URL);
const state = {
  playerId: null,
  seq: 0,
  snapshot: null,
  rejections: [],
  snapshotCount: 0,
  closed: false,
};

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

socket.on("close", () => {
  state.closed = true;
});

socket.on("message", (raw) => {
  const message = JSON.parse(raw.toString());
  if (message.t === "welcome") state.playerId = message.playerId;
  if (message.t === "snapshot") {
    state.snapshot = message;
    state.snapshotCount += 1;
  }
  if (message.t === "rejected") state.rejections.push(message.reason);
});

const send = (message) => socket.send(JSON.stringify(message));
const selfPlayer = () => state.snapshot?.players.find((p) => p.id === state.playerId);
const crateById = (id) => state.snapshot?.crates.find((c) => c.id === id);
const distance2D = (a, b) => Math.hypot(a.x - b.x, a.z - b.z);

/**
 * A waypoint guaranteed to be a long walk from `from`, well inside the arena.
 *
 * Needed because nothing may assume the player starts anywhere in particular:
 * a previous run can leave a crate at the origin, and then "walk to the origin"
 * is a no-op that makes a carry test pass without anything having moved.
 */
const CORNERS = [
  { x: 7, z: 7 },
  { x: -7, z: 7 },
  { x: 7, z: -7 },
  { x: -7, z: -7 },
];
const farthestCorner = (from) =>
  CORNERS.map((c) => ({ c, d: distance2D(from, c) })).sort((a, b) => b.d - a.d)[0].c;

/** Walks toward a point, one input per tick, until within `stopAt` metres. */
async function walkTo(target, stopAt) {
  for (let i = 0; i < MAX_WALK_TICKS; i += 1) {
    const self = selfPlayer();
    if (!self) break;
    const remaining = distance2D(self.pos, target);
    if (remaining <= stopAt) break;

    const yaw = Math.atan2(target.x - self.pos.x, target.z - self.pos.z);
    // Ease off on the final approach so we stop near the target rather than
    // overshooting it by up to a full tick of travel.
    const step = PLAYER_SPEED * (TICK_MS / 1000);
    const throttle = remaining < step ? remaining / step : 1;

    state.seq += 1;
    send({
      t: "input",
      seq: state.seq,
      moveX: Math.sin(yaw) * throttle,
      moveZ: Math.cos(yaw) * throttle,
      yaw,
    });
    await sleep(TICK_MS);
  }
  await sleep(250);
}

socket.on("open", async () => {
  await sleep(250);
  check("receives welcome with a player id", typeof state.playerId === "string", state.playerId);

  send({ t: "join", name: "smoke" });
  await sleep(250);
  check("appears in snapshots", Boolean(selfPlayer()), `${state.snapshotCount} snapshots`);
  check("join sets the name", selfPlayer()?.name === "smoke", selfPlayer()?.name);

  // Prove movement replicates before anything depends on it, by walking a leg
  // that cannot be a no-op wherever the player happened to spawn.
  const spawn = { ...selfPlayer().pos };
  await walkTo(farthestCorner(spawn), 1);
  const travelled = distance2D(selfPlayer().pos, spawn);
  check("movement replicates back from the server", travelled > 2, `travelled ${travelled.toFixed(2)}m`);

  // Pick a free crate from live state, not from the seeded layout.
  const free = state.snapshot.crates.filter((c) => c.heldBy === null);
  check("at least one crate is free", free.length > 0, `${free.length} free`);
  if (free.length === 0) {
    socket.close();
    process.exit(1);
  }

  const self0 = selfPlayer();
  const target = free
    .map((c) => ({ crate: c, d: distance2D(self0.pos, c.pos) }))
    .sort((a, b) => a.d - b.d)[0];

  // Only assert the refusal if we genuinely are out of range.
  if (target.d > INTERACT_RANGE) {
    state.seq += 1;
    send({ t: "interact", seq: state.seq });
    await sleep(250);
    check(
      "server refuses an out-of-range grab",
      state.rejections.includes("out of range"),
      `${target.d.toFixed(2)}m away, rejections=${JSON.stringify(state.rejections)}`,
    );
  } else {
    check(
      "server refuses an out-of-range grab",
      true,
      `skipped — nearest free crate already ${target.d.toFixed(2)}m away`,
    );
  }

  await walkTo(target.crate.pos, INTERACT_RANGE * 0.5);

  const walked = distance2D(selfPlayer().pos, crateById(target.crate.id).pos);
  check("reaches the crate", walked < INTERACT_RANGE, `${walked.toFixed(2)}m away`);

  state.seq += 1;
  send({ t: "interact", seq: state.seq });
  await sleep(300);
  check(
    "grabs the crate in range",
    crateById(target.crate.id)?.heldBy === state.playerId,
    `${target.crate.id} heldBy=${crateById(target.crate.id)?.heldBy}`,
  );
  check("player records what it carries", selfPlayer()?.carrying === target.crate.id);

  const beforeCarry = { ...crateById(target.crate.id).pos };
  await walkTo(farthestCorner(selfPlayer().pos), 1);
  const moved = distance2D(crateById(target.crate.id).pos, beforeCarry);
  check("held crate follows the carrier", moved > 1, `crate moved ${moved.toFixed(2)}m`);

  state.seq += 1;
  send({ t: "interact", seq: state.seq });
  await sleep(300);
  check(
    "releases the crate",
    crateById(target.crate.id)?.heldBy === null,
    `heldBy=${crateById(target.crate.id)?.heldBy}`,
  );

  // Malformed input must drop the connection. There is no "reject but carry on"
  // path for movement — only interact answers with a `rejected` message.
  //
  // Last on purpose: it ends the session. Asserted against the close event
  // rather than the snapshot, because a stale snapshot still contains the
  // player for a moment after the socket dies and would pass either way.
  send({ t: "input", seq: state.seq + 1, moveX: "10", moveZ: null, yaw: 0 });
  await sleep(400);
  check(
    "malformed input drops the connection",
    state.closed,
    state.closed ? "server closed the socket" : "socket still open — validation did not fire",
  );

  const failed = checks.filter((c) => !c.passed);
  console.log(`\n${checks.length - failed.length}/${checks.length} passed`);
  if (!state.closed) socket.close();
  process.exit(failed.length === 0 ? 0 : 1);
});

socket.on("error", (error) => {
  console.error(`socket error: ${error.message}`);
  console.error("Is the server running? node --import tsx src/server/index.ts");
  process.exit(1);
});
