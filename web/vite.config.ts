import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The build lands in the API's wwwroot, so one ASP.NET Core app serves both UI and API.
export default defineConfig({
  plugins: [react()],
  build: { outDir: '../src/SpendIntel.Api/wwwroot', emptyOutDir: true },
  server: { proxy: { '/api': 'http://localhost:5080', '/health': 'http://localhost:5080' } },
});
