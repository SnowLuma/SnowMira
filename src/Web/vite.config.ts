import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [
    react(),
    {
      name: 'desktop-content-policy',
      apply: 'build',
      transformIndexHtml() {
        return [{ tag: 'meta', injectTo: 'head-prepend', attrs: {
          'http-equiv': 'Content-Security-Policy',
          content: "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; form-action 'none'; base-uri 'none'",
        } }];
      },
    },
  ],
  base: './',
  build: { assetsInlineLimit: 0 },
});
