import type { StaffRoutes, PriceLine } from './contract'

export type Profile = {
  id: string
  userName: string
  role: 'Director' | 'Master' | 'Manager'
  groupCode: string
  enabled: boolean
}
export type Row = {
  requestId: number
  version: number
  groupCode: string
  assignedManagerId: string | null
  acceptedAt: string
  status: string
  serviceId: string | null
  intent: string
  dueAt: string | null
  maskedPhone: string | null
  overdue: boolean
  dueSoon: boolean
}
export type Detail = Omit<Row, 'dueAt' | 'maskedPhone'> & {
  vehicleText: string | null
  vehicleId: string | null
  source: string
  replyVia: string
  comment: string | null
  variantIds: string[]
  task: { dueAt: string } | null
  firstReplyDueAt: string
  history: EventRow[]
  hasMoreHistory: boolean
  closeOutcome: string | null
}
type EventRow = {
  id: number
  kind: string
  occurredAt: string
  note: string | null
  outcome: string | null
  reason: string | null
}
export type Vehicle = {
  id: string
  version: number
  model: string
  year: number | null
  distinguishingFeatures: string | null
}
export type Card = {
  version: number
  vehicleId: string | null
  customer: { id: string; version: number; name: string | null }
  contact: { phone: string; verifiedAt: string | null }
  vehicles: Vehicle[]
}
export type Plan = {
  planId: string
  requestId: number
  visitId: string
  visitVersion: number
  status: string
  startsAt: string
  endsAt: string
  bay: string
  purpose: string
  quoteNumber: number | null
  expiresAt: string | null
  stopRequestedAt: string | null
  atRisk: boolean
  reviewReason: string | null
  stageIndex: number
  stages: { kind: string }[]
}
export type Slot = Pick<Plan, 'startsAt' | 'endsAt' | 'bay'> & { shiftId: string; masterId: string }
export type Quote = {
  number: number
  status: string
  total: number
  currency: string
  validUntil: string
  durationMinutes: number
  finishBy: string
  applicability: string
  lines: PriceLine[]
}
type Task = {
  requestId: number
  version: number
  startsAt: string
  planId: string
  hoursBefore: number
  dueAt: string
}
export type Delivery = {
  id: string
  requestId: number
  version: number
  status: 'pending' | 'attempting' | 'unknown' | 'retry'
  topic: string
  attemptId: string | null
  attempts: number
  dueAt: string
  expiresAt: string | null
  due: boolean
  contactCurrent: boolean
  needsReconciliation: boolean
  canRetry: boolean
}
type Queue = Page<Row> & { counts: Record<string, number> }
type Ratio = { count: number; total: number; share: number | null }
type Page<T> = { items: T[]; hasMore: boolean }
interface Responses {
  'GET /changes': {
    employeeId: string
    cursor: string
    reset: boolean
    calendarChanged: boolean
    catalogChanged: boolean
    changed: number[]
    removed: number[]
    asOf: string
  }
  'GET /deliveries': Delivery[]
  'GET /requests/summary': {
    groupCode: string
    active: number
    unassigned: number
    overdue: number
    dueSoon: number
    beforeNextShift: number
  }[]
  'POST /requests/{id}/quotes/review': Responses['GET /requests/{id}/quotes']
  'GET /tasks/contacts': Page<{
    id: number
    requestId: number
    kind: string
    status: string
    replyVia: string
    dueAt: string
    nextAttemptAt: string | null
    finishedAt: string | null
    overdue: boolean
    contactAvailable: boolean
  }> & { counts: Record<string, number> }
  'GET /audit': Page<{
    id: number
    at: string
    userName: string | null
    allowed: boolean
    reason: string | null
    action: string
    requestId: number | null
  }>
  'GET /quotes': Page<
    Pick<Quote, 'number' | 'currency' | 'status' | 'total' | 'finishBy'> & {
      requestId: number
      vehicle: string | null
      serviceId: string | null
    }
  >
  'GET /handovers': Page<{
    planId: string
    state: 'pending' | 'ready' | 'delivered' | 'returned'
    requestId: number
    vehicle: string | null
    bay: string
    master: string
    control: string | null
    finishedAt: string | null
    closed: boolean
    abortReason: string | null
    stopRequestedAt: string | null
  }>
  'GET /auth/csrf': { token: string }
  'GET /auth/me': Profile
  'POST /auth/login': Profile
  'GET /employees': Profile[]
  'GET /requests': Queue
  'POST /requests/review': Queue
  'GET /requests/{id}': Detail
  'POST /requests/{id}/review': Detail
  'GET /requests/{id}/customer': Card
  'GET /requests/{id}/contact': { phone: string | null; masked: boolean }
  'GET /requests/managers': Pick<Profile, 'id' | 'userName'>[]
  'POST /customers/candidates': (Pick<Row, 'version' | 'acceptedAt' | 'status' | 'intent'> & { id: number })[]
  'POST /customers/search': {
    maskedPhone: string
    requests: (Pick<Row, 'requestId' | 'version' | 'acceptedAt' | 'status' | 'serviceId'> & {
      model: string | null
    })[]
  }
  'GET /calendar': {
    zone: string
    entries: { version: number; plan: Plan; serviceId: string | null; model: string | null }[]
    shifts: (Omit<Slot, 'shiftId'> & { id: string })[]
  }
  'GET /calendar/week': Responses['GET /calendar'][]
  'GET /calendar/tasks': {
    reviews: {
      requestId: number
      planId: string
      startsAt: string
      status: string
      reviewReason: string | null
    }[]
    calls: Task[]
    arrange: Task[]
    checks: (Pick<Task, 'requestId' | 'version' | 'startsAt' | 'planId'> & {
      visitId: string
      visitVersion: number
    })[]
  }
  'GET /requests/{id}/slots': {
    version: number
    slots: Slot[]
    visitId: string | null
    visitVersion: number | null
  }
  'GET /requests/{id}/booking': { version: number; plans: Plan[] }
  'GET /requests/{id}/visits/{visitId}': {
    plan: Pick<
      Plan,
      'status' | 'planId' | 'visitVersion' | 'purpose' | 'quoteNumber' | 'stageIndex' | 'stopRequestedAt'
    > & { version: number; stageData: string | null }
    vehicle: Vehicle | null
    scope: { lines: PriceLine[] } | null
    inspection: { reports: { id: string; findings: string }[] } | null
  }
  'GET /requests/{id}/quotes': {
    version: number
    currentReportId: string | null
    quotes: Quote[]
    inspections: { inspection: { reports: { findings: string; recommendation: string }[] } }[]
  }
  'GET /reports': {
    onTime: Ratio
    bookings: Ratio
    works: Ratio
    completedVisits: number
    noShows: Ratio
    requests: number
    overdue: number
    unanswered: number
    usage: {
      resource: string
      plannedShare: number | null
      actualShare: number | null
      plannedMinutes: number
      availableMinutes: number
    }[]
    sources: { source: string; requests: number }[]
  }
  'POST /photos/list/{planId}': {
    id: string
    purpose: string
    createdAt: string
    grants?: { id: string; channel: string; until: string }[]
  }[]
  'POST /photos/{photoId}/read': Blob
  'POST /photos/{photoId}/permissions': { id: string; channel: string; until: string }
  'POST /photos/permissions/{grantId}/publication/{channel}': Blob
  'GET /policies': {
    services: { serviceId: string; revision: number; mode: string; excludedModels: string[] }[]
    days: { date: string; revision: number; intervals: number[] }[]
  }
}
type Route = keyof StaffRoutes
type Result<R extends Route> = R extends keyof Responses ? Responses[R] : unknown
type Options = {
  signal?: AbortSignal
  params?: Record<string, string | number>
  query?: Record<string, string>
  headers?: Record<string, string>
}
const errors: Record<number, string> = {
  400: 'Проверьте данные формы.',
  401: 'Неверный логин или пароль',
  403: 'Недостаточно прав для этого действия.',
  404: 'Запись недоступна.',
  409: 'Данные изменились или действие недоступно. Обновите страницу.',
  410: 'Время удержания истекло.',
  422: 'Проверьте заполненные поля.',
  429: 'Слишком много попыток. Попробуйте позже.',
  503: 'Сервис временно недоступен.',
}
export class SessionExpired extends Error {}
async function request(path: string, init: RequestInit) {
  const send = () => fetch('/api/v1/' + path, { credentials: 'same-origin', cache: 'no-store', ...init })
  // Retry only replay-safe writes with exactly the same payload and idempotency key.
  const replay =
    init.method !== 'GET' &&
    (/^staff\/requests\/\d+\/(assignment|transfer|contacts|notes|close|vehicles?|customer|quotes|holds|visits|inspections)(\/|$)/.test(
      path,
    ) ||
      path.startsWith('staff/photos/upload/') ||
      path.startsWith('staff/calendar/shifts') ||
      path.startsWith('staff/calendar/blocks'))
  const response = await send()
    .catch((error) => {
      if (replay) return send()
      throw error
    })
    .catch(() => {
      throw Error('Нет соединения с сервером. Обновите данные перед повтором.')
    })
  if (!response.ok) {
    if (response.status === 401 && path !== 'staff/auth/login' && path !== 'staff/auth/me')
      window.dispatchEvent(new Event('staff-expired'))
    if (response.status === 401 && path === 'staff/auth/me') throw new SessionExpired()
    const reason = await response.json().catch(() => null)
    throw Error(
      (errors[response.status] ?? 'Сервер CRM недоступен.') +
        (reason?.code && response.status !== 401 ? ' (' + reason.code + ')' : ''),
    )
  }
  if (response.status === 204) return
  if (init.method === 'POST' && (path.endsWith('/read') || path.includes('/publication/')))
    return response.blob()
  const text = await response.text()
  if (!text) return
  if (!response.headers.get('content-type')?.includes('json'))
    throw Error('Проверьте подключение к API студии.')
  return JSON.parse(text)
}

export async function api<R extends Route>(
  route: R,
  body: StaffRoutes[R],
  options: Options = {},
): Promise<Result<R>> {
  const [method, template] = route.split(' ') as [string, string]
  let path =
    'staff/' +
    template.slice(1).replace(/\{(\w+)\}/g, (_, name) => {
      const value = options.params?.[name]
      if (value == null || value === '.' || value === '..') throw Error('Нет идентификатора записи.')
      return encodeURIComponent(value)
    })
  if (options.query) path += '?' + new URLSearchParams(options.query)
  if (method === 'GET') return request(path, { method, signal: options.signal })
  // Obtain a token for the current identity. Never reuse an anonymous token after login.
  const { token } = await api('GET /auth/csrf', undefined)
  const binary = body instanceof File
  const headers = {
    'X-CSRF-Token': token,
    'Idempotency-Key': crypto.randomUUID(),
    'Content-Type': binary ? body.type : 'application/json',
    ...options.headers,
  }
  const init = { method, headers, body: binary ? body : JSON.stringify(body) }
  return request(path, init)
}
export const catalog = (): Promise<{
  revision: string
  services: { id: string; name: string; available: boolean }[]
}> => request('catalog', {})
