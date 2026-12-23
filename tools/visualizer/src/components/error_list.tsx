import type { ReactElement } from "react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import type { ErrorView } from "../planner/views.ts";

/** Load errors with their positions. Choosing one moves the cursor there. */
export function ErrorList({
  title,
  errors,
  onSelect,
}: {
  readonly title: string;
  readonly errors: readonly ErrorView[];
  readonly onSelect: (error: ErrorView) => void;
}): ReactElement {
  return (
    <Alert variant="destructive">
      <AlertTitle>{title}</AlertTitle>
      <AlertDescription>
        <ul className="space-y-1">
          {errors.map((error) => (
            <li key={`${error.line}:${error.column}:${error.kind}`}>
              <Button
                type="button"
                variant="link"
                className="h-auto p-0 text-destructive underline"
                onClick={() => onSelect(error)}
              >
                Line {error.line}, column {error.column}
              </Button>{" "}
              <code className="font-mono">{error.kind}</code>: {error.message}
            </li>
          ))}
        </ul>
      </AlertDescription>
    </Alert>
  );
}
