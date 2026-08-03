# Engine spike — Babylon.js vs Three.js

> **This spike may be answering the wrong question.** It compares two *browser*
> engines because GDD 20.2 assumes a browser prototype. If the project goes
> straight to a native engine — Unity, Unreal, Godot — the comparison below is
> moot and the browser client becomes throwaway. See
> [NATIVE_ENGINE.md](NATIVE_ENGINE.md). Settle that question first; it decides
> whether anything here matters.

## Status: partial

Bundle cost is measured. **Frame time, GC pauses and draw calls are not**, and
they are the criteria the decision actually turns on.

Measuring them needs a browser that is compositing frames, which the
development environment here could not provide. A headless fallback renders
through SwiftShader in software, which produces authoritative-looking numbers
that say nothing about GPU behaviour — worse than no data, because they invite
a decision that feels evidence-backed and is not.

`spike/` contains both scenes, built from one shared spec so neither gets an
easier scene, plus identical instrumentation reporting median/p95/worst frame
time. Run each page in a real window and read `window.__spikeResult`.

### Measured: bundle cost

Vite production build, minified, engine chunks isolated, deep named imports on
both sides (`@babylonjs/core`, not the UMD `babylonjs` bundle, which cannot be
tree-shaken at all).

| | Three 0.185.1 | Babylon 9.19.0 | Ratio |
|---|---|---|---|
| Raw | 507.5 kB | 1,601.4 kB | **3.16x** |
| Gzipped | 127.3 kB | 376.4 kB | **2.96x** |

Babylon ships roughly three times the bytes for the same scene: three rooms, a
corridor, 10 dynamic point lights, 40 props, exponential fog, one animated mesh.

Two caveats against over-reading this. The Babylon build includes
`SceneInstrumentation` for its draw-call counter, which Three exposes free via
`renderer.info` — a small asymmetry in Babylon's favour, nowhere near this
margin. And bundle size is one criterion of eight. An engine that loads slower
but holds frame rate better is the right choice for a horror game; this number
cannot settle that.

GDD 20.2 defers this decision deliberately: *"A two-week engine spike should
compare scene workflow, animation, physics, profiling, input, and packaging
before committing."* This is the rubric for that spike.

**Not yet started.** Nothing in the repo imports either engine, and the
Milestone 0 renderer is a 2D canvas specifically so this stays an open question.

## The rule

The decision is recorded with benchmark evidence or it is not made. "It felt
nicer" does not close this out — Milestone 0's exit criterion is explicit that
the decision carries evidence.

## Build the same scene twice

One scene, implemented once per engine, representative of an actual mission
rather than an empty room. GDD 20.12 is firm that performance gates use a
representative mission.

Minimum contents:

- An interior with at least three rooms and a corridor loop.
- 8–12 dynamic lights, at least two of them moving (a hand torch and a floodlight).
- One rigged humanoid with idle, walk, and a two-handed carry pose.
- One placed equipment prop the player can pick up and set down.
- A volume of fog or particulate.
- One full-screen effect that can be toggled.
- Four networked players moving simultaneously.

## Score each

Score 1–5. No weighting until both are measured — the weights get argued about
honestly once there are numbers to argue about.

| Criterion | What to measure | Why it matters here |
|---|---|---|
| Scene workflow | Time to import a DCC scene, place props, and re-export after an edit | Content cadence is a Critical risk (GDD 24) |
| Animation | Blend trees, layered upper-body carry, IK availability, retarget cost | Carry poses and downed states are core (GDD 9.2, 9.5) |
| Physics | Integration quality, determinism under fixed tick, character controller | Server-authoritative movement needs predictable collision (GDD 20.4) |
| Profiling | Built-in tooling, frame breakdown, GPU timing, memory view | Budgets in GDD 20.12 need measuring, not guessing |
| Input | Pointer lock, gamepad, rebinding, hold/toggle | Full remapping is an accessibility requirement (GDD 19.1) |
| Packaging | Bundle size, tree-shaking, code splitting, cold load time | Browser is the prototype target (GDD 20.1) |
| Desktop path | Behaviour under a wrapper, native migration cost | GDD 20.11 keeps both options open |
| Team familiarity | Honest assessment | GDD 20.2 names it explicitly |

## Numbers to record

Per engine, on the representative scene, at 1080p medium on the recommended
desktop target (GDD 16.6 sets 60 fps as the initial goal):

- Frame time: median, 95th percentile, worst
- Draw calls and visible triangles
- GPU and JS heap memory
- Garbage-collection pause frequency and duration
- Cold load time and total transferred bytes
- Time to first interactive frame
- Frame time with four networked players versus one

GC pauses deserve particular attention. A stutter every few seconds is worse for
a horror game than a slightly lower average frame rate, and it is the failure
mode most easily missed by looking at averages alone.

## Things that would decide it outright

Any of these ends the comparison early:

- Cannot hold the frame target on the representative scene at all.
- Physics is non-deterministic enough that server-authoritative movement needs
  a second physics implementation.
- Animation system cannot do layered upper-body carry without bespoke work.
- Packaging cannot produce an acceptable cold load.
- Licence or dependency terms conflict with the distribution questions still
  open in GDD 25.7.

## Output

A short written decision in this file: which engine, the measured numbers, what
the losing engine was better at, and what would justify revisiting. The last
part matters — a decision with no stated reversal condition tends to get
relitigated on vibes six months later.

## What is already engine-independent

Worth protecting when the engine lands. None of this should need rewriting:

- `src/shared/` — protocol, types, config, movement math
- `src/server/world.ts` — the entire simulation, which has no rendering concept
- The content schemas in `content/`

Only `src/client/render.ts` is genuinely throwaway. That was the point of
writing it as a 2D canvas.
