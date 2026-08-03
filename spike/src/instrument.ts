/**
 * Frame-time instrumentation, identical for both engines.
 *
 * Reports median / p95 / worst rather than an average, because the failure mode
 * that matters for a horror game is the occasional long frame, and an average
 * hides exactly that (docs/ENGINE_SPIKE.md).
 *
 * A warm-up period is discarded — the first seconds include shader compilation
 * and texture upload, which belong in the cold-load number, not the steady
 * frame-time one.
 */

const WARMUP_FRAMES = 120;
const SAMPLE_FRAMES = 900;

export interface EngineCounters {
  drawCalls: number;
  triangles: number;
}

export interface SpikeResult {
  engine: string;
  frames: number;
  medianMs: number;
  p95Ms: number;
  worstMs: number;
  longFrames: number;
  fpsFromMedian: number;
  drawCalls: number;
  triangles: number;
  jsHeapMb: number | null;
  timeToFirstFrameMs: number;
}

declare global {
  interface Window {
    __spikeResult?: SpikeResult;
  }
}

export function startInstrumentation(
  engine: string,
  counters: () => EngineCounters,
): { frame(): void } {
  const samples: number[] = [];
  const pageStart = performance.now();
  let firstFrameMs: number | null = null;
  let previous = performance.now();
  let count = 0;
  let done = false;

  const output = document.getElementById("result");

  function finish(): void {
    done = true;
    const sorted = [...samples].sort((a, b) => a - b);
    const at = (q: number): number => sorted[Math.floor(sorted.length * q)] ?? 0;

    // Anything over 20ms is a visible hitch at a 60fps target.
    const longFrames = sorted.filter((ms) => ms > 20).length;
    const median = at(0.5);

    const memory = (
      performance as Performance & { memory?: { usedJSHeapSize: number } }
    ).memory;

    const result: SpikeResult = {
      engine,
      frames: sorted.length,
      medianMs: Number(median.toFixed(3)),
      p95Ms: Number(at(0.95).toFixed(3)),
      worstMs: Number((sorted[sorted.length - 1] ?? 0).toFixed(3)),
      longFrames,
      fpsFromMedian: Number((1000 / median).toFixed(1)),
      drawCalls: counters().drawCalls,
      triangles: counters().triangles,
      jsHeapMb: memory ? Number((memory.usedJSHeapSize / 1048576).toFixed(1)) : null,
      timeToFirstFrameMs: Number((firstFrameMs ?? 0).toFixed(1)),
    };

    window.__spikeResult = result;
    if (output) output.textContent = JSON.stringify(result, null, 2);
    console.log("[spike]", JSON.stringify(result));
  }

  return {
    frame(): void {
      const now = performance.now();
      if (firstFrameMs === null) firstFrameMs = now - pageStart;

      const delta = now - previous;
      previous = now;
      count += 1;

      if (done || count <= WARMUP_FRAMES) return;
      samples.push(delta);
      if (samples.length >= SAMPLE_FRAMES) finish();
    },
  };
}
