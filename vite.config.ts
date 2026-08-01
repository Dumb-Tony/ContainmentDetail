import { defineConfig } from "vite";

// The client is served by Vite; the authoritative session server is a separate
// Node process on GAME_SERVER_PORT (see src/shared/config.ts). They are not
// proxied together — the client opens a WebSocket straight at the game server,
// which keeps the transport identical in dev and in a hosted build.
export default defineConfig({
  root: ".",
  server: {
    port: 5173,
    strictPort: true,
  },
  build: {
    outDir: "dist",
    emptyOutDir: true,
    sourcemap: true,
  },
});
