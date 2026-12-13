import { index, route, type RouteConfig } from '@react-router/dev/routes'
import { pages } from './site'

export default [
  index('pages/Home.tsx'),
  ...Object.keys(pages).map(path =>
    route(path, 'pages/Section.tsx', { id: path.slice(1) })),
  route('*', 'pages/NotFound.tsx'),
] satisfies RouteConfig
