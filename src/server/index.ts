/**
 * Authoritative session server.
 *
 * Owns the transport, the tick clock, and the trust boundary. All simulation
 * lives in World; this file decides when to call it and what each connection is
 * allowed to ask for.
 */

import { randomUUID } from "node:crypto";
import { performance } from "node:perf_hooks";
// WebSocket is imported as a value, not just a type, so the readyState check
// below can use the static WebSocket.OPEN rather than an instance property.
import { WebSocket, WebSocketServer } from "ws";
import type { RawData } from "ws";

import {
  CLIENT_TIMEOUT_MS,
  GAME_SERVER_PORT,
  INTERACT_RANGE,
  MAX_INPUTS_PER_SECOND,
  MAX_MESSAGE_BYTES,
  PLAYER_SPEED,
  SNAPSHOT_EVERY_N_TICKS,
  SNAPSHOT_HZ,
  TICK_HZ,
  TICK_MS,
  WORLD_HALF_EXTENT,
} from "../shared/config";
import { encodeServerMessage, parseClientMessage } from "../shared/protocol";
import type { ServerMessage } from "../shared/protocol";
import { World } from "./world";

/**
 * If the process stalls (debugger break, GC pause, laptop sleep) the
 * accumulator can hold seconds of backlog. Simulating all of it at once would
 * teleport every player, so the backlog is capped and the excess discarded.
 */
const MAX_TICKS_PER_FRAME = 5;

interface Connection {
  readonly id: string;
  readonly socket: WebSocket;
  lastSeenMs: number;
  /** Token bucket for input rate limiting (GDD 20.9). */
  inputTokens: number;
  lastRefillMs: number;
}

const world = new World();
const connections = new Map<string, Connection>();

const server = new WebSocketServer({
  port: GAME_SERVER_PORT,
  maxPayload: MAX_MESSAGE_BYTES,
});

function send(connection: Connection, message: ServerMessage): void {
  if (connection.socket.readyState !== WebSocket.OPEN) return;
  connection.socket.send(encodeServerMessage(message));
}

function disconnect(connection: Connection, why: string): void {
  console.log(`[session] ${connection.id} dropped: ${why}`);
  connections.delete(connection.id);
  world.removePlayer(connection.id);
  connection.socket.terminate();
}

/** Refills the bucket at MAX_INPUTS_PER_SECOND and spends one token. */
function consumeInputToken(connection: Connection, nowMs: number): boolean {
  const elapsedSeconds = (nowMs - connection.lastRefillMs) / 1000;
  connection.lastRefillMs = nowMs;
  connection.inputTokens = Math.min(
    MAX_INPUTS_PER_SECOND,
    connection.inputTokens + elapsedSeconds * MAX_INPUTS_PER_SECOND,
  );
  if (connection.inputTokens < 1) return false;
  connection.inputTokens -= 1;
  return true;
}

server.on("connection", (socket: WebSocket) => {
  const id = randomUUID();
  const nowMs = performance.now();

  const connection: Connection = {
    id,
    socket,
    lastSeenMs: nowMs,
    inputTokens: MAX_INPUTS_PER_SECOND,
    lastRefillMs: nowMs,
  };

  connections.set(id, connection);
  world.addPlayer(id, "operative");
  console.log(`[session] ${id} connected (${connections.size} online)`);

  send(connection, {
    t: "welcome",
    playerId: id,
    tickHz: TICK_HZ,
    snapshotHz: SNAPSHOT_HZ,
    worldHalfExtent: WORLD_HALF_EXTENT,
    playerSpeed: PLAYER_SPEED,
    interactRange: INTERACT_RANGE,
  });

  socket.on("message", (data: RawData) => {
    const receivedAtMs = performance.now();
    connection.lastSeenMs = receivedAtMs;

    const message = parseClientMessage(data.toString());
    if (!message) {
      disconnect(connection, "protocol violation");
      return;
    }

    switch (message.t) {
      case "join": {
        // The player already exists — it is created on connection so the world
        // is never in a half-joined state. join only supplies the name, and a
        // repeat join is a harmless rename rather than a reset.
        world.renamePlayer(id, message.name);
        break;
      }

      case "input": {
        if (!consumeInputToken(connection, receivedAtMs)) return;
        world.setInput(id, {
          seq: message.seq,
          moveX: message.moveX,
          moveZ: message.moveZ,
          yaw: message.yaw,
        });
        break;
      }

      case "interact": {
        if (!consumeInputToken(connection, receivedAtMs)) return;
        const result = world.interact(id);
        if (!result.ok) {
          send(connection, {
            t: "rejected",
            seq: message.seq,
            reason: result.reason,
          });
        }
        break;
      }

      case "ping": {
        send(connection, {
          t: "pong",
          clientTimeMs: message.clientTimeMs,
          serverTimeMs: Date.now(),
        });
        break;
      }
    }
  });

  socket.on("close", () => {
    if (!connections.has(id)) return;
    connections.delete(id);
    world.removePlayer(id);
    console.log(`[session] ${id} disconnected (${connections.size} online)`);
  });

  socket.on("error", (error: Error) => {
    console.warn(`[session] ${id} socket error: ${error.message}`);
  });
});

/* ------------------------------------------------------------------ *
 * Fixed tick loop
 * ------------------------------------------------------------------ */

let accumulatorMs = 0;
let lastFrameMs = performance.now();
let ticksSinceSnapshot = 0;

const loop = setInterval(() => {
  const nowMs = performance.now();
  accumulatorMs += nowMs - lastFrameMs;
  lastFrameMs = nowMs;

  let ticksThisFrame = 0;
  while (accumulatorMs >= TICK_MS && ticksThisFrame < MAX_TICKS_PER_FRAME) {
    world.step(TICK_MS / 1000);
    accumulatorMs -= TICK_MS;
    ticksThisFrame += 1;
    ticksSinceSnapshot += 1;
  }

  if (ticksThisFrame === MAX_TICKS_PER_FRAME && accumulatorMs > TICK_MS) {
    console.warn(
      `[tick] dropped ${Math.floor(accumulatorMs / TICK_MS)} ticks of backlog`,
    );
    accumulatorMs = 0;
  }

  if (ticksSinceSnapshot >= SNAPSHOT_EVERY_N_TICKS && connections.size > 0) {
    ticksSinceSnapshot = 0;
    const snapshot = world.snapshot(Date.now());
    for (const connection of connections.values()) {
      send(connection, {
        t: "snapshot",
        tick: snapshot.tick,
        serverTimeMs: snapshot.serverTimeMs,
        ackSeq: world.ackFor(connection.id),
        players: snapshot.players,
        crates: snapshot.crates,
      });
    }
  }

  for (const connection of [...connections.values()]) {
    if (nowMs - connection.lastSeenMs > CLIENT_TIMEOUT_MS) {
      disconnect(connection, "timed out");
    }
  }
}, TICK_MS / 2);

server.on("listening", () => {
  console.log(
    `[server] containment-detail session server on ws://localhost:${GAME_SERVER_PORT}`,
  );
  console.log(
    `[server] ${TICK_HZ} Hz simulation, ${SNAPSHOT_HZ} Hz snapshots`,
  );
});

server.on("error", (error: Error) => {
  console.error(`[server] ${error.message}`);
  process.exit(1);
});

function shutdown(signal: string): void {
  console.log(`\n[server] ${signal} — closing`);
  clearInterval(loop);
  for (const connection of connections.values()) {
    connection.socket.close(1001, "server shutting down");
  }
  server.close(() => process.exit(0));
  // Do not wait forever for a stuck socket.
  setTimeout(() => process.exit(0), 2000).unref();
}

process.on("SIGINT", () => shutdown("SIGINT"));
process.on("SIGTERM", () => shutdown("SIGTERM"));
