# Agent development workflow

This project uses lightweight Grill with Docs, domain modeling, ADRs, deep modules and TDD. Skills assist design; they are not build/runtime dependencies. Do not introduce a second permanent specification hierarchy or require a full design ceremony for ordinary fixes.

- Begin with AGENTS.md, GLOSSARY.md, status, relevant ADRs, guides and tests; check the working tree and base commit.
- For important ambiguous behavior, inspect actual source and ask/resolve one design question at a time. Record durable terminology in GLOSSARY and decisions in ADRs. Keep current implementation docs factual.
- For a bug, reproduce it with a failing test first; for new behavior, specify observable acceptance and implement a vertical slice. Prefer public-behavior tests, deterministic concurrency coordination and minimal production changes.
- Test against a virtual device constrained to one ROSpec as well as devices with larger capacities where relevant. Preserve version-specific wire semantics and unknown protocol data; do not hand edit generated code.
- Keep simple public workflows simple. CLI and demos must exercise the public SDK, not internal workarounds.
- For runtime changes, include cancellation, timeout, failure, disconnect and generation isolation cases. For performance claims, measure baseline and candidate with the same workload.
- Independently review public API or resource/protocol semantics before integration. Record actual evidence and distinguish unrun/skipped tests from passing tests.
- Maintain V3 on master; keep historical V2 tags and documentation intact. Respect AGENTS.md commit and release permission requirements; never publish or merge without required approval.

- Follow the [local artifact policy](local-artifact-policy.md); preserve unique evidence and private inputs, keep custom outputs organized, and obtain explicit approval before deleting local files.
