import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

const apiServer = 'http://localhost:5080';

export default defineConfig({
  plugins: [react()],
  resolve: {
    // The shared theme in ../styles loads "bootstrap/scss/bootstrap". It always gets the version of this project. Sass
    // load paths are not enough: Vite would prefer a copy in ../styles/node_modules if there is one.
    alias: { bootstrap: '/node_modules/bootstrap' },
  },
  css: {
    preprocessorOptions: {
      // Bootstrap 5 still uses the old Sass @import.
      scss: { quietDeps: true, silenceDeprecations: ['import'] },
    },
  },
  server: {
    proxy: {
      '/api': apiServer,
      '/hubs': { target: apiServer, ws: true },
      '/workorders': apiServer,
    },
  },
  test: {
    dir: 'src',
    environment: 'jsdom',
    setupFiles: 'src/test/setup.ts',
    env: { TZ: 'UTC' },
    testTimeout: 20_000,
    unstubGlobals: true,
  },
});
