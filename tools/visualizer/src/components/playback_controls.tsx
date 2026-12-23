import {
  PauseIcon,
  PlayIcon,
  SkipBackIcon,
  SkipForwardIcon,
  StepBackIcon,
  StepForwardIcon,
} from "lucide-react";
import { type Dispatch, type ReactElement, type ReactNode, useLayoutEffect, useRef } from "react";
import { Button } from "@/components/ui/button";
import { Slider } from "@/components/ui/slider";
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { type Clock, type ClockAction, positionOf, SPEEDS } from "../playback/clock.ts";

/** Play, pause, step, jump, scrub, and speed. */
export function PlaybackControls({
  clock,
  dispatch,
  status,
  onSpeedChange,
}: {
  readonly clock: Clock;
  readonly dispatch: Dispatch<ClockAction>;
  /** Where playback is, in words. */
  readonly status: string;
  readonly onSpeedChange: (speed: number) => void;
}): ReactElement {
  const end = clock.durations.length;
  const position = positionOf(clock);
  const empty = end === 0;
  const scrubber = useRef<HTMLSpanElement>(null);

  // The generated slider passes no name to its thumb, which is the element that takes focus.
  useLayoutEffect(() => {
    const thumb = scrubber.current?.querySelector('[role="slider"]');
    thumb?.setAttribute("aria-label", "Position in the plan");
    thumb?.setAttribute("aria-valuetext", status);
  }, [status]);

  return (
    <fieldset aria-label="Playback" className="space-y-3 px-4 py-3">
      <Slider
        ref={scrubber}
        value={[position]}
        min={0}
        max={Math.max(end, 1)}
        step={0.05}
        disabled={empty}
        onValueChange={([value]: number[]) => dispatch({ type: "seek", position: value })}
      />
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        <div className="flex items-center gap-1">
          <Control
            name="Back to the start"
            disabled={position === 0}
            onClick={() => dispatch({ type: "seek", position: 0 })}
          >
            <SkipBackIcon />
          </Control>
          <Control
            name="Step back"
            disabled={position === 0}
            onClick={() => dispatch({ type: "previous" })}
          >
            <StepBackIcon />
          </Control>
          <Button
            type="button"
            disabled={empty}
            className="w-24"
            onClick={() => dispatch({ type: clock.playing ? "pause" : "play" })}
          >
            {clock.playing ? <PauseIcon aria-hidden="true" /> : <PlayIcon aria-hidden="true" />}
            {clock.playing ? "Pause" : "Play"}
          </Button>
          <Control
            name="Step forward"
            disabled={position === end}
            onClick={() => dispatch({ type: "next" })}
          >
            <StepForwardIcon />
          </Control>
          <Control
            name="Go to the end"
            disabled={position === end}
            onClick={() => dispatch({ type: "seek", position: end })}
          >
            <SkipForwardIcon />
          </Control>
        </div>
        <p aria-live="polite" className="min-w-0 flex-1 basis-48">
          {status}
        </p>
        <ToggleGroup
          type="single"
          variant="outline"
          size="sm"
          spacing={0}
          aria-label="Speed"
          value={String(clock.speed)}
          onValueChange={(value: string) => {
            // Choosing the current speed again would clear it.
            if (value === "") return;
            dispatch({ type: "speed", speed: Number(value) });
            onSpeedChange(Number(value));
          }}
        >
          {SPEEDS.map((speed) => (
            <ToggleGroupItem key={speed} value={String(speed)} aria-label={`${speed} times speed`}>
              {speed}×
            </ToggleGroupItem>
          ))}
        </ToggleGroup>
      </div>
    </fieldset>
  );
}

function Control({
  name,
  disabled,
  onClick,
  children,
}: {
  readonly name: string;
  readonly disabled: boolean;
  readonly onClick: () => void;
  readonly children: ReactNode;
}): ReactElement {
  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <Button
          type="button"
          variant="ghost"
          size="icon"
          aria-label={name}
          disabled={disabled}
          onClick={onClick}
        >
          {children}
        </Button>
      </TooltipTrigger>
      <TooltipContent>{name}</TooltipContent>
    </Tooltip>
  );
}
