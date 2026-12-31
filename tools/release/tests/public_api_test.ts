import { deepStrictEqual } from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import { PUBLIC_API_HEADER, shipPublicApi } from "../src/core/public_api.ts";

const repoRoot: string = new URL("../../..", import.meta.url).pathname;

/** Joins lines into the text a `PublicAPI.*.txt` file holds: LF-separated, one trailing newline. */
function file(...lines: readonly string[]): string {
  return `${lines.join("\n")}\n`;
}

test("unshipped entries are appended to shipped and sorted ordinally", () => {
  const result = shipPublicApi(
    file(PUBLIC_API_HEADER, "Planter.Terms.Fact", "Planter.Terms.Variable"),
    file(PUBLIC_API_HEADER, "Planter.Zero", "Planter.Goals.Goal", "Planter.Terms.Atom"),
  );

  deepStrictEqual(
    result.shipped,
    file(
      PUBLIC_API_HEADER,
      "Planter.Goals.Goal",
      "Planter.Terms.Atom",
      "Planter.Terms.Fact",
      "Planter.Terms.Variable",
      "Planter.Zero",
    ),
  );
  deepStrictEqual(result.unshipped, file(PUBLIC_API_HEADER));
});

test("the sort is by code unit, not by locale", () => {
  const result = shipPublicApi(
    file(PUBLIC_API_HEADER),
    file(PUBLIC_API_HEADER, "Planter.a", "Planter.B", "Planter.A"),
  );

  // Ordinal: uppercase letters precede lowercase ones. A locale-aware sort would interleave them.
  deepStrictEqual(result.shipped, file(PUBLIC_API_HEADER, "Planter.A", "Planter.B", "Planter.a"));
});

test("a *REMOVED* line takes its entry out of shipped and never lands there itself", () => {
  const result = shipPublicApi(
    file(PUBLIC_API_HEADER, "Planter.Cost.Value.get -> int", "Planter.Terms.Fact"),
    file(
      PUBLIC_API_HEADER,
      "*REMOVED*Planter.Cost.Value.get -> int",
      "Planter.Cost.Value.get -> long",
    ),
  );

  deepStrictEqual(
    result.shipped,
    file(PUBLIC_API_HEADER, "Planter.Cost.Value.get -> long", "Planter.Terms.Fact"),
  );
  deepStrictEqual(result.unshipped, file(PUBLIC_API_HEADER));
});

test("an empty unshipped file leaves shipped untouched", () => {
  const shipped = file(PUBLIC_API_HEADER, "Planter.Terms.Fact", "Planter.Terms.Variable");

  deepStrictEqual(shipPublicApi(shipped, file(PUBLIC_API_HEADER)), {
    shipped,
    unshipped: file(PUBLIC_API_HEADER),
  });
  deepStrictEqual(shipPublicApi(shipped, "").shipped, shipped);
});

test("the header appears exactly once in each file", () => {
  const result = shipPublicApi(file(PUBLIC_API_HEADER), file(PUBLIC_API_HEADER, "Planter.Zero"));

  deepStrictEqual(
    result.shipped.split("\n").filter((line) => line === PUBLIC_API_HEADER).length,
    1,
  );
  deepStrictEqual(result.shipped.split("\n")[0], PUBLIC_API_HEADER);
  deepStrictEqual(result.unshipped, file(PUBLIC_API_HEADER));
});

test("the real Planter public API ships whole", async () => {
  const shipped = await readFile(`${repoRoot}dotnet/src/Planter/PublicAPI.Shipped.txt`, "utf8");
  const unshipped = await readFile(`${repoRoot}dotnet/src/Planter/PublicAPI.Unshipped.txt`, "utf8");
  const entriesOf = (text: string): string[] =>
    text.split("\n").filter((line) => line.length > 0 && line !== PUBLIC_API_HEADER);
  const pending = entriesOf(unshipped);
  const removed = new Set(
    pending.filter((entry) => entry.startsWith("*REMOVED*")).map((entry) => entry.slice(9)),
  );
  const added = pending.filter((entry) => !entry.startsWith("*REMOVED*"));
  const kept = entriesOf(shipped).filter((entry) => !removed.has(entry));

  const result = shipPublicApi(shipped, unshipped);

  // The files are read as the repository has them: before a release Unshipped holds the pending
  // surface, and right after one it holds only the header while Shipped holds everything. Either
  // way, the kept and pending members are all that Shipped lists, and Unshipped keeps the header.
  deepStrictEqual(result.unshipped, file(PUBLIC_API_HEADER));
  const shippedLines = result.shipped.split("\n");
  deepStrictEqual(shippedLines[0], PUBLIC_API_HEADER);
  deepStrictEqual(shippedLines.at(-1), "");
  const entries = shippedLines.slice(1, -1);
  deepStrictEqual(entries, [...new Set([...kept, ...added])].sort());
});
