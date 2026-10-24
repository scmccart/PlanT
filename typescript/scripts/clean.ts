import { rmSync } from "node:fs";
import { fileURLToPath } from "node:url";

// Resolved from the package root, so the clean works from any working directory.
rmSync(fileURLToPath(new URL("../dist", import.meta.url)), { recursive: true, force: true });
