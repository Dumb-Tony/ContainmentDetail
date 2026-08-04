# Netcode

**Decision: Netcode for GameObjects.** Not as a compromise — see
[the architecture argument](#why-ngo-fits-this-project-better-than-it-looks),
which is the part that actually changed my mind.

| | FishNet 4.7.2 | NGO 2.13.1 |
|---|---|---|
| Compiles on Unity 6.5 | **No** — 48 `CS0619` errors | **Yes** — 0 errors |
| Built-in prediction | Yes | No, building blocks only |
| First-party | No | Yes |
| Cost to install here | blocked | 21/21 tests still green |

---

## The NGO spike

Installed `com.unity.netcode.gameobjects@2.13.1` from the Unity registry.
`Unity.Netcode.Runtime.dll` compiled at 670 KB, zero errors, and all 21 EditMode
tests still pass. `ContainmentDetail.Core.dll` references neither `UnityEngine`
nor `Netcode` — adding a networking library did not touch the boundary, which is
the whole point of having one.

### What NGO does and does not give you

It does **not** ship client-side prediction and reconciliation. Unity's own
documentation is direct about it: *"Netcode for GameObjects doesn't have a full
implementation of client-side prediction and reconciliation."*

What it provides instead is `AnticipatedNetworkVariable` and
`AnticipatedNetworkTransform` — primitives that separate the authoritative value
from the value shown to players. History tracking, correction detection and
resync are left to the developer. There is no input replay and no rollback;
Unity's docs list deterministic rollback under techniques *not* relevant to NGO.

On paper that is a clear loss against FishNet.

### Why NGO fits this project better than it looks

FishNet's built-in prediction assumes the thing being predicted is Unity state —
`NetworkBehaviour` fields, transforms, rigidbodies. It reconciles *its own*
representation.

This project's simulation is not Unity state. `ContainmentDetail.Core` owns a
plain C# `WorldState` that knows nothing about the engine, and the prediction
algorithm it needs is already designed and already tested:

- inputs are queued and consumed one per tick, from a bounded queue
- the client keeps unacknowledged inputs and replays them from the last
  server-confirmed position
- the resulting error is eased rather than snapped, unless it is large

That is exactly what the retired browser prototype did, and its rules survive in
`WorldState` today. Replaying it is not novel work — it is re-expressing a
tested algorithm on top of a different pipe.

So the requirement is not "give me prediction". It is "move bytes reliably, tell
me the tick, and tell me who owns what". NGO does all three. FishNet's headline
feature would be fighting our architecture rather than serving it, because it
wants to own a simulation that `Core` already owns.

**This inverts the earlier recommendation, and it should.** The FishNet argument
in [NATIVE_ENGINE.md](NATIVE_ENGINE.md) was made before `Core` existed as a
compiled, tested boundary. It was right for a project whose simulation lived in
`MonoBehaviour`s. It is not right for this one.

### What would justify revisiting

- NGO's `AnticipatedNetworkVariable` proving unusable for a non-Unity simulation
  once wired for real.
- Prediction under simulated latency turning out to need more than the browser
  prototype's algorithm.
- FishNet merging #1051 and #1052 *and* a measured reason to prefer it.

### Wired

`Runtime/Net/NetworkedWorldHost.cs` — **19/19 PlayMode tests pass**, 8 of them
covering the networked path in host mode.

Only the server owns a `WorldState`; `ServerWorld` is null on a pure client and
that is deliberate. Clients send movement intent by RPC and receive snapshots.
The trust boundary is `SenderClientId`: the Core player id is derived from the
connection, never from the payload, so a client cannot submit input as somebody
else. Non-finite input is dropped at the edge rather than clamped, because one
NaN poisons every later comparison silently.

`Core` still references neither `UnityEngine` nor `Netcode`.

**What host-mode testing cannot prove**, listed rather than assumed:

- Two genuinely separate peers. Host mode is server and client in one process.
- Anything about latency. Everything so far is a zero-RTT loopback, where
  prediction has nothing to correct.

### Next

Client prediction, as a Core-side replay of unacknowledged inputs against the
last server-confirmed snapshot — the algorithm the browser prototype ran and the
one thing it never tested under load. It needs a simulated-latency harness
first; without one, prediction code that does nothing looks identical to
prediction code that works.

---

## The FishNet spike

**Result: FishNet does not compile on Unity 6.5. Blocked, not rejected.**

Spiked 2026-08-04 against Unity `6000.5.4f1`. FishNet was the recommendation in
[NATIVE_ENGINE.md](NATIVE_ENGINE.md) for one narrow reason — it ships client-side
prediction with reconciliation, which is exactly the code the browser prototype
never got to test under latency, and exactly the code that is easy to get wrong.
That reasoning still holds. The blocker is unrelated to it.

## What happened

Installed cleanly via UPM git URL and resolved into the lockfile:

```
com.firstgeargames.fishnet
https://github.com/FirstGearGames/FishNet.git?path=Assets/FishNet
version 4.7.2, min Unity 2021.3
```

Then failed to build with **48 `CS0619` errors**, all from two APIs:

```
Runtime/Observing/NetworkObserver.cs(161,38)
    'Object.GetInstanceID()' is obsolete
Runtime/Serializing/SceneComparer.cs(15,20)
    'SceneHandle.implicit operator' is obsolete
```

## This is not FishNet's fault

Unity 6.5 escalated two deprecations from warning to **error**:

- `Object.GetInstanceID()` → `GetEntityId()`
- the implicit `int` → `EntityId` cast on `Scene.handle`, removed

That broke a large slice of the package ecosystem at once — UniVRM, Cesium for
Unity, Animancer, ParticleEffectForUGUI, several Unity-MCP plugins, and by
Unity's own issue tracker the Behavior package and the URP sample project.

FishNet's newest release is **4.7.2R, published April 2026**, which predates the
escalation.

## Where the fix is

Not merged, and it has been sitting a while:

| | Opened | State |
|---|---|---|
| Issue #1050 "Doesn't support Unity 6.5" | 22 Jun 2026 | open |
| PR #1051 — `GetInstanceID` → `GetEntityId`, validated on 6000.5.0f1 | 22 Jun 2026 | open |
| PR #1052 — `Scene.handle` migration, tested on 6000.5 and 6000.0 | 25 Jun 2026 | open |
| Issue #1055 — same failure reported again | 1 Jul 2026 | open |

Two community PRs exist that claim to fix exactly this, both validated against
the Unity version in use here, both unmerged after roughly six weeks.

## Options

**1. Wait.** The fix is written; it needs a maintainer to merge it. FishNet's
release cadence was roughly monthly through early 2026, so this is plausibly
weeks away — but the PRs are already six weeks old and that is not a schedule
anyone here controls.

**2. Point the git URL at a fork with the PR applied.** Immediately unblocking,
and reversible. The cost is depending on a stranger's fork of the networking
layer until upstream merges — acceptable for a spike, poor for production.

**3. Spike Netcode for GameObjects instead.** First-party, so it tracks Unity's
own API breaks by construction — which is precisely the failure mode that just
bit us. NGO's prediction story is weaker than FishNet's and would need its own
evaluation. Note NGO and FishNet **cannot coexist** in one project; installing
one means removing the other.

**4. Downgrade to Unity 6000.0 LTS.** FishNet works there. Rejected as a
suggestion: six other projects on this machine are on 6000.5.4f1, and moving a
whole project to dodge one dependency inverts the priority.

## Outcome

Option 3 was taken and NGO won on its own merits, not just on availability —
see the NGO section above. NGO being first-party also stopped mattering as a
tiebreaker and started mattering as a principle: the thing that broke FishNet
was Unity changing its own API, and first-party code does not lag itself.

Options 2 and 4 stay on the shelf. If NGO's prediction disappoints once wired,
pointing the git URL at a fork with #1051 applied is a working bridge.

## What this cost

Nothing structural, which is the point of a spike. No game code was written
against FishNet, so nothing needed unwinding. `Core` never learns about netcode
at all — the boundary means the networking decision touches `Runtime` and stops
there.

The project was returned to a building state with all tests green; the only
trace left is this document.

## Reproducing

```bash
# add to unity/Packages/manifest.json dependencies, then delete
# Packages/packages-lock.json to force a real re-resolve — Unity will otherwise
# restore from cache and silently ignore the edit
"com.firstgeargames.fishnet": "https://github.com/FirstGearGames/FishNet.git?path=Assets/FishNet"
```

Note the package key must be `com.firstgeargames.fishnet`. A wrong key still
clones the repo but never registers the package, which looks like a silent
no-op.
