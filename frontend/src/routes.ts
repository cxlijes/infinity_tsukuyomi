import { index, route, type RouteConfig } from '@react-router/dev/routes'
import { pages, services, projects } from './site'

const screens: Partial<Record<keyof typeof pages, string>> = {
  '/services': 'Catalog',
  '/works': 'Works',
  '/studio': 'Studio',
  '/contacts': 'Contacts',
  '/request': 'Request',
  '/request/receipt': 'Receipt',
  '/privacy': 'Section',
  '/consent': 'Section',
}

export default [
  index('pages/Home.tsx'),
  route('crm/*', 'crm/Crm.tsx'),
  ...(Object.keys(pages) as (keyof typeof pages)[]).map(path => {
    const screen = path in services ? 'Service' : path in projects ? 'Project' : screens[path]
    if (!screen) throw new Error('Missing screen for ' + path)
    return route(path, `pages/${screen}.tsx`, { id: path.slice(1) })
  }),
  route('*', 'pages/NotFound.tsx'),
] satisfies RouteConfig
