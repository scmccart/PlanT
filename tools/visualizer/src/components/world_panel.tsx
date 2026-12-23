import { type ChangeEvent, type ReactElement, useRef } from "react";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardAction,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Label } from "@/components/ui/label";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { Textarea } from "@/components/ui/textarea";
import { indexAt } from "@/lib/text_position";
import type { ErrorView, WorldView } from "../planner/views.ts";
import { WORLDS, type WorldId } from "../worlds/lumberjack/presets.ts";
import { ErrorList } from "./error_list.tsx";
import { FactList } from "./fact_list.tsx";

/** The world as editable text, its load errors, and the facts it starts from. */
export function WorldPanel({
  worldId,
  text,
  view,
  onWorldChange,
  onTextChange,
}: {
  readonly worldId: WorldId;
  readonly text: string;
  readonly view: WorldView;
  readonly onWorldChange: (id: WorldId) => void;
  readonly onTextChange: (text: string) => void;
}): ReactElement {
  const editor = useRef<HTMLTextAreaElement>(null);
  const original = WORLDS[worldId].text;

  function showError(error: ErrorView): void {
    const index = indexAt(text, error.line, error.column);
    editor.current?.focus();
    editor.current?.setSelectionRange(index, Math.min(index + 1, text.length));
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2>World</h2>
        </CardTitle>
        <CardDescription>
          Facts that start out true, and operators that change them.
        </CardDescription>
        <CardAction>
          <Button
            type="button"
            variant="ghost"
            size="sm"
            disabled={text === original}
            onClick={() => onTextChange(original)}
          >
            Undo edits
          </Button>
        </CardAction>
      </CardHeader>
      <CardContent className="space-y-3">
        <Select value={worldId} onValueChange={(id: string) => onWorldChange(id as WorldId)}>
          <SelectTrigger aria-label="Choose a world" className="w-full">
            <SelectValue />
          </SelectTrigger>
          <SelectContent position="popper">
            {Object.values(WORLDS).map((world) => (
              <SelectItem key={world.id} value={world.id}>
                {world.name}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <Label htmlFor="world-text" className="sr-only">
          World text
        </Label>
        <Textarea
          id="world-text"
          ref={editor}
          value={text}
          spellCheck={false}
          autoCapitalize="off"
          autoCorrect="off"
          aria-invalid={!view.ok}
          className="field-sizing-fixed h-80 resize-y bg-background font-mono text-[13px] leading-relaxed whitespace-pre md:text-[13px]"
          onChange={(event: ChangeEvent<HTMLTextAreaElement>) => onTextChange(event.target.value)}
        />
        {view.ok ? (
          <div className="space-y-1.5">
            <h3 className="font-medium">
              Starts with {view.initial.length} {view.initial.length === 1 ? "fact" : "facts"}
            </h3>
            <FactList facts={view.initial} label="Initial facts" />
          </div>
        ) : (
          <ErrorList title="This world does not load" errors={view.errors} onSelect={showError} />
        )}
      </CardContent>
    </Card>
  );
}
