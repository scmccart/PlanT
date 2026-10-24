import { Constant, Fact, type Result, type Term, Variable } from "../src/unification/mod.ts";

/** Unwraps an `ok` result, failing the test with the error's text otherwise. */
export function unwrap<T, E>(r: Result<T, E>): T {
  if (!r.ok) {
    const e = r.error as { message?: string };
    throw new Error(`unexpected err: ${e.message ?? String(r.error)}`);
  }
  return r.value;
}

/** Builds a string constant, failing the test on an invalid value. */
export const c = (s: string) => unwrap(Constant.string(s));

/** Builds a variable, failing the test on an invalid name. */
export const v = (name: string) => unwrap(Variable.create(name));

/** Builds a fact, failing the test on an invalid functor. */
export const fact = (functor: string, ...args: Term[]) => unwrap(Fact.create(functor, args));
