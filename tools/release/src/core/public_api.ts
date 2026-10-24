/**
 * Shipping the .NET public API surface: moving `PublicAPI.Unshipped.txt` into
 * `PublicAPI.Shipped.txt`, which the release PR does for every .NET package when .NET releases.
 *
 * The function takes and returns text — reading and writing files is the shell's job.
 */

/** The header both files carry, and the only line a freshly emptied Unshipped file holds. */
export const PUBLIC_API_HEADER = "#nullable enable";

/** The prefix an Unshipped line carries when its entry leaves the shipped surface. */
const REMOVED_PREFIX = "*REMOVED*";

/** Both files' new text. */
export interface PublicApi {
  readonly shipped: string;
  readonly unshipped: string;
}

/**
 * Ships the pending surface: every Unshipped entry joins Shipped, every entry named by a
 * `*REMOVED*` line leaves it, and Unshipped is reset to its header. Shipped keeps one header line
 * and lists its entries in the ordinal order the design specifies.
 */
export function shipPublicApi(shipped: string, unshipped: string): PublicApi {
  const pending = entriesOf(unshipped);
  const removed = new Set(
    pending
      .filter((entry) => entry.startsWith(REMOVED_PREFIX))
      .map((entry) => entry.slice(REMOVED_PREFIX.length)),
  );
  const added = pending.filter((entry) => !entry.startsWith(REMOVED_PREFIX));

  const kept = entriesOf(shipped).filter((entry) => !removed.has(entry));
  // The default comparator is code-unit ordering — C#'s `StringComparer.Ordinal`, and stable
  // across machines as a locale-aware comparison would not be.
  const entries = [...new Set([...kept, ...added])].sort();

  return { shipped: render(entries), unshipped: render([]) };
}

/** A file's entries: its lines, without the header and without the blank ones. */
function entriesOf(text: string): readonly string[] {
  return text.split("\n").filter((line) => line.length > 0 && line !== PUBLIC_API_HEADER);
}

/** A `PublicAPI.*.txt` file: the header, the entries, and one trailing newline. */
function render(entries: readonly string[]): string {
  return [PUBLIC_API_HEADER, ...entries].join("\n") + "\n";
}
