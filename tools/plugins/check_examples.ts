/**
 * Checks every `.plant` example in the agent plugin's Markdown sources against the real loader
 * (openspec change `agent-plugin`, design decisions 3 and 4).
 *
 * A fenced code block (backticks or tildes, a fence of three or more, closed by a fence of the same
 * character at least as long) whose info string's first word is `plant` is a checked example. Its
 * info string takes one of two forms:
 *
 * - `plant`: the block's text must load.
 * - `plant fails=<kind>@<line>:<column>`: the block's text must fail to load, and the first error
 *   the loader reports must be exactly that kind, line, and column. A syntax failure holds one
 *   error. A semantic failure may hold several, and the loader sorts them by line, then column,
 *   then kind name; the mark is compared with the first in that order.
 *
 * Anything else after `plant` is rejected, and so is a `plant` block holding a `{{@` template
 * marker, since a checked example must read the same in every build target. Blocks with any other
 * info string (`text`, `rust`, none at all) are not checked.
 *
 * The block's text is its content lines, each ending in a line feed, as CommonMark gives it, so a
 * loader line `n` is Markdown line `fence + n`. A fence may be indented (inside a list item, say);
 * that indentation, up to the opening fence's, is removed from each content line.
 *
 * Usage, from the repository root on the Node pinned in `typescript/.nvmrc`:
 *
 * ```text
 * node --permission --allow-fs-read=plugins/src/ --allow-fs-read=typescript/src/ \
 *   --allow-fs-read=tools/plugins/ tools/plugins/check_examples.ts [root...]
 * ```
 *
 * Each root (default `plugins/src/plugins`) is scanned recursively for `.md` files. Exit codes: 0
 * when every example behaves as marked, 1 when any does not, 2 on a usage error, which includes a
 * root holding no `.md` file, so a mistyped path cannot pass silently.
 *
 * @module
 */

import { readdirSync, readFileSync, statSync } from "node:fs";
import { join } from "node:path";
import { type LoadErrorKind, load } from "../../typescript/src/language/mod.ts";
import { err, ok, type Result } from "../../typescript/src/unification/result.ts";

/**
 * Every load error kind, spelled as `docs/designs/language.md` spells it. A record over
 * {@link LoadErrorKind}, so the compiler rejects a missing or an extra kind.
 */
const LOAD_ERROR_KINDS: Readonly<Record<LoadErrorKind, true>> = {
  unexpectedCharacter: true,
  unexpectedToken: true,
  unexpectedEndOfText: true,
  unterminatedString: true,
  invalidEscape: true,
  blankString: true,
  malformedNumber: true,
  integerOutOfRange: true,
  numberOutOfRange: true,
  reservedWord: true,
  rulesNotSupported: true,
  nestedTerm: true,
  emptyArguments: true,
  nonGroundFact: true,
  parameterNotVariable: true,
  duplicateSection: true,
  invalidCost: true,
  invalidLimit: true,
  expressionNotAllowed: true,
  unnamedGoal: true,
  duplicateGoalName: true,
  unboundEffectVariable: true,
  duplicateSchemaSignature: true,
  unusedParameter: true,
  unbindableParameter: true,
  unboundNumericVariable: true,
  limitKeyNotInPattern: true,
  limitVariableShared: true,
};

function isLoadErrorKind(name: string): name is LoadErrorKind {
  return Object.hasOwn(LOAD_ERROR_KINDS, name);
}

/** One fenced code block found in a Markdown text. */
export interface FencedBlock {
  /** The 1-based Markdown line of the opening fence. */
  readonly line: number;
  /** The info string after the opening fence, trimmed. */
  readonly info: string;
  /** The content lines, each ending in a line feed. */
  readonly text: string;
  /** Whether a closing fence was found; an unclosed block runs to the end of the text. */
  readonly closed: boolean;
}

/** A load error as the checker compares it: its kind and 1-based position. */
export interface ErrorMark {
  /** The load error kind. */
  readonly kind: LoadErrorKind;
  /** The 1-based line within the example. */
  readonly line: number;
  /** The 1-based column within the example, in Unicode code points. */
  readonly column: number;
}

/** What a `plant` block's info string says its text does. */
export type Expectation =
  | { readonly kind: "loads" }
  | { readonly kind: "fails"; readonly error: ErrorMark };

/** The outcome of checking one block. */
export type BlockOutcome =
  | { readonly kind: "ignored" }
  | { readonly kind: "passed" }
  | { readonly kind: "failed"; readonly message: string };

/** One example that did not behave as marked. */
export interface ExampleFailure {
  /** The file, as the caller named it. */
  readonly file: string;
  /** The 1-based Markdown line of the block's opening fence. */
  readonly line: number;
  /** What went wrong, with the stated and the actual outcome. */
  readonly message: string;
}

/** The result of checking one Markdown text. */
export interface FileReport {
  /** How many `plant` blocks the text holds. */
  readonly examples: number;
  /** The blocks among them that did not behave as marked. */
  readonly failures: readonly ExampleFailure[];
}

const OPENING_FENCE = /^([ \t]*)(`{3,}|~{3,})(.*)$/;

/** Extracts every fenced code block from `markdown`, in order. */
export function extractBlocks(markdown: string): FencedBlock[] {
  const lines = markdown.split("\n").map((line) => line.replace(/\r$/, ""));
  const blocks: FencedBlock[] = [];
  let index = 0;
  while (index < lines.length) {
    const opening = OPENING_FENCE.exec(lines[index] ?? "");
    const fence = opening?.[2];
    const rest = opening?.[3] ?? "";
    // A backtick fence's info string may not hold a backtick (CommonMark), so ``` `x` ``` inline
    // code at the start of a line is not a fence.
    if (opening === null || fence === undefined || (fence[0] === "`" && rest.includes("`"))) {
      index += 1;
      continue;
    }
    const indent = (opening[1] ?? "").length;
    const closing = new RegExp(`^[ \\t]*${fence[0] === "`" ? "`" : "~"}{${fence.length},}[ \\t]*$`);
    const content: string[] = [];
    let end = index + 1;
    while (end < lines.length && !closing.test(lines[end] ?? "")) {
      content.push(stripIndent(lines[end] ?? "", indent));
      end += 1;
    }
    const closed = end < lines.length;
    // An unclosed block runs to the end, where a final line feed leaves one empty line behind.
    if (!closed && content.at(-1) === "") content.pop();
    blocks.push({
      line: index + 1,
      info: rest.trim(),
      text: content.map((line) => `${line}\n`).join(""),
      closed,
    });
    index = end + 1;
  }
  return blocks;
}

function stripIndent(line: string, indent: number): string {
  let cut = 0;
  while (cut < indent && (line[cut] === " " || line[cut] === "\t")) cut += 1;
  return line.slice(cut);
}

/** Whether an info string marks a checked example: its first word is exactly `plant`. */
export function isPlantInfo(info: string): boolean {
  return info.split(/\s+/)[0] === "plant";
}

const FAILS = /^fails=([A-Za-z]+)@([1-9][0-9]*):([1-9][0-9]*)$/;

/**
 * Parses a `plant` info string into what its block must do, or a message saying why the string
 * is malformed.
 */
export function parseInfo(info: string): Result<Expectation, string> {
  const words = info.trim().split(/\s+/);
  if (words[0] !== "plant") return err(`'${info}' is not a plant info string`);
  const attributes = words.slice(1);
  if (attributes.length === 0) return ok({ kind: "loads" });
  if (attributes.length > 1) {
    return err(
      `malformed info string '${info}': expected 'plant' or 'plant fails=<kind>@<line>:<column>'`,
    );
  }
  const attribute = attributes[0] ?? "";
  if (!attribute.startsWith("fails=")) {
    return err(`unknown attribute '${attribute}' in info string '${info}'`);
  }
  const match = FAILS.exec(attribute);
  if (match === null) {
    return err(`malformed '${attribute}': expected fails=<kind>@<line>:<column>`);
  }
  const kind = match[1] ?? "";
  if (!isLoadErrorKind(kind)) return err(`unknown load error kind '${kind}' in '${attribute}'`);
  return ok({
    kind: "fails",
    error: { kind, line: Number(match[2]), column: Number(match[3]) },
  });
}

function describe(mark: ErrorMark): string {
  return `${mark.kind}@${mark.line}:${mark.column}`;
}

/**
 * Checks one fenced block. A block whose info string's first word is not `plant` is ignored; a
 * `plant` block passes when its text loads or fails exactly as its info string says.
 */
export function checkBlock(block: FencedBlock): BlockOutcome {
  if (!isPlantInfo(block.info)) return { kind: "ignored" };
  const expectation = parseInfo(block.info);
  if (!expectation.ok) return { kind: "failed", message: expectation.error };
  if (!block.closed) return { kind: "failed", message: "the plant block has no closing fence" };
  if (block.text.includes("{{@")) {
    return {
      kind: "failed",
      message:
        "the plant block holds a '{{@' template marker; a checked example must not vary by target",
    };
  }
  const loaded = load(block.text);
  const stated =
    expectation.value.kind === "loads" ? "loads" : `fails=${describe(expectation.value.error)}`;
  if (loaded.ok) {
    if (expectation.value.kind === "loads") return { kind: "passed" };
    return { kind: "failed", message: `stated ${stated}, actual loads` };
  }
  // A syntax failure holds one error; a semantic failure holds every error, sorted by line, then
  // column, then kind name. The mark names the first.
  const [first] = loaded.error.errors;
  if (first === undefined) throw new Error("check_examples bug: LoadErrors is never empty");
  const actual = `fails=${describe(first)} (${first.message})`;
  if (expectation.value.kind === "fails") {
    const want = expectation.value.error;
    if (first.kind === want.kind && first.line === want.line && first.column === want.column) {
      return { kind: "passed" };
    }
  }
  return { kind: "failed", message: `stated ${stated}, actual ${actual}` };
}

/** Checks every `plant` block in one Markdown text, naming failures by `file`. */
export function checkMarkdown(file: string, markdown: string): FileReport {
  let examples = 0;
  const failures: ExampleFailure[] = [];
  for (const block of extractBlocks(markdown)) {
    const outcome = checkBlock(block);
    if (outcome.kind === "ignored") continue;
    examples += 1;
    if (outcome.kind === "failed")
      failures.push({ file, line: block.line, message: outcome.message });
  }
  return { examples, failures };
}

/** Formats a failure as `<file>:<line>: <message>`. */
export function formatFailure(failure: ExampleFailure): string {
  return `${failure.file}:${failure.line}: ${failure.message}`;
}

/** The default root: the plugin sources, so a failure names an editable file. */
export const DEFAULT_ROOT = "plugins/src/plugins";

const USAGE = "usage: check_examples.ts [root...]  (default root: plugins/src/plugins)";

function markdownFiles(root: string): string[] | null {
  try {
    if (statSync(root).isFile()) return root.endsWith(".md") ? [root] : [];
    return readdirSync(root, { recursive: true, withFileTypes: true })
      .filter((entry) => entry.isFile() && entry.name.endsWith(".md"))
      .map((entry) => join(entry.parentPath, entry.name))
      .sort();
  } catch {
    return null;
  }
}

function plural(count: number, noun: string): string {
  return `${count} ${noun}${count === 1 ? "" : "s"}`;
}

/**
 * Runs the checker over `args` (the roots), writing to `out`, and returns the exit code: 0 when
 * every example behaves as marked, 1 when any does not, 2 on a usage error.
 */
export function run(args: readonly string[], out: (line: string) => void): number {
  if (args.some((arg) => arg.startsWith("-"))) {
    out(USAGE);
    return 2;
  }
  const roots = args.length === 0 ? [DEFAULT_ROOT] : args;
  const files: string[] = [];
  for (const root of roots) {
    const found = markdownFiles(root);
    if (found === null || found.length === 0) {
      out(`error: ${found === null ? "cannot read" : "no .md files under"} '${root}'`);
      out(USAGE);
      return 2;
    }
    files.push(...found);
  }
  let examples = 0;
  let failed = 0;
  for (const file of files) {
    const report = checkMarkdown(file, readFileSync(file, "utf8"));
    examples += report.examples;
    failed += report.failures.length;
    for (const failure of report.failures) out(formatFailure(failure));
  }
  out(
    `checked ${plural(examples, "plant example")} in ${plural(files.length, "file")}: ${failed} failed`,
  );
  return failed === 0 ? 0 : 1;
}

if (import.meta.main) {
  process.exitCode = run(process.argv.slice(2), (line) => console.log(line));
}
