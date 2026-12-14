import { useSyncExternalStore } from 'react'
import { useLocation, useSearchParams } from 'react-router'

// Static HTML is built once per path, without query strings or history state.
// Apply browser-only selection after hydration, including on a direct link.
const subscribe = () => () => {}
function useBrowserReady() {
  return useSyncExternalStore(subscribe, () => true, () => false)
}

export function useFilters() {
  const [params, setParams] = useSearchParams()
  return [useBrowserReady() ? params : new URLSearchParams(), setParams] as const
}

export function usePageLocation() {
  const { pathname, state } = useLocation()
  return { pathname, state: useBrowserReady() ? state : null }
}
