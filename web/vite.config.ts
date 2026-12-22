import { fileURLToPath, URL } from 'node:url'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Dev proxy target; override with VITE_BACKEND when port 8080 is taken on the dev machine.
const backend = process.env.VITE_BACKEND ?? 'http://localhost:8080'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  server: {
    port: 5173,
    proxy: {
      '/api': { target: backend, changeOrigin: true, xfwd: true },
      '/hubs': { target: backend, changeOrigin: true, ws: true, xfwd: true },
      '/dav': { target: backend, changeOrigin: true, xfwd: true },
      '/tus': { target: backend, changeOrigin: true, xfwd: true },
      // BlueID (BFF): the OIDC callbacks and BlueID's calls (events, back-channel logout) reach the API through the dev server.
      // xfwd: the API builds redirect_uri from X-Forwarded-Host (this server's origin, the one registered at BlueID) when the
      // API trusts 127.0.0.1 (ReverseProxy:TrustedProxies=127.0.0.1/32).
      '/signin-oidc': { target: backend, changeOrigin: true, xfwd: true },
      '/signout-callback-oidc': { target: backend, changeOrigin: true, xfwd: true },
      '/blueid': { target: backend, changeOrigin: true, xfwd: true },
      '/blueadmin': { target: backend, changeOrigin: true, xfwd: true },
    },
  },
})
