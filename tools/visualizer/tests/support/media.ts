/** Makes `matchMedia` answer from `matches`, by query; anything unlisted does not match. */
export function setMedia(matches: Readonly<Record<string, boolean>>): void {
  if (typeof window === "undefined") return;
  window.matchMedia = (query: string): MediaQueryList =>
    ({
      matches: matches[query] ?? false,
      media: query,
      addEventListener: (): void => {},
      removeEventListener: (): void => {},
    }) as unknown as MediaQueryList;
}
