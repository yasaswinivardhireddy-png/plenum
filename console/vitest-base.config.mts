import { defineConfig } from 'vitest/config';

export default defineConfig({
  test: {
    // Every worker starts its own jsdom. For a few small test files, four workers are faster than one per CPU core.
    maxWorkers: 4,
  },
});
