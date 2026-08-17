# Containment Detail

A 1-5 player cooperative first-person investigation and containment game set in
the SCP Foundation universe. The squad wins by learning an anomaly's rules,
building a field procedure, and establishing custody — not by reducing a health
bar to zero.

## Status

Milestone 1 in progress in Unity 6 — its exit criterion ("two players can
deploy, place a sensor, observe synchronized data, and extract") is stamped
verb by verb, including the client-join run over a real socket;
[`docs/MILESTONE_1.md`](docs/MILESTONE_1.md) tracks what remains (polish).

**326 tests passing headless** — 222 EditMode covering the rules with no engine
involved, 104 PlayMode covering the hosts that tick and replicate them and the
content loaders that refuse bad files before they become anyone's mission.
[`unity/README.md`](unity/README.md) explains how to run them and the batchmode
discipline that makes it reliable. Netcode is measured, not assumed:
[`docs/NETCODE.md`](docs/NETCODE.md).

```
GAME_BIBLE/   the design bible — the design authority
content/      attribution records and content schemas
docs/         milestone status, engine decisions, structure
unity/        the game
```

## Design source of truth

[`GAME_BIBLE/GDD.md`](GAME_BIBLE/GDD.md) — version 1.0, 28 sections.

Imported verbatim; it has not been edited since import. Treat it as the design
authority. When a decision contradicts it, update the document and note which
assumption changed — the Document Purpose section requires a version note and an
explicit statement of what changed.

## Stack

**Unity 6** (`6000.5.4f1`), targeting Windows PC via Steam.

GDD 20 specifies a browser prototype and defers the native question to 20.11.
That question was asked early and answered: see
[`docs/NATIVE_ENGINE.md`](docs/NATIVE_ENGINE.md) for the reasoning and
[`docs/UNITY_STRUCTURE.md`](docs/UNITY_STRUCTURE.md) for the shape.

The browser prototype that proved Milestone 0 has been retired — what it proved
and what survived it is recorded in
[`docs/BROWSER_PROTOTYPE.md`](docs/BROWSER_PROTOTYPE.md).

The architectural rule everything else hangs off:
**`ContainmentDetail.Core` does not reference `UnityEngine`**, enforced by the
compiler rather than by convention.

## Licensing constraint

SCP material is CC BY-SA 3.0 and carries attribution and ShareAlike
obligations. GDD section 25 makes an attribution record a prerequisite for
implementing any SCP-derived content, and Milestone 0 gates production on legal
advice. That is production guidance in the document, not legal advice, and not
settled — see section 25.7 for the open questions about how ShareAlike applies
to game code and assets.

Practical rule for this repo: no SCP-derived content lands without its
attribution record landing in the same commit.

The first anomaly is deliberately original, not an SCP
(`content/anomalies/graybox-draught.json`, `licensingRecordId: null`), so the
whole discovery-to-procedure loop can be built and tested while that question
is still open with counsel.
