import { fileURLToPath } from "node:url";
import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

function local(path: string): string {
  return fileURLToPath(new URL(path, import.meta.url));
}

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: {
      "@": local("./src"),
      // The TypeScript port, from source and only through its public barrel.
      planter: local("../../typescript/src/mod.ts"),
    },
  },
  // The dev server may read this folder and the port's sources, and nothing else in the clone.
  server: { fs: { allow: [local("."), local("../../typescript/src")] } },
  worker: { format: "es" },
  test: {
    environment: "jsdom",
    include: ["tests/**/*_test.{ts,tsx}"],
    setupFiles: ["./tests/setup.ts"],
  },
});
