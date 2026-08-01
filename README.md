# Containment Detail

A 1-5 player cooperative first-person investigation and containment game set in
the SCP Foundation universe. The squad wins by learning an anomaly's rules,
building a field procedure, and establishing custody — not by reducing a health
bar to zero.

## Status

Milestone 0. The replication spike is written but **has never been run** — Node
is not installed on the development machine, so nothing has been type-checked or
executed. [`docs/MILESTONE_0.md`](docs/MILESTONE_0.md) records exactly what is
proven and what is merely written, and how to start it.

```
GAME_BIBLE/   the design bible
content/      attribution records and content schemas
docs/         milestone status, engine spike rubric
src/shared/   protocol, types, config, movement — imported by both sides
src/server/   authoritative simulation and transport
src/client/   transport, 2D debug renderer, prediction
```

## Design source of truth

[`GAME_BIBLE/GDD.md`](GAME_BIBLE/GDD.md) — version 1.0, 28 sections.

Imported verbatim; it has not been edited since import. Treat it as the design
authority. When a decision contradicts it, update the document and note which
assumption changed — the Document Purpose section requires a version note and an
explicit statement of what changed.

## Intended stack

Per GDD section 20, the prototype targets a desktop browser:

- TypeScript, Vite
- Babylon.js or Three.js, chosen after a timed engine spike
- Node.js authoritative session server over WebSocket
- Versioned JSON schemas for anomaly and mission content

This is deliberately different from `bedroom-racers/`, which is plain
browser JS with no build server. The two games share a repository, nothing else.

## Licensing constraint

SCP material is CC BY-SA 3.0 and carries attribution and ShareAlike
obligations. GDD section 25 makes an attribution record a prerequisite for
implementing any SCP-derived content, and Milestone 0 gates production on legal
advice. That is production guidance in the document, not legal advice, and not
settled — see section 25.7 for the open questions about how ShareAlike applies
to game code and assets.

Practical rule for this repo: no SCP-derived content lands without its
attribution record landing in the same commit.
