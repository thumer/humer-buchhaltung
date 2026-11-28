import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Im Entwicklungsbetrieb läuft die API getrennt (dotnet run, Port 5280).
// Anfragen an /api werden dorthin weitergereicht, damit Cookies am selben Ursprung bleiben.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': {
        target: 'http://localhost:5280',
        changeOrigin: false,
      },
    },
  },
})
