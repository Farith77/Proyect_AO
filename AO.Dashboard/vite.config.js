import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'
import tailwindcss from '@tailwindcss/vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    host: true,
    port: 5173,
    proxy: {
      '/api': {
        target: 'http://localhost:5259',
        changeOrigin: true
      },
      '/hubs': {
        target: 'http://localhost:5259',
        ws: true,
        changeOrigin: true
      }
    }
  }
})
