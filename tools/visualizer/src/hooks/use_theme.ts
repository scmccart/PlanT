import { useEffect, useState } from "react";
import { useMediaQuery } from "./use_media_query.ts";

/** The page's colour theme. */
export type Theme = "light" | "dark";

/** The theme: the system's until the user picks one, which lasts until the page reloads. */
export function useTheme(): readonly [Theme, (theme: Theme) => void] {
  const systemDark = useMediaQuery("(prefers-color-scheme: dark)");
  const [chosen, setChosen] = useState<Theme | null>(null);
  const theme = chosen ?? (systemDark ? "dark" : "light");
  useEffect(() => {
    document.documentElement.classList.toggle("dark", theme === "dark");
    document.documentElement.style.colorScheme = theme;
  }, [theme]);
  return [theme, setChosen];
}
