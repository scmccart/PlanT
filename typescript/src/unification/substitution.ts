import { Fact } from "./fact.ts";
import { isVariable, keyOf, type Term, type Variable } from "./term.ts";

/** One frame of the binding chain: `variable ↦ term`, the frame it extends, and the chain length. */
interface Node {
  readonly variable: Variable;
  readonly term: Term;
  readonly parent: Node | undefined;
  readonly length: number;
}

/**
 * The chain-length cutoff at or under which `equals` compares by direct walks instead of
 * allocating the maps its memoized path needs. This is the value Rust measured and Design 13
 * adopted; both sides must be at or under it to take the short path.
 */
const SMALL_CHAIN_THRESHOLD = 32;

// Binding is module-private: the `let` is assigned in the class's static block, the only code
// that may call the private constructor, and is reachable from outside only through `bind`.
let makeSubstitution: (head: Node | undefined) => Substitution;

/**
 * Extends `theta` with `variable ↦ term`, returning a new substitution; `theta` and every value
 * sharing structure with it are untouched. Only the unifier may call this, and only with an
 * already-walked (unbound) variable, which keeps every chain finite and acyclic.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function bind(theta: Substitution, variable: Variable, term: Term): Substitution {
  const parent = headOf(theta);
  return makeSubstitution(
    Object.freeze({ variable, term, parent, length: (parent?.length ?? 0) + 1 }),
  );
}

const HEAD = Symbol("head");

function headOf(theta: Substitution): Node | undefined {
  return theta[HEAD];
}

function sameTerm(a: Term, b: Term): boolean {
  return keyOf(a) === keyOf(b);
}

/**
 * Persistent bindings `Variable ↦ Term`, an immutable cons chain. Extending allocates one frame
 * on top of the existing chain, so older substitutions stay valid and backtracking is free.
 * Bindings may chain (`?log ↦ ?tree ↦ oak3`); {@link Substitution.walk} resolves them lazily.
 */
export class Substitution {
  /** The empty substitution: no bindings. */
  static readonly EMPTY: Substitution = new Substitution(undefined);

  /** @internal The newest frame, or `undefined` when empty; readable only inside this module. */
  declare readonly [HEAD]: Node | undefined;

  /** Not callable outside this module; use {@link Substitution.EMPTY} and the unifier. */
  private constructor(head: Node | undefined) {
    Object.defineProperty(this, HEAD, { value: head });
    Object.freeze(this);
  }

  static {
    makeSubstitution = (head: Node | undefined): Substitution => new Substitution(head);
  }

  /**
   * Dereferences `term` through the chain to a constant or an unbound variable. No path
   * compression: the chain is never mutated, so repeated calls re-walk it.
   */
  walk(term: Term): Term {
    let current = term;
    for (;;) {
      if (!isVariable(current)) return current;
      const next = this.get(current);
      if (next === undefined) return current;
      current = next;
    }
  }

  /** Full replacement of `term`; terms are flat, so this is exactly {@link Substitution.walk}. */
  apply(term: Term): Term {
    return this.walk(term);
  }

  /**
   * Applies this substitution to every argument of `fact`. Returns `fact` itself when no
   * argument changes.
   */
  applyFact(fact: Fact): Fact {
    if (fact.isGround) return fact;
    let rebuilt: Term[] | undefined;
    for (let i = 0; i < fact.args.length; i++) {
      const arg = fact.args[i];
      const applied = this.walk(arg);
      if (!sameTerm(applied, arg)) {
        rebuilt ??= [...fact.args];
        rebuilt[i] = applied;
      }
    }
    if (rebuilt === undefined) return fact;
    const result = Fact.create(fact.functor, rebuilt);
    if (!result.ok) {
      throw new Error("Planner bug: applyFact rebuilt a fact with an invalid functor");
    }
    return result.value;
  }

  /**
   * The most recent direct binding of `variable`: exactly one hop, no chain resolution (unlike
   * {@link Substitution.walk}). `undefined` when unbound.
   */
  get(variable: Variable): Term | undefined {
    const key = keyOf(variable);
    for (let node = this[HEAD]; node !== undefined; node = node.parent) {
      if (keyOf(node.variable) === key) return node.term;
    }
    return undefined;
  }

  /** The number of distinct bound variables; a rebound variable counts once. */
  get size(): number {
    return this.latest().size;
  }

  /**
   * The bindings, one pair per distinct variable, oldest-bound first; a rebound variable sits
   * where its most recent binding was made.
   */
  entries(): IterableIterator<[Variable, Term]> {
    const pairs = [...this.latest().values()].reverse();
    return pairs.map((n): [Variable, Term] => [n.variable, n.term]).values();
  }

  /**
   * ADR-0006 walked-resolution equality: the same set of bound variables, each walking to the
   * same term on both sides (an unbound terminal must be the same variable). Binding order and
   * chain shape do not matter. Linear in chain length: at or under the threshold it compares by
   * direct walks, above it each side's chain is resolved once with memoization.
   */
  equals(other: Substitution): boolean {
    if (this === other) return true;
    const mine = this[HEAD];
    const theirs = other[HEAD];
    if (mine === theirs) return true;
    if (
      (mine?.length ?? 0) <= SMALL_CHAIN_THRESHOLD &&
      (theirs?.length ?? 0) <= SMALL_CHAIN_THRESHOLD
    ) {
      return this.equalsSmall(other);
    }
    const resolvedMine = this.resolved();
    const resolvedTheirs = other.resolved();
    if (resolvedMine.size !== resolvedTheirs.size) return false;
    for (const [key, term] of resolvedMine) {
      const o = resolvedTheirs.get(key);
      if (o === undefined || !sameTerm(term, o)) return false;
    }
    return true;
  }

  /** `{?x ↦ oak3, ?y ↦ ?x}` in `entries()` order, or `{}` when empty. */
  toString(): string {
    const parts: string[] = [];
    for (const [variable, term] of this.entries()) parts.push(`${variable} ↦ ${term}`);
    return `{${parts.join(", ")}}`;
  }

  /** Each distinct variable's newest frame, keyed by canonical key, in newest-first order. */
  private latest(): Map<string, Node> {
    const map = new Map<string, Node>();
    for (let node = this[HEAD]; node !== undefined; node = node.parent) {
      const key = keyOf(node.variable);
      if (!map.has(key)) map.set(key, node);
    }
    return map;
  }

  /** Short-chain path: same distinct variables and same walk per variable, no maps allocated. */
  private equalsSmall(other: Substitution): boolean {
    const mine = this.distinctSmall();
    const theirs = other.distinctSmall();
    if (mine.length !== theirs.length) return false;
    const theirKeys = theirs.map(keyOf);
    return mine.every(
      (variable) =>
        theirKeys.includes(keyOf(variable)) && sameTerm(this.walk(variable), other.walk(variable)),
    );
  }

  /** The distinct bound variables, newest binding first, found by linear scan for short chains. */
  private distinctSmall(): Variable[] {
    const vars: Variable[] = [];
    const keys: string[] = [];
    for (let node = this[HEAD]; node !== undefined; node = node.parent) {
      const key = keyOf(node.variable);
      if (!keys.includes(key)) {
        keys.push(key);
        vars.push(node.variable);
      }
    }
    return vars;
  }

  /**
   * Every distinct bound variable (by key) mapped to the term it walks to. One pass collects each
   * variable's newest binding; resolution then follows each path once and back-fills every
   * variable on it, so the whole pass is linear. Iterative, because chains can be long.
   */
  private resolved(): Map<string, Term> {
    const raw = new Map<string, Term>();
    for (const [key, node] of this.latest()) raw.set(key, node.term);
    const resolved = new Map<string, Term>();
    for (const start of raw.keys()) {
      if (resolved.has(start)) continue;
      const path = [start];
      let current: Term | undefined = raw.get(start);
      let result: Term;
      for (;;) {
        if (current === undefined) throw new Error("Planner bug: unreachable");
        if (!isVariable(current)) {
          result = current;
          break;
        }
        const key = keyOf(current);
        const cached = resolved.get(key);
        if (cached !== undefined) {
          result = cached;
          break;
        }
        const next = raw.get(key);
        if (next === undefined) {
          result = current;
          break;
        }
        path.push(key);
        current = next;
      }
      for (const key of path) resolved.set(key, result);
    }
    return resolved;
  }
}
