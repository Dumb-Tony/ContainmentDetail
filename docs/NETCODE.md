# Netcode: the FishNet spike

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

## Recommendation

**Spike NGO next, and keep FishNet as the preferred destination.**

The argument for FishNet was never "it is the only option" — it was prediction
and reconciliation out of the box. That advantage is worth nothing while it does
not compile. NGO being first-party is not a small point given what just
happened: the thing that broke FishNet is Unity changing its own API, and
first-party code does not lag itself.

If NGO's prediction turns out to be materially worse, option 2 becomes the
sensible bridge — take the fork, ship the vertical slice, and move to upstream
FishNet when #1051 and #1052 land.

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
