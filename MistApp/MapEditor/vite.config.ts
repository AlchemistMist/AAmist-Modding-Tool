import { defineConfig } from "vite";
import path from "path";

export default defineConfig({
  root: ".",
  base: "./",
  build: {
    outDir: path.resolve(import.meta.dirname, "../WebContent/map"),
    emptyOutDir: true,
  },
  test: {
    include: ["src/**/*.test.ts"],
  },
});
