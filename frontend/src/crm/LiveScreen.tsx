import { useEffect, useEffectEvent, useRef, useState, type ReactNode } from 'react'
import { useNavigate } from 'react-router'
import { api, type Profile } from './api'
import { home, LiveRevision } from './shared'

type Changes = Awaited<ReturnType<typeof api<'GET /changes'>>>

export function LiveScreen({ user, path, children }: { user: Profile; path: string; children: ReactNode }) {
  const panel = useRef<HTMLDivElement>(null)
  const [revision, update] = useState(0)
  const [generation, reset] = useState(0)
  const [pending, warn] = useState<string>()
  const [offline, disconnected] = useState(false)
  const [ready, start] = useState(false)
  const go = useNavigate()
  const reload = () => {
    warn(undefined)
    reset((n) => n + 1)
  }

  const receive = useEffectEvent((feed: Changes, initial: boolean) => {
    if (feed.employeeId !== user.id) {
      window.dispatchEvent(new Event('staff-expired'))
      return
    }
    const [page, id] = path.split('/')
    const detail = (page === 'requests' || page === 'visit') && !!id
    // On cursor expiry the server returns the complete visible set instead of removals.
    if (detail && (feed.removed.includes(Number(id)) || (feed.reset && !feed.changed.includes(Number(id))))) {
      go(home(user), { replace: true })
      return
    }
    if (initial && !ready) return
    if (
      !feed.reset &&
      !feed.calendarChanged &&
      !feed.catalogChanged &&
      !feed.changed.length &&
      !feed.removed.length
    )
      return
    if (page === 'profile') return
    if (page === 'clients' && (feed.removed.length || feed.reset)) {
      reload()
      return
    }
    if (
      detail &&
      !feed.reset &&
      !feed.changed.includes(Number(id)) &&
      !feed.calendarChanged &&
      !feed.catalogChanged
    )
      return
    if (panel.current?.querySelector('form[data-dirty], form[aria-busy="true"], [data-review-open]')) {
      warn(path)
      return
    }
    update((n) => n + 1)
  })

  useEffect(() => {
    let cursor: string | undefined
    let busy = false
    const controller = new AbortController()
    async function poll() {
      if (busy || document.hidden || controller.signal.aborted) return
      busy = true
      try {
        const feed = await api('GET /changes', undefined, {
          query: cursor ? { cursor } : undefined,
          signal: AbortSignal.any([controller.signal, AbortSignal.timeout(12000)]),
        })
        if (controller.signal.aborted) return
        receive(feed, !cursor)
        cursor = feed.cursor
        disconnected(false)
      } catch {
        if (!controller.signal.aborted) disconnected(true)
      } finally {
        busy = false
        if (!controller.signal.aborted) start(true)
      }
    }
    void poll()
    const timer = window.setInterval(poll, 15000)
    document.addEventListener('visibilitychange', poll)
    window.addEventListener('online', poll)
    return () => {
      controller.abort()
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', poll)
      window.removeEventListener('online', poll)
    }
  }, [user.id])

  useEffect(() => warn(undefined), [path])
  return (
    <div className="crm-body" ref={panel}>
      {offline && <p role="status">Нет синхронизации. Повторим подключение автоматически.</p>}
      {pending === path && (
        <div className="crm-sync" role="status">
          Данные изменились. При обновлении несохранённый ввод будет сброшен.
          <button className="crm-btn secondary" onClick={reload}>
            Обновить экран
          </button>
        </div>
      )}
      {ready ? (
        <LiveRevision.Provider key={path + ':' + generation} value={revision}>
          {children}
        </LiveRevision.Provider>
      ) : (
        <p role="status">Загрузка…</p>
      )}
    </div>
  )
}
