import { AxeIcon, SquareIcon } from "lucide-react";
import { type ChangeEvent, type FormEvent, type ReactElement, useRef } from "react";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  Select,
  SelectContent,
  SelectGroup,
  SelectItem,
  SelectLabel,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { Switch } from "@/components/ui/switch";
import { indexAt } from "@/lib/text_position";
import type { ErrorView, WorldGoalView } from "../planner/views.ts";
import { PRESETS, type Preset } from "../worlds/lumberjack/presets.ts";
import { ErrorList } from "./error_list.tsx";
import { type OptionsDraft, readOptions } from "./options_draft.ts";

const WORLD_GOAL = "world-goal:";

/** The goal, the preset goals, the planner options, and the plan button. */
export function GoalPanel({
  goal,
  presetId,
  worldGoals,
  options,
  errors,
  worldLoads,
  running,
  onGoalChange,
  onOptionsChange,
  onPreset,
  onPlan,
  onCancel,
}: {
  readonly goal: string;
  readonly presetId: string | null;
  /** The goals the world text declares. */
  readonly worldGoals: readonly WorldGoalView[];
  readonly options: OptionsDraft;
  readonly errors: readonly ErrorView[];
  readonly worldLoads: boolean;
  readonly running: boolean;
  readonly onGoalChange: (goal: string) => void;
  readonly onOptionsChange: (options: OptionsDraft) => void;
  readonly onPreset: (preset: Preset) => void;
  readonly onPlan: () => void;
  readonly onCancel: () => void;
}): ReactElement {
  const field = useRef<HTMLInputElement>(null);
  const read = readOptions(options);
  const blocked = !worldLoads
    ? "Fix the world before planning."
    : goal.trim() === ""
      ? "Enter a goal to plan for."
      : null;

  function choose(value: string): void {
    if (value.startsWith(WORLD_GOAL)) {
      onGoalChange(worldGoals[Number(value.slice(WORLD_GOAL.length))].text);
      return;
    }
    const preset = PRESETS.find((each) => each.id === value);
    if (preset !== undefined) onPreset(preset);
  }

  function submit(event: FormEvent): void {
    event.preventDefault();
    if (blocked === null && read.ok && !running) onPlan();
  }

  function showError(error: ErrorView): void {
    const index = indexAt(goal, error.line, error.column);
    field.current?.focus();
    field.current?.setSelectionRange(index, Math.min(index + 1, goal.length));
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>Goal</h2>
        </CardTitle>
        <CardDescription>
          What should be true at the end. Separate conditions with commas, and use{" "}
          <code className="font-mono">?name</code> for “any”.
        </CardDescription>
      </CardHeader>
      <CardContent>
        <form className="space-y-3" onSubmit={submit}>
          <Select value={presetId ?? ""} onValueChange={choose}>
            <SelectTrigger aria-label="Try a goal" className="w-full">
              <SelectValue placeholder="Try a goal" />
            </SelectTrigger>
            <SelectContent position="popper">
              <SelectGroup>
                <SelectLabel>Plans that work out</SelectLabel>
                {PRESETS.filter((preset) => !preset.showsLimit).map(presetItem)}
              </SelectGroup>
              <SelectGroup>
                <SelectLabel>Limits of the planner</SelectLabel>
                {PRESETS.filter((preset) => preset.showsLimit).map(presetItem)}
              </SelectGroup>
              {worldGoals.length === 0 ? null : (
                <SelectGroup>
                  <SelectLabel>Goals in the world text</SelectLabel>
                  {worldGoals.map((each, index) => (
                    <SelectItem key={each.name ?? ""} value={`${WORLD_GOAL}${index}`}>
                      {each.name ?? each.text}
                    </SelectItem>
                  ))}
                </SelectGroup>
              )}
            </SelectContent>
          </Select>
          <div className="space-y-1.5">
            <Label htmlFor="goal-text" className="sr-only">
              Goal
            </Label>
            <Input
              id="goal-text"
              ref={field}
              value={goal}
              spellCheck={false}
              autoCapitalize="off"
              autoComplete="off"
              aria-invalid={errors.length > 0}
              className="bg-background font-mono"
              onChange={(event: ChangeEvent<HTMLInputElement>) => onGoalChange(event.target.value)}
            />
          </div>
          {errors.length > 0 ? (
            <ErrorList title="This goal does not load" errors={errors} onSelect={showError} />
          ) : null}
          <OptionFields options={options} onChange={onOptionsChange} />
          <div className="flex items-center gap-3">
            <Button type="submit" disabled={blocked !== null || !read.ok || running}>
              <AxeIcon aria-hidden="true" />
              {running ? "Planning…" : "Plan"}
            </Button>
            {running ? (
              <Button type="button" variant="outline" onClick={onCancel}>
                <SquareIcon aria-hidden="true" />
                Cancel
              </Button>
            ) : null}
            {blocked === null ? null : <p className="text-muted-foreground">{blocked}</p>}
          </div>
        </form>
      </CardContent>
    </Card>
  );
}

function presetItem(preset: Preset): ReactElement {
  return (
    <SelectItem key={preset.id} value={preset.id}>
      {preset.name}
    </SelectItem>
  );
}

function OptionFields({
  options,
  onChange,
}: {
  readonly options: OptionsDraft;
  readonly onChange: (options: OptionsDraft) => void;
}): ReactElement {
  const read = readOptions(options);
  const problems = read.ok ? {} : read.problems;
  return (
    <fieldset className="grid grid-cols-2 gap-3">
      <legend className="sr-only">Planner options</legend>
      <div className="space-y-1.5">
        <Label htmlFor="max-iterations">Iteration limit</Label>
        <Input
          id="max-iterations"
          inputMode="numeric"
          value={options.maxIterations}
          aria-invalid={problems.maxIterations !== undefined}
          aria-describedby={problems.maxIterations && "max-iterations-problem"}
          className="bg-background"
          onChange={(event: ChangeEvent<HTMLInputElement>) =>
            onChange({ ...options, maxIterations: event.target.value })
          }
        />
        {problems.maxIterations === undefined ? null : (
          <p id="max-iterations-problem" className="text-destructive">
            {problems.maxIterations}
          </p>
        )}
      </div>
      <div className="space-y-1.5">
        <Label htmlFor="max-plan-length">Longest plan</Label>
        <Input
          id="max-plan-length"
          inputMode="numeric"
          placeholder="No limit"
          value={options.maxPlanLength}
          aria-invalid={problems.maxPlanLength !== undefined}
          aria-describedby={problems.maxPlanLength && "max-plan-length-problem"}
          className="bg-background"
          onChange={(event: ChangeEvent<HTMLInputElement>) =>
            onChange({ ...options, maxPlanLength: event.target.value })
          }
        />
        {problems.maxPlanLength === undefined ? null : (
          <p id="max-plan-length-problem" className="text-destructive">
            {problems.maxPlanLength}
          </p>
        )}
      </div>
      <div className="col-span-2 space-y-1.5">
        <Label htmlFor="max-selection-revisits">Alternative conditions</Label>
        <Input
          id="max-selection-revisits"
          inputMode="numeric"
          placeholder="No limit"
          value={options.maxSelectionRevisits}
          aria-invalid={problems.maxSelectionRevisits !== undefined}
          aria-describedby={
            problems.maxSelectionRevisits === undefined
              ? "max-selection-revisits-hint"
              : "max-selection-revisits-problem"
          }
          className="bg-background"
          onChange={(event: ChangeEvent<HTMLInputElement>) =>
            onChange({ ...options, maxSelectionRevisits: event.target.value })
          }
        />
        {problems.maxSelectionRevisits === undefined ? (
          <p id="max-selection-revisits-hint" className="text-muted-foreground">
            How many a plan may need. 0 stops after the first pass.
          </p>
        ) : (
          <p id="max-selection-revisits-problem" className="text-destructive">
            {problems.maxSelectionRevisits}
          </p>
        )}
      </div>
      <div className="col-span-2 flex items-center gap-2">
        <Switch
          id="branch-over-tied"
          checked={options.branchOverTiedConditions}
          onCheckedChange={(checked: boolean) =>
            onChange({ ...options, branchOverTiedConditions: checked })
          }
        />
        <Label htmlFor="branch-over-tied" className="font-normal">
          Prefer every tied condition (slower)
        </Label>
      </div>
    </fieldset>
  );
}
