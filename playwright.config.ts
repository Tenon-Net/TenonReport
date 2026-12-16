import { resolve } from 'node:path';
import { defineConfig } from '@playwright/test';

// 每次运行使用独立的宿主存储目录（位于已忽略的 TestResults 下），避免历史数据影响断言。
process.env.TENON_E2E_RUN ??= String(Date.now());
const storageRoot = resolve(__dirname, 'TestResults', 'e2e-host-data', process.env.TENON_E2E_RUN);
const browserChannel = process.env.PLAYWRIGHT_CHANNEL;

export default defineConfig({
  testDir: './tests/e2e',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  timeout: 120_000,
  expect: { timeout: 20_000 },
  reporter: [['list']],
  outputDir: './TestResults/playwright-output',
  use: {
    baseURL: 'http://127.0.0.1:5173',
    // 本地默认复用本机 Microsoft Edge；Linux CI 可设 PLAYWRIGHT_CHANNEL=chromium
    channel: browserChannel === 'chromium' || browserChannel === 'none' ? undefined : (browserChannel ?? 'msedge'),
    headless: true,
    acceptDownloads: true,
    trace: 'retain-on-failure',
  },
  webServer: [
    {
      command: 'dotnet run --project samples/TenonReport.Sample.Host/TenonReport.Sample.Host.csproj --no-launch-profile --urls http://127.0.0.1:5189',
      url: 'http://127.0.0.1:5189/api/health',
      timeout: 240_000,
      reuseExistingServer: false,
      env: { SampleHost__StorageRoot: storageRoot },
    },
    {
      command: 'npm run dev --workspace=tenon-report-sample-web -- --host 127.0.0.1 --port 5173 --strictPort',
      url: 'http://127.0.0.1:5173',
      timeout: 120_000,
      reuseExistingServer: false,
      env: { TENON_HOST_URL: 'http://127.0.0.1:5189' },
    },
  ],
});
