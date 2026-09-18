import { assertEquals } from "@std/assert";
import { PUBLIC_API_HEADER, shipPublicApi } from "../src/core/public_api.ts";

const repoRoot = new URL("../../..", import.meta.url).pathname;

/** Joins lines into the text a `PublicAPI.*.txt` file holds: LF-separated, one trailing newline. */
function file(...lines: readonly string[]): string {
  return `${lines.join("\n")}\n`;
}

Deno.test("unshipped entries are appended to shipped and sorted ordinally", () => {
  const result = shipPublicApi(
    file(PUBLIC_API_HEADER, "PlanT.Terms.Fact", "PlanT.Terms.Variable"),
    file(PUBLIC_API_HEADER, "PlanT.Zero", "PlanT.Goals.Goal", "PlanT.Terms.Atom"),
  );

  assertEquals(
    result.shipped,
    file(
      PUBLIC_API_HEADER,
      "PlanT.Goals.Goal",
      "PlanT.Terms.Atom",
      "PlanT.Terms.Fact",
      "PlanT.Terms.Variable",
      "PlanT.Zero",
    ),
  );
  assertEquals(result.unshipped, file(PUBLIC_API_HEADER));
});

Deno.test("the sort is by code unit, not by locale", () => {
  const result = shipPublicApi(
    file(PUBLIC_API_HEADER),
    file(PUBLIC_API_HEADER, "PlanT.a", "PlanT.B", "PlanT.A"),
  );

  // Ordinal: uppercase letters precede lowercase ones. A locale-aware sort would interleave them.
  assertEquals(result.shipped, file(PUBLIC_API_HEADER, "PlanT.A", "PlanT.B", "PlanT.a"));
});

Deno.test("a *REMOVED* line takes its entry out of shipped and never lands there itself", () => {
  const result = shipPublicApi(
    file(PUBLIC_API_HEADER, "PlanT.Cost.Value.get -> int", "PlanT.Terms.Fact"),
    file(PUBLIC_API_HEADER, "*REMOVED*PlanT.Cost.Value.get -> int", "PlanT.Cost.Value.get -> long"),
  );

  assertEquals(
    result.shipped,
    file(PUBLIC_API_HEADER, "PlanT.Cost.Value.get -> long", "PlanT.Terms.Fact"),
  );
  assertEquals(result.unshipped, file(PUBLIC_API_HEADER));
});

Deno.test("an empty unshipped file leaves shipped untouched", () => {
  const shipped = file(PUBLIC_API_HEADER, "PlanT.Terms.Fact", "PlanT.Terms.Variable");

  assertEquals(shipPublicApi(shipped, file(PUBLIC_API_HEADER)), {
    shipped,
    unshipped: file(PUBLIC_API_HEADER),
  });
  assertEquals(shipPublicApi(shipped, "").shipped, shipped);
});

Deno.test("the header appears exactly once in each file", () => {
  const result = shipPublicApi(file(PUBLIC_API_HEADER), file(PUBLIC_API_HEADER, "PlanT.Zero"));

  assertEquals(result.shipped.split("\n").filter((line) => line === PUBLIC_API_HEADER).length, 1);
  assertEquals(result.shipped.split("\n")[0], PUBLIC_API_HEADER);
  assertEquals(result.unshipped, file(PUBLIC_API_HEADER));
});

Deno.test("the real PlanT public API ships whole", async () => {
  const shipped = await Deno.readTextFile(`${repoRoot}dotnet/src/PlanT/PublicAPI.Shipped.txt`);
  const unshipped = await Deno.readTextFile(`${repoRoot}dotnet/src/PlanT/PublicAPI.Unshipped.txt`);
  const pending = unshipped.split("\n").filter((line) =>
    line.length > 0 && line !== PUBLIC_API_HEADER
  );

  const result = shipPublicApi(shipped, unshipped);

  // The scenario: every pending member appears in Shipped, and Unshipped is left with the header.
  assertEquals(result.unshipped, file(PUBLIC_API_HEADER));
  const shippedLines = result.shipped.split("\n");
  assertEquals(shippedLines[0], PUBLIC_API_HEADER);
  assertEquals(shippedLines.at(-1), "");
  const entries = shippedLines.slice(1, -1);
  assertEquals(entries.length, pending.length);
  assertEquals(entries, [...pending].sort());
});
