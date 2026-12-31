//! Serde DTOs mirroring the JSON shape in `corpus/FORMAT.md`, and the domain model
//! ([`Scenario`], [`Expectation`]) [`crate::validate`] builds from them.
//!
//! DTOs are deliberately "dumb": every field is optional at the serde layer (even required ones,
//! as `Option<String>`) so a missing/null value is a data fact [`crate::validate`] can report with
//! a precise message, rather than an opaque serde deserialization failure. `deny_unknown_fields`
//! plus case-sensitive `rename_all = "camelCase"` reject unknown properties and wrong-case
//! properties at any level, per `corpus/FORMAT.md`'s "Malformed files always fail".

use planter_fact_store::State;
use planter_planner::{
    Cost, Goal, Limit, OperatorSchema, PlannerOptions, PlanningFailureKind, SchemaSet,
    SchemaValidationErrorKind, SchemaValidationErrors,
};
use planter_unification::GroundFact;
use serde::Deserialize;
use serde::de::{self, Deserializer, MapAccess, Visitor};
use std::fmt;

/// Reads an optional list field, treating an explicit JSON `null` exactly like an omitted field
/// (`corpus/FORMAT.md`: "an explicit `null` for an optional field is treated as omitted").
/// `#[serde(default)]` alone covers only omission; a bare `Vec` rejects `null`.
fn null_as_empty<'de, D, T>(deserializer: D) -> Result<Vec<T>, D::Error>
where
    D: Deserializer<'de>,
    T: Deserialize<'de>,
{
    Option::<Vec<T>>::deserialize(deserializer).map(Option::unwrap_or_default)
}

/// The top-level scenario JSON shape (`corpus/FORMAT.md`, "Scenario shape").
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub struct ScenarioDto {
    pub name: Option<String>,
    pub description: Option<String>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub facts: Vec<Option<String>>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub schemas: Vec<Option<SchemaDto>>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub limits: Vec<Option<LimitDto>>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub goal: Vec<Option<String>>,
    pub options: Option<OptionsDto>,
    pub expect: Option<ExpectDto>,
}

/// A schema entry (`corpus/FORMAT.md`, "Schema shape").
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub struct SchemaDto {
    pub name: Option<String>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub parameters: Vec<Option<String>>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub preconditions: Vec<Option<String>>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub add: Vec<Option<String>>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub delete: Vec<Option<String>>,
    pub cost: Option<CostDto>,
}

/// A limit entry (`corpus/FORMAT.md`, "Limit shape").
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub struct LimitDto {
    pub count: Option<i64>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub key: Vec<Option<String>>,
    #[serde(default, deserialize_with = "null_as_empty")]
    pub patterns: Vec<Option<String>>,
}

/// A schema's `cost` field (`corpus/FORMAT.md`, "Schema shape"): either a plain number (a static
/// cost, as before this task), or an object naming a registry function
/// (`{ "fn": "argumentKnown", ... }`). Deserialization is hand-written rather than
/// `serde(untagged)`: a derived struct also accepts a JSON sequence, so an untagged enum would
/// silently read `["argumentKnown", "?x", 1, 5]` as a cost function. Anything that is neither
/// a JSON number nor a JSON object is rejected (mirrors `CostDtoJsonConverter.Read` in
/// `dotnet/tests/Planter.ScenarioTests/ScenarioLoader.cs`).
#[derive(Clone, Debug)]
pub enum CostDto {
    /// A static cost, unchanged from before this task.
    Number(f64),
    /// A named cost function from the fixed registry (`corpus/FORMAT.md`, "The cost function
    /// registry").
    Function(CostFunctionDto),
}

impl<'de> Deserialize<'de> for CostDto {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        struct CostVisitor;

        impl<'de> Visitor<'de> for CostVisitor {
            type Value = CostDto;

            fn expecting(&self, formatter: &mut fmt::Formatter) -> fmt::Result {
                formatter.write_str("a cost: a JSON number or a cost function object")
            }

            fn visit_f64<E: de::Error>(self, value: f64) -> Result<CostDto, E> {
                Ok(CostDto::Number(value))
            }

            // Integer literals are still numeric costs; the `as` conversion is intentional.
            #[allow(clippy::cast_precision_loss)]
            fn visit_i64<E: de::Error>(self, value: i64) -> Result<CostDto, E> {
                Ok(CostDto::Number(value as f64))
            }

            #[allow(clippy::cast_precision_loss)]
            fn visit_u64<E: de::Error>(self, value: u64) -> Result<CostDto, E> {
                Ok(CostDto::Number(value as f64))
            }

            // Only a map reaches `CostFunctionDto`'s derived impl, so its `deny_unknown_fields`
            // and all-`Option` fields behave exactly as before; sequences never get that far.
            fn visit_map<A: MapAccess<'de>>(self, map: A) -> Result<CostDto, A::Error> {
                CostFunctionDto::deserialize(de::value::MapAccessDeserializer::new(map))
                    .map(CostDto::Function)
            }
        }

        deserializer.deserialize_any(CostVisitor)
    }
}

/// The `cost` object shape naming a registry function: the fields of both functions together.
/// `deny_unknown_fields` rejects any other property, per `corpus/FORMAT.md`'s "Malformed files
/// always fail". Every field is `Option` at the DTO layer, so [`crate::costs`] can say which field
/// the named function lacks or does not have.
#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub struct CostFunctionDto {
    /// `argumentKnown` or `argumentPrice`.
    #[serde(rename = "fn")]
    pub function: Option<String>,
    /// The schema's parameter (e.g. `"?tree"`) whose argument the function reads.
    pub parameter: Option<String>,
    /// `argumentKnown`: the cost while the argument is not known.
    pub unknown: Option<f64>,
    /// `argumentKnown`: the cost when the argument is a constant.
    pub known: Option<f64>,
    /// `argumentPrice`: constants, as term strings, each with its cost.
    pub prices: Option<Vec<(String, f64)>>,
    /// `argumentPrice`: the cost for any other argument, and while it is not known.
    pub otherwise: Option<f64>,
}

/// The `options` object (`corpus/FORMAT.md`, "Options").
#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub struct OptionsDto {
    pub strategy: Option<String>,
    pub max_ground_steps: Option<i64>,
    pub max_iterations: Option<i64>,
    pub max_nodes_created: Option<i64>,
    pub timeout_ms: Option<i64>,
    pub max_plan_length: Option<i64>,
    pub max_selection_revisits: Option<i64>,
    pub branch_over_tied_conditions: Option<bool>,
}

/// The `expect` object, before `kind` discriminates its shape (`corpus/FORMAT.md`, "Expectation
/// kinds").
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub struct ExpectDto {
    pub kind: Option<String>,
    pub steps: Option<Vec<Option<String>>>,
    pub length: Option<i64>,
    pub total_cost: Option<f64>,
    pub max_total_cost: Option<f64>,
    pub failure_kind: Option<String>,
    pub ungrounded_schema: Option<String>,
    pub ungrounded_symbol: Option<String>,
    pub refused_operator: Option<String>,
    pub refused_parameter: Option<String>,
    pub refused_goal: Option<bool>,
    /// A position in the scenario's `limits`, from 0.
    pub broken_limit: Option<i64>,
    /// A position in the plan, from 0.
    pub broken_at_step: Option<i64>,
    pub error_kinds: Option<Vec<Option<String>>>,
    /// The optional node-count pin (`corpus/FORMAT.md`, "Optional node-count pin"). Legal only on
    /// `plan` and `failure` expectations; [`crate::validate`] rejects it on `alreadySatisfied` and
    /// `schemaRejection`, and rejects a negative value.
    pub nodes_expanded: Option<i64>,
}

/// One fully parsed and validated scenario file: the domain to plan over (`initial_state`,
/// `schemas`, `goal`, `options`) and the outcome it is expected to produce (`expectation`).
///
/// `schemas` is deliberately raw, unregistered [`OperatorSchema`] data — `SchemaSet::create` is
/// the Task 16 runner's job, not the loader's, so a `schemaRejection` scenario's broken schemas
/// still load successfully as data (mirrors
/// `dotnet/tests/Planter.ScenarioTests/Scenario.cs`).
#[derive(Debug)]
pub struct Scenario {
    pub name: String,
    pub description: Option<String>,
    /// The facts of `initial_state`, in the order the file lists them.
    pub facts: Vec<GroundFact>,
    pub initial_state: State,
    pub schemas: Vec<OperatorSchema>,
    /// As raw as `schemas`: a malformed limit is a `schemaRejection` too.
    pub limits: Vec<Limit>,
    pub goal: Goal,
    pub options: PlannerOptions,
    pub expectation: Expectation,
}

impl Scenario {
    /// Registers the scenario's operators and limits.
    ///
    /// # Errors
    ///
    /// Returns every finding when the set is rejected.
    pub fn register(&self) -> Result<SchemaSet, SchemaValidationErrors> {
        SchemaSet::create_with_limits(self.schemas.clone(), self.limits.iter().cloned())
    }
}

/// What a refusal must name (`corpus/FORMAT.md`, "Expectation kinds").
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Refusal {
    /// An operator, and its parameter that no precondition binds.
    Parameter { operator: String, parameter: String },
    /// An operator that compares or computes numbers, or with `None` a goal that compares them.
    Numbers { operator: Option<String> },
}

/// A scenario's expected outcome (mirrors
/// `dotnet/tests/Planter.ScenarioTests/Expectation.cs`'s closed hierarchy).
#[derive(Clone, Debug, PartialEq)]
pub enum Expectation {
    /// The planner must return a plan. `steps`, when present, is asserted exactly. Any of
    /// `length`/`total_cost`/`max_total_cost` present are asserted as properties. At least one of
    /// the four is always present — [`crate::validate`] rejects a `plan` expectation with none.
    Plan {
        /// Exact, ordered, ground plan-step facts, if pinned.
        steps: Option<Vec<GroundFact>>,
        /// The expected plan length, if pinned.
        length: Option<usize>,
        /// The expected total cost, if pinned.
        total_cost: Option<Cost>,
        /// The maximum acceptable total cost, if pinned.
        max_total_cost: Option<Cost>,
        /// The optional node-count pin, checked under all eleven orderings
        /// `corpus/FORMAT.md`'s "Optional node-count pin" specifies.
        nodes_expanded: Option<u64>,
    },
    /// The goal already holds in the initial state; the planner must return the empty plan.
    AlreadySatisfied,
    /// Planning must fail with exactly this [`PlanningFailureKind`].
    Failure {
        /// The exact failure kind expected.
        failure_kind: PlanningFailureKind,
        /// When present, asserted against the failure's `UngroundedStep::schema_name` — only
        /// meaningful (and only ever populated) alongside
        /// [`PlanningFailureKind::UngroundPlanStep`].
        ungrounded_schema: Option<String>,
        /// When present, asserted against the failure's `UngroundedStep::offending_symbol` —
        /// only meaningful (and only ever populated) alongside
        /// [`PlanningFailureKind::UngroundPlanStep`].
        ungrounded_symbol: Option<String>,
        /// What the refusal must name. Present exactly alongside
        /// [`PlanningFailureKind::StrategyCannotHandleModel`].
        refusal: Option<Refusal>,
        /// The limit that the failure must name, as a position in the scenario's `limits`. `None`
        /// says that it must name none.
        broken_limit: Option<usize>,
        /// The step after which the limit broke, as a position in the plan. `None` alongside
        /// [`PlanningFailureKind::LimitBroken`] says that the start facts break it.
        broken_at_step: Option<usize>,
        /// The optional node-count pin, checked under all eleven orderings
        /// `corpus/FORMAT.md`'s "Optional node-count pin" specifies.
        nodes_expanded: Option<u64>,
    },
    /// `SchemaSet::create` must fail, its errors carrying at least these
    /// [`SchemaValidationErrorKind`]s.
    SchemaRejection {
        /// The error kinds that must appear among the registration failures.
        error_kinds: Vec<SchemaValidationErrorKind>,
    },
}
