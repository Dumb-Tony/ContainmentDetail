/**
 * Client transport.
 *
 * Reconnects with backoff because a prototype server gets restarted constantly
 * and having to reload every tab to pick the connection back up wastes more
 * time than this costs to write.
 */

import { parseServerMessage } from "../shared/protocol";
import type { ClientMessage, ServerMessage } from "../shared/protocol";

export type ConnectionState = "connecting" | "open" | "closed";

export interface NetHandlers {
  onMessage(message: ServerMessage): void;
  onStateChange(state: ConnectionState): void;
}

export interface NetClient {
  send(message: ClientMessage): void;
  getState(): ConnectionState;
  dispose(): void;
}

const RECONNECT_BASE_MS = 500;
const RECONNECT_MAX_MS = 8_000;

export function connect(url: string, handlers: NetHandlers): NetClient {
  let socket: WebSocket | null = null;
  let state: ConnectionState = "connecting";
  let reconnectAttempts = 0;
  let reconnectTimer: number | null = null;
  let disposed = false;

  function setState(next: ConnectionState): void {
    if (state === next) return;
    state = next;
    handlers.onStateChange(next);
  }

  function scheduleReconnect(): void {
    if (disposed) return;
    const delay = Math.min(
      RECONNECT_MAX_MS,
      RECONNECT_BASE_MS * 2 ** reconnectAttempts,
    );
    reconnectAttempts += 1;
    reconnectTimer = window.setTimeout(open, delay);
  }

  function open(): void {
    if (disposed) return;
    setState("connecting");

    const next = new WebSocket(url);
    socket = next;

    next.addEventListener("open", () => {
      reconnectAttempts = 0;
      setState("open");
    });

    next.addEventListener("message", (event: MessageEvent) => {
      const data: unknown = event.data;
      if (typeof data !== "string") return;
      const message = parseServerMessage(data);
      if (message) handlers.onMessage(message);
    });

    next.addEventListener("close", () => {
      if (socket === next) socket = null;
      setState("closed");
      scheduleReconnect();
    });

    // 'error' is always followed by 'close', so reconnection is handled there.
    next.addEventListener("error", () => setState("closed"));
  }

  open();

  return {
    send(message: ClientMessage): void {
      if (socket && socket.readyState === WebSocket.OPEN) {
        socket.send(JSON.stringify(message));
      }
    },
    getState: () => state,
    dispose(): void {
      disposed = true;
      if (reconnectTimer !== null) window.clearTimeout(reconnectTimer);
      socket?.close();
      socket = null;
    },
  };
}
