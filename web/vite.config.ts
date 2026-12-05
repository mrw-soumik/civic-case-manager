import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// In development the API runs on :5029; in Docker, nginx proxies /api to the API container.
const proxy = { "/api": "http://127.0.0.1:5029", "/health": "http://127.0.0.1:5029" };

export default defineConfig({
  plugins: [react()],
  server: { proxy },
  preview: { proxy }, // the end-to-end test runs against the production build
});
