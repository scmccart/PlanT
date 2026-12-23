import "@testing-library/jest-dom/vitest";
import { cleanup } from "@testing-library/react";
import { afterEach, beforeEach } from "vitest";
import { setMedia } from "./support/media.ts";

// The browser features the components use that jsdom does not have.
if (typeof window !== "undefined") {
  class NoResizeObserver {
    observe(): void {}
    unobserve(): void {}
    disconnect(): void {}
  }
  window.ResizeObserver ??= NoResizeObserver as unknown as typeof ResizeObserver;
  Element.prototype.scrollIntoView ??= (): void => {};
  Element.prototype.hasPointerCapture ??= (): boolean => false;
  Element.prototype.releasePointerCapture ??= (): void => {};
  Element.prototype.setPointerCapture ??= (): void => {};
}

beforeEach(() => setMedia({}));
afterEach(() => {
  if (typeof document !== "undefined") cleanup();
});
