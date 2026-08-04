# Unity project structure

Sketch for Unity 6 (`6000.5.4f1`, matching the editor already installed). Not
scaffolded — this is the shape to build into, with the decisions that are
expensive to reverse called out.

## The one decision that matters

**`Core` must not reference `UnityEngine`.**

Every rule the game runs on — anomaly state machines, trigger evaluation,
containment integrity, the evidence ledger, incident pressure, the objective
graph — lives in an assembly that does not know Unity exists. It uses
`System.Numerics.Vector3`, not `UnityEngine.Vector3`.

This is the lesson from the browser prototype restated. `world.ts` had no
sockets, no timers and no JSON in it, and that is the only reason 14
deterministic tests could exist at all. The same boundary in Unity buys:

- Tests that run in milliseconds on CI with no editor, no GPU, no play mode —
  exactly the deterministic simulation tests GDD 21.4 asks for.
- Rules that survive an engine change. If Unity is ever wrong, `Core` ports.
- Fast compiles. `Core` recompiling does not touch scenes or prefabs.

The temptation will be to reach for `MonoBehaviour` because a rule needs a
position. Resist it: the server mirrors authoritative positions into `Core`
each tick, and range checks happen there. That is exactly how grab range is
validated in `world.ts`, and it is why the check cannot be spoofed by a client.

## Tree

```
containment-detail-unity/
  Assets/
    ContainmentDetail/

      Core/                          asmdef — NO UnityEngine, NO netcode
        Anomaly/
          AnomalyDefinition.cs       deserialised from content JSON
          AnomalyStateMachine.cs
          TriggerEvaluator.cs
          ConstraintSet.cs
        Containment/
          ContainmentEvaluator.cs    integrity conditions, GDD 8.4
          ProcedureVerb.cs           the 11 verbs, GDD 8.3
          CustodyState.cs
        Evidence/
          EvidenceLedger.cs          raw observations before interpretation
          Observation.cs
          Hypothesis.cs
        Pressure/
          IncidentDirector.cs        GDD 5.4 — may choose timing, never invent powers
        Mission/
          MissionStateMachine.cs     the phase graph, GDD 20.7
          ObjectiveGraph.cs
          DebriefScorer.cs           the nine dimensions, GDD 6.4
        Sim/
          WorldState.cs              the direct descendant of world.ts
          TickService.cs             fixed step, independent of Unity's physics rate
          MoveIntent.cs              shared by server sim and client prediction

      Core.Tests/                    asmdef — references Core only. Fast, headless.

      Runtime/                       asmdef — UnityEngine + netcode
        Net/
          SessionServer.cs           owns the tick, drives Core
          ClientPrediction.cs
          SnapshotSync.cs
        Player/
          PlayerMotor.cs
          Interactor.cs
          Inventory.cs               GDD 9.2 slots and encumbrance
          Conditions.cs              trauma, bleeding, exposure, stress
        Equipment/
          Tool.cs                    base contract: ask a question, or hold a condition
          Detection/                 thermal, EM, motion, audio, dosimeter
          Containment/               barriers, anchors, lures, transit cases
          Support/                   trauma kit, power pack, drone
        World/
          InfrastructureNode.cs      power, doors, ventilation, alarms
          Zone.cs
          NpcAgent.cs
        Presentation/
          AnomalyView.cs             binds Core state to model, VFX, audio
          InstrumentVision.cs        thermal and alternate-spectrum render modes
        UI/
          FieldTablet/               briefing, evidence, hypothesis board, planner
          Hud/

      Editor/                        asmdef — editor only
        ContentValidation/           schema validation at build, GDD 20.8
        AttributionAudit/            fails the build on an unrecorded SCP asset
        AnomalyAuthoring/            inspector over the anomaly JSON

      Content/StreamingAssets/       synced from ../content, never hand-edited here
      Art/  Audio/  Scenes/  Prefabs/
```

## Assembly definitions

`Core.asmdef` — the important one. No references at all:

```json
{
  "name": "ContainmentDetail.Core",
  "references": [],
  "autoReferenced": false,
  "noEngineReferences": true
}
```

`noEngineReferences: true` is the part that enforces this. Without it the rule
is a convention someone breaks in month three; with it, the compiler refuses.

`Core.Tests.asmdef`:

```json
{
  "name": "ContainmentDetail.Core.Tests",
  "references": ["ContainmentDetail.Core"],
  "optionalUnityReferences": ["TestAssemblies"],
  "noEngineReferences": false
}
```

`Runtime.asmdef` references `ContainmentDetail.Core` plus the netcode package.
`Editor.asmdef` references both and sets `"includePlatforms": ["Editor"]`.

## Content stays JSON

`content/` remains the source of truth, outside the Unity project, exactly as
it is now. A build step validates it against the schemas and copies it into
`StreamingAssets`.

Not ScriptableObjects. They are the Unity-idiomatic answer and they are wrong
here: GDD 20.6 asks for versioned JSON validated at build and load, GDD 15.3
requires a revision snapshot per adapted article, and both want content that
diffs in review and can be authored outside the editor. ScriptableObject YAML
does none of that well.

If profiling later shows JSON parsing at load is a real cost, bake JSON into
ScriptableObjects as a build artefact. Keep the JSON authoritative.

## Netcode

**Spiked, and blocked.** FishNet was the pick — it ships the client-side
prediction and reconciliation this game needs — but it does not compile on
Unity 6.5, because Unity escalated two API deprecations to hard errors and
FishNet's latest release predates them. Fixes exist as unmerged community PRs.

Full finding and the four options: [NETCODE.md](NETCODE.md). Current
recommendation is to spike Netcode for GameObjects next while keeping FishNet
as the preferred destination.

Whichever wins, the boundary holds: netcode replicates, `Core` decides. That is
also why the spike cost nothing — no game code was written against FishNet, and
`Core` never learns a networking library exists.

## Editor tooling worth building early

Two build-time gates that turn GDD prose into something that fails a build:

**Attribution audit.** GDD 25.8 says an Incident Package cannot reach content
lock without a complete attribution record. That is a checklist a human forgets.
Walk `content/anomalies/*.json`, and for any with a non-null `licensingRecordId`
confirm the record exists, is complete, and every referenced asset has
provenance. Fail the build otherwise.

**Schema validation.** Already specified in GDD 20.8 step 2. Validate every
content file against its schema, verify cross-references resolve, and confirm
procedure reachability. The graybox anomaly already exercises this; writing it
is what exposed a schema description narrower than its own enum.

## Against the milestones

| Milestone | What exists |
|---|---|
| **1** Graybox interaction | `Core/Sim`, `Runtime/Player`, `Runtime/Net`, one graybox scene. Two players deploy, place a sensor, extract. |
| **2** Containment proof | `Core/Anomaly`, `Core/Containment`, `Core/Evidence`, 6–8 tools, the field tablet, one full procedure with recovery. Four players. |
| **3** Vertical slice | One polished map, four-room base, three incident packages, `Core/Mission` debrief, progression, accessibility baseline. |
| **4** Production alpha | `Editor/AnomalyAuthoring` matures so designers add incidents without engineering. Three environment families, 6–8 anomalies. |

Milestone 1 is smaller than it looks, because the rules it needs are already
written and tested in TypeScript. The port is mechanical; the design is done.

## What not to do

- **Do not put anomaly logic in `MonoBehaviour`.** It is the single change that
  would make the deterministic tests impossible, and it will feel natural every
  single time.
- **Do not trust the client.** Range, line of sight, ownership, timing, and
  state prerequisites are all server-side (GDD 20.9). The browser prototype
  refuses an out-of-range grab and drops a malformed packet; keep that.
- **Do not drive the sim from `FixedUpdate`.** Give `Core` its own accumulator
  so the simulation rate is independent of the physics timestep and unaffected
  by `Time.timeScale`.
- **Do not start with HDRP** unless atmosphere is proven to need it. URP hits
  the GDD 16.6 target more easily and the switch later is survivable; the
  reverse is less so.
