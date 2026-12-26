import { createContext, useContext, useState, useEffect, type ReactNode, type ComponentProps } from 'react'
import { Link } from 'react-router'
import { services } from '../site'
import type { Profile } from './api'
export const roles = { Manager: 'Менеджер', Master: 'Мастер', Director: 'Руководитель' }
export const menus = {
  Manager: {
    requests: 'Заявки',
    calendar: 'Календарь',
    quotes: 'Сметы',
    handover: 'Выдача',
    clients: 'Клиенты',
    tasks: 'Задачи',
  },
  Master: { calendar: 'Мои визиты', work: 'Работы', photos: 'Фотографии' },
  Director: {
    reports: 'Обзор',
    queue: 'Заявки',
    calendar: 'График',
    services: 'Услуги',
    team: 'Команда',
    review: 'Журнал',
    privacy: 'Данные',
  },
}
export const home = (profile: Profile) => '/crm/' + Object.keys(menus[profile.role])[0]
export const service = (id: string | null) =>
  services[('/services/' + id) as keyof typeof services] ?? id ?? 'Консультация'
export const labels: Record<string, string> = {
  authority_confirmed: 'Полномочия подтверждены',
  identity_confirmed: 'Личность подтверждена',
  correction: 'Исправление',
  customer_request: 'По просьбе клиента',
  shift: 'Смена',
  workload: 'Загрузка',
  replacement: 'Замена',
  client_request: 'По просьбе клиента',
  studio: 'По решению студии',
  resource_failure: 'Неисправность',
  restored: 'Заявка восстановлена',
  duplicate_corrected: 'Дубль исправлен',
  day_publish: 'Рабочие часы',
  policy_publish: 'Условия услуги',
  service_availability: 'Доступность услуги',
  TakeRequest: 'Заявка взята в работу',
  web_request_accepted: 'Заявка с сайта',
  RecordCall: 'Результат звонка',
  TransferRequest: 'Передача заявки',
  CloseRequest: 'Закрытие заявки',
  AddNote: 'Заметка студии',
  EditCustomer: 'Изменение контакта',
  LinkCustomer: 'Связывание клиента',
  AddVehicle: 'Добавление автомобиля',
  EditVehicle: 'Изменение автомобиля',
  SelectVehicle: 'Выбор автомобиля',
  LinkVehicle: 'Привязка автомобиля',
  EndVehicleLink: 'Связь с автомобилем завершена',
  IssueQuote: 'Выпуск сметы',
  DecideQuote: 'Решение по смете',
  WithdrawQuote: 'Отзыв сметы',
  TerminateQuote: 'Прекращение сметы',
  HoldSlot: 'Удержание времени',
  ReleaseSlot: 'Освобождение времени',
  ConfirmSlot: 'Запись на визит',
  CancelVisit: 'Отмена визита',
  CheckAttendance: 'Проверка явки',
  PlanCall: 'Перенос напоминания',
  ReminderCall: 'Напоминание',
  StartVisit: 'Начало визита',
  VisitFact: 'Отметка визита',
  WorkControl: 'Контроль работ',
  AdvanceStage: 'Смена этапа',
  StopWork: 'Остановка работ',
  ReturnStopped: 'Возврат автомобиля',
  RecordInspection: 'Заключение по осмотру',
  web_request: 'Заявка с сайта',
  arrival: 'Прибытие',
  released: 'Автомобиль выдан',
  passed: 'Контроль пройден',
  report: 'Заключение',
  first_contact: 'Первый ответ',
  follow_up: 'Повторный звонок',
  request_read: 'Просмотр заявки',
  queue_read: 'Просмотр очереди',
  contact_read: 'Просмотр контакта',
  customer_read: 'Карточка клиента',
  quotes_read: 'Просмотр смет',
  quotes_list: 'Список смет',
  handovers_read: 'Просмотр выдачи',
  technical_read: 'Просмотр визита',
  booking_read: 'Запись на визит',
  calendar_day: 'Просмотр календаря',
  calendar_week_read: 'Просмотр недели',
  contact_tasks_read: 'Просмотр задач по клиентам',
  calendar_tasks: 'Просмотр задач',
  audit_read: 'Просмотр журнала',
  studio_report: 'Отчёт студии',
  login: 'Вход',
  logout: 'Выход',
  employee_access: 'Изменение прав',
  employee_create: 'Создание сотрудника',
  employees_read: 'Список сотрудников',
  password_change: 'Смена пароля',
  bootstrap: 'Создание руководителя',
  photo_upload: 'Загрузка фото',
  photo_list: 'Список фотографий',
  photo_read: 'Чтение фото',
  customer_search: 'Поиск клиента',
  quality_review: 'Проверка качества',
  complaint: 'Жалоба',
  reassignment: 'Смена ответственного',
  privacy: 'Данные клиента',
  PublishShift: 'Публикация смены',
  BlockResource: 'Блокировка ресурса',
  changes_read: 'Синхронизация',
  deliveries_read: 'Очередь уведомлений',
  delivery: 'Результат уведомления',
  admission: 'Проблема при приёмке',
  recipient: 'Проверить получателя',
  return_pending: 'Согласовать возврат',
  overrun: 'Задержка работ',
  blocked: 'Ресурс заблокирован',
  break: 'Перерыв',
  maintenance: 'Обслуживание оборудования',
  failure: 'Поломка',
  absence: 'Отсутствие мастера',
  pending: 'Ждёт звонка',
  attempting: 'Звонок начат',
  unknown: 'Исход неизвестен',
  retry: 'Повторный звонок',
  consultation: 'Консультация',
  visit: 'Осмотр',
  dry: 'Сушка',
  move: 'Перемещение',
  storage: 'Хранение',
  inspection: 'Осмотр',
  work: 'Работа',
  estimate: 'Смета',
  web: 'Сайт',
  site: 'Сайт',
  phone: 'Звонок',
  call: 'Звонок',
  telegram: 'Telegram',
  new: 'Новая',
  closed: 'Закрыта',
  in_progress: 'В работе',
  assigned: 'Заявка взята в работу',
  accepted: 'Принято',
  created: 'Создана заявка',
  note: 'Заметка студии',
  confirmed: 'Подтверждено',
  arrived: 'Автомобиль в студии',
  completed: 'Завершено',
  held: 'Удержание',
  offered: 'На рассмотрении',
  fulfilled: 'Исполнено',
  expired: 'Срок истёк',
  declined: 'Отказ',
  replaced: 'Заменена',
  withdrawn: 'Отозвано',
  terminated: 'Прекращено',
  no_show: 'Неявка',
  cancelled: 'Отменено',
  control: 'Контроль',
  defect: 'Замечание',
  answered: 'Успешный контакт',
  no_answer: 'Нет ответа',
  wrong_number: 'Неверный номер',
}
export const label = (v: string | null) => (v ? (labels[v] ?? v) : '—')
export const photos = import.meta.glob<string>('../assets/full/catalog-*.webp', {
  eager: true,
  import: 'default',
})
const examples = import.meta.glob<string>('../assets/full/{gle,g-class,s-class}-[012].webp', {
  eager: true,
  import: 'default',
})
export function VehicleCover({
  model,
  id,
  view = 0,
}: {
  model?: string | null
  id: string | null
  view?: number
}) {
  const slug = /\bGLE\b/i.test(model ?? '')
    ? 'gle'
    : /G[- ]?(class|класс)/i.test(model ?? '')
      ? 'g-class'
      : /S[- ]?(class|класс)/i.test(model ?? '')
        ? 's-class'
        : null
  return slug ? (
    <img alt="Пример модели" src={examples['../assets/full/' + slug + '-' + view + '.webp']} />
  ) : (
    <Cover id={id} />
  )
}
export function Cover({ id }: { id: string | null }) {
  const idx = Object.keys(services).indexOf('/services/' + id)
  return idx < 0 ? null : <img alt="" src={photos['../assets/full/catalog-' + idx + '.webp']} />
}
export const time = (value?: string | null) =>
  value ? new Date(value).toLocaleTimeString('ru', { hour: '2-digit', minute: '2-digit' }) : '—'
export const stamp = (value: string) =>
  new Date(value).toLocaleString('ru', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })
export const date = (offset = 0) => {
  const d = new Date()
  d.setDate(d.getDate() + offset)
  return d.toLocaleDateString('sv-SE')
}
export const str = (data: FormData, name: string) => String(data.get(name) ?? '').trim()
export const instant = (data: FormData, name: string) =>
  data.get(name) ? new Date(str(data, name)).toISOString() : undefined
export const LiveRevision = createContext(0)
export function useLoad<T>(load: () => Promise<T>, key = '') {
  const live = useContext(LiveRevision)
  const [state, set] = useState<{ key: string; value?: T; error?: string }>({ key })
  const [revision, update] = useState(0)
  useEffect(() => {
    let active = true
    set((previous) => (previous.key === key && previous.value ? previous : { key }))
    // React development mode mounts effects twice. Avoid duplicate audit entries.
    Promise.resolve()
      .then(() => (active ? load() : undefined))
      .then(
        (value) => {
          if (active) set({ key, value })
        },
        (e) => {
          if (active) set({ key, error: e.message })
        },
      )
    return () => {
      active = false
    }
  }, [key, revision, live])
  const value = state.key === key ? state.value : undefined
  const refresh = () => {
    set({ key })
    update((r) => r + 1)
  }
  const status = state.error ? (
    <p role="alert">
      {state.error}{' '}
      <button type="button" onClick={refresh}>
        Повторить
      </button>
    </p>
  ) : !value ? (
    <p role="status">Загрузка…</p>
  ) : null
  return { value, status, refresh }
}
export function Title({
  children,
  path,
  actions,
}: {
  children: ReactNode
  path?: ReactNode
  actions?: ReactNode
}) {
  return (
    <div className="crm-title">
      <div>
        {path && <small>{path}</small>}
        <h1>{children}</h1>
      </div>
      {actions && <div className="crm-actions">{actions}</div>}
    </div>
  )
}
export function Back({ to, children }: { to: string; children: ReactNode }) {
  return (
    <Link className="crm-btn secondary" to={to}>
      {children}
    </Link>
  )
}
export function Field({ title, ...props }: ComponentProps<'input'> & { title: string }) {
  return (
    <label>
      {title}
      <input {...props} />
    </label>
  )
}
export function Check({
  name,
  children,
  optional = false,
  checked = false,
}: {
  name: string
  children: ReactNode
  optional?: boolean
  checked?: boolean
}) {
  return (
    <label className="crm-check">
      <input name={name} type="checkbox" required={!optional} defaultChecked={checked} />
      {children}
    </label>
  )
}
export function Form({
  children,
  submit,
  action,
  cancel,
}: {
  children?: ReactNode
  submit: (data: FormData) => Promise<unknown>
  action: string
  cancel?: string
}) {
  const [busy, wait] = useState(false),
    [error, fail] = useState('')
  return (
    <form
      className="crm-form"
      onChangeCapture={(e) => {
        e.currentTarget.dataset.dirty = 'true'
      }}
      aria-busy={busy}
      onSubmit={async (e) => {
        e.preventDefault()
        if (busy) return
        const form = e.currentTarget
        const data = new FormData(form)
        wait(true)
        fail('')
        try {
          await submit(data)
          delete form.dataset.dirty
        } catch (err) {
          fail((err as Error).message)
        } finally {
          wait(false)
        }
      }}
    >
      {children}
      {error && <p role="alert">{error}</p>}
      <div className="crm-actions">
        {cancel && <Back to={cancel}>Отмена</Back>}
        <button disabled={busy} className="crm-btn">
          {busy ? 'Подождите…' : action}
        </button>
      </div>
    </form>
  )
}
