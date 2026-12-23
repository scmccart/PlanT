import { type ReactElement, type ReactNode, useMemo } from "react";
import { Badge } from "@/components/ui/badge";
import { cn } from "@/lib/utils";
import { useClock } from "../hooks/use_clock.ts";
import { useMediaQuery } from "../hooks/use_media_query.ts";
import type { SceneState } from "../playback/scene_state.ts";
import { type Stage, sceneAt, stepDurations } from "../playback/scene_state.ts";
import { Scene } from "../scene/scene.tsx";
import { FactList } from "./fact_list.tsx";
import { PlaybackControls } from "./playback_controls.tsx";
import { StepDetails } from "./step_details.tsx";
import { StepList } from "./step_list.tsx";

/**
 * The scene, its controls, and the plan beneath it. Mount it with a new `key` for each plan, so
 * that a new plan starts from its beginning.
 */
export function PlayArea({
  stage,
  stale,
  initialSpeed,
  onSpeedChange,
  onStepSelect,
  onShowInSearch,
  outcome,
}: {
  readonly stage: Stage;
  readonly stale: boolean;
  readonly initialSpeed: number;
  readonly onSpeedChange: (speed: number) => void;
  /** Called when the user chooses a step from the list. */
  readonly onStepSelect: (index: number) => void;
  /** Called when the user asks where the search found a step. */
  readonly onShowInSearch: (index: number) => void;
  /** Shown between the scene and the steps. */
  readonly outcome: ReactNode;
}): ReactElement {
  const durations = useMemo(() => stepDurations(stage), [stage]);
  const [clock, dispatch] = useClock(durations, initialSpeed);
  const reducedMotion = useMediaQuery("(prefers-reduced-motion: reduce)");
  const { steps, states } = stage;

  // With reduced motion the clock still runs, but the picture changes only between steps.
  const scene = sceneAt(stage, clock.step, reducedMotion ? 0 : clock.progress);
  // At the end there is no next step to explain, so the last one stays selected.
  const selected = Math.min(clock.step, steps.length - 1);
  const status = describePosition(stage, clock.step, clock.progress);

  return (
    <div className="space-y-5">
      <div className="overflow-hidden rounded-xl bg-card ring-1 ring-foreground/10">
        <div className={cn(stale && "opacity-60 saturate-50")}>
          <Scene scene={scene} binding={stage.binding} description={describeScene(scene, status)} />
        </div>
        {scene.unbound.length === 0 ? null : (
          <div className="flex flex-wrap items-baseline gap-2 border-t px-4 py-2">
            <h3 className="text-muted-foreground">Also true, with no picture</h3>
            <FactList facts={scene.unbound} label="Facts with no picture" />
          </div>
        )}
        {steps.length === 0 ? null : (
          <div className="border-t">
            <PlaybackControls
              clock={clock}
              dispatch={dispatch}
              status={status}
              onSpeedChange={onSpeedChange}
            />
          </div>
        )}
      </div>
      {outcome}
      {steps.length === 0 ? null : (
        <div className={cn("grid gap-6 xl:grid-cols-[minmax(0,2fr)_minmax(0,3fr)]")}>
          <section aria-label="Plan">
            <h2 className="mb-2 flex items-center gap-2 font-heading text-base font-medium">
              Plan
              {stale ? <Badge variant="outline">Out of date</Badge> : null}
            </h2>
            <StepList
              steps={steps}
              selected={selected}
              done={clock.step}
              onSelect={(index: number) => {
                dispatch({ type: "seek", position: index });
                onStepSelect(index);
              }}
            />
          </section>
          <StepDetails
            step={steps[selected]}
            before={states[selected]}
            after={states[selected + 1]}
            onShowInSearch={() => onShowInSearch(selected)}
          />
        </div>
      )}
    </div>
  );
}

function describePosition({ steps }: Stage, step: number, progress: number): string {
  if (steps.length === 0) return "The world as it starts";
  if (step === steps.length) return "Finished";
  const where = `step ${step + 1} of ${steps.length}: ${steps[step].text}`;
  return progress > 0 ? `Doing ${where}` : `Before ${where}`;
}

function describeScene(scene: SceneState, status: string): string {
  const facts = scene.objects.map((object) => object.id).join(", ");
  return `${status}. The picture shows ${facts === "" ? "an empty clearing" : facts}.`;
}
