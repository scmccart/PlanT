//! The solve-rate fixture as a value: reading a snapshot of `fixtures/solve-rate/` into the things
//! a run measures, and naming every file that is missing or malformed. It follows
//! `fixtures/solve-rate/README.md`. Everything here is a pure function of a [`Snapshot`]; reading
//! the folder is the shell's job (`shell.rs`).
//!
//! It does not repeat the three world rules or the rules for the models of one problem, which the
//! tool's `check` enforces in continuous integration.

use std::collections::{BTreeMap, HashMap, HashSet};

use planter_language::load;
use planter_planner::Effect;
use planter_unification::Term;

use crate::json::{self, Json};

/// One file of the fixture: its name within its folder and its bytes.
#[derive(Clone)]
pub struct File {
    pub name: String,
    pub bytes: Vec<u8>,
}

/// One folder at the top of the fixture: a type and what is in it.
#[derive(Clone)]
pub struct TypeFolder {
    pub name: String,
    pub files: Vec<File>,
    /// The names of the folders directly in it; a type folder should hold none.
    pub folders: Vec<String>,
}

/// What the fixture folder holds, read once.
#[derive(Clone)]
pub struct Snapshot {
    pub files: Vec<File>,
    pub folders: Vec<TypeFolder>,
}

/// The two limits every planning call runs under.
#[derive(Clone, Copy, Debug, PartialEq, Eq, serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Bounds {
    pub max_iterations: u64,
    pub max_nodes_created: u64,
}

/// The strategies a configuration may name.
#[derive(Clone, Copy, Debug, PartialEq, Eq, serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Strategy {
    Forward,
    ForwardFast,
    Backward,
}

/// The planner options a configuration may set in this port.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Options {
    #[serde(skip_serializing_if = "Option::is_none")]
    pub strategy: Option<Strategy>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub max_plan_length: Option<u64>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub branch_over_tied_conditions: Option<bool>,
}

/// One way of calling the planner.
#[derive(Clone, Debug)]
pub struct Configuration {
    pub name: String,
    pub options: Options,
}

/// A measured goal: one to three pool names, in pool order.
pub type GoalNames = Vec<String>;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Answer {
    Solvable { least_cost: u64 },
    Impossible,
    HoldsAtStart,
}

/// One entry of a reference file.
#[derive(Clone, Debug)]
pub struct ReferenceGoal {
    pub goal: GoalNames,
    pub answer: Answer,
}

/// The goals each recorded configuration solves, by configuration name.
pub type Baseline = BTreeMap<String, Vec<GoalNames>>;

/// A world with its reference and, when it has a sound one, its baseline.
#[derive(Clone, Debug)]
// `world` is the name the fixture and the summary give it.
#[allow(clippy::struct_field_names)]
pub struct World {
    /// `<problem>.<model>`.
    pub world: String,
    pub kind: String,
    pub problem: String,
    pub model: String,
    /// The world's `Planter` language text.
    pub text: String,
    /// Whether an operator holds a comparison or a sum, so that a strategy may refuse the world.
    pub uses_numbers: bool,
    /// One entry for each measured goal, in goal order.
    pub goals: Vec<ReferenceGoal>,
    /// Absent when the file is missing or malformed.
    pub baseline: Option<Baseline>,
}

/// Everything a run measures. `worlds` is ordered by type and then by world name.
#[derive(Clone, Debug)]
pub struct Measurement {
    pub bounds: Bounds,
    pub configurations: Vec<Configuration>,
    pub worlds: Vec<World>,
}

/// What reading the fixture found. Every fault is a sentence naming a file, and fails the run.
pub struct Reading {
    /// Absent when a fault leaves something that cannot be measured or counted: the bounds, the
    /// configurations, a world, or a reference. A baseline or a stray file does not, so a search
    /// with no sound baseline still gets a summary.
    pub measurement: Option<Measurement>,
    pub faults: Vec<String>,
}

/// A measured goal as a failure message and a lookup key show it.
pub fn goal_text(goal: &[String]) -> String {
    let names: Vec<String> = goal.iter().map(|name| format!("\"{name}\"")).collect();
    format!("[{}]", names.join(", "))
}

/// Every combination of one to three of the positions `0` to `count - 1`: by size, and within one
/// size in the order of the positions compared one by one.
pub fn combinations(count: usize) -> Vec<Vec<usize>> {
    fn extend(
        found: &mut Vec<Vec<usize>>,
        chosen: &mut Vec<usize>,
        from: usize,
        count: usize,
        size: usize,
    ) {
        if chosen.len() == size {
            found.push(chosen.clone());
            return;
        }
        for position in from..count {
            chosen.push(position);
            extend(found, chosen, position + 1, count, size);
            chosen.pop();
        }
    }
    let mut found = Vec::new();
    for size in 1..=count.min(3) {
        extend(&mut found, &mut Vec::new(), 0, count, size);
    }
    found
}

type Entries<'a> = HashMap<&'a str, &'a Json>;
type Decoded<T> = Result<T, String>;

fn object<'a>(value: &'a Json, what: &str) -> Decoded<&'a [(String, Json)]> {
    match value {
        Json::Object(entries) => Ok(entries),
        _ => Err(format!("{what} is not an object")),
    }
}

/// An object with exactly the named properties, and no other.
fn record<'a>(value: &'a Json, what: &str, names: &[&str]) -> Decoded<Entries<'a>> {
    let mut found = Entries::new();
    for (key, value) in object(value, what)? {
        if !names.contains(&key.as_str()) {
            return Err(format!(
                "{what} holds the property '{key}', which the format does not define"
            ));
        }
        found.insert(key, value);
    }
    if let Some(name) = names.iter().find(|name| !found.contains_key(**name)) {
        return Err(format!("{what} has no property '{name}'"));
    }
    Ok(found)
}

fn list<'a>(value: &'a Json, what: &str) -> Decoded<&'a [Json]> {
    match value {
        Json::Array(items) => Ok(items),
        _ => Err(format!("{what} is not a list")),
    }
}

fn string<'a>(value: &'a Json, what: &str) -> Decoded<&'a str> {
    match value {
        Json::String(text) => Ok(text),
        _ => Err(format!("{what} is not a string")),
    }
}

fn count(value: &Json, what: &str) -> Decoded<u64> {
    match value {
        Json::Count(number) => Ok(*number),
        _ => Err(format!("{what} is not a whole number of 0 or more")),
    }
}

fn goal_names(value: &Json, what: &str) -> Decoded<GoalNames> {
    list(value, what)?
        .iter()
        .map(|item| Ok(string(item, &format!("a name in {what}"))?.to_string()))
        .collect()
}

fn json_of(file: Option<&File>) -> Decoded<Json> {
    json::parse(&file.ok_or("is missing")?.bytes)
}

/// Turns what `read` found malformed into a fault naming `path`.
fn reading<T>(faults: &mut Vec<String>, path: &str, read: Decoded<T>) -> Option<T> {
    read.map_err(|detail| faults.push(format!("{path}: {detail}")))
        .ok()
}

fn read_bounds(file: Option<&File>) -> Decoded<Bounds> {
    let value = json_of(file)?;
    let entries = record(&value, "the file", &["maxIterations", "maxNodesCreated"])?;
    Ok(Bounds {
        max_iterations: count(entries["maxIterations"], "'maxIterations'")?,
        max_nodes_created: count(entries["maxNodesCreated"], "'maxNodesCreated'")?,
    })
}

/// Words of lowercase letters and digits joined by `-`.
fn is_name(text: &str) -> bool {
    text.split('-').all(|word| {
        !word.is_empty()
            && word
                .bytes()
                .all(|byte| byte.is_ascii_lowercase() || byte.is_ascii_digit())
    })
}

const DEFAULT: &str = "default";
/// The bounds are shared, and the ground-step limit, the clock and the candidate ordering are
/// never set.
const FIXED_OPTIONS: [&str; 5] = [
    "maxIterations",
    "maxNodesCreated",
    "maxGroundSteps",
    "timeoutMs",
    "candidateOrdering",
];

fn read_options(name: &str, entries: &[(String, Json)]) -> Decoded<Options> {
    let mut options = Options::default();
    for (option, value) in entries {
        let what = format!("configuration '{name}', option '{option}'");
        if name == DEFAULT {
            return Err(format!("{what}: '{DEFAULT}' sets no option"));
        }
        if FIXED_OPTIONS.contains(&option.as_str()) {
            return Err(format!("{what}: no configuration may set it"));
        }
        match option.as_str() {
            "strategy" => {
                options.strategy = Some(match string(value, &what)? {
                    "forward" => Strategy::Forward,
                    "forwardFast" => Strategy::ForwardFast,
                    "backward" => Strategy::Backward,
                    other => return Err(format!("{what}: there is no strategy '{other}'")),
                });
            }
            "maxPlanLength" => options.max_plan_length = Some(count(value, &what)?),
            "branchOverTiedConditions" => {
                let Json::Bool(flag) = value else {
                    return Err(format!("{what} is not true or false"));
                };
                options.branch_over_tied_conditions = Some(*flag);
            }
            _ => return Err(format!("{what}: this port does not have the option")),
        }
    }
    if options.branch_over_tied_conditions.is_some() && options.strategy != Some(Strategy::Backward)
    {
        return Err(format!(
            "configuration '{name}', option 'branchOverTiedConditions': only the strategy \
             'backward' reads it"
        ));
    }
    Ok(options)
}

fn read_configurations(file: Option<&File>) -> Decoded<Vec<Configuration>> {
    let value = json_of(file)?;
    let entries = record(&value, "the file", &["configurations"])?;
    let mut seen = HashSet::new();
    let mut found = Vec::new();
    for (index, item) in list(entries["configurations"], "'configurations'")?
        .iter()
        .enumerate()
    {
        let number = index + 1;
        let entry = record(item, &format!("entry {number}"), &["name", "options"])?;
        let name = string(entry["name"], &format!("the name of entry {number}"))?;
        if !is_name(name) {
            return Err(format!(
                "configuration '{name}': the name is not of the form of a name"
            ));
        }
        if !seen.insert(name.to_string()) {
            return Err(format!("configuration '{name}' is listed twice"));
        }
        if name == DEFAULT && index != 0 {
            return Err(format!("configuration '{DEFAULT}' is not first"));
        }
        let what = format!("the options of configuration '{name}'");
        let options = read_options(name, object(entry["options"], &what)?)?;
        found.push(Configuration {
            name: name.to_string(),
            options,
        });
    }
    if !seen.contains(DEFAULT) {
        return Err(format!("there is no configuration '{DEFAULT}'"));
    }
    Ok(found)
}

/// What a run needs of a world's text.
struct Loaded {
    goals: Vec<GoalNames>,
    uses_numbers: bool,
}

/// The measured goals of a world's text, or what stops it from being a world.
fn load_world(text: &str) -> Decoded<Loaded> {
    let document = load(text).map_err(|error| format!("does not load: {error}"))?;
    let mut pool: Vec<&str> = Vec::new();
    let mut variables: HashMap<String, &str> = HashMap::new();
    for named in document.goals() {
        let name = named.name().ok_or("holds an unnamed goal")?;
        let ([condition], []) = (named.goal().conditions(), named.goal().comparisons()) else {
            return Err(format!(
                "pool goal '{name}' does not have exactly one condition"
            ));
        };
        for term in condition.args() {
            let Term::Variable(variable) = term else {
                continue;
            };
            let earlier = variables.insert(variable.name().to_string(), name);
            if let Some(earlier) = earlier.filter(|earlier| *earlier != name) {
                return Err(format!(
                    "variable '?{}' is in the pool goals '{earlier}' and '{name}'",
                    variable.name()
                ));
            }
        }
        pool.push(name);
    }
    if pool.is_empty() {
        return Err("has no goal".to_string());
    }
    let goals = combinations(pool.len())
        .iter()
        .map(|positions| positions.iter().map(|&at| pool[at].to_string()).collect())
        .collect();
    let uses_numbers = document.schemas().schemas().iter().any(|schema| {
        let computes = |effect: &Effect| matches!(effect, Effect::Computed(_));
        !schema.comparisons().is_empty() || schema.add_list().iter().any(computes)
    });
    Ok(Loaded {
        goals,
        uses_numbers,
    })
}

fn read_world_field(value: &Json, world: &str) -> Decoded<()> {
    let recorded = string(value, "'world'")?;
    if recorded == world {
        Ok(())
    } else {
        Err(format!(
            "'world' is '{recorded}', which is not the file's own name '{world}'"
        ))
    }
}

fn read_reference_goal(value: &Json, index: usize) -> Decoded<ReferenceGoal> {
    let what = format!("goal {}", index + 1);
    let answer = object(value, &what)?
        .iter()
        .find(|(key, _)| key == "answer")
        .ok_or_else(|| format!("{what} has no property 'answer'"))?;
    let answer = string(&answer.1, &format!("the answer of {what}"))?;
    let (entry, answer) = match answer {
        "solvable" => {
            let entry = record(value, &what, &["goal", "answer", "leastCost"])?;
            let least_cost = count(entry["leastCost"], &format!("'leastCost' of {what}"))?;
            (entry, Answer::Solvable { least_cost })
        }
        "impossible" => (
            record(value, &what, &["goal", "answer"])?,
            Answer::Impossible,
        ),
        "holdsAtStart" => (
            record(value, &what, &["goal", "answer"])?,
            Answer::HoldsAtStart,
        ),
        other => return Err(format!("{what} answers '{other}'")),
    };
    Ok(ReferenceGoal {
        goal: goal_names(entry["goal"], &what)?,
        answer,
    })
}

fn read_reference(
    file: Option<&File>,
    world: &str,
    measured: Option<&[GoalNames]>,
) -> Decoded<Vec<ReferenceGoal>> {
    let value = json_of(file)?;
    let entries = record(&value, "the file", &["world", "reachableStates", "goals"])?;
    read_world_field(entries["world"], world)?;
    count(entries["reachableStates"], "'reachableStates'")?;
    let goals = list(entries["goals"], "'goals'")?
        .iter()
        .enumerate()
        .map(|(index, item)| read_reference_goal(item, index))
        .collect::<Decoded<Vec<_>>>()?;
    if measured.is_some_and(|measured| !goals.iter().map(|entry| &entry.goal).eq(measured)) {
        return Err(
            "does not hold one answer for each measured goal of its world, in goal order"
                .to_string(),
        );
    }
    Ok(goals)
}

fn read_baseline(
    file: Option<&File>,
    world: &str,
    configurations: &[Configuration],
    goals: &[ReferenceGoal],
) -> Decoded<Baseline> {
    let value = json_of(file)?;
    let entries = record(&value, "the file", &["world", "solved"])?;
    read_world_field(entries["world"], world)?;
    let solved = object(entries["solved"], "'solved'")?;
    for Configuration { name, .. } in configurations {
        if !solved.iter().any(|(key, _)| key == name) {
            return Err(format!(
                "world '{world}' has no entry for configuration '{name}'"
            ));
        }
    }
    let measured: HashSet<&GoalNames> = goals.iter().map(|entry| &entry.goal).collect();
    let mut found = Baseline::new();
    for (name, value) in solved {
        if !configurations.iter().any(|known| &known.name == name) {
            return Err(format!(
                "world '{world}' has an entry for configuration '{name}', which is not in \
                 configurations.json"
            ));
        }
        let what = format!("'solved.{name}'");
        let mut listed = HashSet::new();
        let mut baseline = Vec::new();
        for item in list(value, &what)? {
            let goal = goal_names(item, &format!("a goal of {what}"))?;
            if !measured.contains(&goal) {
                let shown = goal_text(&goal);
                return Err(format!(
                    "{what} holds {shown}, which is not a measured goal"
                ));
            }
            if !listed.insert(goal.clone()) {
                return Err(format!("{what} holds {} twice", goal_text(&goal)));
            }
            baseline.push(goal);
        }
        found.insert(name.clone(), baseline);
    }
    Ok(found)
}

const REFERENCE_SUFFIX: &str = ".reference.json";
const BASELINE_SUFFIX: &str = ".baseline.json";
/// The solve-rate tool's host-strategy results. The tool checks them; a runner does not read them.
const STRATEGIES_SUFFIX: &str = ".strategies.json";
const TOP_FILES: [&str; 3] = ["README.md", "bounds.json", "configurations.json"];

/// The problem and model of a file named `<problem>.<model>.plant`.
fn world_file(name: &str) -> Option<(&str, &str)> {
    let (problem, model) = name.strip_suffix(".plant")?.split_once('.')?;
    (is_name(problem) && is_name(model)).then_some((problem, model))
}

/// The faults found so far, and the worlds that can be measured.
#[derive(Default)]
struct Found {
    /// Faults that leave no summary to write.
    blocking: Vec<String>,
    faults: Vec<String>,
    worlds: Vec<World>,
}

fn read_type_folder(
    found: &mut Found,
    folder: &TypeFolder,
    configurations: Option<&[Configuration]>,
) {
    let kind = &folder.name;
    if !is_name(kind) {
        found.blocking.push(format!(
            "{kind}/: the folder's name is not of the form of a type"
        ));
    }
    for inner in &folder.folders {
        found
            .faults
            .push(format!("{kind}/{inner}/: a type folder holds no folder"));
    }
    let mut worlds: Vec<(String, &str, &str, &File)> = folder
        .files
        .iter()
        .filter_map(|file| {
            let (problem, model) = world_file(&file.name)?;
            Some((format!("{problem}.{model}"), problem, model, file))
        })
        .collect();
    worlds.sort_by(|a, b| a.0.cmp(&b.0));
    let belonging: HashSet<String> = worlds
        .iter()
        .flat_map(|(world, ..)| {
            [
                ".plant",
                REFERENCE_SUFFIX,
                BASELINE_SUFFIX,
                STRATEGIES_SUFFIX,
            ]
            .map(|suffix| format!("{world}{suffix}"))
        })
        .collect();
    for file in &folder.files {
        if !belonging.contains(&file.name) {
            found
                .faults
                .push(format!("{kind}/{}: belongs to no world", file.name));
        }
    }

    for (world, problem, model, file) in worlds {
        let sibling = |suffix: &str| {
            let name = format!("{world}{suffix}");
            folder.files.iter().find(|other| other.name == name)
        };
        let path = format!("{kind}/{}", file.name);
        let text = reading(
            &mut found.blocking,
            &path,
            String::from_utf8(file.bytes.clone()).map_err(|_| "is not UTF-8 text".to_string()),
        );
        let loaded = text
            .as_deref()
            .and_then(|text| reading(&mut found.blocking, &path, load_world(text)));
        let measured = loaded.as_ref().map(|loaded| loaded.goals.as_slice());
        let goals = reading(
            &mut found.blocking,
            &format!("{kind}/{world}{REFERENCE_SUFFIX}"),
            read_reference(sibling(REFERENCE_SUFFIX), &world, measured),
        );
        let baseline = configurations
            .zip(goals.as_deref())
            .and_then(|(configurations, goals)| {
                reading(
                    &mut found.faults,
                    &format!("{kind}/{world}{BASELINE_SUFFIX}"),
                    read_baseline(sibling(BASELINE_SUFFIX), &world, configurations, goals),
                )
            });
        if let (Some(text), Some(goals)) = (text, goals) {
            found.worlds.push(World {
                kind: kind.clone(),
                problem: problem.to_string(),
                model: model.to_string(),
                world,
                text,
                uses_numbers: loaded.is_some_and(|loaded| loaded.uses_numbers),
                goals,
                baseline,
            });
        }
    }
}

/// Reads the whole fixture, collecting every fault rather than stopping at the first.
pub fn read_fixture(snapshot: &Snapshot) -> Reading {
    let mut found = Found::default();
    let top = |name: &str| snapshot.files.iter().find(|file| file.name == name);
    let bounds = reading(
        &mut found.blocking,
        "bounds.json",
        read_bounds(top("bounds.json")),
    );
    let configurations = reading(
        &mut found.blocking,
        "configurations.json",
        read_configurations(top("configurations.json")),
    );
    for file in &snapshot.files {
        if !TOP_FILES.contains(&file.name.as_str()) {
            found
                .faults
                .push(format!("{}: is not a file of the fixture", file.name));
        }
    }

    let mut folders: Vec<&TypeFolder> = snapshot.folders.iter().collect();
    folders.sort_by(|a, b| a.name.cmp(&b.name));
    for folder in folders {
        read_type_folder(&mut found, folder, configurations.as_deref());
    }
    if found.worlds.is_empty() && found.blocking.is_empty() {
        found
            .blocking
            .push("the fixture holds no world".to_string());
    }

    let measurement = match (bounds, configurations) {
        (Some(bounds), Some(configurations)) if found.blocking.is_empty() => Some(Measurement {
            bounds,
            configurations,
            worlds: found.worlds,
        }),
        _ => None,
    };
    let mut faults = found.blocking;
    faults.append(&mut found.faults);
    Reading {
        measurement,
        faults,
    }
}
