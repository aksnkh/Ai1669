import { defineConfig } from "@playwright/test";
export default defineConfig({
  testDir: "./tests",
  use: {
    baseURL: "http://127.0.0.1:4217",
    launchOptions: { executablePath: process.env["CHROMIUM_PATH"] },
  },
  webServer: {
    command: "npm start -- --port 4217",
    url: "http://127.0.0.1:4217",
    timeout: 120000,
  },
});
