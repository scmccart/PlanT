//! The directed worlds of the soundness audit, shared by `audit_directed.rs` (the unmodified
//! planner must stay sound on them) and `audit_mutants.rs` (with one rule removed it must not).
//! Text format: see `World::parse` in `mod.rs`.
#![allow(dead_code, missing_docs)]

// (a) "Pending nogoods whose needed fact is a discharged condition are kept."
// S(?z) deletes w(?z) while w(a) is still open -> Nogood(w(?z), w(a)). O then DISCHARGES w(a) as a
// second effect while regressing q. ?z is bound only afterwards (j(a) is the first candidate).
// S(a) would delete w(a) between its supplier O and its consumer F.
pub const A_DISCHARGED_OPEN: &str = "
init j(a) j(b) j(c) j(d) j(e)
op F() pre[w(a) m] add[fin]
op S(?z) pre[j(?z) q] add[m] del[w(?z)]
op O() pre[] add[q w(a)]
goal fin
";

// (a'), the same with the needed fact SELECTED (regressed directly) rather than discharged:
// p sorts before q, so p(a) is the selected condition and q the discharged one.
pub const A_SELECTED: &str = "
init j(a) j(b) j(c) j(d) j(e)
op F() pre[p(a) m] add[fin]
op S(?z) pre[j(?z) q] add[m] del[p(?z)]
op O() pre[] add[q p(a)]
goal fin
";

// (b) protected-condition discharge. w(a) is true initially and is resolved (protected) BEFORE
// O is regressed (q has 3 achievers, w(a) 2 candidates). S(?z) was prepended earlier and probed
// against w(a) -> Nogood(w(?z), w(a)). O deletes and re-adds w(a): the discharge removes w(a)
// from `protected`. ?z is bound last. S(a) would delete w(a) after O re-added it.
pub const B_PROTECTED_DISCHARGE: &str = "
init w(a) j(a) j(b) j(c) j(d) j(e) fuel
op F() pre[w(a) m] add[fin]
op S(?z) pre[j(?z) q] add[m] del[w(?z)]
op O() pre[fuel] add[q w(a)] del[w(a) fuel]
op D1() pre[never1] add[q]
op D2() pre[never2] add[q]
goal fin
";

// (b'') the binding twin: the re-adding effect is w(?y), bound to a only by the discharge.
pub const B_PROTECTED_DISCHARGE_BINDING: &str = "
init w(a) j(a) j(b) j(c) j(d) j(e) fuel r(a) r(b)
op F() pre[w(a) m] add[fin]
op S(?z) pre[j(?z) q] add[m] del[w(?z)]
op O(?y) pre[fuel r(?y)] add[q w(?y)] del[w(a) fuel]
op D1() pre[never1] add[q]
op D2() pre[never2] add[q]
goal fin
";

// (b''') a step prepended AFTER the discharge must be free to delete the fact (it runs before the
// re-adding step), and a step that needs it before O must get it from the initial state.
pub const B_DELETE_BEFORE_READD: &str = "
init w(a) fuel
op F() pre[w(a) m] add[fin]
op O() pre[fuel k] add[m w(a)] del[fuel]
op K() pre[w(a)] add[k] del[w(a)]
goal fin
";

// (d) duplicate-dropping. S1(?z1) and S2(?z2) each record Nogood(w(?z), w(a)); J(?y) then aliases
// ?z1 and ?z2 (one instance discharges both j conditions), making the two nogoods equivalent, so
// one is dropped. The survivor must still reject ?y = a (src(a) is the first candidate).
pub const D_DEDUP_THEN_VIOLATION: &str = "
init w(a) src(a) src(b)
op F() pre[w(a) m1 m2] add[fin]
op S1(?z) pre[j(?z)] add[m1] del[w(?z)]
op S2(?z) pre[j(?z)] add[m2] del[w(?z)]
op J(?y) pre[src(?y)] add[j(?y)]
goal fin
";

// (e) same-theta collapse of duplicate add effects (and a free + binding match on one condition).
pub const E_DUPLICATE_EFFECTS: &[&str] = &[
    "
init r(a) r(b)
op A(?y) pre[r(?y)] add[g p(?y) p(?y) p(a)]
goal g p(a) p(?x)
",
    "
init r(b) r(a) k
op A(?y,?z) pre[r(?y) r(?z)] add[g p(?y) p(?z) p(?y)] del[k]
op B() pre[k] add[h]
goal g h p(a) p(b)
",
    "
init e(a,b) e(b,a)
op A(?y,?z) pre[e(?y,?z)] add[g p(?y,?z) p(?z,?y) p(?y,?y)] del[e(?z,?y)]
goal g p(?x,?x) p(a,b) e(?u,a)
",
];

// (f) a resolved condition is guarded against every later-prepended step, with textually
// identical open conditions, one resolved and one regressed.
pub const F_IDENTICAL_CONDITIONS: &[&str] = &[
    // two consumers of p(a); K deletes it; valid plans must re-add it or use K2(b)
    "
init p(a) t t2(a) t2(b)
op Use1() pre[p(a) k] add[g1]
op Use2() pre[p(a)] add[g2]
op K() cost=1 pre[t] add[k] del[p(a)]
op K2(?z) cost=3 pre[t2(?z)] add[k] del[p(?z)]
op Mk() cost=1 pre[] add[p(a)]
goal g1 g2
",
    // identical only after binding: p(?x) may resolve to p(a) while p(a) is regressed, or v.v.
    "
init p(a) s(a) s(b)
op G(?z) pre[s(?z)] add[done] del[p(?z)]
op R() cost=5 pre[] add[p(a)]
goal done p(?x) p(a)
",
    // duplicate goal conditions, and a deleter whose argument is a precondition-only variable
    "
init p(a) p(b) tok(a) tok(b)
op G() pre[tok(?h)] add[done] del[p(?h) tok(?h)]
goal p(a) done p(a)
",
    // the only fact that can satisfy a repeated-variable condition is the one the step deletes
    "
init e(a,b) e(b,b)
op Mk() pre[] add[g] del[e(b,b)]
goal g e(?x,?x)
",
];

// Miscellaneous silent-wrong-answer bait.
pub const MISC: &[&str] = &[
    // goal variables named exactly like schema variables (capture bait), same schema three times
    "
init at(a) road(a,b) road(b,c) road(c,d)
op Mv(?x,?y) pre[at(?x) road(?x,?y)] add[at(?y) was(?x)] del[at(?x)]
goal at(?y) was(?x) road(?x,?y) was(a)
",
    // swap: delete unifiable with add; repeated variable must not be produced
    "
init on(a,b) clear
op Swap(?x,?y) pre[on(?x,?y) clear] add[on(?y,?x)] del[on(?x,?y)]
goal on(b,a) on(?x,?x)
",
    "
init on(a,b) on(c,c) clear
op Swap(?x,?y) pre[on(?x,?y) clear] add[on(?y,?x)] del[on(?x,?y)]
goal on(b,a) on(?x,?x)
",
    // fast path with a shared variable: only x=b satisfies both
    "
init p(a) p(b) q(b)
op Bad() pre[] add[q(a)] del[p(a)]
goal p(?x) q(?x)
",
    // a consumed resource needed twice. T(a), Refill(), T(b) is valid, but the planner returns
    // SearchExhausted under BOTH option sets (2 and 3 nodes): `done(b)` has fewer candidates than
    // `r`, so it is selected first and its only achiever T(b) deletes the still-open `r`. This is
    // the documented "selection commitment" completeness boundary, not a soundness defect; it is
    // recorded here only because the audit tripped over it. No assertion on plan existence.
    "
init raw(a) raw(b) r
op T(?x) cost=1 pre[raw(?x) r] add[done(?x)] del[r]
op Refill() cost=1 pre[] add[r]
goal done(a) done(b)
",
    // delete and re-add through different variables that are only equal after binding
    "
init p(a) s(a) s(b)
op Rf(?y,?z) pre[s(?y) s(?z)] add[p(?y) q] del[p(?z)]
goal p(a) q
",
    "
init p(a) s(a) s(b)
op Rf(?y,?z) pre[s(?y) s(?z)] add[p(?y) q] del[p(?z)]
goal p(b) q p(a)
",
];
