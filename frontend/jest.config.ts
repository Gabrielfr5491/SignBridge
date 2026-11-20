import type { Config } from 'jest';
import { createCjsPreset } from 'jest-preset-angular/presets';

const presetConfig = createCjsPreset();

const config: Config = {
  ...presetConfig,
  setupFilesAfterEnv: ['<rootDir>/setup-jest.ts'],
  testEnvironment: 'jsdom',
  testMatch: ['<rootDir>/src/**/*.spec.ts'],
  transformIgnorePatterns: ['node_modules/(?!(@angular|rxjs|three|@microsoft/signalr|.*\\.mjs$))'],
  moduleNameMapper: {
    '^(\\.\\.?/.*)vision-worker\\.factory$':
      '<rootDir>/src/app/vision/__mocks__/vision-worker.factory.ts',
  },
  collectCoverageFrom: [
    '<rootDir>/src/app/**/*.ts',
    '!<rootDir>/src/app/**/*.spec.ts',
    '!<rootDir>/src/main.ts',
  ],
};

export default config;
