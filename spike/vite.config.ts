import { resolve } from "node:path";
import { defineConfig } from "vite";

// Two independent entries so each engine's bundle is measured on its own.
// Sharing a chunk between them would make the per-engine number meaningless.
export default defineConfig({
  build: {
    outDir: "dist",
    emptyOutDir: true,
    // Minified, no sourcemaps — this is measuring shipped bytes.
    sourcemap: false,
    rollupOptions: {
      input: {
        three: resolve(__dirname, "three.html"),
        babylon: resolve(__dirname, "babylon.html"),
      },
      output: {
        manualChunks(id) {
          if (id.includes("node_modules/three")) return "engine-three";
          if (id.includes("node_modules/@babylonjs")) return "engine-babylon";
          return undefined;
        },
      },
    },
  },
});
