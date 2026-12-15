import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 2 : 0,
  workers: process.env.CI ? 1 : undefined,
  reporter: 'html',
  use: {
    baseURL: 'http://127.0.0.1:4210',
    trace: 'on-first-retry',
  },
  webServer: [
    {
      // Without the launch profile, whose applicationUrl would override ASPNETCORE_URLS. Migrates its own database first.
      command:
        'dotnet run --no-launch-profile --project services/api/src/Api/Api.csproj -- migrate && ' +
        'dotnet run --no-launch-profile --project services/api/src/Api/Api.csproj',
      cwd: '../../..',
      // Its own ports, so a development API with a working AI provider is never reused by mistake.
      url: 'http://127.0.0.1:5054/health',
      // Covers the migration run and the API start, two `dotnet run` calls on a cold build.
      timeout: 120_000,
      reuseExistingServer: !process.env.CI,
      env: {
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: 'http://127.0.0.1:5054',
        // Its own database, so its ingestion workers never claim jobs of a development API on the same server.
        ConnectionStrings__Campaigns:
          process.env.ConnectionStrings__Campaigns ??
          'Host=localhost;Port=5433;Database=lorekeeper_e2e;Username=lorekeeper;Password=lorekeeper_dev_password',
        // No AI provider in E2E: embeddings fail fast and deterministically, so the failed-embedding state is tested
        // the same way locally and in CI (`05`, Vector retrieval).
        Ai__Endpoint: 'http://127.0.0.1:9/v1',
        Ai__MaxRetries: '0',
        Sources__Ingestion__RetryBaseDelay: '00:00:00.500',
        State__Proposals__RetryBaseDelay: '00:00:00.500',
      },
    },
    {
      command: 'pnpm exec ng serve --host 127.0.0.1 --port 4210 --proxy-config e2e/proxy.e2e.json',
      cwd: '..',
      url: 'http://127.0.0.1:4210',
      reuseExistingServer: !process.env.CI,
    },
  ],
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'] },
    },
  ],
});
