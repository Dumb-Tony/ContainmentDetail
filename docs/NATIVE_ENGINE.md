# Native engine: Unity, Unreal, or Godot

GDD 20.1 picks a browser prototype and 20.11 defers the native question until
after the vertical slice. This is that question asked early, because the answer
changes what the browser work is worth.

**Recommendation: Unity.** Reasoning below, along with what it would cost to be
wrong.

## What the GDD actually demands of an engine

Only some requirements discriminate between these three. These do:

1. **Server-authoritative multiplayer for 1-5 players** with prediction and
   reconciliation (GDD 20.3, 20.4, 20.9). Central, not incidental.
2. **Layered upper-body animation** — carry poses over locomotion, downed and
   dragged states, two-person carries (GDD 9.1, 9.2, 9.5).
3. **Atmospheric first-person lighting** — many dynamic lights, real darkness,
   volumetrics (GDD 16.2).
4. **Instrument vision as a render mode** — thermal, UV, alternate spectrum
   (GDD 10.2). Post-process work, and a core mechanic rather than a garnish.
5. **A content pipeline designers can drive without engineers** (Milestone 4).
6. **Sustainable cadence for a small team.** GDD 24 rates content volume
   exceeding team capacity as a Critical risk.

## Unity — recommended

**The strongest argument is precedent.** The two closest commercial analogues
to this design — *Phasmophobia* and *Lethal Company* — are both Unity, both
co-op first-person horror, and both were built by very small teams. One of them
by a single developer. That is not a coincidence of taste: it means every hard
problem this project will hit has been solved in Unity by a team this size,
and the solutions are documented.

Against the list above:

- **Networking:** Netcode for GameObjects is viable, and FishNet and Mirror are
  mature, free, and proven in exactly this genre. Prediction and reconciliation
  are provided rather than hand-rolled.
- **Animation:** avatar masks and layered state machines do upper-body carry
  directly. This is the requirement most likely to be underestimated, and it is
  where Unity is strongest relative to Godot.
- **Lighting:** URP covers it. HDRP if atmosphere justifies the cost.
- **Instrument vision:** renderer features and replacement shaders; standard.
- **Content pipeline:** the anomaly JSON schema deserialises to C# directly, or
  becomes ScriptableObjects. Little rework.
- **Ecosystem:** the asset store is a genuine multiplier at this team size.

**Against it:** Unity's 2023 Runtime Fee announcement did real damage to trust
even though it was withdrawn. Verify the current licensing terms directly
before committing — do not take any summary, including this one, as current.

**Already installed:** Unity 6 (`6000.5.4f1`), with six existing Unity 6
projects on this machine. Familiarity is not a tiebreaker here, it is most of
the argument — GDD 24 rates team capacity as the Critical risk, and an engine
already in hand costs nothing to learn.

Structure sketch: [UNITY_STRUCTURE.md](UNITY_STRUCTURE.md).

## Unreal 5 — better on paper, worse in practice here

Unreal is the *better technical fit* for two of the six requirements, and it is
not close. Its replication model was built for authoritative multiplayer
shooters; Lyra is effectively a co-op FPS reference implementation. Lumen and
volumetric fog would give this game atmosphere the others need work to match.

It loses on the requirement that decides the project: sustainable cadence for a
small team. C++ iteration, long compiles, heavyweight tooling, and a systemic
data-driven anomaly framework that gets unpleasant in Blueprints. GDD 24 already
flags scope against team capacity as Critical, and Unreal spends that budget
before any content exists.

Choose Unreal if the team grows past a handful of people with engine
experience, or if visual fidelity becomes the product's differentiator. Neither
is true today.

## Godot 4 — third for this specific game

No licence, no royalty, no vendor risk, and genuinely pleasant to work in. It
loses on the specifics rather than in general:

- 3D with many dynamic lights and volumetrics in a dark first-person scene is
  where its renderer strains hardest relative to the other two.
- Authoritative multiplayer with prediction is more DIY; the high-level API is
  built more for lockstep and simple state sync than for reconciled FPS
  movement.
- Animation retargeting and layered blending improved in 4.x but remain behind
  Mecanim, and this design leans on them.

Godot would be the pick for a smaller-scope or more stylised version of this
game. It is not the pick for the one in the GDD.

## What this costs the existing work

Going native makes the browser client throwaway. Honestly:

**Lost:** `src/client/` entirely. `src/server/index.ts` transport. Most of
`src/server/world.ts` as *code* — a networking library would own movement
replication rather than this hand-rolled loop.

**Kept:** the content schemas in `content/`, which are engine-agnostic JSON.
The GDD. And the design decisions the spike proved, which transfer as rules even
though the C# is a rewrite — server-validated grab range, inputs consumed rather
than repeated so a throttled client stops instead of sliding, one input per tick
so refresh rate cannot buy movement, bounded input queues so nobody banks a
burst. Those were learned cheaply here and would have been learned expensively
later.

**The real question** is not which engine but whether the browser prototype
earns its cost. Its one advantage the GDD does not state outright: playtesters
click a link instead of installing a build, which matters when the thing being
tested is whether five friends find rule-discovery fun. If that friction is
real, build the prototype in the browser and port. If it is not, go to Unity now
and stop paying for two codebases.
