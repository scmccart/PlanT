# Release tool build, test, format

Run from `tools/release/` (Deno):

```bash
deno check
deno test --allow-read --allow-write --allow-run --allow-env
deno fmt --check
deno lint
```
