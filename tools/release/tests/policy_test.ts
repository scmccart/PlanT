import { deepStrictEqual, ok } from "node:assert/strict";
import { test } from "node:test";
import {
  affected,
  type Commit,
  type CommitsByLanguage,
  type Level,
  levelOf,
  plan,
  type Released,
  type ReleasePlan,
} from "../src/core/policy.ts";
import { describe } from "../src/core/errors.ts";
import type { Language } from "../src/core/language.ts";
import { parse, type Version } from "../src/core/version.ts";
import { parseTitle } from "../src/core/title.ts";

/** Parses a version that the test author knows is valid. */
function version(text: string): Version {
  const result = parse(text);
  ok(result.ok, `test version "${text}" should parse`);
  return result.value;
}

/** A commit whose subject is a valid title. */
function commit(
  sha: string,
  title: string,
  files: readonly string[],
  breakingFooter = false,
): Commit {
  const parsed = parseTitle(title);
  ok(parsed.ok, `test title "${title}" should parse`);
  return { sha, title: parsed.value, breakingFooter, files };
}

/** A commit whose subject is not a valid title, as pre-epic history has. */
function unparsed(sha: string, files: readonly string[], breakingFooter = false): Commit {
  return { sha, title: null, breakingFooter, files };
}

/** The last releases, given as `X.Y.Z` per language. */
function releasedAt(dotnet: string, rust: string, typescript: string): Released {
  return {
    dotnet: { version: version(dotnet), ref: `dotnet-v${dotnet}` },
    rust: { version: version(rust), ref: `rust-v${rust}` },
    typescript: { version: version(typescript), ref: `typescript-v${typescript}` },
  };
}

/** The same commit window for every language, as a merge newer than all three releases has. */
function everyWindow(...commits: readonly Commit[]): CommitsByLanguage {
  return { dotnet: commits, rust: commits, typescript: commits };
}

/** The plan value, or a test failure naming the error. */
function planned(released: Released, windows: CommitsByLanguage): ReleasePlan {
  const result = plan(released, windows);
  ok(result.ok, result.ok ? "" : `expected a plan, got ${describe(result.error)}`);
  return result.value;
}

test("levelOf reads the type, with either breaking marker overriding it", () => {
  const cases: readonly { readonly commit: Commit; readonly expected: Level }[] = [
    { commit: commit("a", "feat: add plan repair", []), expected: "minor" },
    { commit: commit("a", "fix: handle empty goal", []), expected: "patch" },
    { commit: commit("a", "perf: prune clobbered goals sooner", []), expected: "patch" },
    { commit: commit("a", "deps: bump xunit to 2.9.3", []), expected: "patch" },
    { commit: commit("a", "docs: fix typo", []), expected: "none" },
    { commit: commit("a", "test: cover empty goal sets", []), expected: "none" },
    { commit: commit("a", "ci: repair cache key", []), expected: "none" },
    { commit: commit("a", "chore: tidy imports", []), expected: "none" },
    { commit: commit("a", "refactor: extract the clobber check", []), expected: "none" },
    { commit: commit("a", "build: split the solution", []), expected: "none" },
    { commit: commit("a", "style: reformat the corpus loader", []), expected: "none" },
    // `!` outranks the type, including on types that never release on their own.
    { commit: commit("a", "fix(dotnet)!: rename Planner.Plan", []), expected: "breaking" },
    { commit: commit("a", "feat!: drop legacy planner", []), expected: "breaking" },
    { commit: commit("a", "chore!: remove the tag-push release path", []), expected: "breaking" },
    // A `BREAKING CHANGE:` footer in the body, with no `!` in the title.
    { commit: commit("a", "fix(dotnet): rename Planner.Plan", [], true), expected: "breaking" },
    { commit: commit("a", "docs: describe the new shape", [], true), expected: "breaking" },
    // A subject that did not parse asks for nothing, whatever its body says.
    { commit: unparsed("a", []), expected: "none" },
    { commit: unparsed("a", [], true), expected: "none" },
  ];

  for (const { commit: c, expected } of cases) {
    const subject = c.title === null ? "<unparsed>" : c.title.subject;
    deepStrictEqual(levelOf(c), expected, `${subject} (footer: ${c.breakingFooter})`);
  }
});

test("affected maps paths to languages, with corpus and fixtures shared by all three", () => {
  const cases: readonly {
    readonly files: readonly string[];
    readonly expected: readonly Language[];
  }[] = [
    { files: [], expected: [] },
    { files: ["dotnet/src/Planter/Planner.cs"], expected: ["dotnet"] },
    { files: ["rust/crates/planter-planner/src/lib.rs"], expected: ["rust"] },
    { files: ["typescript/src/planner/mod.ts"], expected: ["typescript"] },
    { files: ["corpus/Domains/blocks.json"], expected: ["dotnet", "rust", "typescript"] },
    {
      files: ["fixtures/unification/substitutions.json"],
      expected: ["dotnet", "rust", "typescript"],
    },
    { files: ["docs/designs/planner.md"], expected: [] },
    { files: ["tools/release/src/core/policy.ts"], expected: [] },
    { files: [".github/workflows/release.yml"], expected: [] },
    { files: ["README.md", "CLAUDE.md"], expected: [] },
    // The agent plugin and its build tool release nothing: the plugin is versioned by hand.
    { files: ["plugins/src/skills/write-plant/SKILL.md"], expected: [] },
    { files: ["tools/plugins/build.ts"], expected: [] },
    // Near misses: a top-level file whose name merely starts with a language folder's name.
    { files: ["rust-toolchain.toml"], expected: [] },
    { files: ["dotnet-tools.json"], expected: [] },
    { files: ["docs/rust/porting.md"], expected: [] },
    // Mixed lists union their languages.
    {
      files: ["dotnet/src/Planter/Planner.cs", "typescript/src/mod.ts"],
      expected: ["dotnet", "typescript"],
    },
    {
      files: ["docs/guide/releasing.md", "rust/Cargo.toml"],
      expected: ["rust"],
    },
    {
      files: ["corpus/FORMAT.md", "dotnet/tests/CorpusTests.cs"],
      expected: ["dotnet", "rust", "typescript"],
    },
  ];

  for (const { files, expected } of cases) {
    deepStrictEqual(affected(files), new Set(expected), files.join(", ") || "<no files>");
  }
});

test("plan: a feature in one language releases every language at the shared next minor", () => {
  // releasing.md, scenario "Feature in one language": the patch numbers have already diverged.
  const released = releasedAt("0.2.1", "0.2.3", "0.2.0");
  const feature = commit("aaa1", "feat(rust): add plan repair (#12)", ["rust/src/repair.rs"]);

  deepStrictEqual(planned(released, everyWindow(feature)), {
    releases: [
      {
        language: "dotnet",
        from: version("0.2.1"),
        to: version("0.3.0"),
        entries: [],
        alignmentOnly: true,
      },
      {
        language: "rust",
        from: version("0.2.3"),
        to: version("0.3.0"),
        entries: [feature],
        alignmentOnly: false,
      },
      {
        language: "typescript",
        from: version("0.2.0"),
        to: version("0.3.0"),
        entries: [],
        alignmentOnly: true,
      },
    ],
  });
});

test("plan: a breaking change below 1.0 releases every language at the next minor", () => {
  // releasing.md, scenario "Pre-1.0": all languages at 0.3.x.
  const released = releasedAt("0.3.0", "0.3.1", "0.3.0");
  const breaking = commit("bbb1", "fix(dotnet)!: rename Planner.Plan (#31)", [
    "dotnet/src/Planter/Planner.cs",
  ]);

  deepStrictEqual(planned(released, everyWindow(breaking)), {
    releases: [
      {
        language: "dotnet",
        from: version("0.3.0"),
        to: version("0.4.0"),
        entries: [breaking],
        alignmentOnly: false,
      },
      {
        language: "rust",
        from: version("0.3.1"),
        to: version("0.4.0"),
        entries: [],
        alignmentOnly: true,
      },
      {
        language: "typescript",
        from: version("0.3.0"),
        to: version("0.4.0"),
        entries: [],
        alignmentOnly: true,
      },
    ],
  });
});

test("plan: a breaking change from 1.0 on releases every language at the next major", () => {
  // releasing.md, scenario "Post-1.0": all languages at 1.2.x, same title.
  const released = releasedAt("1.2.0", "1.2.4", "1.2.1");
  const breaking = commit("ccc1", "fix(dotnet)!: rename Planner.Plan (#31)", [
    "dotnet/src/Planter/Planner.cs",
  ]);

  deepStrictEqual(planned(released, everyWindow(breaking)), {
    releases: [
      {
        language: "dotnet",
        from: version("1.2.0"),
        to: version("2.0.0"),
        entries: [breaking],
        alignmentOnly: false,
      },
      {
        language: "rust",
        from: version("1.2.4"),
        to: version("2.0.0"),
        entries: [],
        alignmentOnly: true,
      },
      {
        language: "typescript",
        from: version("1.2.1"),
        to: version("2.0.0"),
        entries: [],
        alignmentOnly: true,
      },
    ],
  });
});

test("plan: a breaking change at 0.9.x reaches 0.10.0, never 1.0.0", () => {
  // versioning.md, MODIFIED requirement "What triggers 1.0.0", scenario "Breaking change below 1.0".
  const released = releasedAt("0.9.2", "0.9.0", "0.9.1");
  const breaking = commit("ddd1", "feat(typescript)!: drop the legacy entry point (#77)", [
    "typescript/src/mod.ts",
  ]);

  const result = planned(released, everyWindow(breaking));
  deepStrictEqual(
    result.releases.map((release) => release.to),
    [version("0.10.0"), version("0.10.0"), version("0.10.0")],
  );
  deepStrictEqual(
    result.releases.map((release) => release.alignmentOnly),
    [true, true, false],
  );
});

test("plan: a fix in one language releases only that language, at its own next patch", () => {
  // releasing.md, scenario "Single-language fix".
  const released = releasedAt("0.3.0", "0.3.1", "0.3.0");
  const fix = commit("eee1", "fix(rust): handle empty goal (#44)", [
    "rust/crates/planter-planner/src/search.rs",
  ]);

  deepStrictEqual(planned(released, everyWindow(fix)), {
    releases: [
      {
        language: "rust",
        from: version("0.3.1"),
        to: version("0.3.2"),
        entries: [fix],
        alignmentOnly: false,
      },
    ],
  });
});

test("plan: a corpus fix releases every language at its own next patch", () => {
  // releasing.md, scenario "Corpus fix": patch numbers stay diverged.
  const released = releasedAt("0.3.0", "0.3.2", "0.3.0");
  const fix = commit("fff1", "fix(corpus): correct expected plan cost (#51)", [
    "corpus/Domains/blocks.json",
  ]);

  deepStrictEqual(planned(released, everyWindow(fix)), {
    releases: [
      {
        language: "dotnet",
        from: version("0.3.0"),
        to: version("0.3.1"),
        entries: [fix],
        alignmentOnly: false,
      },
      {
        language: "rust",
        from: version("0.3.2"),
        to: version("0.3.3"),
        entries: [fix],
        alignmentOnly: false,
      },
      {
        language: "typescript",
        from: version("0.3.0"),
        to: version("0.3.1"),
        entries: [fix],
        alignmentOnly: false,
      },
    ],
  });
});

test("plan: perf and deps are patch-level, like fix", () => {
  const released = releasedAt("0.3.0", "0.3.0", "0.3.0");

  for (const title of ["perf(rust): prune clobbered goals sooner", "deps(rust): bump serde"]) {
    const change = commit("ggg1", title, ["rust/Cargo.toml"]);
    deepStrictEqual(
      planned(released, everyWindow(change)),
      {
        releases: [
          {
            language: "rust",
            from: version("0.3.0"),
            to: version("0.3.1"),
            entries: [change],
            alignmentOnly: false,
          },
        ],
      },
      title,
    );
  }
});

test("plan: a BREAKING CHANGE footer alone releases every language", () => {
  const released = releasedAt("0.3.0", "0.3.0", "0.3.0");
  const footer = commit(
    "hhh1",
    "fix(dotnet): rename Planner.Plan (#61)",
    ["dotnet/src/Planter/Planner.cs"],
    true,
  );

  deepStrictEqual(planned(released, everyWindow(footer)), {
    releases: [
      {
        language: "dotnet",
        from: version("0.3.0"),
        to: version("0.4.0"),
        entries: [footer],
        alignmentOnly: false,
      },
      {
        language: "rust",
        from: version("0.3.0"),
        to: version("0.4.0"),
        entries: [],
        alignmentOnly: true,
      },
      {
        language: "typescript",
        from: version("0.3.0"),
        to: version("0.4.0"),
        entries: [],
        alignmentOnly: true,
      },
    ],
  });
});

test("plan: non-releasable windows produce an empty plan", () => {
  const released = releasedAt("0.3.0", "0.3.1", "0.3.0");
  const cases: readonly { readonly label: string; readonly commits: readonly Commit[] }[] = [
    // releasing.md, scenario "Docs-only".
    { label: "docs only", commits: [commit("i1", "docs: fix typo", ["docs/guide/releasing.md"])] },
    // releasing.md, scenario "Releasable type, no language touched".
    {
      label: "releasable type, no language touched",
      commits: [commit("i2", "fix(ci): repair cache key", [".github/workflows/release.yml"])],
    },
    // A releasable type touching a language folder, but with an unparsed subject.
    {
      label: "unparsed subject",
      commits: [unparsed("i3", ["rust/crates/planter-planner/src/lib.rs"])],
    },
    { label: "no commits", commits: [] },
    {
      label: "a chore in a language folder and a fix outside every language",
      commits: [
        commit("i4", "chore(rust): tidy imports", ["rust/crates/planter-planner/src/lib.rs"]),
        commit("i5", "fix(docs): correct the algorithm steps", ["docs/designs/planner.md"]),
      ],
    },
  ];

  for (const { label, commits } of cases) {
    deepStrictEqual(planned(released, everyWindow(...commits)), { releases: [] }, label);
  }
});

test("plan: a minor bump carries each language's own counting commits", () => {
  const released = releasedAt("0.3.0", "0.3.1", "0.3.0");
  const feature = commit("j1", "feat(dotnet): add plan repair (#70)", [
    "dotnet/src/Planter/Repair.cs",
  ]);
  const fix = commit("j2", "fix(rust): handle empty goal (#71)", ["rust/crates/x/src/lib.rs"]);
  const docs = commit("j3", "docs: fix typo", ["docs/guide/releasing.md"]);

  deepStrictEqual(planned(released, everyWindow(feature, fix, docs)), {
    releases: [
      {
        language: "dotnet",
        from: version("0.3.0"),
        to: version("0.4.0"),
        entries: [feature],
        alignmentOnly: false,
      },
      {
        language: "rust",
        from: version("0.3.1"),
        to: version("0.4.0"),
        entries: [fix],
        alignmentOnly: false,
      },
      {
        language: "typescript",
        from: version("0.3.0"),
        to: version("0.4.0"),
        entries: [],
        alignmentOnly: true,
      },
    ],
  });
});

test("plan: each language sees only its own commit window", () => {
  // Rust's last release is newer than this feature, so the feature is in dotnet's and typescript's
  // windows but not rust's. It touches only `rust/`, so it counts for nobody and releases nothing.
  const feature = commit("k1", "feat(rust): add plan repair (#80)", ["rust/src/repair.rs"]);

  deepStrictEqual(
    plan(releasedAt("0.3.0", "0.3.0", "0.3.0"), {
      dotnet: [feature],
      rust: [],
      typescript: [feature],
    }),
    { ok: true, value: { releases: [] } },
  );
});

test("plan: released versions that disagree on MAJOR.MINOR are refused", () => {
  // releasing.md, scenario "Hand-edited declaration": rust is the outlier.
  const feature = commit("l1", "feat(rust): add plan repair", ["rust/src/repair.rs"]);
  const outlier = plan(releasedAt("0.3.1", "0.4.0", "0.3.2"), everyWindow(feature));

  ok(!outlier.ok);
  deepStrictEqual(outlier.error, {
    kind: "MinorMismatch",
    versions: {
      dotnet: version("0.3.1"),
      rust: version("0.4.0"),
      typescript: version("0.3.2"),
    },
  });
  deepStrictEqual(
    describe(outlier.error),
    "Languages disagree on MAJOR.MINOR: dotnet 0.3.1, rust 0.4.0, typescript 0.3.2; " +
      "correct rust to 0.3.x",
  );

  // dotnet is the outlier even though the agreeing pair's patch numbers differ.
  const twoOutliers = plan(releasedAt("0.3.0", "0.4.0", "0.4.1"), everyWindow(feature));
  ok(!twoOutliers.ok);
  deepStrictEqual(
    describe(twoOutliers.error),
    "Languages disagree on MAJOR.MINOR: dotnet 0.3.0, rust 0.4.0, typescript 0.4.1; " +
      "correct dotnet to 0.4.x",
  );

  const noMajority = plan(releasedAt("0.3.0", "0.4.0", "1.0.0"), everyWindow(feature));
  ok(!noMajority.ok);
  deepStrictEqual(
    describe(noMajority.error),
    "Languages disagree on MAJOR.MINOR: dotnet 0.3.0, rust 0.4.0, typescript 1.0.0; " +
      "correct all three onto one MAJOR.MINOR",
  );

  // The guard runs even when nothing would have released.
  const nothingToRelease = plan(
    releasedAt("0.3.0", "0.4.0", "0.3.0"),
    everyWindow(commit("l2", "docs: fix typo", ["docs/guide/releasing.md"])),
  );
  ok(!nothingToRelease.ok);
  deepStrictEqual(nothingToRelease.error.kind, "MinorMismatch");
});
