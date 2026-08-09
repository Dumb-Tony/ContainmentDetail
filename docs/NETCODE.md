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

### Prediction, and the latency harness

`Core/Net/PredictionClient.cs` — **31/31 EditMode tests pass**, 10 of them under
simulated latency, jitter and loss.

This is the piece NGO does not ship, and the reason not shipping it costs little
here: prediction is a `Core`-side replay of unacknowledged inputs against the
last server-confirmed snapshot. No engine, no transport, no `MonoBehaviour`.

`Core.Tests/SimulatedLink.cs` is the harness. It is **tick-driven and seeded**,
not wall-clock and random — a latency test that sleeps is a flaky test, and a
red run that cannot be reproduced teaches nothing. Jitter genuinely reorders,
because out-of-order delivery is the case that quietly breaks naive
reconciliation.

`Core.Tests/PredictionUnderLatencyTests.cs` runs a client and a real
`WorldState` server across two lossy links in lockstep. Covered:

- zero RTT — prediction must be exact, correction ~0
- ~400ms RTT — the local player must not be able to tell
- jitter with reordering — must still converge
- 15% packet loss — must self-heal
- loss costs distance but not correctness — the client may end up behind the
  clean run, never ahead, because prediction inventing progress is the failure
  that matters
- the arena wall — where client and server most easily disagree and rubber-band
- pending inputs stay bounded by RTT rather than growing without limit
- `Reset` clears the stale ack, which would otherwise silently discard a new
  session's inputs

**Why loss self-heals:** `ackSeq` is a high-water mark, not a per-input
acknowledgement. A dropped input is never acked on its own, but a later ack
clears it along with everything older, so the client stops replaying a movement
the server never applied and converges on server truth.

### Still not covered

- **Two genuinely separate peers.** Host mode is one process; the latency
  harness is a model, not a socket. Neither proves the real transport.
- **Bandwidth.** Snapshots are full state with no delta encoding. That is the
  right order — measure first — but nothing has measured it yet.

### Prediction is wired

`NetworkedWorldHost` predicts the local player and draws it at tick rate.
**23/23 PlayMode and 31/31 EditMode.**

`ackSeq` rides in `PlayerSnap` rather than on the message, because a snapshot is
broadcast and an acknowledgement is meaningful only to the client it belongs to.
Four bytes per player buys each client the ability to reconcile from a shared
broadcast.

Only the local player is predicted. Remote players are drawn where the server
says — guessing at other people's input has no upside.

Wiring it up surfaced two defects that the earlier commit had shipped:

**Input was produced per frame, not per tick.** `SendInput` ran from `Update`,
so a 144Hz machine would queue nearly five times the input of a 60Hz one for the
same held key, overflow the server's bounded queue and diverge. The client now
has its own `TickService`. `InputIsProducedPerTickNotPerFrame` guards it.

**The client validated nothing.** The NaN guard lived only on the server RPC,
which runs *after* the client has already predicted locally — so a broken input
source poisoned this client's own view while the server stayed perfectly
correct. Unity caught it as `transform.position assign attempt ... is not valid`.
Both ends now guard independently.

A third, smaller: the local view updated only when a snapshot arrived, so it
showed local movement at the 15Hz wire rate. That is most of the benefit of
predicting thrown away. It now redraws every client tick.

### Two real peers, over a real socket

`Runtime/Net/HeadlessPeer.cs` and `Editor/Build/NetTestBuild.cs` build a
standalone player and run it twice — server and client, separate processes,
real UDP over loopback.

```
CLIENT  arrived at 2.21,1.48 (0.95m from crate-1)
        connected=True  lastTick=586  inputs=406
        predicted=2.213,1.476   confirmed=2.213,1.476
        pending=2  lastCorrection=0.0000  driftFromConfirmed=0.0000
```

Proven that host mode and the harness could not: input crosses a real socket and
moves the server's authoritative world, snapshots come back, the Core player id
is derived from the connection, and prediction agrees with the server exactly
with pending inputs bounded at 2.

```bash
Unity.exe -batchmode -quit -projectPath . -executeMethod ContainmentDetail.EditorTools.NetTestBuild.Build
Build/NetPeer/ContainmentDetail.exe -batchmode -nographics -logFile s.log -mode server -port 7777 -seconds 45
Build/NetPeer/ContainmentDetail.exe -batchmode -nographics -logFile c.log -mode client -port 7777 -seconds 8
```

The server must outlive the client. When it does not, acks stop, the client
free-runs, and its numbers look catastrophic while nothing is actually wrong.

Three things this cost, worth knowing before repeating it:

- **`StandaloneBuildSubtarget.Server` needs the Dedicated Server Hub module.**
  Not installed here, and not worth installing — an ordinary Player build
  launched with `-batchmode -nographics` is headless enough.
- **`EnableSceneManagement` must be on.** The world host is a scene
  `NetworkObject`; with scene management off the client never synchronises it,
  NGO tries to resolve it as a prefab, and every RPC afterwards throws
  "NetworkBehaviour must be spawned".
- **Walk by distance, not by duration.** A timed walk covered 25m against a
  3.6m target and parked the player in a corner clamped on both axes.

### Prediction measured over a real socket, under real conditioning

`com.unity.multiplayer.tools@2.2.10`, driven from `HeadlessPeer` via
`NetworkSimulatorPreset.Create`. Two runs of the same walk, one conditioned and
one clean as a control:

| | clean | 120ms delay / 30ms jitter / 5% loss |
|---|---|---|
| `peakLead` while moving | **0.420 m** | **2.660 m** |
| `peakPending` | 3 | 26 |
| settled `pending` | 2 | 16 |
| final position | 2.213, 1.476 | 1.980, 1.320 |

**`peakLead` is the measurement that settles it.** It is how far ahead of the
server's last confirmed position the client drew the player while moving. With
no prediction it would be zero in both columns; instead it scales 6.3x with
round-trip time. At 4.2 m/s, 2.66m is roughly 630ms of buffered movement, and
the clean run's 0.42m is roughly 100ms — one snapshot interval plus a tick.
Both are what the arithmetic says they should be.

`peakCorrection` stays at 0.0000, and that is the correct result rather than a
suspicious one. Client and server run the identical movement rules from
`Core`, and `ackSeq` is a high-water mark, so a lost input is dropped from the
replay once a later ack supersedes it instead of being fought over. The cost
shows up as distance: the conditioned run finished **shorter** (1.98 vs 2.21).

That is the same behaviour `LostInputCostsDistanceRatherThanCorrectness`
asserts in the EditMode suite, reproduced independently over a real socket. The
model and the measurement agree.

Two notes for anyone repeating it. `NetworkSimulator.IsAvailable` reads false
at `Start` and true once connected, so checking it too early is misleading —
the peer logs it at report time as `simulatorActive`, deliberately, because a
simulator that is present but inert is precisely how the old obsolete API
failed. And peaks must be sampled *while moving*: a settled player has nothing
left to correct, so reporting only final values measures convergence and calls
it prediction, which is how an inert predictor would look identical to a
working one.

### The Join click, proven

The co-op review left one documented gap: the client JOIN path — the real
front door's `StartClientSession`, the bind against an in-scene host
synchronized from a remote server, the rig and tablet on a peer whose
`ServerWorld` is null — ran only when a human clicked Join. It cannot run
in one process: NGO allows one `NetworkManager`, and two peers of an
in-scene NetworkObject cannot share one loaded scene.

So the two-process harness grew a second head. `NetTestBuild.BuildCoop`
builds the **committed** `GrayboxCoop.unity` — not a generated stand-in,
because the serialized `GlobalObjectIdHash` is exactly what client
synchronization keys on — and `CoopHarnessDriver` arms itself only in a
process launched with `-coopMode`, so the scene asset carries no harness
code and stays byte-identical to what a player runs.

```bash
Unity.exe -batchmode -nographics -quit -projectPath . -executeMethod ContainmentDetail.EditorTools.NetTestBuild.BuildCoop
Build/CoopJoin/ContainmentDetailCoop.exe -batchmode -nographics -logFile h.log -coopMode host -coopPort 7788 -coopSeconds 60
Build/CoopJoin/ContainmentDetailCoop.exe -batchmode -nographics -logFile j.log -coopMode join -coopPort 7788 -coopSeconds 50
```

The stamp, real UDP over loopback, both processes exiting 0:

```
JOIN  bound=True (in-scene host synchronized and seams bound)
      serverWorld=null on the client (correct)
      sessionMap=plant-room-b1
      seeded at 7.50,-7.50 kit=5/5 items
      tablet renders the replicated session
      extracted=True (round trip: intent up, snapshots back, verb honoured)
HOST  joiner=client-1 seated tick=63
      joiner extracted tick=77
      missionComplete=False with host in the field (correct)
```

The kit line is a gate, not a log: the driver compares what arrived
against the scene's own authored StartingKit length (the four-slice
review caught the first version passing on "non-empty", which would have
let a half-delivered kit through).

Every line is one of the review's unexercised claims, now exercised: the
committed identity soft-syncs (`bound=True` is impossible without the hash
matching), the authority boundary holds on a genuine client, the session
handshake arrives, snapshots seed prediction and deliver the scene's kit,
the welded tablet renders replicated state, and a verb round-trips. The
host's last line is the inverse guard: one operative leaving must not end
everyone's mission.

One timing lesson: the `SessionRpc` is sent the moment the server seats
the client, and NGO defers it until the target object finishes spawning
on the receiving end — asserting the session immediately after binding
races that deferral queue. The driver waits for it, as any client UI
implicitly does.

This run is on-demand (build + two processes), not part of the PlayMode
suite — the suite's committed-scene test covers the server half of the
sweep; this covers the client half over a socket.

### Still not covered

- **Bandwidth.** Snapshots are full state with no delta encoding. Right order —
  measure first — but nothing has measured it.
- **More than two peers.** Everything so far is one server and one client. The
  GDD targets 1-5, and snapshot cost grows with player count.
- **Real networks.** Loopback with artificial conditioning is not the internet,
  as Unity's own documentation is careful to say.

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
