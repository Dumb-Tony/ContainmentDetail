# Milestone 1 — status

GDD Milestone 1 ("Graybox Interaction Prototype") wants first-person movement
and interaction, inventory, tool placement, power, doors, simple injury, two
connected players in a graybox map, and a basic tablet with evidence logging.
Exit criterion: *"Two players can deploy, place a sensor, observe synchronized
data, and extract."*

## The exit criterion, verb by verb

| Verb | Status | Proven by |
|---|---|---|
| Deploy (two connected players) | **Done** | Two-process socket run (see [NETCODE.md](NETCODE.md)); PlayMode host-mode suite |
| Place a sensor | **Done** | Deploy/retrieve RPCs, server-validated; `DeployingSomethingNotCarriedIsRefused` |
| Observe synchronized data | **Done** | Evidence ledger replicated in snapshots; `ADeployedSensorsObservationsReachTheClient` |
| Extract | **Done** | Extraction zone + mission end; `ExtractionOverRpcEndsTheMission` |

**Stamped over a real socket.** Two processes, real UDP: the client deployed a
sensor by RPC, held still through the arming window (zero observations
arrived, as they should), moved for 0.7 s, and received the episode back
through snapshots:

```
RESULT observations=2
  seq=1 MotionStarted source=deployed-1 channel=motion duration=0
  seq=2 MotionEnded   source=deployed-1 channel=motion duration=20
```

Duration 20 ticks is 0.67 s at 30 Hz — the scripted movement was 0.7 s. The
observation can only originate in the server's simulation, so the arithmetic
agreeing across the wire is the criterion demonstrated end to end.

## Systems in place

- **Inventory** (GDD 9.2 slot layout), server-granted kit, broadcast per player
- **Deployables** — place/retrieve, range-validated, ownership-free (GDD 11.7),
  surviving owner disconnect
- **Evidence seed** — motion sensors with arming/hysteresis/rearm, episode-pair
  records, append-only ledger, server-only provenance, observations on the wire
  (design ran through a three-perspective panel + judge; see the commit
  message of `0f85a0c` for the load-bearing decisions)
- **Extraction** — zone, per-player leave, mission completion, order remembered
- **Equipment content as JSON** (GDD 20.6) with a refusing loader and a parity
  gate against the compiled-in fallback; items author `heatOutputCelsius` and
  the heat physics stays in code
- **The first anomaly, running** — the graybox-draught loads from
  `content/anomalies/graybox-draught.json` through a refusing parser into a
  compiled closed sense vocabulary (five senses; a JSON key may name a
  quantity, never an operator). It hunts heat, is fenced by floodlights above
  40C, banks against the gradient, and is sealed by a transit case while
  vulnerable. Replication is gated by thermal-imager coverage: no carrier in
  range, and its position never crosses the wire. It trips motion sensors like
  any other mover — subject identity stays in server-side provenance.
- **Stress (GDD 9.4, seeded ahead of Milestone 2)** — a restrained
  feedback meter, one quantized byte on the wire like the speed law. The
  GDD's own sources, hooked to systems that exist: darkness while the
  site is unpowered (suppressed inside a deployed floodlight's glow —
  restoring the circuit is the first relief), isolation when a squad
  splits past 12m (squads only; solo is not punished), unstabilized
  injury, the hunter inside the body-tell range, and a spike per landed
  contact. Relief per the GDD too: calm recovery doubled by regrouping or
  the extraction ring, treatment relieving the treated. Exactly ONE
  mechanical effect — a HIGH-band medic's kneel runs half again as long
  ("reduced fine motor steadiness") — and the restraint is pinned by
  absence: stress never slows movement and never touches the evidence
  ledger. Breathing audio, delayed callouts and peripheral presentation
  are stated sockets; there is no audio system to hang them on yet. Two
  GDD clauses are open sockets too, named in the code: "anomalous effects"
  as a source beyond direct exposure (no authored anomaly has one), and
  "anomaly-specific countermeasures" as bespoke relief (today containment
  ending the exposure source is the implicit version).
- **The field debrief (GDD 6.1 Phase H, seeded ahead of Milestone 2)** —
  mission completion replaces the HUD with the report on both transports:
  GDD 6.4's dimensions (graded where graybox systems exist, `NOT ASSESSED`
  with the reason where they don't), the Foundation-language assessment
  (Exemplary through Failed), and a pivotal-events timeline built from the
  ledger with its server-side provenance, the anomaly's own transition log,
  and the extraction ticks. Server-built; the rendered text ships once at
  mission end.

## Milestone goals not started

- ~~First-person movement~~ — done: mouse look with body-relative WASD,
  eye-height camera (that drops to the floor when you are downed), Tab
  overhead map toggle, crosshair, cursor capture. The simulation, wire and
  prediction are untouched — first person is a client-side change of basis,
  and a weld test pins the rotation to the simulation's own idea of forward.
  Aim-based interaction landed after it: all five proximity verbs prefer the
  target inside the facing cone, server-resolved from the player's own yaw —
  facing narrows choice among things in reach, never extends it, and falls
  back to nearest so a crate underfoot is never refused.
- ~~Doors and power~~ — done: one door on one circuit, obstacle collision in Movement (axis-separated, prediction-parity tested), power gating, toggles over RPCs.
- ~~Simple injury (GDD 9.3)~~ — done: the full 9.3 condition taxonomy as
  data; chill-contact as an authored capability (8-tick dwell window, 90-tick
  per-victim cooldown, compounding Serious→Critical); one quantized speed
  byte as the replicated law of motion, adopted snapshot-tick-gated by
  prediction; a 3-second kneel treatment channel that stabilizes-not-erases
  and consumes the trauma kit on completion only; the escapability invariant
  (Critical 50% = 2.10 m/s > drawn 2.0 m/s) pinned by a content-vs-config
  test. Downed & rescue (9.5) landed in that reserved socket — third contact
  downs, every verb refuses server-side, a teammate's kneel revives — and
  the drag verb completes the set: a body outranks a box on E, the drag law
  (55%, still faster than the drawn anomaly's 2.0 m/s — a rescue that
  cannot outrun the cause is a trap) rides the same replicated speed byte
  min-combined, a dragger who goes down drops the casualty, a revived
  casualty stands out of the drag, and a dragger in the extraction ring
  sends the casualty through first. Missing and Dead remain socketed:
  nothing in the graybox kills or relocates players yet, and saying so
  beats faking it.
- ~~A graybox map beyond the flat arena~~ — done: **plant-room-b1**, the
  graybox-draught incident site (dock, dogleg stairwell, fence-width service
  corridor, sealed plant room with the designed unpowered long way round, a
  generator room powering both doors). Compiled map data injected at world
  construction; the default arena fixture is untouched; connectivity proven
  by flood-fill; every mission beat is a deterministic test; the playable
  scene runs it. Map #2 fired the recorded pipeline trigger: **maps are
  content now** (`content/maps/*.json`, refusing parser + a validator that
  flood-fills reachability before a map can become anyone's mission), the
  plant room's JSON twin is parity-welded to the compiled original, and
  **cold-storage-l2** — 4.2m aisles one floodlight cannot seal, a two-step
  power chain behind a stuck office door — is the first content-only site,
  playable via its own committed scene. Co-op stays on the plant room:
  clients do not load map content yet, and saying so beats implying it.
- ~~The field tablet UI~~ — done, graybox edition: Q raises an in-world
  overlay with the evidence log (raw facts with mission-clock timestamps and
  reliability tags, rendered by a tested pure formatter), a medical readout
  (conditions, the speed law, downed, treat progress) and the mission line.
  The world keeps ticking while you read — someone should be watching the
  corridor.

**Every Milestone 1 goal now has a running implementation**, including the
second-player pass: `GrayboxCoop.unity` runs the plant room over the real
netcode with a Host/Join menu, the first-person rig and tablet bound through
the same seams the single-player scene uses, session death handing the menu
back, and the in-scene host's cross-peer identity committed into the asset.
The client-join path is proven by the two-process harness — the committed
scene built standalone, host and joiner over a real socket, the joiner
binding against the synchronized in-scene host, receiving the session and
kit, and extracting; the stamped run is in [`NETCODE.md`](NETCODE.md).
What remains before calling the milestone closed is polish.

## Test totals

222 EditMode + 104 PlayMode = **326 tests**, all headless, all green. Every
substantive slice — the anomaly, the injury system, downed/rescue and the
map, first-person + tablet, the co-op front door, the
debrief/join-harness/aim/drag batch, and stress — has been through a
20+-agent adversarial review (14, 13, 11, 6, 14, 23 and 15 confirmed
findings respectively, latent Core bugs among them); every confirmed finding
is fixed and pinned by a test. Carry encumbrance (GDD 9.2) is closed: a crate carrier
moves at 75%, min-combined with the injury law through the same replicated
speed byte.
