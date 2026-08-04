# The browser prototype (retired)

Retired 2026-08-04, when Unity became the production target. The code is gone
from the working tree; it is intact in git history at **`66b79ae`**, the last
commit that contains it.

```bash
git show 66b79ae:containment-detail/src/server/world.ts
git checkout 66b79ae -- containment-detail/src   # to bring it back
```

## Why it was retired

Not because it failed. It did exactly its job and then the job ended.

GDD 20.1 chose a browser prototype, and GDD 20.11 deferred the native question
until after the vertical slice. Asking that question early landed on Unity
([NATIVE_ENGINE.md](NATIVE_ENGINE.md)), which made the browser client throwaway
by definition.

Keeping it would have meant the same rules living in two languages with two
independent test suites and nothing to catch them drifting. Two implementations
of one ruleset is a bug factory, and the cheaper of the two to lose was the one
that cannot ship to Steam.

The `spike/` directory went with it. It compared Babylon against Three, which
only matters if the client runs in a browser.

## What it proved

It met Milestone 0's engineering exit criterion — *"one client can connect to a
server and manipulate a replicated object"* — and was verified, not assumed:

- 14 deterministic simulation tests
- 12 wire-protocol checks over a real socket, order-independent across runs
- typecheck clean under `strict`, `noUncheckedIndexedAccess`,
  `exactOptionalPropertyTypes` and `verbatimModuleSyntax`

## What survived it

All of this is now in `unity/Assets/ContainmentDetail/Core/`, and every rule
below was carried over deliberately rather than reinvented:

- **Inputs are consumed, not repeated.** A client that stops sending stops
  moving. The alternative sends a throttled or backgrounded client sliding
  across the map unattended.
- **One input per tick, from a bounded queue.** Refresh rate cannot buy
  movement, and nobody banks a burst by going quiet then flooding.
- **Range is validated server-side**, against the server's position for the
  player, never one the client supplied.
- **Rename is separate from add.** Reusing the add path reset `Carrying` while
  the crate kept `HeldBy`, stranding it permanently. That was a real bug, found
  by reading rather than running.
- **The simulation owns no I/O.** `world.ts` had no sockets, timers or JSON in
  it, which is the only reason its tests existed — and the reason they ported
  to C# intact. `Core.asmdef` enforces the same boundary now with
  `noEngineReferences`.

Also carried over: the arithmetic. Crate positions, player speed, interact
range, carry offset and the 26-tick walk to crate-1 are identical in both, which
is why the ported tests could assert the same numbers.

## What it cost to learn twice

Nothing, and that is the point. Every rule above was cheap to discover in
TypeScript and would have been expensive to discover in Unity with netcode
attached. The prototype was a place to be wrong quickly.

## Bundle measurement, for the record

The retired `spike/` measured one thing worth keeping. Same scene, deep named
imports on both sides so tree-shaking got a fair run:

| | Three 0.185.1 | Babylon 9.19.0 |
|---|---|---|
| Raw | 507.5 kB | 1,601.4 kB |
| Gzipped | 127.3 kB | 376.4 kB |

Frame time was never measured — it needs a compositing browser, which the
development environment could not provide. See [ENGINE_SPIKE.md](ENGINE_SPIKE.md).
