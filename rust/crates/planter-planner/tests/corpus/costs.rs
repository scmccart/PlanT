//! The fixed registry of named cost functions (`corpus/FORMAT.md`, "The cost function registry").

use std::collections::HashMap;
use std::sync::Arc;

use planter_planner::{ActionCost, Cost, StepArgument};
use planter_unification::{Constant, Term, Variable};

use super::error::ScenarioLoadError;
use super::model::CostFunctionDto;
use super::terms;

/// Builds the function that `dto` names, for the schema that declares `parameters`.
pub fn build_cost_function(
    path: &str,
    schema_name: &str,
    dto: &CostFunctionDto,
    parameters: &[Variable],
) -> Result<ActionCost, ScenarioLoadError> {
    let reader = Reader {
        path,
        context: format!("schema '{schema_name}' cost"),
    };
    let function = dto
        .function
        .as_deref()
        .filter(|name| !name.trim().is_empty())
        .ok_or_else(|| reader.error("'fn' is required"))?;

    match function {
        "argumentKnown" => {
            reader.reject("prices", dto.prices.is_some(), function)?;
            reader.reject("otherwise", dto.otherwise.is_some(), function)?;
            let position = reader.parameter(dto, function, parameters)?;
            let unknown = reader.cost("unknown", dto.unknown, function)?;
            let known = reader.cost("known", dto.known, function)?;
            Ok(ActionCost::Computed(Arc::new(
                move |arguments, _| match arguments.at(position) {
                    StepArgument::Known(_) => known,
                    _ => unknown,
                },
            )))
        }
        "argumentPrice" => {
            reader.reject("unknown", dto.unknown.is_some(), function)?;
            reader.reject("known", dto.known.is_some(), function)?;
            let position = reader.parameter(dto, function, parameters)?;
            let otherwise = reader.cost("otherwise", dto.otherwise, function)?;
            let prices = reader.prices(dto, function)?;
            Ok(ActionCost::Computed(Arc::new(move |arguments, _| {
                let listed = arguments.at(position).known().and_then(|c| prices.get(c));
                listed.copied().unwrap_or(otherwise)
            })))
        }
        other => Err(reader.error(&format!(
            "unknown cost function '{other}'; the registry contains only 'argumentKnown' and \
             'argumentPrice'"
        ))),
    }
}

struct Reader<'a> {
    path: &'a str,
    context: String,
}

impl Reader<'_> {
    fn error(&self, detail: &str) -> ScenarioLoadError {
        ScenarioLoadError::new(self.path, format!("{}: {detail}", self.context))
    }

    fn required<T>(
        &self,
        field: &str,
        value: Option<T>,
        function: &str,
    ) -> Result<T, ScenarioLoadError> {
        value.ok_or_else(|| self.error(&format!("'{field}' is required for '{function}'")))
    }

    fn reject(&self, field: &str, present: bool, function: &str) -> Result<(), ScenarioLoadError> {
        if present {
            return Err(self.error(&format!("'{field}' is not a field of '{function}'")));
        }
        Ok(())
    }

    fn cost(
        &self,
        field: &str,
        value: Option<f64>,
        function: &str,
    ) -> Result<Cost, ScenarioLoadError> {
        let value = self.required(field, value, function)?;
        Cost::new(value)
            .map_err(|err| self.error(&format!("'{field}' cost {value} is invalid ({err})")))
    }

    // The one term of `token`, read by the term parser inside a fact of its own.
    fn term(&self, token: &str) -> Result<Term, ScenarioLoadError> {
        let wrapped = terms::parse_fact(&format!("p({token})"))
            .map_err(|err| self.error(&format!("'{token}' is not a valid term ({err})")))?;
        match wrapped.args() {
            [term] => Ok(term.clone()),
            _ => Err(self.error(&format!("'{token}' must be one term"))),
        }
    }

    fn parameter(
        &self,
        dto: &CostFunctionDto,
        function: &str,
        parameters: &[Variable],
    ) -> Result<usize, ScenarioLoadError> {
        let token = self.required("parameter", dto.parameter.as_deref(), function)?;
        let Term::Variable(variable) = self.term(token)? else {
            return Err(self.error(&format!("'{token}' must be a '?variable', not a constant")));
        };
        parameters
            .iter()
            .position(|parameter| *parameter == variable)
            .ok_or_else(|| self.error(&format!("'{token}' is not one of the schema's parameters")))
    }

    fn prices(
        &self,
        dto: &CostFunctionDto,
        function: &str,
    ) -> Result<HashMap<Constant, Cost>, ScenarioLoadError> {
        let mut prices = HashMap::new();
        for (token, price) in self.required("prices", dto.prices.as_ref(), function)? {
            let Term::Constant(constant) = self.term(token)? else {
                return Err(self.error(&format!("'{token}' must be a constant, not a variable")));
            };
            let price = self.cost("prices", Some(*price), function)?;
            if prices.insert(constant, price).is_some() {
                return Err(self.error(&format!("'prices' lists '{token}' twice")));
            }
        }
        Ok(prices)
    }
}
