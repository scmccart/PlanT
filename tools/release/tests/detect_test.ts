import { assert, assertEquals, assertStringIncludes } from "@std/assert";
import {
  type Declared,
  detect,
  INITIAL_REF,
  manualTag,
  type PendingTag,
  resolveReleased,
  tagFor,
} from "../src/core/detect.ts";
import type { Released } from "../src/core/policy.ts";
import { type Language, LANGUAGES } from "../src/core/language.ts";
import { describe } from "../src/core/errors.ts";
import { parse, type Version } from "../src/core/version.ts";

/** Parses a version that the test author knows is valid. */
function version(text: string): Version {
  const result = parse(text);
  assert(result.ok, `test version "${text}" should parse`);
  return result.value;
}

/** Each language's last release, given as `X.Y.Z` text; the ref is that version's own tag. */
function released(dotnet: string, rust: string, typescript: string): Released {
  return {
    dotnet: { version: version(dotnet), ref: `dotnet-v${dotnet}` },
    rust: { version: version(rust), ref: `rust-v${rust}` },
    typescript: { version: version(typescript), ref: `typescript-v${typescript}` },
  };
}

/** Each language's declared version, given as `X.Y.Z` text. */
function declared(dotnet: string, rust: string, typescript: string): Declared {
  return {
    dotnet: version(dotnet),
    rust: version(rust),
    typescript: version(typescript),
  };
}

/** A distinct sha per language, so a mixed-up `PendingTag.sha` cannot pass unnoticed. */
const SHAS: Readonly<Record<Language, string>> = {
  dotnet: "a".repeat(40),
  rust: "b".repeat(40),
  typescript: "c".repeat(40),
};

/** The pending tags of a successful `detect`. */
function pending(result: ReturnType<typeof detect>): readonly PendingTag[] {
  assert(result.ok, `expected pending tags, got ${result.ok ? "" : describe(result.error)}`);
  return result.value;
}

Deno.test("nothing is pending when every language declares the version it released", () => {
  const result = detect(released("0.3.1", "0.3.4", "0.3.0"), declared("0.3.1", "0.3.4", "0.3.0"), {
    dotnet: null,
    rust: null,
    typescript: null,
  });

  assertEquals(pending(result), []);
});

Deno.test("a declared patch bump is pending for that language alone", () => {
  const result = detect(released("0.3.1", "0.3.4", "0.3.0"), declared("0.3.1", "0.3.5", "0.3.0"), {
    ...SHAS,
    dotnet: null,
    typescript: null,
  });

  assertEquals(pending(result), [
    { language: "rust", version: version("0.3.5"), tag: "rust-v0.3.5", sha: SHAS.rust },
  ]);
});

Deno.test("a declared minor bump is pending for every language", () => {
  const result = detect(
    released("0.3.1", "0.3.4", "0.3.0"),
    declared("0.4.0", "0.4.0", "0.4.0"),
    SHAS,
  );

  assertEquals(pending(result).map((tag) => tag.tag), [
    "dotnet-v0.4.0",
    "rust-v0.4.0",
    "typescript-v0.4.0",
  ]);
  assertEquals(pending(result).map((tag) => tag.sha), [SHAS.dotnet, SHAS.rust, SHAS.typescript]);
});

Deno.test("a declared major bump is pending for every language", () => {
  const result = detect(
    released("1.2.1", "1.2.4", "1.2.0"),
    declared("2.0.0", "2.0.0", "2.0.0"),
    SHAS,
  );

  assertEquals(pending(result).map((tag) => tag.tag), [
    "dotnet-v2.0.0",
    "rust-v2.0.0",
    "typescript-v2.0.0",
  ]);
});

Deno.test("a declared version that went backwards is drift", () => {
  const result = detect(
    released("0.3.1", "0.3.1", "0.3.1"),
    declared("0.3.1", "0.3.0", "0.3.1"),
    SHAS,
  );

  assert(!result.ok);
  assertEquals(result.error.kind, "DeclarationDrift");
  assertStringIncludes(describe(result.error), "rust");
  assertStringIncludes(describe(result.error), "0.3.2");
});

Deno.test("a declared version that skipped a number is drift", () => {
  const result = detect(
    released("0.3.0", "0.3.0", "0.3.0"),
    declared("0.3.0", "0.3.2", "0.3.0"),
    SHAS,
  );

  assert(!result.ok);
  assertEquals(result.error.kind, "DeclarationDrift");
  assertStringIncludes(describe(result.error), "expected 0.3.1, 0.4.0, or 1.0.0");
});

// releasing.md scenario: Hand-edited declaration. The mismatch guard runs before the drift guard,
// because 0.4.0 is a legal minor bump of rust's own 0.3.0 — only the other two disagreeing with it
// makes it wrong.
Deno.test("declarations that disagree on MAJOR.MINOR are refused, naming all three", () => {
  const result = detect(
    released("0.3.0", "0.3.0", "0.3.0"),
    declared("0.3.1", "0.4.0", "0.3.1"),
    SHAS,
  );

  assert(!result.ok);
  assertEquals(result.error.kind, "MinorMismatch");
  const message = describe(result.error);
  assertStringIncludes(message, "dotnet 0.3.1");
  assertStringIncludes(message, "rust 0.4.0");
  assertStringIncludes(message, "typescript 0.3.1");
});

Deno.test("a mixed repository reports only the pending languages", () => {
  const result = detect(released("0.3.1", "0.3.4", "0.3.0"), declared("0.3.2", "0.3.4", "0.3.0"), {
    ...SHAS,
    rust: null,
    typescript: null,
  });

  assertEquals(pending(result), [
    { language: "dotnet", version: version("0.3.2"), tag: "dotnet-v0.3.2", sha: SHAS.dotnet },
  ]);
});

// The release ref is not a first-parent ancestor of what HEAD declares: the declared version is a
// legal successor of the ref's name, but no first-parent commit in the window changed the
// declaration, so there is no commit to release at. One mis-cut tag — or a branch reset behind its
// own tag — creates this, so it is a value, not a throw.
Deno.test("a pending language with no version-changing commit is a tag/declaration mismatch", () => {
  // The other two are steady at 0.4.0, so the declarations agree on MAJOR.MINOR and only rust's
  // mis-cut `rust-v0.3.4` is wrong.
  const result = detect(released("0.4.0", "0.3.4", "0.4.0"), declared("0.4.0", "0.4.0", "0.4.0"), {
    dotnet: null,
    rust: null,
    typescript: null,
  });

  assert(!result.ok);
  assertEquals(result.error.kind, "NoReleaseCommit");
  const message = describe(result.error);
  assertStringIncludes(message, "rust-v0.3.4");
  assertStringIncludes(message, "claims 0.3.4");
  assertStringIncludes(message, "rust declares 0.4.0");
  assertStringIncludes(message, "disagree about history");
  assertStringIncludes(message, "rust/Cargo.toml");
});

Deno.test("the manual path returns the existing tag as the single pending tag", () => {
  const result = manualTag("dotnet", version("0.3.1"), "d".repeat(40));

  assert(result.ok);
  assertEquals(result.value, [{
    language: "dotnet",
    version: version("0.3.1"),
    tag: "dotnet-v0.3.1",
    sha: "d".repeat(40),
  }]);
});

Deno.test("the manual path fails with TagNotFound when the version was never tagged", () => {
  const result = manualTag("dotnet", version("0.9.9"), null);

  assert(!result.ok);
  assertEquals(result.error.kind, "TagNotFound");
  assertStringIncludes(describe(result.error), "dotnet-v0.9.9");
});

Deno.test("a language with no tag of its own falls back to 0.1.0 at v0.1.0", () => {
  const result = resolveReleased({ dotnet: [], rust: [], typescript: [] });

  assert(result.ok);
  for (const language of LANGUAGES) {
    assertEquals(result.value[language].version, version("0.1.0"));
    assertEquals(result.value[language].ref, INITIAL_REF);
  }
});

Deno.test("the last release is the highest version among a language's tags, not the last listed", () => {
  const result = resolveReleased({
    dotnet: ["dotnet-v0.2.0", "dotnet-v0.10.0", "dotnet-v0.9.3"],
    rust: ["rust-v1.0.0"],
    typescript: [],
  });

  assert(result.ok);
  assertEquals(result.value.dotnet, { version: version("0.10.0"), ref: "dotnet-v0.10.0" });
  assertEquals(result.value.rust, { version: version("1.0.0"), ref: "rust-v1.0.0" });
  assertEquals(result.value.typescript, { version: version("0.1.0"), ref: INITIAL_REF });
});

Deno.test("a tag whose suffix is not a plain X.Y.Z version is refused", () => {
  const result = resolveReleased({
    dotnet: ["dotnet-v0.2.0-rc.1"],
    rust: [],
    typescript: [],
  });

  assert(!result.ok);
  assertEquals(result.error.kind, "InvalidVersion");
  assertStringIncludes(describe(result.error), "0.2.0-rc.1");
});

Deno.test("a tag names the language and its version", () => {
  assertEquals(tagFor("typescript", version("1.2.3")), "typescript-v1.2.3");
});
