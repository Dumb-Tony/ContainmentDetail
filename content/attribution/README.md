# Attribution records

Every piece of SCP-derived content needs a record here **before** it is
implemented. This is the process GDD section 25.3 requires, and section 25.8
makes a complete record a precondition for content lock.

The records are JSON so credits can be generated from them rather than
maintained by hand. Section 25.3: *"Credits should be generated from this
database to reduce omissions."*

## Layout

```
content/attribution/
    README.md                 this file
    attribution.schema.json   the record schema
    TEMPLATE.json             copy this to start a record
    records/                  one file per adapted article
```

Name each record after its designation, lowercased: `records/scp-XXXX.json`.

## The rule

No SCP-derived content lands without its attribution record landing in the same
commit. Not "before release" — the same commit. A record written months later
is reconstructed from memory, and the wiki may have changed underneath it.

## Why the revision field matters

Wiki articles are edited. An adaptation built against one revision can end up
crediting text that no longer exists, or missing an author added later. Section
15.3 requires a revision snapshot; section 24 rates "Article revisions
invalidate designs or credits" as a High risk.

Record the permanent link if the wiki offers one, and the access date always.

## Media is separate

Text-license compliance does **not** clear the images, audio, or models attached
to an article (section 25.5). Each asset carries its own provenance and needs its
own compatible rights. The default is to create original assets.

Do not copy article images because they appear on the wiki. Reject assets with
unknown provenance.

## SCP-173

Section 25.6 flags this one specifically. The former image is Izumi Kato's
*Untitled 2004*, which is **not** Creative Commons licensed, and the SCP
licensing guide warns against commercial use connected to it.

If SCP-173 is ever considered: original visual interpretation only, specific
legal review first, and no use, tracing, close reproduction, or marketing that
relies on the former photograph or sculpture.

## The gate

An Incident Package cannot reach content lock unless all of section 25.8 is
satisfied:

- [ ] Article attribution complete
- [ ] Source revision archived internally
- [ ] All assets have provenance and compatible permissions
- [ ] Changes documented
- [ ] Required notices generated and reviewed
- [ ] Special restrictions resolved
- [ ] Legal review status recorded

## Standing caveat

Section 25 opens by saying it is production guidance, not legal advice, and
section 25.7 lists unresolved questions about how ShareAlike applies to game
code, assets, and compiled distribution. This directory implements the
record-keeping the document asks for. It does not resolve the legal question,
and nothing here should be read as having done so.
