import { MoonIcon, SunIcon } from "lucide-react";
import { type ReactElement, useMemo, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { TooltipProvider } from "@/components/ui/tooltip";
import { GoalPanel } from "./components/goal_panel.tsx";
import { DEFAULT_OPTIONS, type OptionsDraft, readOptions } from "./components/options_draft.ts";
import { OutcomePanel } from "./components/outcome_panel.tsx";
import { PlayArea } from "./components/play_area.tsx";
import { SearchPanel } from "./components/search_panel.tsx";
import { WorldPanel } from "./components/world_panel.tsx";
import { usePlanner } from "./hooks/use_planner.ts";
import { useTheme } from "./hooks/use_theme.ts";
import { createBrowserClient, type PlannerClient } from "./planner/client.ts";
import { readGoal, viewWorld } from "./planner/load.ts";
import type { ErrorView, FactView, RunInput } from "./planner/views.ts";
import { buildStage } from "./playback/scene_state.ts";
import { PRESETS, type Preset, WORLDS, type WorldId } from "./worlds/lumberjack/presets.ts";
import { LUMBERJACK_SCENE } from "./worlds/lumberjack/scene.ts";

const NO_GOALS: readonly never[] = [];

/** What a preset puts in the option Alternative conditions. */
function revisitsOf(preset: Preset): string {
  return preset.maxSelectionRevisits?.toString() ?? DEFAULT_OPTIONS.maxSelectionRevisits;
}

/** The whole page. `createClient` lets tests plan without a browser's Web Worker. */
export function App({
  createClient = createBrowserClient,
}: {
  readonly createClient?: () => PlannerClient;
}): ReactElement {
  const [theme, setTheme] = useTheme();
  const [worldId, setWorldId] = useState<WorldId>("lumberjack");
  // Each world keeps its own edits, so switching between them loses nothing.
  const [texts, setTexts] = useState<Readonly<Record<WorldId, string>>>({
    lumberjack: WORLDS.lumberjack.text,
    walking: WORLDS.walking.text,
    limits: WORLDS.limits.text,
  });
  const [goal, setGoal] = useState("");
  const [goalErrors, setGoalErrors] = useState<readonly ErrorView[]>([]);
  const [options, setOptions] = useState<OptionsDraft>(DEFAULT_OPTIONS);
  const [speed, setSpeed] = useState(1);
  const { run, running, cancelled, plan, cancel } = usePlanner(createClient);

  const text = texts[worldId];
  const world = useMemo(() => viewWorld(text), [text]);
  const optionsRead = readOptions(options);

  // While the text does not load, the scene keeps showing the last world that did.
  const [lastInitial, setLastInitial] = useState<readonly FactView[]>([]);
  if (world.ok && world.initial !== lastInitial) setLastInitial(world.initial);

  const stale =
    run !== null &&
    !(
      run.input.world === text &&
      run.input.goal === goal &&
      optionsRead.ok &&
      JSON.stringify(run.input.options) === JSON.stringify(optionsRead.options)
    );

  const success =
    run?.settled.kind === "finished" && run.settled.result.kind === "success"
      ? run.settled.result
      : null;
  const search =
    run?.settled.kind === "finished" && "search" in run.settled.result
      ? run.settled.result.search
      : null;
  const searchPanel = useRef<HTMLElement>(null);
  const [picked, setPicked] = useState<{ readonly run: number; readonly node: number } | null>(
    null,
  );
  // A selection belongs to the run it was made in. A new run starts at its goal.
  const searchNode = picked !== null && picked.run === run?.id ? picked.node : 0;
  const stage = useMemo(
    () =>
      success === null
        ? buildStage(LUMBERJACK_SCENE, [lastInitial])
        : buildStage(LUMBERJACK_SCENE, success.states, success.steps),
    [success, lastInitial],
  );

  // A preset's notes hold for its own world, goal, and options, and nothing else.
  const preset =
    PRESETS.find(
      (each) =>
        each.world === worldId &&
        each.goal === goal &&
        WORLDS[each.world].text === text &&
        revisitsOf(each) === options.maxSelectionRevisits,
    ) ?? null;
  const notesApply =
    preset !== null &&
    JSON.stringify(options) ===
      JSON.stringify({ ...DEFAULT_OPTIONS, maxSelectionRevisits: revisitsOf(preset) });

  function start(input: RunInput): void {
    const reading = readGoal(input.goal);
    setGoalErrors(reading.ok ? [] : reading.errors);
    if (reading.ok) plan(input);
  }

  function selectSearchNode(node: number | undefined): void {
    if (run !== null && node !== undefined) setPicked({ run: run.id, node });
  }

  function choosePreset(chosen: Preset): void {
    setWorldId(chosen.world);
    setGoal(chosen.goal);
    setGoalErrors([]);
    const chosenOptions = { ...options, maxSelectionRevisits: revisitsOf(chosen) };
    setOptions(chosenOptions);
    const chosenText = texts[chosen.world];
    const read = readOptions(chosenOptions);
    if (read.ok && viewWorld(chosenText).ok) {
      start({ world: chosenText, goal: chosen.goal, options: read.options });
    }
  }

  return (
    <TooltipProvider>
      <div className="mx-auto max-w-[1500px] px-4 pb-12 text-sm sm:px-6">
        <header className="flex items-center justify-between py-4">
          <h1 className="font-heading text-2xl font-bold">Planter visualizer</h1>
          <Button
            type="button"
            variant="ghost"
            onClick={() => setTheme(theme === "dark" ? "light" : "dark")}
          >
            {theme === "dark" ? <SunIcon aria-hidden="true" /> : <MoonIcon aria-hidden="true" />}
            {theme === "dark" ? "Use light theme" : "Use dark theme"}
          </Button>
        </header>
        <div className="grid items-start gap-6 lg:grid-cols-[minmax(320px,400px)_minmax(0,1fr)]">
          <div className="space-y-6">
            <GoalPanel
              goal={goal}
              presetId={preset?.id ?? null}
              worldGoals={world.ok ? world.goals : NO_GOALS}
              options={options}
              errors={goalErrors}
              worldLoads={world.ok}
              running={running}
              onGoalChange={(next: string) => {
                setGoal(next);
                setGoalErrors([]);
              }}
              onOptionsChange={setOptions}
              onPreset={choosePreset}
              onPlan={() => {
                if (optionsRead.ok) start({ world: text, goal, options: optionsRead.options });
              }}
              onCancel={cancel}
            />
            <WorldPanel
              worldId={worldId}
              text={text}
              view={world}
              onWorldChange={setWorldId}
              onTextChange={(next: string) => setTexts({ ...texts, [worldId]: next })}
            />
          </div>
          <main className="space-y-8">
            <PlayArea
              key={success === null ? "world" : run?.id}
              stage={stage}
              stale={stale && success !== null}
              initialSpeed={speed}
              onSpeedChange={setSpeed}
              onStepSelect={(index: number) => selectSearchNode(search?.stepNodes[index])}
              onShowInSearch={(index: number) => {
                selectSearchNode(search?.stepNodes[index]);
                searchPanel.current?.scrollIntoView();
              }}
              outcome={
                <OutcomePanel
                  run={run}
                  stale={stale}
                  running={running}
                  cancelled={cancelled}
                  preset={notesApply ? preset : null}
                />
              }
            />
            {search === null ? null : (
              <SearchPanel
                key={`search ${run?.id}`}
                ref={searchPanel}
                search={search}
                selected={searchNode}
                stale={stale}
                onSelect={selectSearchNode}
              />
            )}
          </main>
        </div>
      </div>
    </TooltipProvider>
  );
}
