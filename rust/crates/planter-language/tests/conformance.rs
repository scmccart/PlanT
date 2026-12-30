//! The language conformance runner (`[[test]] harness = false`): `cargo test -p planter-language
//! --test conformance`.
//!
//! Discovers every case under the shared root-level `fixtures/language/` and runs each as a named
//! trial (`load::<name>`, `write::<name>`), following `fixtures/language/README.md`. A file the
//! runner cannot read or does not understand is a failing trial naming that file, never a skip.

#[path = "conformance/model.rs"]
mod model;

use std::collections::{BTreeMap, HashSet};
use std::path::{Path, PathBuf};
use std::sync::Arc;

use libtest_mimic::{Arguments, Failed, Trial};
use model::{
    ComparisonDto, CostDto, DocumentDto, ErrorDto, FactDto, GoalDto, LimitDto, LoadCase,
    LoadExpectation, OperatorDto, TermDto, WriteCase, WriteExpectation,
};
use planter_fact_store::State;
use planter_language::{
    Document, LoadErrorKind, LoadPhase, NamedGoal, WriteErrorKind, load, write,
};
use planter_planner::{
    ActionCost, Comparison, Cost, Effect, EffectArgument, Expression, Goal, Limit, Number, Operand,
    OperatorSchema, Relation, SchemaSet, Sign,
};
use planter_unification::{Constant, Fact, GroundFact, Renaming, Symbol, Term, Variable};

fn main() {
    let args = Arguments::from_args();
    let root = fixtures_root();
    let mut trials = Vec::new();
    let mut load_count = 0;
    let mut write_count = 0;

    match discover_load_cases(&root.join("load")) {
        Ok((cases, problems)) => {
            load_count = cases.len();
            trials.extend(cases.into_iter().map(load_trial));
            trials.extend(problems.into_iter().map(problem_trial));
        }
        Err(problem) => trials.push(problem_trial(problem)),
    }
    match discover_write_cases(&root.join("write")) {
        Ok((cases, problems)) => {
            write_count = cases.len();
            trials.extend(cases.into_iter().map(write_trial));
            trials.extend(problems.into_iter().map(problem_trial));
        }
        Err(problem) => trials.push(problem_trial(problem)),
    }
    trials.push(Trial::test("meta::cases-exist", move || {
        if load_count == 0 || write_count == 0 {
            Err(Failed::from(format!(
                "expected load and write cases under fixtures/language/, found {load_count} load \
                 and {write_count} write cases"
            )))
        } else {
            Ok(())
        }
    }));

    libtest_mimic::run(&args, trials).exit();
}

/// `{CARGO_MANIFEST_DIR}/../../../fixtures/language`: the shared suite at the repository root.
fn fixtures_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../fixtures/language")
}

/// A file the runner cannot pair into a case: it fails the run under its own name.
struct Problem {
    file: String,
    detail: String,
}

fn problem_trial(problem: Problem) -> Trial {
    Trial::test(format!("malformed::{}", problem.file), move || {
        Err(Failed::from(format!(
            "malformed case file '{}': {}",
            problem.file, problem.detail
        )))
    })
}

/// A load case: its directory and its name (the files' shared base name).
struct LoadCaseFiles {
    dir: PathBuf,
    name: String,
    has_canonical: bool,
}

/// A file's name and its path.
type NamedFile = (String, PathBuf);

/// An error kind at a line and column.
type LocatedKind = (LoadErrorKind, usize, usize);

/// Lists `dir`'s files, or a problem naming the directory.
fn list_files(dir: &Path) -> Result<Vec<NamedFile>, Problem> {
    let display = dir.display().to_string();
    let entries = std::fs::read_dir(dir).map_err(|err| Problem {
        file: display.clone(),
        detail: format!("cannot read the directory: {err}"),
    })?;
    let mut files = Vec::new();
    for entry in entries {
        let entry = entry.map_err(|err| Problem {
            file: display.clone(),
            detail: format!("cannot read a directory entry: {err}"),
        })?;
        let name = entry.file_name().to_string_lossy().into_owned();
        files.push((name, entry.path()));
    }
    files.sort_by(|(a, _), (b, _)| a.as_bytes().cmp(b.as_bytes()));
    Ok(files)
}

fn discover_load_cases(dir: &Path) -> Result<(Vec<LoadCaseFiles>, Vec<Problem>), Problem> {
    let mut problems = Vec::new();
    // For each base name: (has .json, has .plant, has .canonical.plant).
    let mut families: BTreeMap<String, (bool, bool, bool)> = BTreeMap::new();
    for (file, path) in list_files(dir)? {
        let label = format!("load/{file}");
        if path.is_dir() {
            problems.push(Problem {
                file: label,
                detail: "a directory where only case files belong".to_string(),
            });
        } else if let Some(name) = file.strip_suffix(".canonical.plant") {
            families.entry(name.to_string()).or_default().2 = true;
        } else if let Some(name) = file.strip_suffix(".plant") {
            families.entry(name.to_string()).or_default().1 = true;
        } else if let Some(name) = file.strip_suffix(".json") {
            families.entry(name.to_string()).or_default().0 = true;
        } else {
            problems.push(Problem {
                file: label,
                detail: "not a .json, .plant, or .canonical.plant file".to_string(),
            });
        }
    }
    let mut cases = Vec::new();
    for (name, (json, plant, canonical)) in families {
        match (json, plant) {
            (true, true) => cases.push(LoadCaseFiles {
                dir: dir.to_path_buf(),
                name,
                has_canonical: canonical,
            }),
            (true, false) => problems.push(Problem {
                file: format!("load/{name}.json"),
                detail: format!("there is no load/{name}.plant beside it"),
            }),
            (false, true) => problems.push(Problem {
                file: format!("load/{name}.plant"),
                detail: format!("there is no load/{name}.json beside it"),
            }),
            (false, false) => problems.push(Problem {
                file: format!("load/{name}.canonical.plant"),
                detail: format!("there is no load/{name}.json or load/{name}.plant beside it"),
            }),
        }
    }
    Ok((cases, problems))
}

fn discover_write_cases(dir: &Path) -> Result<(Vec<NamedFile>, Vec<Problem>), Problem> {
    let mut problems = Vec::new();
    let mut cases = Vec::new();
    for (file, path) in list_files(dir)? {
        match file.strip_suffix(".json") {
            Some(name) if !path.is_dir() => cases.push((name.to_string(), path)),
            _ => problems.push(Problem {
                file: format!("write/{file}"),
                detail: "not a .json file".to_string(),
            }),
        }
    }
    Ok((cases, problems))
}

// --- Reading files ------------------------------------------------------------------------------

fn read_json<T: serde::de::DeserializeOwned>(path: &Path) -> Result<T, String> {
    let bytes = std::fs::read(path).map_err(|err| format!("malformed: cannot read: {err}"))?;
    serde_json::from_slice(&bytes).map_err(|err| format!("malformed: {err}"))
}

/// A `.plant` file's bytes decoded as UTF-8, with any byte order mark kept for the loader.
fn read_plant(path: &Path) -> Result<String, String> {
    let bytes = std::fs::read(path)
        .map_err(|err| format!("malformed: cannot read '{}': {err}", path.display()))?;
    String::from_utf8(bytes)
        .map_err(|err| format!("malformed: '{}' is not UTF-8: {err}", path.display()))
}

fn check_name(name: &str, expected: &str) -> Result<(), String> {
    if name == expected {
        Ok(())
    } else {
        Err(format!(
            "malformed: the case's name is {name:?} but its file's base name is {expected:?}"
        ))
    }
}

// --- Load cases -------------------------------------------------------------------------------

fn load_trial(files: LoadCaseFiles) -> Trial {
    Trial::test(format!("load::{}", files.name), move || {
        run_load_case(&files)
            .map_err(|detail| Failed::from(format!("load/{}.json: {detail}", files.name)))
    })
}

fn run_load_case(files: &LoadCaseFiles) -> Result<(), String> {
    let name = &files.name;
    let case: LoadCase = read_json(&files.dir.join(format!("{name}.json")))?;
    check_name(&case.name, name)?;
    let source = read_plant(&files.dir.join(format!("{name}.plant")))?;
    let canonical = if files.has_canonical {
        Some(read_plant(
            &files.dir.join(format!("{name}.canonical.plant")),
        )?)
    } else {
        None
    };

    match case.expect {
        LoadExpectation::Document {
            facts,
            limits,
            operators,
            goals,
        } => {
            if canonical.as_deref() == Some(source.as_str()) {
                return Err(
                    "malformed: the .canonical.plant matches the source byte for byte; delete it"
                        .to_string(),
                );
            }
            let mut terms = TermBuilder::load_case();
            let expected = ExpectedDocument {
                facts: ground_facts(&facts, &mut terms)?,
                limits: expected_limits(&limits, &mut terms)?,
                operators: operators
                    .iter()
                    .map(|operator| expected_operator(operator, &mut terms))
                    .collect::<Result<_, _>>()?,
                goals: goals
                    .iter()
                    .map(|goal| expected_goal(goal, &mut terms))
                    .collect::<Result<_, _>>()?,
            };

            let document = load(&source)
                .map_err(|errors| format!("expected a document, but loading failed: {errors}"))?;
            expected.check(&document)?;

            let text = write(&document)
                .map_err(|error| format!("writing the loaded document failed: {error}"))?;
            let expected_text = canonical.as_deref().unwrap_or(&source);
            if text != expected_text {
                return Err(format!(
                    "the written text differs from {}\nexpected: {expected_text:?}\n     got: {text:?}",
                    if canonical.is_some() {
                        format!("{name}.canonical.plant")
                    } else {
                        format!("the source {name}.plant")
                    }
                ));
            }
            let reloaded = load(&text)
                .map_err(|errors| format!("the written text failed to load: {errors}"))?;
            same_document(&reloaded, &document)
                .map_err(|detail| format!("the written text loads to another document: {detail}"))
        }
        LoadExpectation::Errors { phase, errors } => {
            if canonical.is_some() {
                return Err("malformed: an errors case has a .canonical.plant".to_string());
            }
            let (phase, expected) = expected_errors(&phase, &errors)?;
            let failure = match load(&source) {
                Ok(document) => {
                    return Err(format!(
                        "expected {} errors, but loading succeeded: {document:?}",
                        phase.name()
                    ));
                }
                Err(failure) => failure,
            };
            let actual: Vec<LocatedKind> = failure
                .iter()
                .map(|error| (error.kind(), error.line(), error.column()))
                .collect();
            if failure.phase() != phase || actual != expected {
                return Err(format!(
                    "expected {} errors {}\n     got {} errors {}\n(messages: {failure})",
                    phase.name(),
                    describe_errors(&expected),
                    failure.phase().name(),
                    describe_errors(&actual)
                ));
            }
            Ok(())
        }
    }
}

/// The expected phase and errors, checked against the README's rules for an errors case.
fn expected_errors(
    phase: &str,
    errors: &[ErrorDto],
) -> Result<(LoadPhase, Vec<LocatedKind>), String> {
    let phase = match phase {
        "syntax" => LoadPhase::Syntax,
        "semantic" => LoadPhase::Semantic,
        other => return Err(format!("malformed: unknown phase {other:?}")),
    };
    let mut expected = Vec::with_capacity(errors.len());
    for error in errors {
        let kind = LoadErrorKind::from_name(&error.kind)
            .ok_or_else(|| format!("malformed: unknown error kind {:?}", error.kind))?;
        if kind.phase() != phase {
            return Err(format!(
                "malformed: {} is a {} kind in a {} case",
                kind.name(),
                kind.phase().name(),
                phase.name()
            ));
        }
        if error.line == 0 || error.column == 0 {
            return Err(format!(
                "malformed: lines and columns start at 1, got {}:{}",
                error.line, error.column
            ));
        }
        expected.push((kind, error.line, error.column));
    }
    match phase {
        LoadPhase::Syntax if expected.len() != 1 => {
            return Err(format!(
                "malformed: a syntax case lists exactly one error, this one lists {}",
                expected.len()
            ));
        }
        LoadPhase::Semantic if expected.is_empty() => {
            return Err("malformed: a semantic case lists at least one error".to_string());
        }
        _ => {}
    }
    let sort_key = |&(kind, line, column): &LocatedKind| (line, column, kind.name());
    if expected
        .windows(2)
        .any(|pair| sort_key(&pair[0]) >= sort_key(&pair[1]))
    {
        return Err(
            "malformed: the errors are not sorted by line, column, and kind name (or repeat one)"
                .to_string(),
        );
    }
    Ok((phase, expected))
}

fn describe_errors(errors: &[LocatedKind]) -> String {
    let items: Vec<String> = errors
        .iter()
        .map(|(kind, line, column)| format!("{}@{line}:{column}", kind.name()))
        .collect();
    format!("[{}]", items.join(", "))
}

/// A load case's expected document, as values.
struct ExpectedDocument {
    facts: Vec<GroundFact>,
    limits: Vec<Limit>,
    operators: Vec<ExpectedOperator>,
    goals: Vec<(Option<String>, Goal)>,
}

struct ExpectedOperator {
    name: String,
    parameters: Vec<Variable>,
    cost: Cost,
    needs: Vec<Fact>,
    comparisons: Vec<Comparison>,
    adds: Vec<Effect>,
    drops: Vec<Fact>,
}

impl ExpectedDocument {
    fn check(&self, document: &Document) -> Result<(), String> {
        // Facts compare as a set.
        let expected_state = State::from_facts(self.facts.iter().cloned());
        if document.state() != &expected_state {
            let missing: Vec<String> = self
                .facts
                .iter()
                .filter(|fact| !document.state().contains(fact))
                .map(ToString::to_string)
                .collect();
            let extra: Vec<String> = document
                .state()
                .facts()
                .filter(|fact| !expected_state.contains(fact))
                .map(ToString::to_string)
                .collect();
            return Err(format!(
                "the initial state differs: missing {missing:?}, unexpected {extra:?}"
            ));
        }

        if document.schemas().limits() != self.limits.as_slice() {
            return Err(format!(
                "the limits differ\nexpected: {:?}\n     got: {:?}",
                self.limits,
                document.schemas().limits()
            ));
        }

        // Operators compare in order, field by field (schema equality excludes the cost).
        let schemas = document.schemas().schemas();
        if schemas.len() != self.operators.len() {
            return Err(format!(
                "expected {} operators, got {}",
                self.operators.len(),
                schemas.len()
            ));
        }
        for (index, (schema, expected)) in schemas.iter().zip(&self.operators).enumerate() {
            let actual_cost = match schema.cost() {
                ActionCost::Static(cost) => Some(*cost),
                ActionCost::Computed(_) => None,
            };
            let matches = schema.name() == expected.name
                && schema.parameters() == expected.parameters.as_slice()
                && actual_cost == Some(expected.cost)
                && schema.preconditions() == expected.needs.as_slice()
                && schema.comparisons() == expected.comparisons.as_slice()
                && schema.add_list() == expected.adds.as_slice()
                && schema.delete_list() == expected.drops.as_slice();
            if !matches {
                return Err(format!(
                    "operator {index} differs\nexpected: {} params {:?} cost {} needs {:?} comparisons {:?} adds {:?} drops {:?}\n     got: {schema:?}",
                    expected.name,
                    expected.parameters,
                    expected.cost,
                    expected.needs,
                    expected.comparisons,
                    expected.adds,
                    expected.drops
                ));
            }
        }

        // Goals compare in order, with their names.
        let goals = document.goals();
        if goals.len() != self.goals.len() {
            return Err(format!(
                "expected {} goals, got {}",
                self.goals.len(),
                goals.len()
            ));
        }
        for (index, (goal, (name, conditions))) in goals.iter().zip(&self.goals).enumerate() {
            if goal.name() != name.as_deref() || goal.goal() != conditions {
                return Err(format!(
                    "goal {index} differs\nexpected: {name:?} {conditions:?}\n     got: {goal:?}"
                ));
            }
        }
        Ok(())
    }
}

/// Two documents are the same when they are equal and their operators' static costs are equal
/// too (operator schema equality excludes the cost).
fn same_document(a: &Document, b: &Document) -> Result<(), String> {
    if a != b {
        return Err(format!("{a:?}\n  is not equal to\n{b:?}"));
    }
    for (x, y) in a.schemas().schemas().iter().zip(b.schemas().schemas()) {
        let static_cost = |schema: &OperatorSchema| match schema.cost() {
            ActionCost::Static(cost) => Some(*cost),
            ActionCost::Computed(_) => None,
        };
        if static_cost(x) != static_cost(y) {
            return Err(format!(
                "operator '{}' has cost {:?}, not {:?}",
                x.name(),
                x.cost(),
                y.cost()
            ));
        }
    }
    Ok(())
}

// --- Write cases ------------------------------------------------------------------------------

fn write_trial((name, path): NamedFile) -> Trial {
    Trial::test(format!("write::{name}"), move || {
        run_write_case(&name, &path)
            .map_err(|detail| Failed::from(format!("write/{name}.json: {detail}")))
    })
}

fn run_write_case(name: &str, path: &Path) -> Result<(), String> {
    let case: WriteCase = read_json(path)?;
    check_name(&case.name, name)?;
    let mut terms = TermBuilder::write_case();
    let document = build_document(&case.document, &mut terms)?;
    match case.expect {
        WriteExpectation::Text { text: expected } => {
            let text = write(&document)
                .map_err(|error| format!("expected text, but writing failed: {error}"))?;
            if text != expected {
                return Err(format!(
                    "the written text differs\nexpected: {expected:?}\n     got: {text:?}"
                ));
            }
            let loaded = load(&text)
                .map_err(|errors| format!("the written text failed to load: {errors}"))?;
            same_document(&loaded, &document)
                .map_err(|detail| format!("the written text loads to another document: {detail}"))
        }
        WriteExpectation::WriteError { error_kind } => {
            let expected = WriteErrorKind::from_name(&error_kind)
                .ok_or_else(|| format!("malformed: unknown write error kind {error_kind:?}"))?;
            match write(&document) {
                Ok(text) => Err(format!(
                    "expected {}, but writing succeeded: {text:?}",
                    expected.name()
                )),
                Err(error) if error.kind() == expected => Ok(()),
                Err(error) => Err(format!(
                    "expected {}, got {}: {}",
                    expected.name(),
                    error.kind().name(),
                    error.message()
                )),
            }
        }
    }
}

/// Builds a write case's document through the public API. A document the API rejects is a
/// malformed case, unless `terms` records the README's one exception.
fn build_document(dto: &DocumentDto, terms: &mut TermBuilder) -> Result<Document, String> {
    let facts = ground_facts(&dto.facts, terms)?;
    let mut schemas = Vec::with_capacity(dto.operators.len());
    for operator in &dto.operators {
        let expected = expected_operator_shape(operator, terms)?;
        let schema = OperatorSchema::new(
            &operator.name,
            expected.parameters,
            expected.needs,
            [],
            expected.drops,
        )
        .map_err(|error| {
            format!(
                "malformed: the API rejects operator {:?}: {error}",
                operator.name
            )
        })?
        .with_comparisons(expected.comparisons)
        .with_add_list(expected.adds);
        let cost = match &operator.cost {
            CostDto::Static(value) => ActionCost::Static(static_cost(*value)?),
            CostDto::Host(host) if host.host => ActionCost::Computed(Arc::new(|_, _| Cost::ZERO)),
            CostDto::Host(_) => {
                return Err("malformed: a host cost is written { \"host\": true }".to_string());
            }
        };
        schemas.push(schema.with_cost(cost));
    }
    let limits = expected_limits(&dto.limits, terms)?;
    let schemas = SchemaSet::create_with_limits(schemas, limits)
        .map_err(|errors| format!("malformed: the API rejects the schemas: {errors}"))?;
    let goals = dto
        .goals
        .iter()
        .map(|goal| {
            let (name, conditions) = expected_goal(goal, terms)?;
            match name {
                None => Ok(NamedGoal::anonymous(conditions)),
                Some(name) => Symbol::new(&name)
                    .map(|name| NamedGoal::named(name, conditions))
                    .map_err(|error| format!("malformed: goal name {name:?}: {error}")),
            }
        })
        .collect::<Result<Vec<_>, String>>()?;
    Document::new(State::from_facts(facts), schemas, goals)
        .map_err(|error| format!("malformed: the API rejects the document: {error}"))
}

// --- Terms and facts ------------------------------------------------------------------------------

/// Turns term objects into terms. In a write case it holds the one renaming every
/// `renamedVariable` goes through; in a load case `renamedVariable` is malformed.
struct TermBuilder {
    renaming: Option<Renaming>,
}

impl TermBuilder {
    fn load_case() -> Self {
        Self { renaming: None }
    }

    fn write_case() -> Self {
        Self {
            renaming: Some(Renaming::fresh()),
        }
    }

    fn term(&mut self, dto: &TermDto) -> Result<Term, String> {
        Ok(match dto {
            TermDto::Variable(name) => Term::Variable(variable(name)?),
            TermDto::RenamedVariable(name) => {
                let renaming = self.renaming.as_mut().ok_or_else(|| {
                    "malformed: renamedVariable appears only in write cases".to_string()
                })?;
                Term::Variable(renaming.rename(&variable(name)?))
            }
            TermDto::Str(value) => Term::Constant(
                Constant::str(value)
                    .map_err(|error| format!("malformed: string {value:?}: {error}"))?,
            ),
            TermDto::Long(value) => {
                Term::Constant(Constant::Long(value.parse().map_err(|error| {
                    format!("malformed: long {value:?} is not a 64-bit integer: {error}")
                })?))
            }
            TermDto::Double(value) => Term::Constant(
                Constant::double(*value)
                    .map_err(|error| format!("malformed: double {value}: {error}"))?,
            ),
            TermDto::Bool(value) => Term::Constant(Constant::Bool(*value)),
            TermDto::Sum(_) => {
                return Err("malformed: a sum appears only in adds and in a comparison".to_string());
            }
        })
    }

    fn operand(&mut self, dto: &TermDto) -> Result<Operand, String> {
        match self.term(dto)? {
            Term::Variable(variable) => Ok(Operand::Variable(variable)),
            Term::Constant(constant) => Number::from_constant(&constant)
                .map(Operand::Number)
                .ok_or_else(|| format!("malformed: the operand {constant} is not a number")),
        }
    }

    /// An operand alone, or a sum.
    fn expression(&mut self, dto: &TermDto) -> Result<Expression, String> {
        let TermDto::Sum(sum) = dto else {
            return Ok(Expression::of(self.operand(dto)?));
        };
        if sum.rest.is_empty() {
            return Err("malformed: a sum has at least two operands".to_string());
        }
        let mut expression = Expression::of(self.operand(&sum.first)?);
        for next in &sum.rest {
            let sign = match next.sign.as_str() {
                "+" => Sign::Plus,
                "-" => Sign::Minus,
                other => return Err(format!("malformed: unknown sign {other:?}")),
            };
            expression = expression.then(sign, self.operand(&next.operand)?);
        }
        Ok(expression)
    }

    fn comparisons(&mut self, dtos: &[ComparisonDto]) -> Result<Vec<Comparison>, String> {
        dtos.iter()
            .map(|dto| {
                let relation = match dto.relation.as_str() {
                    "<" => Relation::Less,
                    "<=" => Relation::AtMost,
                    ">" => Relation::Greater,
                    ">=" => Relation::AtLeast,
                    other => return Err(format!("malformed: unknown relation {other:?}")),
                };
                Ok(Comparison::new(
                    self.expression(&dto.left)?,
                    relation,
                    self.expression(&dto.right)?,
                ))
            })
            .collect()
    }

    /// A fact in `adds`, whose arguments may be sums.
    fn effect(&mut self, dto: &FactDto) -> Result<Effect, String> {
        let args = dto
            .args
            .iter()
            .map(|arg| match arg {
                TermDto::Sum(_) => self.expression(arg).map(EffectArgument::from),
                _ => self.term(arg).map(EffectArgument::from),
            })
            .collect::<Result<Vec<_>, _>>()?;
        Effect::new(&dto.functor, args)
            .map_err(|error| format!("malformed: functor {:?}: {error}", dto.functor))
    }

    fn fact(&mut self, dto: &FactDto) -> Result<Fact, String> {
        let args = dto
            .args
            .iter()
            .map(|arg| self.term(arg))
            .collect::<Result<Vec<_>, _>>()?;
        Fact::new(&dto.functor, args)
            .map_err(|error| format!("malformed: functor {:?}: {error}", dto.functor))
    }

    fn facts(&mut self, dtos: &[FactDto]) -> Result<Vec<Fact>, String> {
        dtos.iter().map(|dto| self.fact(dto)).collect()
    }
}

fn variable(name: &str) -> Result<Variable, String> {
    Variable::new(name).map_err(|error| format!("malformed: variable {name:?}: {error}"))
}

fn static_cost(value: f64) -> Result<Cost, String> {
    Cost::new(value).map_err(|error| format!("malformed: cost {value}: {error}"))
}

/// The facts of an initial state: ground, and none listed twice.
fn ground_facts(dtos: &[FactDto], terms: &mut TermBuilder) -> Result<Vec<GroundFact>, String> {
    let mut seen = HashSet::new();
    let mut facts = Vec::with_capacity(dtos.len());
    for fact in terms.facts(dtos)? {
        let ground = fact
            .to_ground()
            .ok_or_else(|| format!("malformed: the initial-state fact {fact} is not ground"))?;
        if !seen.insert(ground.clone()) {
            return Err(format!("malformed: the fact {ground} is listed twice"));
        }
        facts.push(ground);
    }
    Ok(facts)
}

fn expected_limits(dtos: &[LimitDto], terms: &mut TermBuilder) -> Result<Vec<Limit>, String> {
    dtos.iter()
        .map(|dto| {
            let key = dto
                .key
                .iter()
                .map(|name| variable(name))
                .collect::<Result<Vec<_>, _>>()?;
            Ok(Limit::new(dto.count, key, terms.facts(&dto.patterns)?))
        })
        .collect()
}

/// An operator's name, parameters, and three lists (its cost is read separately).
fn expected_operator_shape(
    dto: &OperatorDto,
    terms: &mut TermBuilder,
) -> Result<ExpectedOperator, String> {
    Ok(ExpectedOperator {
        name: dto.name.clone(),
        parameters: dto
            .parameters
            .iter()
            .map(|name| variable(name))
            .collect::<Result<_, _>>()?,
        cost: Cost::ZERO,
        needs: terms.facts(&dto.needs)?,
        comparisons: terms.comparisons(&dto.comparisons)?,
        adds: dto
            .adds
            .iter()
            .map(|effect| terms.effect(effect))
            .collect::<Result<_, _>>()?,
        drops: terms.facts(&dto.drops)?,
    })
}

/// A load case's operator: its cost must be a static number.
fn expected_operator(
    dto: &OperatorDto,
    terms: &mut TermBuilder,
) -> Result<ExpectedOperator, String> {
    let cost = match dto.cost {
        CostDto::Static(value) => static_cost(value)?,
        CostDto::Host(_) => {
            return Err("malformed: a host cost appears only in write cases".to_string());
        }
    };
    Ok(ExpectedOperator {
        cost,
        ..expected_operator_shape(dto, terms)?
    })
}

fn expected_goal(dto: &GoalDto, terms: &mut TermBuilder) -> Result<(Option<String>, Goal), String> {
    let goal = Goal::with_comparisons(
        terms.facts(&dto.conditions)?,
        terms.comparisons(&dto.comparisons)?,
    )
    .map_err(|error| format!("malformed: the API rejects goal {:?}: {error}", dto.name))?;
    Ok((dto.name.clone(), goal))
}
