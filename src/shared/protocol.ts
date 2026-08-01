/**
 * The client/server wire contract.
 *
 * Shared types are the reason GDD 20.2 picks TypeScript on both ends, but a
 * shared type is a compile-time promise and the client is untrusted. Everything
 * arriving from a socket goes through `parseClientMessage`, which re-checks the
 * shape at runtime. GDD 20.9: "Never trust client claims."
 *
 * WebSocket is already reliable and ordered, so there is no separate reliable
 * channel — the ordered-events requirement in GDD 20.4 is satisfied by the
 * transport itself.
 */

import type { CrateState, PlayerState } from "./types";

/* ------------------------------------------------------------------ *
 * Client -> server
 * ------------------------------------------------------------------ */

export interface JoinMessage {
  t: "join";
  name: string;
}

/**
 * A movement intent, not a position. The client never says where it is; it says
 * which way it is pushing, and the server decides what that achieves.
 */
export interface InputMessage {
  t: "input";
  /** Monotonic per-client. Echoed back as ackSeq so prediction can reconcile. */
  seq: number;
  /** Intent on the X axis, -1..1. */
  moveX: number;
  /** Intent on the Z axis, -1..1. */
  moveZ: number;
  /** Facing, radians. Cosmetic plus carry placement; not trusted for reach. */
  yaw: number;
}

/** Toggle grab/release on the nearest eligible crate. */
export interface InteractMessage {
  t: "interact";
  seq: number;
}

export interface PingMessage {
  t: "ping";
  clientTimeMs: number;
}

export type ClientMessage =
  | JoinMessage
  | InputMessage
  | InteractMessage
  | PingMessage;

/* ------------------------------------------------------------------ *
 * Server -> client
 * ------------------------------------------------------------------ */

export interface WelcomeMessage {
  t: "welcome";
  playerId: string;
  tickHz: number;
  snapshotHz: number;
  worldHalfExtent: number;
  playerSpeed: number;
  interactRange: number;
}

export interface SnapshotMessage {
  t: "snapshot";
  tick: number;
  serverTimeMs: number;
  /** Highest input seq this client had processed as of this tick. */
  ackSeq: number;
  players: PlayerState[];
  crates: CrateState[];
}

/**
 * An action the server refused. Sent so a rejection is visible rather than
 * silently swallowed — a client that thinks it grabbed something and did not
 * should be able to say why.
 */
export interface RejectedMessage {
  t: "rejected";
  seq: number;
  reason: string;
}

export interface PongMessage {
  t: "pong";
  clientTimeMs: number;
  serverTimeMs: number;
}

export type ServerMessage =
  | WelcomeMessage
  | SnapshotMessage
  | RejectedMessage
  | PongMessage;

/* ------------------------------------------------------------------ *
 * Runtime validation — the trust boundary
 * ------------------------------------------------------------------ */

const MAX_NAME_LENGTH = 24;

const C0_MAX = 0x1f;
const DEL = 0x7f;
const C1_MAX = 0x9f;

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

/**
 * Finite numbers only. NaN and Infinity are rejected rather than clamped: a
 * single NaN entering a position poisons every later comparison silently, and
 * the difference between a hostile client and a buggy one does not matter here.
 */
function finiteNumber(value: unknown): number | null {
  return typeof value === "number" && Number.isFinite(value) ? value : null;
}

function boundedNumber(value: unknown, min: number, max: number): number | null {
  const n = finiteNumber(value);
  if (n === null) return null;
  return n < min || n > max ? null : n;
}

/**
 * Strips control characters and truncates. GDD 20.9: sanitize player text.
 *
 * Written as numeric comparisons rather than a regex character class on
 * purpose — the class would have to contain escape sequences for C0/C1
 * controls, and those are easy to mangle into literal control bytes in source.
 */
function sanitizeName(value: unknown): string | null {
  if (typeof value !== "string") return null;

  let cleaned = "";
  for (const character of value) {
    const code = character.codePointAt(0);
    if (code === undefined) continue;
    const isControl = code <= C0_MAX || (code >= DEL && code <= C1_MAX);
    if (!isControl) cleaned += character;
  }

  cleaned = cleaned.trim();
  if (cleaned.length === 0) return null;
  return cleaned.slice(0, MAX_NAME_LENGTH);
}

/**
 * Parses one raw socket payload into a known message, or null if it is
 * malformed in any way. Callers treat null as a protocol violation.
 */
export function parseClientMessage(raw: string): ClientMessage | null {
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!isRecord(parsed)) return null;

  switch (parsed["t"]) {
    case "join": {
      const name = sanitizeName(parsed["name"]);
      return name === null ? null : { t: "join", name };
    }

    case "input": {
      const seq = boundedNumber(parsed["seq"], 0, Number.MAX_SAFE_INTEGER);
      const moveX = boundedNumber(parsed["moveX"], -1, 1);
      const moveZ = boundedNumber(parsed["moveZ"], -1, 1);
      const yaw = boundedNumber(parsed["yaw"], -Math.PI * 4, Math.PI * 4);
      if (seq === null || moveX === null || moveZ === null || yaw === null) {
        return null;
      }
      return { t: "input", seq, moveX, moveZ, yaw };
    }

    case "interact": {
      const seq = boundedNumber(parsed["seq"], 0, Number.MAX_SAFE_INTEGER);
      return seq === null ? null : { t: "interact", seq };
    }

    case "ping": {
      const clientTimeMs = finiteNumber(parsed["clientTimeMs"]);
      return clientTimeMs === null ? null : { t: "ping", clientTimeMs };
    }

    default:
      return null;
  }
}

/** Server-side only; the client trusts what the server sends it. */
export function encodeServerMessage(message: ServerMessage): string {
  return JSON.stringify(message);
}

export function parseServerMessage(raw: string): ServerMessage | null {
  try {
    const parsed: unknown = JSON.parse(raw);
    if (!isRecord(parsed) || typeof parsed["t"] !== "string") return null;
    return parsed as unknown as ServerMessage;
  } catch {
    return null;
  }
}
