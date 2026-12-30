//! Options for tests about the backward strategy.

use planter_planner::{BackwardSettings, PlannerOptions, PlanningStrategy};

/// Default options that name `backward`.
#[must_use]
pub fn backward() -> PlannerOptions {
    PlannerOptions::default().with_strategy(PlanningStrategy::backward())
}

/// Whether `options` name `backward`, the only strategy that reports events to an observer.
#[must_use]
pub fn is_backward(options: &PlannerOptions) -> bool {
    matches!(options.strategy(), PlanningStrategy::Backward(_))
}

/// The settings of `options`' strategy.
///
/// # Panics
///
/// When the strategy is not `backward`: the test has set up the wrong search.
#[must_use]
pub fn settings(options: &PlannerOptions) -> &BackwardSettings {
    match options.strategy() {
        PlanningStrategy::Backward(settings) => settings,
        other => panic!("the options name {}, not backward", other.name()),
    }
}

/// `options` with its strategy's settings replaced by what `change` makes of them.
#[must_use]
pub fn with_settings(
    options: PlannerOptions,
    change: impl FnOnce(BackwardSettings) -> BackwardSettings,
) -> PlannerOptions {
    let changed = change(settings(&options).clone());
    options.with_strategy(changed)
}
