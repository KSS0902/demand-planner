import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// Sending /api to the backend keeps everything on one origin, so the strict cookie works.
export default defineConfig({
  plugins: [react()],
  server: { port: 5175, proxy: { '/api': 'http://localhost:5100' } },
})
