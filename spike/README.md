# Engine spike

Throwaway comparison harness for GDD 20.2. Not part of the game build — it has
its own `package.json` so neither engine ends up a dependency of the game by
accident.

```bash
npm install && npm approve-scripts esbuild && npm rebuild esbuild
npm run dev     # then open /three.html and /babylon.html
npm run build   # bundle sizes per engine
```

Both scenes are built from `src/scene-spec.ts`, which is pure data generated
from a fixed seed. Neither engine gets an easier scene, and the layout is
identical between runs.

`src/instrument.ts` is shared and reports median / p95 / worst frame time —
not an average, because the failure mode that matters for a horror game is the
occasional long frame, and an average hides exactly that. It discards a warm-up
period so shader compilation lands in the cold-load number instead.

Let each page run about 17 seconds, then read the overlay or
`window.__spikeResult`.

**Frame-time numbers require a real, visible browser window.** A headless run
falls back to software rendering and produces numbers that look authoritative
and mean nothing for a GPU decision.

Results and the standing caveat: [`../docs/ENGINE_SPIKE.md`](../docs/ENGINE_SPIKE.md).
Before spending time here, read [`../docs/NATIVE_ENGINE.md`](../docs/NATIVE_ENGINE.md) —
if the project goes native, this whole comparison is moot.
