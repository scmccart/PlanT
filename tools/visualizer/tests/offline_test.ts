// @vitest-environment node
import { fileURLToPath } from "node:url";
import { build, type Rolldown } from "vite";
import { expect, test } from "vitest";

test("offline/the built page requests nothing from another machine", async () => {
  const root = fileURLToPath(new URL("..", import.meta.url));
  const built = (await build({
    root,
    logLevel: "silent",
    build: { write: false },
  })) as Rolldown.RolldownOutput;
  const text = (name: RegExp): string =>
    built.output
      .filter((file) => name.test(file.fileName))
      .map((file) => (file.type === "chunk" ? file.code : String(file.source)))
      .join("\n");

  const html = text(/\.html$/);
  const css = text(/\.css$/);
  const js = text(/\.js$/);
  expect(html).toContain("<script");
  expect(css).toContain("National Park");
  expect(html).not.toMatch(/(?:src|href)="(?:https?:)?\/\//);
  expect(css).not.toMatch(/(?:url\(|@import\s*)["']?(?:https?:)?\/\//);
  expect(js).not.toMatch(
    /(?:fetch|import|importScripts|WebSocket|EventSource)\(\s*["'`](?:https?|wss?):/,
  );
}, 60_000);
