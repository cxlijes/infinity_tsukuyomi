import { reactRouter } from '@react-router/dev/vite'
import { defineConfig } from 'vite'
import { pages } from './src/site.ts'

export default defineConfig({
  css: {
    modules: {
      // Class names are shared across modules. Name related parts together, e.g. hero-image.
      generateScopedName: '[local]',
      localsConvention: 'camelCaseOnly',
    },
  },
  plugins: [
    reactRouter(),
    {
      name: 'preview-static-routes',
      configurePreviewServer(server) {
        // Vite's default SPA fallback serves the home page even for nested routes.
        server.middlewares.use((req, _res, next) => {
          if (req.url && req.headers.accept?.includes('text/html')) {
            const path = req.url.split('?')[0]!.replace(/\/$/, '')
            if (path && !path.includes('.')) {
              req.url = Object.hasOwn(pages, path) ? path + '/index.html' : '/__spa-fallback.html'
            }
          }
          next()
        })
      },
    },
  ],
})
