/**
 * Internal test-time assertion helper; deliberately not re-exported from the public surface.
 *
 * The design treats some invariants (for example "no pending nogood at a groundable solution") as
 * defect checks that exist only in debug builds: .NET uses `Debug.Assert`, Rust `debug_assert!`.
 * TypeScript has no debug build, so the check is enabled by the `PLANTER_DEBUG_ASSERTIONS=1`
 * environment variable, which the package's `test` script sets. A consumer never sets it, so
 * `plan` never throws for a host: expected outcomes are failure values (ADR-0002).
 */

/** Name of the environment variable that turns debug assertions on. */
export const DEBUG_ASSERTIONS_ENV = "PLANTER_DEBUG_ASSERTIONS";

/** Whether the environment asks for debug assertions; read once at module load. */
const environmentEnabled: boolean = readEnvironmentFlag();

/** Reads the switch without assuming Node typings or a Node host; absent means off. */
function readEnvironmentFlag(): boolean {
  const host = globalThis as {
    readonly process?: { readonly env?: Readonly<Record<string, string | undefined>> };
  };
  return host.process?.env?.[DEBUG_ASSERTIONS_ENV] === "1";
}

/**
 * Throws an `Error` carrying `message()` when assertions are enabled and `condition` is false;
 * otherwise does nothing. `message` is only evaluated on failure.
 *
 * @param condition - The invariant, which must hold.
 * @param message - Lazily builds the defect description.
 * @param enabled - Overrides the environment switch; tests use it to force either mode.
 */
export function debugAssert(
  condition: boolean,
  message: () => string,
  enabled: boolean = environmentEnabled,
): void {
  if (enabled && !condition) {
    throw new Error(message());
  }
}
