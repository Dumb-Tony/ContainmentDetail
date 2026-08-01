# Milestone 0 — status

GDD Milestone 0 has four exit criteria. This records where each stands.

| Exit criterion | Status |
|---|---|
| Written legal questions and counsel guidance captured | **Not started** — needs a lawyer, not code |
| One client can connect to a server and manipulate a replicated object | **Written, never run** |
| Engine decision recorded with benchmark evidence | **Not started** — see [ENGINE_SPIKE.md](ENGINE_SPIKE.md) |
| No prototype content enters production without a source record | **Done** — see [`content/attribution/`](../content/attribution/) |

## Read this first

**None of the TypeScript in this repo has ever been executed, or even
type-checked.** Node is not installed on the development machine, so there was
no `npm install`, no `tsc`, no browser run. Everything below describes intent.
Expect the first run to surface compile errors.

What *was* verified, mechanically:

- All JSON parses (`ConvertFrom-Json` on every `.json` file).
- `TEMPLATE.json` carries all 13 required fields of `attribution.schema.json`
  and no fields outside it.
- `content/anomalies/graybox-draught.json` validates against
  `anomaly.schema.json`: required fields, enum members, `minItems`, the 3–6
  verb bound, `concurrentRoles >= 2`, and cross-references — every trigger
  resolves to a real state, every counter to a real constraint, and every
  `revealsRule` to a real trigger, constraint, or capability.
- No source file contains stray control bytes.

That is a low bar and it is the honest one. It says nothing about whether the
TypeScript compiles.

## First content: a graybox anomaly

`content/anomalies/graybox-draught.json` is an original anomaly, not an SCP —
`licensingRecordId` is `null`. That is deliberate. GDD Milestones 1 and 2 need
no SCP-derived content at all: a graybox anomaly with invented rules proves the
discovery-to-procedure loop just as well, so the whole prototype can be built
and tested while the licensing questions in GDD 25.7 are still open with
counsel.

It also exists to put the schema under load. Writing it is what exposed that
the schema's `revealsRule` description was narrower than its own `dimension`
enum allowed.

The design: a cold mass that hunts heat, is always visible on thermal, and
cannot cross a sustained heat gradient. The squad fences it rather than fights
it. Two of its seven evidence entries are false leads grounded in the incident
— a chiller that ran for eleven days, a draught in the wrong direction — rather
than arbitrary lies, per GDD 6.1.

## Getting it running

Node 20+ is required and absent. Install it, then:

```bash
cd C:/Dev/ClaudeGaming/containment-detail && npm install
```

Type-check before anything else — this is where the unrun code will complain:

```bash
cd C:/Dev/ClaudeGaming/containment-detail && npm run typecheck
```

Then the simulation tests, which need no browser and no server:

```bash
cd C:/Dev/ClaudeGaming/containment-detail && npm test
```

Then two terminals:

```bash
cd C:/Dev/ClaudeGaming/containment-detail && npm run dev:server
```

```bash
cd C:/Dev/ClaudeGaming/containment-detail && npm run dev:client
```

Open <http://localhost:5173>, then open a second tab. Two operatives, one world.

## What it should do

- <kbd>W</kbd><kbd>A</kbd><kbd>S</kbd><kbd>D</kbd> moves. <kbd>E</kbd> grabs or
  releases the nearest crate.
- Both tabs see the same three crates and each other's movement.
- A crate held by one tab moves in the other.
- Walking away from a crate and pressing <kbd>E</kbd> logs `rejected: out of
  range` — the server refusing a claim the client made.
- Killing the server shows `disconnected — retrying`; restarting it reconnects.

The metrics panel exists to make the netcode falsifiable. `correction` is the
distance between predicted and server-confirmed position each snapshot. If
prediction is working it sits near zero while moving in a straight line and
spikes briefly at a wall. If it sits high constantly, client and server
disagree about movement, which would mean `shared/movement.ts` is not actually
being used by both.

## Architecture, and why

Follows GDD 20.3–20.5.

```
src/shared/    protocol, types, config, movement   — imported by both sides
src/server/    world.ts (pure sim) + index.ts (transport)
src/client/    net.ts, render.ts, main.ts
```

**The server owns everything.** Clients send movement *intent*, never position.
Grab range is checked against the server's idea of where the player is
(GDD 20.9). `parseClientMessage` re-validates every field at runtime, because a
shared TypeScript type is a compile-time promise and the client is untrusted.

**Movement math is shared, not duplicated.** `shared/movement.ts` is imported by
both the server simulation and client prediction. Two copies would drift the
first time either was tuned, and the symptom — constant small corrections —
looks like a network fault rather than a code duplication fault.

**One input per tick, not per frame.** A 144 Hz display and a 60 Hz display must
queue the same number of inputs for the same held key. The server consumes one
input per tick from a bounded queue and echoes the seq it applied.

**Inputs are consumed, not repeated.** A client that stops sending stops moving.
The alternative fails badly: browsers throttle timers in background tabs, and a
repeating input would send that player sliding across the map unattended.

## Deliberately not done

- **No 3D engine.** The renderer is a top-down 2D canvas. GDD 20.2 defers the
  engine to a timed spike; importing Babylon or Three now would quietly decide
  it. Positions are already `Vec3` so the wire format survives the switch.
- **No delta encoding, no interest management.** Full state every snapshot.
  GDD 20.2: "Debug first; optimize measured bottlenecks."
- **No persistence, no profiles, no reconnect-to-same-character.** A reconnect
  is a new player at the origin.
- **No voice, no matchmaking, no Steam.** GDD 20.1 excludes all of it.
- **Tests are written but unrun.** `src/server/world.test.ts` covers the
  deterministic simulation cases GDD 21.4 asks for — speed, diagonal
  normalisation, arena clamping, input consumption, replay rejection, queue
  capping, grab range, carry follow, release, carrier disconnect, and the
  rename regression. Uses the Node built-in runner, so no dependency. The
  `node --import tsx --test` invocation is the one part most likely to need
  adjusting on first contact.

## Next

1. Install Node, `npm install`, `npm run typecheck`, fix what falls out.
2. Confirm the two-tab behaviour above actually happens.
3. Write deterministic `World` tests — the first thing worth doing once a
   runner exists, and the reason `World` has no I/O in it.
4. Run the engine spike ([ENGINE_SPIKE.md](ENGINE_SPIKE.md)).
5. Milestone 1 proper: inventory, doors, power, and a graybox map.
