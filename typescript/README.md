# PlanT (TypeScript / Deno)

This is the TypeScript port skeleton for PlanT, mirroring the layering contract of the .NET
implementation (`dotnet/`) and the Rust port (`rust/`): the unification engine has no
dependencies, the fact store depends only on it, and the planner depends on both. See the
repository root [CLAUDE.md](../CLAUDE.md) and [docs/designs/planner.md](../docs/designs/planner.md)
for the authoritative design.

Currently this tree contains only placeholder modules — the port itself lands as future epics.

## Toolchain

Pinned Deno version: **2.7.4** (matches `deno-version` in
[`.github/workflows/typescript-validation.yml`](../.github/workflows/typescript-validation.yml)).

## Layout

- `src/unification/mod.ts` — unification engine layer (no dependencies).
- `src/fact_store/mod.ts` — fact store layer (depends on unification).
- `src/planner/mod.ts` — planner layer (depends on both).
- `tests/` — Deno tests.

## Gates

Run from this directory (`typescript/`):

```bash
deno check
deno test
deno fmt --check
deno lint
```
