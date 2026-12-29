/**
 * The import rules of the tool (design decision 4 and the tool's `CLAUDE.md`): nothing under
 * `tools/solve-rate/` imports anything from `typescript/` but `typescript/src/mod.ts`, and the
 * oracle and the world never reach the planning entry point, `plan` of `typescript/src/mod.ts`'s
 * `planner` namespace.
 *
 * The rules are functions over source text so that the test can also show them catching an
 * offending text. A small scanner reads the source first, so that an import written in a comment
 * or inside a string is not an import, and a name inside a string is not a reference.
 */

import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { dirname, isAbsolute, join, relative, resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

/** Source text with comments gone and each string or regular expression replaced by `"#n"`. */
interface Scanned {
  /** The code, in which a string literal `n` reads `"#n"`, and a regular expression `/""/`. */
  readonly code: string;
  /** The contents of the string literals, by number. */
  readonly strings: readonly string[];
  /** Whether the scan ended in plain code, as a source file that is balanced does. */
  readonly balanced: boolean;
}

/** Where a regular expression literal may start: after one of these, `/` is not a division. */
const BEFORE_REGEX = new Set(["", "(", ",", "=", ":", "[", "!", "&", "|", "?", "{", "}", ";"]);

/** The end of the string literal that starts at `from` with the quote `quote`, or -1. */
function endOfString(text: string, from: number, quote: string): number {
  for (let at = from + 1; at < text.length; at++) {
    if (text[at] === "\\") at += 1;
    else if (text[at] === quote) return at;
    else if (text[at] === "\n" && quote !== "`") return -1;
  }
  return -1;
}

/** The end of the template literal that starts at `from`, over nested `${ }` and templates, or -1. */
function endOfTemplate(text: string, from: number): number {
  for (let at = from + 1; at < text.length; at++) {
    if (text[at] === "\\") {
      at += 1;
    } else if (text[at] === "`") {
      return at;
    } else if (text[at] === "$" && text[at + 1] === "{") {
      let depth = 1;
      for (at += 2; at < text.length && depth > 0; at++) {
        if (text[at] === "{") depth += 1;
        else if (text[at] === "}") depth -= 1;
        else if (text[at] === "`") at = endOfTemplate(text, at);
        else if (text[at] === '"' || text[at] === "'") at = endOfString(text, at, text[at]);
        if (at < 0) return -1;
      }
      at -= 1;
    }
  }
  return -1;
}

/** The end of the regular expression literal that starts at `from`, flags included, or -1. */
function endOfRegex(text: string, from: number): number {
  let inClass = false;
  for (let at = from + 1; at < text.length; at++) {
    const char = text[at];
    if (char === "\\") at += 1;
    else if (char === "\n") return -1;
    else if (char === "[") inClass = true;
    else if (char === "]") inClass = false;
    else if (char === "/" && !inClass) {
      let end = at;
      while (/[a-z]/.test(text[end + 1] ?? "")) end += 1;
      return end;
    }
  }
  return -1;
}

/** Reads `text` as TypeScript source: drops comments and takes the contents out of literals. */
export function scan(text: string): Scanned {
  const strings: string[] = [];
  let code = "";
  let last = "";
  let at = 0;
  let balanced = true;
  const literal = (end: number): void => {
    strings.push(text.slice(at + 1, end));
    code += `"#${strings.length - 1}"`;
    last = '"';
    at = end + 1;
  };
  while (at < text.length) {
    const char = text[at];
    const next = text[at + 1];
    if (char === "/" && next === "/") {
      while (at < text.length && text[at] !== "\n") at += 1;
    } else if (char === "/" && next === "*") {
      const end = text.indexOf("*/", at + 2);
      if (end < 0) {
        balanced = false;
        break;
      }
      code += text.slice(at, end + 2).replace(/[^\n]/g, " ");
      at = end + 2;
    } else if (char === '"' || char === "'" || char === "`") {
      const end = char === "`" ? endOfTemplate(text, at) : endOfString(text, at, char);
      if (end < 0) {
        balanced = false;
        break;
      }
      literal(end);
    } else if (char === "/" && BEFORE_REGEX.has(last)) {
      const end = endOfRegex(text, at);
      if (end < 0) {
        balanced = false;
        break;
      }
      code += '/""/';
      last = "/";
      at = end + 1;
    } else {
      code += char;
      if (!/\s/.test(char)) last = char;
      at += 1;
    }
  }
  return { code, strings, balanced };
}

/** The module specifiers `text` imports, re-exports from, or loads with `import(...)`. */
export function specifiersOf(text: string): string[] {
  const { code, strings } = scan(text);
  const found: string[] = [];
  for (const pattern of [
    /\bfrom\s*"#(\d+)"/g, // import x from "..."  and  export * from "..."
    /\bimport\s*"#(\d+)"/g, // import "..."
    /\bimport\s*\(\s*"#(\d+)"/g, // import("...")
  ]) {
    for (const match of code.matchAll(pattern)) found.push(strings[Number(match[1])]);
  }
  return found;
}

/**
 * The specifiers `text`, the source of the file `file`, imports from `typescript/` other than
 * `typescript/src/mod.ts`. `root` is the repository root. A specifier that is not a path (such as
 * `node:fs`) is never from `typescript/`.
 */
export function forbiddenImports(file: string, text: string, root: string): string[] {
  const port = join(root, "typescript");
  const entry = join(port, "src", "mod.ts");
  return specifiersOf(text).filter((specifier) => {
    if (!/^(\.|\/|file:)/.test(specifier)) return false;
    const target = specifier.startsWith("file:")
      ? fileURLToPath(specifier)
      : resolve(dirname(file), specifier);
    const inside = relative(port, target);
    return !inside.startsWith("..") && !isAbsolute(inside) && target !== entry;
  });
}

/**
 * What in `text` reaches the planning entry point: the name `plan` in code, however it is
 * imported or called, or the string `"plan"` that could name it as a property. The `planner`
 * namespace itself is allowed: the world uses its operator schema type.
 */
export function planningReferences(text: string): string[] {
  const { code, strings } = scan(text);
  const found: string[] = [];
  if (/\bplan\b/.test(code)) found.push("the name plan");
  if (strings.includes("plan")) found.push('the string "plan"');
  return found;
}

/**
 * The members of the planner's values that work out a number: an expression's value, a comparison's
 * truth, a goal's test, and a plan's replay. As members only, because the oracle has functions of
 * its own called `holds` and `satisfies`.
 */
const PLANNER_ARITHMETIC = ["evaluate", "holds", "isSatisfiedBy", "simulate", "validate"];

/** What in `text` reaches the planner's arithmetic, as a member or by its name in a string. */
export function arithmeticReferences(text: string): string[] {
  const { code, strings } = scan(text);
  return PLANNER_ARITHMETIC.filter(
    (name) =>
      new RegExp(`\\.\\s*${name}\\b`).test(code) ||
      new RegExp(`\\{[^{}]*\\b${name}\\b[^{}]*\\}\\s*=[^=]`).test(code) ||
      strings.includes(name),
  );
}

const TOOL = resolve(import.meta.dirname, "..");
const ROOT = resolve(TOOL, "..", "..");

/** Every `.ts` file under the tool, as an absolute path and its text. */
function sources(): { file: string; text: string }[] {
  return readdirSync(TOOL, { recursive: true })
    .map(String)
    .filter((name) => name.endsWith(".ts") && !name.split(/[\\/]/).includes("node_modules"))
    .sort()
    .map((name) => ({ file: join(TOOL, name), text: readFileSync(join(TOOL, name), "utf8") }));
}

const MOD = "../../../typescript/src/mod.ts";

test("the tool's sources are found, and each is scanned to its end", () => {
  const names = sources().map(({ file }) => relative(TOOL, file).split(/[\\/]/).join("/"));
  for (const expected of [
    "main.ts",
    "src/answer.ts",
    "src/fixture.ts",
    "src/oracle.ts",
    "src/reference.ts",
    "src/violation.ts",
    "src/world.ts",
    "tests/support.ts",
  ]) {
    assert.ok(names.includes(expected), `${expected} is not among ${names.join(", ")}`);
  }
  for (const { file, text } of sources()) {
    assert.ok(scan(text).balanced, `${relative(TOOL, file)} could not be scanned to its end`);
  }
});

test("no source file under tools/solve-rate imports from typescript/ but typescript/src/mod.ts", () => {
  const offending = sources().flatMap(({ file, text }) =>
    forbiddenImports(file, text, ROOT).map((specifier) => `${relative(TOOL, file)}: ${specifier}`),
  );
  assert.deepEqual(offending, []);
});

test("the scanner sees the imports the sources really have", () => {
  // If it saw none, the rule above would pass for nothing. The oracle and the world each import
  // the entry point and a sibling; none imports anything else under typescript/.
  const byFile = new Map(
    sources().map(({ file, text }) => [relative(TOOL, file).split(/[\\/]/).join("/"), text]),
  );
  for (const name of ["src/oracle.ts", "src/world.ts", "src/fixture.ts", "src/reference.ts"]) {
    const specifiers = specifiersOf(byFile.get(name) ?? "");
    assert.ok(specifiers.includes(MOD), `${name} imports ${specifiers.join(", ")}`);
    assert.ok(
      specifiers.some((specifier) => specifier.startsWith("./")),
      name,
    );
  }
  assert.ok(specifiersOf(byFile.get("main.ts") ?? "").includes("node:fs"));
});

test("src/oracle.ts and src/world.ts never reference the planning entry point", () => {
  for (const name of ["oracle.ts", "world.ts"]) {
    const text = readFileSync(join(TOOL, "src", name), "utf8");
    assert.deepEqual(planningReferences(text), [], name);
  }
});

test("the oracle, its arithmetic, and the world never reach the planner's arithmetic", () => {
  for (const name of ["arithmetic.ts", "oracle.ts", "world.ts"]) {
    const text = readFileSync(join(TOOL, "src", name), "utf8");
    assert.deepEqual(arithmeticReferences(text), [], name);
  }
  // The two that compute do not name the planner's namespace at all, not even for a type.
  for (const name of ["arithmetic.ts", "oracle.ts"]) {
    const { code } = scan(readFileSync(join(TOOL, "src", name), "utf8"));
    assert.doesNotMatch(code, /\bplanner\b/, name);
  }
});

test("a reference to the planner's arithmetic is caught, and the oracle's own is not", () => {
  const reaching: readonly (readonly [string, string])[] = [
    ["const value = expression.evaluate(values);", "evaluate"],
    ["const value = expression\n  .evaluate(values);", "evaluate"],
    ["if (comparison.holds(values)) count += 1;", "holds"],
    ["const met = goal.isSatisfiedBy(state);", "isSatisfiedBy"],
    ["const { evaluate } = expression;", "evaluate"],
    ['const run = comparison["holds"];', "holds"],
  ];
  for (const [text, name] of reaching) assert.deepEqual(arithmeticReferences(text), [name], text);
  for (const text of [
    'import { holds, sumUnder } from "./arithmetic.ts";',
    "if (!holds(comparison, theta)) continue;",
    "// comparison.holds(values) is the planner's\nexport const x = 1;",
  ]) {
    assert.deepEqual(arithmeticReferences(text), [], text);
  }
});

/** A tool source's name from the tool's folder, with `/` between its parts. */
function nameOf(file: string): string {
  return relative(TOOL, file).split(/[\\/]/).join("/");
}

test("only src/baseline.ts and src/strategies.ts call the planning entry point outside the tests", () => {
  const reaching = sources()
    .filter(({ file }) => !nameOf(file).startsWith("tests/"))
    .filter(({ text }) => planningReferences(text).length > 0)
    .map(({ file }) => nameOf(file));
  assert.deepEqual(reaching, ["src/baseline.ts", "src/strategies.ts"]);
});

test("the oracle, the reference, and the world never import baseline.ts, even indirectly", () => {
  const byFile = new Map(sources().map(({ file, text }) => [file, text]));
  const baseline = join(TOOL, "src", "baseline.ts");
  assert.ok(byFile.has(baseline));
  for (const name of ["oracle.ts", "reference.ts", "world.ts"]) {
    // Every tool file reached by following relative imports, the start among them.
    const reached = new Set([join(TOOL, "src", name)]);
    for (const file of reached) {
      for (const specifier of specifiersOf(byFile.get(file) ?? "")) {
        const target = resolve(dirname(file), specifier);
        if (specifier.startsWith(".") && byFile.has(target)) reached.add(target);
      }
    }
    assert.ok(!reached.has(baseline), `${name} reaches baseline.ts`);
    assert.ok(!reached.has(join(TOOL, "src", "strategies.ts")), `${name} reaches strategies.ts`);
  }
  // The walk does follow imports: main.ts reaches it.
  const main = specifiersOf(byFile.get(join(TOOL, "main.ts")) ?? "");
  assert.ok(main.includes("./src/baseline.ts"), main.join(", "));
});

test("an import from typescript/ other than the entry point is caught", async (t) => {
  const from = join(ROOT, "tools", "solve-rate", "src", "oracle.ts");
  const inTests = join(ROOT, "tools", "solve-rate", "tests", "any_test.ts");
  const mainTs = join(ROOT, "tools", "solve-rate", "main.ts");
  const offending: readonly (readonly [string, string, string, string])[] = [
    [
      "a named import of the planner",
      from,
      'import { plan } from "../../../typescript/src/planner/mod.ts";',
      "../../../typescript/src/planner/mod.ts",
    ],
    [
      "a type import of another layer",
      from,
      'import type { State } from "../../../typescript/src/fact_store/mod.ts";',
      "../../../typescript/src/fact_store/mod.ts",
    ],
    [
      "a namespace import",
      from,
      'import * as everything from "../../../typescript/src/planner/planner.ts";',
      "../../../typescript/src/planner/planner.ts",
    ],
    [
      "a re-export",
      from,
      'export * from "../../../typescript/src/unification/mod.ts";',
      "../../../typescript/src/unification/mod.ts",
    ],
    [
      "a named re-export",
      from,
      'export { plan } from "../../../typescript/src/planner/mod.ts";',
      "../../../typescript/src/planner/mod.ts",
    ],
    [
      "a side-effect import",
      from,
      'import "../../../typescript/src/planner/planner.ts";',
      "../../../typescript/src/planner/planner.ts",
    ],
    [
      "a dynamic import",
      from,
      'const planner = await import("../../../typescript/src/planner/mod.ts");',
      "../../../typescript/src/planner/mod.ts",
    ],
    [
      "a single-quoted import",
      from,
      "import { plan } from '../../../typescript/src/planner/mod.ts';",
      "../../../typescript/src/planner/mod.ts",
    ],
    [
      "an import over several lines",
      from,
      'import {\n  plan,\n  PlanningFailure,\n} from "../../../typescript/src/planner/mod.ts";',
      "../../../typescript/src/planner/mod.ts",
    ],
    [
      "an import from a test",
      inTests,
      'import { Plan } from "../../../typescript/src/planner/plan.ts";',
      "../../../typescript/src/planner/plan.ts",
    ],
    [
      "an import from main.ts",
      mainTs,
      'import { plan } from "../../typescript/src/planner/mod.ts";',
      "../../typescript/src/planner/mod.ts",
    ],
    [
      "a path that wanders back into typescript/",
      from,
      'import { x } from "../../../typescript/src/../src/planner/mod.ts";',
      "../../../typescript/src/../src/planner/mod.ts",
    ],
    [
      "the port's tests",
      from,
      'import { x } from "../../../typescript/tests/util.ts";',
      "../../../typescript/tests/util.ts",
    ],
    [
      "a file in the port's folder, not under src/",
      from,
      'import { x } from "../../../typescript/deno.ts";',
      "../../../typescript/deno.ts",
    ],
    [
      "an absolute path",
      from,
      `import { x } from "${join(ROOT, "typescript", "src", "planner", "mod.ts")}";`,
      join(ROOT, "typescript", "src", "planner", "mod.ts"),
    ],
    [
      "a file URL",
      from,
      `import { x } from "file://${join(ROOT, "typescript", "src", "planner", "mod.ts")}";`,
      `file://${join(ROOT, "typescript", "src", "planner", "mod.ts")}`,
    ],
  ];
  for (const [name, file, text, specifier] of offending) {
    await t.test(name, () => {
      assert.deepEqual(forbiddenImports(file, text, ROOT), [specifier]);
    });
  }
});

test("the entry point, a sibling file, and a node module are allowed", () => {
  const oracle = join(ROOT, "tools", "solve-rate", "src", "oracle.ts");
  const main = join(ROOT, "tools", "solve-rate", "main.ts");
  const tests = join(ROOT, "tools", "solve-rate", "tests", "x_test.ts");
  const allowed: readonly (readonly [string, string])[] = [
    [oracle, 'import { unification } from "../../../typescript/src/mod.ts";'],
    [oracle, 'import { type factStore, unification } from "../../../typescript/src/mod.ts";'],
    [oracle, 'import type { Answer } from "./answer.ts";'],
    [oracle, 'import { World } from "./world.ts";'],
    [main, 'import { language } from "../../typescript/src/mod.ts";'],
    [tests, 'import { language } from "../../../typescript/src/mod.ts";'],
    [main, 'import { readFileSync } from "node:fs";'],
    [main, 'import assert from "node:assert/strict";'],
    [main, 'export { run } from "./main.ts";'],
  ];
  for (const [file, text] of allowed) {
    assert.deepEqual(forbiddenImports(file, text, ROOT), [], text);
  }
});

test("an import in a comment or in a string is not an import", () => {
  const file = join(ROOT, "tools", "solve-rate", "src", "oracle.ts");
  const offending = `from "${MOD.replace("mod.ts", "planner/mod.ts")}"`;
  const harmless: readonly string[] = [
    `// import { plan } ${offending};`,
    `/* import { plan } ${offending}; */`,
    `/**\n * import { plan } ${offending};\n */\nexport const x = 1;`,
    `const text = 'import { plan } ${offending};';`,
    `const text = "import { plan } ${offending.replaceAll('"', "'")};";`,
    `const text = \`import { plan } \${1} ${offending}\`;`,
    `const pattern = /import ${offending.replaceAll('"', "[\"']")}/;`,
    `const quote = /["'\`]/;\nconst x = 1;`,
  ];
  for (const text of harmless) {
    assert.deepEqual(forbiddenImports(file, text, ROOT), [], text);
  }
});

test("a world that names the planning entry point is caught, however it names it", async (t) => {
  const reaching: readonly (readonly [string, string])[] = [
    ["a named import", 'import { plan } from "../../../typescript/src/planner/mod.ts";'],
    ["a renamed import", 'import { plan as run } from "../../../typescript/src/planner/mod.ts";'],
    ["a call through the namespace", "const outcome = planner.plan(goal, state, schemas);"],
    ["a destructured name", "const { plan } = planner;"],
    ["a renamed destructure", "const { plan: run } = planner;"],
    ["a bare call", "const outcome = plan(goal, state, schemas);"],
    ["a property by name", 'const run = planner["plan"];'],
    ["a property by name in a single-quoted string", "const run = planner['plan'];"],
  ];
  for (const [name, text] of reaching) {
    await t.test(name, () => {
      assert.ok(planningReferences(text).length > 0, text);
    });
  }
});

test("the planner namespace for its types, and the word in prose, are not the entry point", () => {
  const harmless: readonly string[] = [
    "import { type planner } from '../mod.ts';\nconst schemas: readonly planner.OperatorSchema[] = [];",
    "// it never calls the planner or plan\nexport const x = 1;",
    "/** A plan is a list of steps. */\nexport const y = 2;",
    'const message = "no plan found";',
    "const planned = 1;\nconst Plan = 2;\nconst plans = [];\nconst planCost = 3;",
    "const planner = 1;",
  ];
  for (const text of harmless) {
    assert.deepEqual(planningReferences(text), [], text);
  }
});

test("the scanner's own limits: an unterminated string or comment is not balanced", () => {
  assert.equal(scan("const x = 'abc;\nconst y = 1;").balanced, false);
  assert.equal(scan("/* never closed").balanced, false);
  assert.equal(scan("const x = `open").balanced, false);
  assert.equal(scan("const x = 1; // a comment with 'a quote\nconst y = 2;").balanced, true);
  assert.equal(scan("const r = /[/]'/; const y = 2;").balanced, true);
});
