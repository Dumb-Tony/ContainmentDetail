# Containment Detail — Unity

Unity 6 (`6000.5.4f1`). The production target; the browser prototype in `../`
remains the proving ground for rules before they are ported here.

Full rationale: [`../docs/UNITY_STRUCTURE.md`](../docs/UNITY_STRUCTURE.md).
Why Unity at all: [`../docs/NATIVE_ENGINE.md`](../docs/NATIVE_ENGINE.md).

## The rule

**`ContainmentDetail.Core` does not reference `UnityEngine`.**

It is enforced, not agreed — `Core.asmdef` sets `"noEngineReferences": true`,
so the compiler refuses rather than trusting anyone to remember. `Core` uses
`System.Numerics.Vector3`.

Everything the game runs on lives there: anomaly state machines, containment
evaluation, the evidence ledger, incident pressure, the mission graph. It buys
three things:

- Tests that run headless on CI in milliseconds, with no editor and no GPU —
  the deterministic simulation tests GDD 21.4 asks for.
- Rules that survive being wrong about the engine.
- Compiles that do not touch scenes or prefabs.

The temptation will be to reach for `MonoBehaviour` because a rule needs a
position. Don't. The server mirrors authoritative positions into `Core` each
tick and range checks happen there — which is exactly why a client cannot spoof
a grab.

## Running the tests

From this directory, headless:

```bash
"/c/Program Files/Unity/Hub/Editor/6000.5.4f1/Editor/Unity.exe" -runTests -batchmode -nographics -projectPath . -testPlatform EditMode -testResults results.xml -logFile test.log
```

Do not pass `-quit` alongside `-runTests` — it races the run and the editor
exits before results are written.

In the editor: **Window > General > Test Runner > EditMode**.

## Layout

```
Assets/ContainmentDetail/
  Core/          asmdef, no UnityEngine — the rules
    Sim/         WorldState, Movement, SimConfig, entities
  Core.Tests/    asmdef, Editor-only, references Core
  Runtime/       (not yet) UnityEngine + netcode: presentation, input, replication
  Editor/        (not yet) content validation and the attribution audit
```

## Ported, not reinvented

`Core/Sim/WorldState.cs` is a port of `../src/server/world.ts`, whose behaviour
is proven by 14 deterministic tests and a 12-check wire-protocol smoke test.
The rules carried over on purpose, including the ones that were bugs first:

- Inputs are **consumed, not repeated** — a client that stops sending stops
  moving. The alternative sends a backgrounded client sliding across the map.
- **One input per tick**, from a bounded queue, so refresh rate cannot buy
  movement and nobody banks a burst by going quiet then flooding.
- **Grab range is checked server-side**, against the server's position for the
  player, never one the client supplied.
- **Rename is separate from add** — reusing the add path reset `Carrying` while
  the crate kept `HeldBy`, stranding it permanently.

`Core.Tests` uses looser tolerances than the TypeScript original's `1e-9`.
`System.Numerics.Vector3` is single-precision where a JS number is a double, so
accumulated steps carry more error. `1e-3` is far tighter than any behaviour
under test and far looser than float noise.
