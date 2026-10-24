# Release tool build, test, format

Run from `tools/release/` (Node, version pinned in `.nvmrc`; `npm ci` first):

```bash
npm run check
npm run test
npm run fmt:check
npm run lint
```

The tool itself runs from the repository root: `node tools/release/main.ts <command>`.
