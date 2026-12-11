import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 2 : 0,
  workers: process.env.CI ? 1 : undefined,
  reporter: 'html',
  use: {
    baseURL: 'http://127.0.0.1:4200',
    trace: 'on-first-retry',
  },
  webServer: [
    {
      command: 'dotnet run --project services/api/src/Api/Api.csproj',
      cwd: '../../..',
      url: 'http://127.0.0.1:5044/health',
      reuseExistingServer: !process.env.CI,
      env: {
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: 'http://127.0.0.1:5044',
        // No AI provider in E2E: embeddings fail fast and deterministically, so the failed-embedding state is tested
        // the same way locally and in CI (`05`, Vector retrieval).
        Ai__Endpoint: 'http://127.0.0.1:9/v1',
        Ai__MaxRetries: '0',
        Sources__Ingestion__RetryBaseDelay: '00:00:00.200',
      },
    },
    {
      command: 'pnpm run start --host 127.0.0.1',
      cwd: '..',
      url: 'http://127.0.0.1:4200',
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
