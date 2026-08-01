/**
 * Client entry point: input capture, prediction, reconciliation, and metrics.
 *
 * Prediction model, matching the server exactly:
 *   - one input is sent per simulation tick, never per rendered frame
 *   - each input is predicted locally as exactly one tick of movement
 *   - the server consumes one input per tick and echoes the seq it applied
 *   - on each snapshot, acknowledged inputs are dropped and the rest replayed
 *     from the server's confirmed position
 *
 * Sending per tick rather than per frame is what keeps a 144 Hz display and a
 * 60 Hz display in agreement. Sending per frame would mean the fast machine
 * queued more inputs for the same held key.
 */

import { GAME_SERVER_PORT, PING_INTERVAL_MS, TICK_MS } from "../shared/config";
import { applyMoveIntent } from "../shared/movement";
import type { CrateState, PlayerState, Vec3 } from "../shared/types";
import { connect } from "./net";
import type { ConnectionState } from "./net";
import { createRenderer } from "./render";
import type { RenderState } from "./render";

const TICK_SECONDS = TICK_MS / 1000;

/** Beyond this much divergence, snap instead of easing — the ease would crawl. */
const SNAP_THRESHOLD_METRES = 2;

/** Fraction of remaining error removed per frame while easing. */
const CORRECTION_RATE = 0.2;

interface SentInput {
  seq: number;
  moveX: number;
  moveZ: number;
}

function requireElement(id: string): HTMLElement {
  const element = document.getElementById(id);
  if (!element) throw new Error(`missing element #${id}`);
  return element;
}

const canvas = requireElement("view") as HTMLCanvasElement;
const statusEl = requireElement("status");
const logEl = requireElement("log");

const metrics = {
  id: requireElement("m-id"),
  tick: requireElement("m-tick"),
  snaps: requireElement("m-snaps"),
  rtt: requireElement("m-rtt"),
  ack: requireElement("m-ack"),
  pending: requireElement("m-pending"),
  corr: requireElement("m-corr"),
  carry: requireElement("m-carry"),
};

const renderer = createRenderer(canvas);

/* ------------------------------------------------------------------ *
 * State
 * ------------------------------------------------------------------ */

let selfId: string | null = null;
let worldHalfExtent = 12;
let interactRange = 1.8;

let players: PlayerState[] = [];
let crates: CrateState[] = [];

/** Local predicted position, what the player actually sees themselves at. */
let predicted: Vec3 = { x: 0, y: 0, z: 0 };
/** Server's last confirmed position for us. */
let confirmed: Vec3 | null = null;

let inputSeq = 0;
let pendingInputs: SentInput[] = [];
let yaw = 0;

let serverTick = 0;
let ackSeq = 0;
let rttMs = 0;
let lastCorrection = 0;

let snapshotsThisSecond = 0;
let snapshotRate = 0;

const heldKeys = new Set<string>();

function log(text: string, warn = false): void {
  const line = document.createElement("div");
  if (warn) line.className = "warn";
  line.textContent = text;
  logEl.prepend(line);
  while (logEl.childElementCount > 40) logEl.lastElementChild?.remove();
}

/* ------------------------------------------------------------------ *
 * Networking
 * ------------------------------------------------------------------ */

const serverUrl = `ws://${window.location.hostname || "localhost"}:${GAME_SERVER_PORT}`;

const net = connect(serverUrl, {
  onStateChange(state: ConnectionState): void {
    statusEl.dataset["state"] = state;
    statusEl.textContent =
      state === "open"
        ? "connected"
        : state === "connecting"
          ? "connecting…"
          : "disconnected — retrying";

    if (state === "open") {
      net.send({ t: "join", name: `op-${Math.floor(Math.random() * 900 + 100)}` });
      // A reconnect gets a new server identity spawned at the origin, so
      // prediction state from the previous connection is meaningless. Resetting
      // the predicted position too avoids an immediate snap from wherever the
      // old session left us. The welcome message that follows sets selfId.
      pendingInputs = [];
      confirmed = null;
      selfId = null;
      predicted = { x: 0, y: 0, z: 0 };
    }
  },

  onMessage(message): void {
    switch (message.t) {
      case "welcome": {
        selfId = message.playerId;
        worldHalfExtent = message.worldHalfExtent;
        interactRange = message.interactRange;
        metrics.id.textContent = message.playerId.slice(0, 8);
        log(`joined as ${message.playerId.slice(0, 8)}`);
        break;
      }

      case "snapshot": {
        serverTick = message.tick;
        ackSeq = message.ackSeq;
        players = message.players;
        crates = message.crates;
        snapshotsThisSecond += 1;
        reconcile();
        break;
      }

      case "rejected": {
        log(`rejected: ${message.reason}`, true);
        break;
      }

      case "pong": {
        rttMs = Date.now() - message.clientTimeMs;
        break;
      }
    }
  },
});

/**
 * Replays unacknowledged inputs on top of the server's confirmed position.
 *
 * The result is where the client believes it is *given* everything the server
 * has not yet seen. Easing toward it rather than snapping keeps an occasional
 * disagreement from reading as a stutter.
 */
function reconcile(): void {
  if (!selfId) return;

  const self = players.find((player) => player.id === selfId);
  if (!self) return;

  confirmed = { ...self.pos };

  pendingInputs = pendingInputs.filter((input) => input.seq > ackSeq);

  let replayed: Vec3 = { ...self.pos };
  for (const input of pendingInputs) {
    replayed = applyMoveIntent(replayed, input.moveX, input.moveZ, TICK_SECONDS);
  }

  const error = Math.hypot(replayed.x - predicted.x, replayed.z - predicted.z);
  lastCorrection = error;

  if (error > SNAP_THRESHOLD_METRES) {
    predicted = replayed;
  } else {
    predicted = {
      x: predicted.x + (replayed.x - predicted.x) * CORRECTION_RATE,
      y: replayed.y,
      z: predicted.z + (replayed.z - predicted.z) * CORRECTION_RATE,
    };
  }
}

/* ------------------------------------------------------------------ *
 * Input
 * ------------------------------------------------------------------ */

window.addEventListener("keydown", (event: KeyboardEvent) => {
  if (event.repeat) return;
  const key = event.key.toLowerCase();
  heldKeys.add(key);
  if (key === "e") {
    inputSeq += 1;
    net.send({ t: "interact", seq: inputSeq });
  }
});

window.addEventListener("keyup", (event: KeyboardEvent) => {
  heldKeys.delete(event.key.toLowerCase());
});

// A held key with the window unfocused would otherwise stay held forever.
window.addEventListener("blur", () => heldKeys.clear());

function readMoveIntent(): { moveX: number; moveZ: number } {
  let moveX = 0;
  let moveZ = 0;
  if (heldKeys.has("w")) moveZ += 1;
  if (heldKeys.has("s")) moveZ -= 1;
  if (heldKeys.has("d")) moveX += 1;
  if (heldKeys.has("a")) moveX -= 1;
  return { moveX, moveZ };
}

/* ------------------------------------------------------------------ *
 * Loops
 * ------------------------------------------------------------------ */

let inputAccumulatorMs = 0;
let lastFrameMs = performance.now();

function sendTickInput(): void {
  const { moveX, moveZ } = readMoveIntent();

  // Yaw follows movement; with no mouse look in the debug view, a stationary
  // player keeps facing wherever they last moved.
  if (moveX !== 0 || moveZ !== 0) {
    yaw = Math.atan2(moveX, moveZ);
  }

  inputSeq += 1;
  net.send({ t: "input", seq: inputSeq, moveX, moveZ, yaw });
  pendingInputs.push({ seq: inputSeq, moveX, moveZ });

  // Predict the same step the server will take for this input.
  predicted = applyMoveIntent(predicted, moveX, moveZ, TICK_SECONDS);
}

function frame(nowMs: number): void {
  const deltaMs = nowMs - lastFrameMs;
  lastFrameMs = nowMs;

  if (net.getState() === "open") {
    inputAccumulatorMs += deltaMs;
    // Cap the catch-up so a backgrounded tab does not dump a burst on return.
    let sent = 0;
    while (inputAccumulatorMs >= TICK_MS && sent < 5) {
      sendTickInput();
      inputAccumulatorMs -= TICK_MS;
      sent += 1;
    }
    if (inputAccumulatorMs > TICK_MS * 5) inputAccumulatorMs = 0;
  } else {
    inputAccumulatorMs = 0;
  }

  const self = selfId ? players.find((player) => player.id === selfId) : undefined;

  const state: RenderState = {
    selfId,
    predictedSelf: selfId ? predicted : null,
    confirmedSelf: confirmed,
    players,
    crates,
    worldHalfExtent,
    interactRange,
  };
  renderer.draw(state);

  metrics.tick.textContent = String(serverTick);
  metrics.snaps.textContent = String(snapshotRate);
  metrics.rtt.textContent = `${rttMs} ms`;
  metrics.ack.textContent = String(ackSeq);
  metrics.pending.textContent = String(pendingInputs.length);
  metrics.corr.textContent = `${lastCorrection.toFixed(3)} m`;
  metrics.carry.textContent = self?.carrying ?? "—";

  requestAnimationFrame(frame);
}

requestAnimationFrame(frame);

window.setInterval(() => {
  snapshotRate = snapshotsThisSecond;
  snapshotsThisSecond = 0;
}, 1000);

window.setInterval(() => {
  if (net.getState() === "open") {
    net.send({ t: "ping", clientTimeMs: Date.now() });
  }
}, PING_INTERVAL_MS);

window.addEventListener("beforeunload", () => {
  net.dispose();
  renderer.dispose();
});
