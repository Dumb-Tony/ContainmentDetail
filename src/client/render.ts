/**
 * Top-down debug renderer.
 *
 * Deliberately a 2D canvas and deliberately not Babylon or Three. GDD 20.2
 * defers the engine choice to a timed spike, and Milestone 0 is about proving
 * replication — drawing it flat keeps the networking honest and means the spike
 * is not quietly pre-decided by whatever got imported first.
 *
 * Colours follow the GDD 16.2 instrument palette: cyan for instrument data,
 * amber for operational warning, red for immediate danger.
 */

import type { CrateState, PlayerState, Vec3 } from "../shared/types";

const COLOURS = {
  grid: "#1d2529",
  bounds: "#2f3a40",
  self: "#4fb9c4",
  selfGhost: "#2b6b72",
  other: "#8d979d",
  crate: "#d8a33c",
  crateHeld: "#e6c37a",
  range: "#2a4d52",
  text: "#d6dde1",
} as const;

export interface RenderState {
  selfId: string | null;
  /** Predicted local position; drawn solid. */
  predictedSelf: Vec3 | null;
  /** Last server-confirmed local position; drawn as a ghost when it diverges. */
  confirmedSelf: Vec3 | null;
  players: PlayerState[];
  crates: CrateState[];
  worldHalfExtent: number;
  interactRange: number;
}

export interface Renderer {
  draw(state: RenderState): void;
  dispose(): void;
}

export function createRenderer(canvas: HTMLCanvasElement): Renderer {
  const context = canvas.getContext("2d");
  if (!context) {
    throw new Error("2D canvas context unavailable");
  }
  const ctx = context;

  let cssWidth = 0;
  let cssHeight = 0;

  function resize(): void {
    const ratio = window.devicePixelRatio || 1;
    const rect = canvas.getBoundingClientRect();
    cssWidth = rect.width;
    cssHeight = rect.height;
    canvas.width = Math.max(1, Math.round(rect.width * ratio));
    canvas.height = Math.max(1, Math.round(rect.height * ratio));
    ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
  }

  const observer = new ResizeObserver(resize);
  observer.observe(canvas);
  resize();

  function draw(state: RenderState): void {
    const { worldHalfExtent } = state;
    const span = worldHalfExtent * 2;
    // Uniform scale, so the arena stays square in a non-square viewport.
    const scale = Math.min(cssWidth, cssHeight) / (span * 1.1);
    const originX = cssWidth / 2;
    const originY = cssHeight / 2;

    const toScreenX = (x: number): number => originX + x * scale;
    // Screen Y grows downward; world Z grows "north", so it is negated.
    const toScreenY = (z: number): number => originY - z * scale;

    ctx.clearRect(0, 0, cssWidth, cssHeight);

    // Grid, one line per metre.
    ctx.strokeStyle = COLOURS.grid;
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (let i = -worldHalfExtent; i <= worldHalfExtent; i += 1) {
      ctx.moveTo(toScreenX(i), toScreenY(-worldHalfExtent));
      ctx.lineTo(toScreenX(i), toScreenY(worldHalfExtent));
      ctx.moveTo(toScreenX(-worldHalfExtent), toScreenY(i));
      ctx.lineTo(toScreenX(worldHalfExtent), toScreenY(i));
    }
    ctx.stroke();

    // Arena boundary.
    ctx.strokeStyle = COLOURS.bounds;
    ctx.lineWidth = 2;
    ctx.strokeRect(
      toScreenX(-worldHalfExtent),
      toScreenY(worldHalfExtent),
      span * scale,
      span * scale,
    );

    // Interact range around the local player, so "out of range" is visible
    // rather than something the server merely asserts.
    if (state.predictedSelf) {
      ctx.strokeStyle = COLOURS.range;
      ctx.lineWidth = 1;
      ctx.beginPath();
      ctx.arc(
        toScreenX(state.predictedSelf.x),
        toScreenY(state.predictedSelf.z),
        state.interactRange * scale,
        0,
        Math.PI * 2,
      );
      ctx.stroke();
    }

    // Crates.
    const crateSize = 0.5 * scale;
    for (const crate of state.crates) {
      ctx.fillStyle = crate.heldBy ? COLOURS.crateHeld : COLOURS.crate;
      ctx.fillRect(
        toScreenX(crate.pos.x) - crateSize / 2,
        toScreenY(crate.pos.z) - crateSize / 2,
        crateSize,
        crateSize,
      );
    }

    // Remote players.
    for (const player of state.players) {
      if (player.id === state.selfId) continue;
      drawOperative(player.pos, player.yaw, COLOURS.other, player.name);
    }

    // Server-confirmed local position, shown only when prediction has drifted
    // far enough to be worth seeing.
    const { confirmedSelf, predictedSelf } = state;
    if (confirmedSelf && predictedSelf) {
      const drift = Math.hypot(
        confirmedSelf.x - predictedSelf.x,
        confirmedSelf.z - predictedSelf.z,
      );
      if (drift > 0.05) {
        ctx.globalAlpha = 0.5;
        drawOperative(confirmedSelf, 0, COLOURS.selfGhost, "");
        ctx.globalAlpha = 1;
      }
    }

    // Local player, drawn last so it is never occluded.
    const self = state.players.find((p) => p.id === state.selfId);
    if (predictedSelf && self) {
      drawOperative(predictedSelf, self.yaw, COLOURS.self, self.name);
    }

    function drawOperative(
      pos: Vec3,
      yaw: number,
      colour: string,
      label: string,
    ): void {
      const screenX = toScreenX(pos.x);
      const screenY = toScreenY(pos.z);
      const radius = 0.35 * scale;

      ctx.fillStyle = colour;
      ctx.beginPath();
      ctx.arc(screenX, screenY, radius, 0, Math.PI * 2);
      ctx.fill();

      // Facing indicator. World forward is (sin yaw, cos yaw); Y is negated to
      // match the screen transform.
      ctx.strokeStyle = colour;
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.moveTo(screenX, screenY);
      ctx.lineTo(
        screenX + Math.sin(yaw) * radius * 2,
        screenY - Math.cos(yaw) * radius * 2,
      );
      ctx.stroke();

      if (label) {
        ctx.fillStyle = COLOURS.text;
        ctx.font = "11px ui-monospace, Consolas, monospace";
        ctx.textAlign = "center";
        ctx.fillText(label, screenX, screenY - radius - 6);
      }
    }
  }

  return {
    draw,
    dispose: () => observer.disconnect(),
  };
}
