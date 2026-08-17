# Containment Detail — Unity

Unity 6 (`6000.5.4f1`). The production target. The browser prototype that
seeded the rules here is retired — see
[`../docs/BROWSER_PROTOTYPE.md`](../docs/BROWSER_PROTOTYPE.md).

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

Two suites. EditMode covers `Core` with no engine involved; PlayMode covers
`WorldHost`, which only exists once a MonoBehaviour is ticking.

```bash
"/c/Program Files/Unity/Hub/Editor/6000.5.4f1/Editor/Unity.exe" -runTests -batchmode -nographics -projectPath . -testPlatform EditMode -testResults edit.xml -logFile edit.log
```

```bash
"/c/Program Files/Unity/Hub/Editor/6000.5.4f1/Editor/Unity.exe" -runTests -batchmode -nographics -projectPath . -testPlatform PlayMode -testResults play.xml -logFile play.log
```

Current: **222 EditMode** (~3s) and **104 PlayMode** (~50s).

## Playing it

Open **`Assets/Scenes/Graybox.unity`** and press Play. The scene is one
bootstrap object; the map (**plant-room-b1**, the graybox-draught incident
site), world, content (equipment roster and the anomaly, loaded through the
real refusing parsers) and camera are all built on Play from simulation
state, so the scene can never drift from what Core runs. You spawn on the
loading dock; the stairwell in the south-west is the only unpowered way into
the service corridor, the generator switch in the LP room powers both doors,
and the draught is latent in the plant room's cold corner. It plays in
first person: click to capture the mouse, look around, WASD moves relative
to where you face; Tab flips to the overhead map view, Esc releases the
cursor. Other controls are on the in-game HUD: E grab/release, 1–6 deploy
by inventory slot, R retrieve, T door, G switch, H treat self, X extract.
Verbs prefer what you face: with two things in reach, the nearest one you
are roughly facing wins over anything behind you (a 120° cone,
server-resolved from your yaw — facing narrows choice, never extends
reach, and inside the cone nearest still wins). A downed teammate outranks a crate
on E — E drags them (55% speed, the body trails behind you), E again
releases, and X in the extraction ring sends the casualty through first.
The HUD's stress line (GDD 9.4) climbs in the unpowered dark, when the
squad splits up, when you are hurt, and when the draught is close;
restore power, regroup, treat and it recovers. At HIGH, a medic's kneel
takes half again as long — that is stress's only mechanical tooth.

**Maps are content.** `content/maps/*.json` load through a refusing
parser and a validator that demands the compiled maps' own rules — the
extraction disc fully inside the movement clamp, and flood-fill
certificates: extraction reachable with every door closed, every switch
reachable with doors open. A map that cannot be finished is refused
before it becomes anyone's mission. The compiled registry keeps the
arena (test fixture) and plant-room-b1 (the committed scenes' map);
content cannot shadow their ids, and the plant room's JSON twin in
`content/maps/reference/` exists so a parity test can prove the format
carries a real site exactly. **Containment Detail → Create Cold Storage
Scene** writes `Assets/Scenes/GrayboxColdStorage.unity` — map #2,
**cold-storage-l2**: four 4.2m aisles one floodlight cannot seal (the
plant room's single-tripod fence needs two here, or a flank), and a
two-step power chain whose second switch sits inside the office the
first switch unlocks. Single-player only for now: co-op clients resolve
session maps against the compiled registry and do not load map content
yet.
Extracting hands you the overhead map table, and the mission completing
replaces the HUD with the field debrief — the Phase H report, graded on
GDD 6.4's dimensions with the operation's pivotal events on the mission
clock. Regenerate the scene any time via
**Containment Detail → Create Graybox Scene**.

### Co-op

**Containment Detail → Create Co-op Graybox Scene** writes
`Assets/Scenes/GrayboxCoop.unity`: the same plant room over the real netcode.
Open it, press Play, click **Host**; a second editor or build opens the same
scene and clicks **Join** (address defaults to 127.0.0.1). The first-person
rig, verbs and tablet bind to the networked host through the same seams the
single-player scene uses — the eye rides client prediction, the tablet reads
replicated snapshots through the same formatter.

Two caveats, stated because papering over them is how netcode lies:

- **The Join click is proven by the two-process harness, on demand.** The
  PlayMode suite drives Host (including loading the committed scene through
  NGO's real in-scene spawn sweep); the client half runs over a real socket
  via `NetTestBuild.BuildCoop` + `CoopHarnessDriver` — the committed scene,
  byte-identical, with the driver arming itself from `-coopMode` on the
  command line. The stamped run (bind, session, kit, tablet, extraction
  round-trip) is in [`../docs/NETCODE.md`](../docs/NETCODE.md). It is a
  build-and-run, not part of the suite — rerun it when the join path or the
  scene changes.
- **Everyone joins on the same committed scene generation.** Regenerating the
  scene mints a new identity for the in-scene NetworkObject (fresh fileIDs
  under the same scene GUID), and peers whose scenes disagree about that
  identity cannot soft-sync. Regenerate deliberately, commit the result, and
  make sure every peer is on it.

In the editor: **Window > General > Test Runner**.

### Batchmode discipline

Three rules, each learned by hitting it:

**One Unity at a time.** A stale instance keeps the project lock and the next
run dies almost immediately with return code 1 and a ~1KB log that explains
nothing. Always pre-flight:

```bash
powershell "Get-Process | Where-Object { $_.ProcessName -match '^Unity' -and $_.ProcessName -ne 'Unity Hub' } | Stop-Process -Force" && rm -f Temp/UnityLockfile
```

Note the Editor being open counts. Batchmode and a running Editor are mutually
exclusive.

**Wait for the artefact, not the exit code.** The shell frequently returns while
Unity is still importing, so a `results.xml` check immediately after the command
reports a false negative. Poll for the file, with a fallback for the process
disappearing without writing one.

**Never pass `-quit` alongside `-runTests` or `-executeMethod`.** It races the
run and the editor exits before results are written.

## Headless screenshots

`Editor/Screenshot/` renders the simulated world to a PNG from batchmode, with
no editor window. It exists because an agent working headlessly cannot
otherwise tell whether a scene looks right, and it doubles as the mechanism for
catching visual regressions in CI.

The geometry is **not** decorative. `GrayboxSceneBuilder` places crates and
players from a live `WorldState` snapshot, so the image is a view of what `Core`
computed. If the simulation is wrong, the picture is wrong in the same way.

```bash
"/c/Program Files/Unity/Hub/Editor/6000.5.4f1/Editor/Unity.exe" -batchmode -projectPath . -executeMethod ContainmentDetail.EditorTools.HeadlessScreenshot.Capture -cdOut shot.png -cdTicks 26 -cdGrab -logFile shot.log
```

| Flag | Meaning |
|---|---|
| `-cdOut` | output PNG path |
| `-cdWidth` / `-cdHeight` | resolution, default 1280x720 |
| `-cdTicks` | simulation ticks to run before rendering; 26 walks onto crate-1 |
| `-cdGrab` | attempt a grab after walking |

### Three things that will waste your time

**Do not pass `-nographics`.** Rendering needs a graphics device. With it you
get a black frame and no error.

**Do not pass `-quit`.** It races `-executeMethod`; the editor exits before the
file is written. `Capture` calls `EditorApplication.Exit` itself.

**One Unity at a time.** A stale batchmode instance keeps the project lock, and
the next run dies almost immediately with return code 1 and a ~1KB log that
says nothing useful — the real reason never appears. Check first:

```bash
powershell "Get-Process | Where-Object { $_.ProcessName -match '^Unity' -and $_.ProcessName -ne 'Unity Hub' }"
```

If the run died, `Temp/UnityLockfile` is usually still there. Kill the stale
processes and delete it. Note that a failed launch can also leave asset-import
workers behind, which hold the lock on their own.

## Layout

```
Assets/ContainmentDetail/
  Core/          asmdef, no UnityEngine — the rules
    Sim/         WorldState, Movement, TickService, SimConfig, entities
    Items/       ItemDefinition, ItemCatalog, Inventory (GDD 9.2 slots)
    Evidence/    ObservationRecord, EvidenceLedger, MotionSensorSystem
    Net/         PredictionClient
  Core.Tests/    asmdef, Editor-only, references Core — 93 tests
  Runtime/       UnityEngine: hosts, view binder, input, content loading
    Net/         NetworkedWorldHost, NetSnapshot, HeadlessPeer
    Content/     EquipmentContent — JSON roster loader (refuses bad content)
  Runtime.Tests/ asmdef, PlayMode — 44 tests
  Editor/        asmdef, Editor-only
    Screenshot/  headless render harness + Core<->Unity vector bridge
    Build/       NetTestBuild — two-peer standalone builder
```

`WorldHost` owns the authoritative `WorldState` and mirrors it into GameObjects.
That direction is the rule, and `ViewsCannotWriteBackIntoTheSimulation` makes it
falsifiable: shoving a view 50 metres must not move the simulated crate, and the
view must be corrected on the next sync. Views also carry no colliders — a
collider implies the object is physics-simulated, and it is not.

When netcode arrives it takes over deciding *when* to tick and *who* may send
input. The ownership rule does not change.

`CoreVectorBridge` is the only place `System.Numerics.Vector3` and
`UnityEngine.Vector3` meet. That friction is the cost of the `Core` boundary and
it is deliberate — every conversion is a spot where engine types could leak
inward, so they go through one auditable file rather than scattered inline
casts.

## Ported, not reinvented

`Core/Sim/WorldState.cs` began as a port of the retired browser prototype's
`world.ts` (intact in git history at `66b79ae`), whose behaviour was proven by
14 deterministic tests and a 12-check wire-protocol smoke test. The rules
carried over on purpose, including the ones that were bugs first:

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
