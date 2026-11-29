import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// During development the API runs separately (dotnet run, port 5280).
// Requests to /api are proxied there so that cookies stay on the same origin.
// To run several worktrees side by side, give each its own ports, for example
// HB_WEB_PORT=5183 and HB_API_URL=http://localhost:5290 (API started with --urls http://localhost:5290).
const port = Number(process.env['HB_WEB_PORT'] ?? 5173)
const apiUrl = process.env['HB_API_URL'] ?? 'http://localhost:5280'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port,
    strictPort: true,
    proxy: {
      '/api': {
        target: apiUrl,
        changeOrigin: false,
      },
    },
  },
})
