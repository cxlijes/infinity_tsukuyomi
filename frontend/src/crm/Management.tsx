import { useState } from 'react'
import { Audit } from './Lists'
import { DirectorQueue, Reason, ReviewQuotes } from './DirectorQueue'
import { api, catalog, type Profile, type Detail } from './api'
import { Check, Form, Title, Field, useLoad, str, date, stamp, label, instant, roles, Cover } from './shared'
export function Management({ part, user }: { part: string; user: Profile }) {
  if (part === 'team') return <Team user={user} />
  if (part === 'services') return <Services />
  if (part === 'reports') return <Reports />
  return <Review privacy={part === 'privacy'} queue={part === 'queue'} />
}
function Reports() {
  const [from, start] = useState(date(-6)),
    [until, end] = useState(date(1))
  const [actual, toggle] = useState(false)
  const { value, status } = useLoad(
    () => api('GET /reports', undefined, { query: { from, until } }),
    from + until,
  )
  return (
    <>
      <Title
        actions={
          <>
            <Field title="С" value={from} type="date" onChange={(e) => start(e.target.value)} />
            <Field title="До, не включая" value={until} type="date" onChange={(e) => end(e.target.value)} />
          </>
        }
      >
        Загрузка студии
      </Title>
      {status}
      {value && (
        <div className="crm-columns detail">
          <div>
            <h2>Занятое время</h2>
            <label className="crm-check">
              <input type="checkbox" checked={actual} onChange={() => toggle(!actual)} />
              Фактическая загрузка
            </label>
            {value.usage.map((u, i) => {
              const ratio = actual ? u.actualShare : u.plannedShare
              return (
                <div key={i} className="crm-list">
                  <span>{u.resource}</span>
                  <progress max={1} value={ratio ?? 0} />
                  <strong>{ratio == null ? '—' : Math.round(ratio * 100) + '%'}</strong>
                </div>
              )
            })}
            {!value.usage.length && <p>Нет смен за период</p>}
          </div>
          <div>
            <h2>Новые обращения</h2>
            <h1>{value.requests}</h1>
            {value.sources.map((s) => (
              <div key={s.source} className="crm-list">
                {label(s.source)}
                <strong>{s.requests}</strong>
              </div>
            ))}
            <small>Без ответа</small>
            {value.unanswered}
            <small>Просрочено</small>
            {value.overdue}
            <small>Первый ответ в срок</small>
            {value.onTime.count} из {value.onTime.total}
            <small>Подтвердили визит</small>
            {value.bookings.count} из {value.bookings.total}
            <small>Получили автомобиль</small>
            {value.works.count} из {value.works.total}
            <small>Неявки</small>
            {value.noShows.count} из {value.noShows.total}
            <small>Завершённые визиты</small>
            {value.completedVisits}
            <p>
              <a className="crm-btn secondary" href="/crm/calendar">
                Изменить график
              </a>
            </p>
          </div>
        </div>
      )}
    </>
  )
}

function Team({ user }: { user: Profile }) {
  const { value, status, refresh } = useLoad(() => api('GET /employees', undefined))
  const [selected, select] = useState<Profile>()
  return (
    <>
      <Title
        actions={
          <button className="crm-btn" onClick={() => select(undefined)}>
            Новый сотрудник
          </button>
        }
      >
        Сотрудники
      </Title>
      {status}
      {value && (
        <div className="crm-columns">
          <div>
            {value.map((p) => (
              <button key={p.id} className="crm-list" disabled={p.id === user.id} onClick={() => select(p)}>
                {p.userName}
                <span>{roles[p.role]}</span>
                <span>{p.enabled ? p.groupCode : 'Отключён'}</span>
              </button>
            ))}
          </div>
          <Form
            key={selected?.id}
            action={selected ? 'Сохранить права' : 'Создать сотрудника'}
            submit={async (d) => {
              const role = str(d, 'role'),
                groupCode = str(d, 'group')
              if (selected)
                await api(
                  'PUT /employees/{id}/access',
                  { role, groupCode, enabled: d.has('enabled') },
                  { params: { id: selected.id } },
                )
              else
                await api('POST /employees', {
                  role,
                  groupCode,
                  userName: str(d, 'userName'),
                  password: String(d.get('password')),
                })
              select(undefined)
              refresh()
            }}
          >
            <h2>{selected?.userName ?? 'Новый сотрудник'}</h2>
            {selected ? (
              <Check name="enabled" optional checked={selected.enabled}>
                Доступ включён
              </Check>
            ) : (
              <>
                <Field title="Логин" name="userName" autoComplete="off" required />
                <Field
                  title="Пароль"
                  type="password"
                  autoComplete="new-password"
                  minLength={12}
                  name="password"
                  required
                />
              </>
            )}
            <label>
              Роль
              <select name="role" defaultValue={selected?.role ?? 'Manager'}>
                {Object.entries(roles).map(([v, t]) => (
                  <option key={v} value={v}>
                    {t}
                  </option>
                ))}
              </select>
            </label>
            <Field title="Группа" name="group" defaultValue={selected?.groupCode ?? 'main'} required />
          </Form>
        </div>
      )}
    </>
  )
}
function Services() {
  const { value, status, refresh } = useLoad(async () => ({
    catalog: await catalog(),
    policies: await api('GET /policies', undefined),
  }))
  return (
    <>
      <Title>Услуги студии</Title>
      {status}
      {value?.catalog.services.map((s) => {
        const prior = value.policies.services.filter((p) => p.serviceId === s.id).at(-1)
        const params = { serviceId: s.id }
        return (
          <details key={s.id}>
            <summary>
              <span className="crm-service">
                <Cover id={s.id} />
                {s.name}　 /　 {s.available ? 'Доступна' : 'Отключена'}
              </span>
            </summary>
            <div className="crm-columns">
              <Form
                action={s.available ? 'Отключить услугу' : 'Включить услугу'}
                submit={async (d) => {
                  await api(
                    'PUT /services/{serviceId}/availability',
                    { revision: value.catalog.revision, available: !s.available, reason: str(d, 'reason') },
                    { params },
                  )
                  refresh()
                }}
              >
                <label>
                  Причина
                  <select name="reason">
                    <option value="capacity">Загрузка</option>
                    <option value="materials">Материалы</option>
                    <option value="correction">Исправление</option>
                    <option value="catalog">Каталог</option>
                  </select>
                </label>
                <Check name="ok">Подтверждаю изменение доступности</Check>
              </Form>
              <Form
                action="Опубликовать условия"
                submit={async (d) => {
                  await api(
                    'PUT /services/{serviceId}/policy',
                    {
                      revision: prior?.revision ?? 0,
                      mode: str(d, 'mode'),
                      excludedModels: str(d, 'models')
                        .split(',')
                        .map((s) => s.trim())
                        .filter(Boolean),
                      effectiveAt: instant(d, 'date'),
                      preview: false,
                    },
                    { params },
                  )
                  refresh()
                }}
              >
                <label>
                  Режим
                  <select name="mode" defaultValue={prior?.mode}>
                    <option value="bookable">Запись</option>
                    <option value="estimate">Оценка</option>
                    <option value="hidden">Скрыта</option>
                  </select>
                </label>
                <Field
                  title="Исключённые модели через запятую"
                  name="models"
                  defaultValue={prior?.excludedModels?.join(', ')}
                />
                <Field title="Начало действия" type="datetime-local" name="date" required />
              </Form>
            </div>
          </details>
        )
      })}
    </>
  )
}

export function Schedule({
  refresh,
  shifts,
}: {
  refresh: () => void
  shifts: { id: string; bay: string; startsAt: string }[]
}) {
  const [work, selectWork] = useState(false)
  const [count, resize] = useState(0)
  const { value, status } = useLoad(() => api('GET /employees', undefined))
  const timeFields = (
    <>
      <Field name="start" type="datetime-local" title="Начало" required />
      <Field name="end" type="datetime-local" title="Окончание" required />
    </>
  )
  return (
    <>
      {status}
      <Hours refresh={refresh} />
      <div className="crm-columns">
        <Form
          action="Опубликовать смену"
          submit={async (d) => {
            const stages =
              work && count
                ? Array.from({ length: count }, (_, i) => ({
                    kind: str(d, 'kind' + i),
                    minutes: Number(d.get('minutes' + i)),
                    bay: str(d, 'bay' + i) || str(d, 'bay'),
                    equipment: str(d, 'equipment' + i) || (i === 0 ? str(d, 'equipment') : null) || null,
                  }))
                : undefined
            if (stages && stages.reduce((sum, s) => sum + s.minutes, 0) !== Number(d.get('duration')))
              throw Error('Сумма длительностей этапов должна совпадать с длительностью работы.')
            await api('POST /calendar/shifts', {
              stages,
              storageApproved: d.has('storage'),
              resumeShiftId: str(d, 'resume') || null,
              replacesShiftId: str(d, 'replace') || null,
              masterId: str(d, 'master'),
              purpose: str(d, 'purpose'),
              bay: str(d, 'bay'),
              equipment: str(d, 'equipment') || null,
              startsAt: instant(d, 'start'),
              endsAt: instant(d, 'end'),
              durationMinutes: Number(d.get('duration')),
              stepMinutes: Number(d.get('step')),
              setupMinutes: Number(d.get('setup')),
              cleanupMinutes: Number(d.get('cleanup')),
            })
            refresh()
          }}
        >
          <h2>Настройка смены</h2>
          <label>
            Мастер
            <select required name="master">
              {value
                ?.filter((p) => p.role === 'Master' && p.enabled)
                .map((m) => (
                  <option value={m.id} key={m.id}>
                    {m.userName}
                  </option>
                ))}
            </select>
          </label>
          <label>
            Тип
            <select name="purpose" onChange={(e) => selectWork(e.target.value === 'work')}>
              <option value="inspection">Осмотр</option>
              <option value="work">Работа</option>
            </select>
          </label>
          {shifts.length > 0 && (
            <label>
              Смена
              <select name="replace">
                <option value="">Создать новую</option>
                {shifts.map((s) => (
                  <option key={s.id} value={s.id}>
                    Заменить　{s.bay}　{stamp(s.startsAt)}
                  </option>
                ))}
              </select>
            </label>
          )}
          <Field title="Пост" name="bay" required />
          <Field title="Оборудование" name="equipment" />
          {timeFields}
          <div className="crm-pairs">
            {['Длительность', 'Шаг', 'Подготовка', 'Уборка'].map((s, i) => (
              <Field
                key={s}
                title={s + ', мин'}
                type="number"
                name={['duration', 'step', 'setup', 'cleanup'][i]}
                min={i < 2 ? 1 : 0}
                defaultValue={i < 2 ? 30 : 0}
                required
              />
            ))}
          </div>
          {work && (
            <>
              <h2>Этапы рабочей смены</h2>
              {Array.from({ length: count }, (_, i) => (
                <div className="crm-pairs" key={i}>
                  <label>
                    Этап {i + 1}
                    <select name={'kind' + i}>
                      <option value="work">Работа</option>
                      {i > 0 && (
                        <>
                          <option value="move">Перемещение</option>
                          <option value="storage">Хранение</option>
                          <option value="dry">Сушка</option>
                        </>
                      )}
                    </select>
                  </label>
                  <Field title="Длительность, мин" name={'minutes' + i} type="number" min={1} required />
                  {i > 0 && (
                    <>
                      <Field title="Пост" name={'bay' + i} placeholder="Основной" />
                      <Field title="Оборудование" name={'equipment' + i} />
                    </>
                  )}
                </div>
              ))}
              <div className="crm-actions">
                {count < 32 && (
                  <button type="button" onClick={() => resize(count + 1)}>
                    + Добавить этап
                  </button>
                )}
                {count > 0 && (
                  <button type="button" onClick={() => resize(count - 1)}>
                    Удалить последний
                  </button>
                )}
              </div>
              {count > 0 && (
                <>
                  <Check name="storage" optional>
                    Хранение автомобиля согласовано
                  </Check>
                  <label>
                    Продолжение после хранения
                    <select name="resume">
                      <option value="">Без хранения</option>
                      {shifts.map((s) => (
                        <option key={s.id} value={s.id}>
                          {s.bay}　{stamp(s.startsAt)}
                        </option>
                      ))}
                    </select>
                  </label>
                </>
              )}
            </>
          )}
        </Form>
        <Form
          action="Заблокировать ресурс"
          submit={async (d) => {
            await api('POST /calendar/blocks', {
              kind: str(d, 'kind'),
              resource: str(d, 'resource'),
              startsAt: instant(d, 'start'),
              endsAt: instant(d, 'end'),
              reason: str(d, 'reason'),
            })
            refresh()
          }}
        >
          <h2>Блокировка ресурса</h2>
          <label>
            Тип
            <select name="kind">
              <option value="bay">Пост</option>
              <option value="equipment">Оборудование</option>
            </select>
          </label>
          <Field title="Код ресурса" name="resource" required />
          {timeFields}
          <label>
            Причина
            <select name="reason">
              <option value="maintenance">Обслуживание</option>
              <option value="break">Перерыв</option>
              <option value="failure">Поломка</option>
            </select>
          </label>
        </Form>
      </div>
    </>
  )
}

function Hours({ refresh }: { refresh: () => void }) {
  const [day, pick] = useState(date())
  const { value, status } = useLoad(() => api('GET /policies', undefined))
  const [preview, set] = useState('')
  const prior = value?.days.filter((p) => p.date === day).at(-1)
  function asTime(m: number) {
    return String(Math.floor(m / 60)).padStart(2, '0') + ':' + String(m % 60).padStart(2, '0')
  }
  const hours = prior?.intervals.map(asTime).join(' ') ?? '09:00 18:00'
  return (
    <details>
      <summary>Рабочие часы</summary>
      {status}
      {value && (
        <Form
          key={day}
          action="Сохранить часы"
          submit={async (d) => {
            const intervals = str(d, 'hours')
              .split(/\s+/)
              .filter(Boolean)
              .map((t) => {
                if (!/^([01]\d|2[0-3]):[0-5]\d$|^24:00$/.test(t))
                  throw Error('Укажите часы и минуты в формате 09:00.')
                return +t.slice(0, 2) * 60 + +t.slice(3)
              })
            if (!d.has('closed') && (!intervals.length || intervals.length % 2))
              throw Error('Укажите начало и конец каждого интервала.')
            const input = { revision: prior?.revision ?? 0, intervals: d.has('closed') ? [] : intervals }
            const result = (await api(
              'PUT /calendar/days/{date}',
              { ...input, preview: true },
              { params: { date: day } },
            )) as { conflicts: { id: number }[] }
            if (result.conflicts.length) {
              set('Конфликт с заявками ' + result.conflicts.map((c) => c.id).join(', '))
              return
            }
            await api('PUT /calendar/days/{date}', { ...input, preview: false }, { params: { date: day } })
            refresh()
          }}
        >
          <Field
            title="Дата"
            type="date"
            min={date()}
            value={day}
            onChange={(e) => {
              pick(e.target.value)
              set('')
            }}
            required
          />
          <Field title="Начало и конец каждого интервала через пробел" name="hours" defaultValue={hours} />
          <Check name="closed" optional checked={hours === ''}>
            Выходной
          </Check>
          {preview && <p role="alert">{preview}</p>}
        </Form>
      )}
    </details>
  )
}
function Review({ privacy, queue }: { privacy: boolean; queue: boolean }) {
  const [reason, basis] = useState('')
  const [quotes, view] = useState(false)
  const [selected, select] = useState<number>()
  const [record, show] = useState<Detail>()
  const [message, set] = useState('')
  const employees = useLoad(() => api('GET /employees', undefined))
  const id = record?.requestId,
    version = record?.version
  return (
    <>
      <Title>{privacy ? 'Данные клиента' : queue ? 'Очередь студии' : 'Журнал действий'}</Title>
      {!privacy &&
        !selected &&
        !record &&
        (queue ? (
          <DirectorQueue employees={employees.value ?? []} open={select} />
        ) : (
          <Audit select={select} />
        ))}
      {(!queue || !!selected || !!record) && (
        <div className="crm-columns">
          <div>
            <Form
              key={selected}
              action="Открыть заявку"
              submit={async (d) => {
                show(undefined)
                set('')
                const reason = str(d, 'reason')
                basis(reason)
                view(false)
                show(
                  await api(
                    'POST /requests/{id}/review',
                    { reason },
                    { params: { id: Number(d.get('id')) } },
                  ),
                )
              }}
            >
              {!privacy && !!(selected || record) && (
                <button
                  type="button"
                  onClick={() => {
                    show(undefined)
                    select(undefined)
                  }}
                >
                  {queue ? '← Вернуться к очереди' : '← Вернуться в журнал'}
                </button>
              )}
              <Field title="Номер заявки" defaultValue={selected} name="id" type="number" min={1} required />
              <Reason />
            </Form>
            {message && <p role="status">{message}</p>}
            {record && id && version && (
              <Form
                action="Подтвердить"
                submit={async (d) => {
                  const action = str(d, 'action'),
                    options = { params: { id } }
                  if (action === 'transfer')
                    await api(
                      'POST /requests/{id}/transfer',
                      { version, managerId: str(d, 'manager'), reason: 'replacement' },
                      options,
                    )
                  else if (action === 'restore')
                    await api(
                      'POST /requests/{id}/restore',
                      {
                        version,
                        identityConfirmed: d.has('identity'),
                        consentConfirmed: d.has('consent'),
                        reason: 'wrong_duplicate',
                      },
                      options,
                    )
                  else if (action === 'no_contact' || action === 'duplicate')
                    await api(
                      'POST /requests/{id}/close',
                      {
                        version,
                        outcome: action,
                        confirmed: d.has('confirm'),
                        duplicateOfId: Number(d.get('duplicate')) || null,
                      },
                      options,
                    )
                  else
                    await api(
                      'POST /requests/{id}/privacy',
                      { version, reason: action, confirmed: d.has('confirm') },
                      options,
                    )
                  show(undefined)
                  set('Изменения сохранены')
                }}
              >
                <label>
                  Действие
                  <select name="action" required>
                    <option value="">Выберите действие</option>
                    {privacy ? (
                      <>
                        <option value="withdrawn">Зарегистрировать отзыв согласия</option>
                        <option value="mark_test">Пометить тестовой</option>
                        <option value="unmark_test">Убрать отметку</option>
                      </>
                    ) : (
                      <>
                        <option value="transfer">Передать заявку</option>
                        <option value="no_contact">Закрыть без связи</option>
                        <option value="duplicate">Закрыть дубль</option>
                        <option value="restore">Восстановить ошибочный дубль</option>
                      </>
                    )}
                  </select>
                </label>
                {!privacy && (
                  <>
                    {employees.status}
                    <label>
                      При передаче
                      <select name="manager">
                        <option value="">Новый ответственный</option>
                        {employees.value
                          ?.filter(
                            (p) => p.enabled && p.role === 'Manager' && p.groupCode === record.groupCode,
                          )
                          .map((p) => (
                            <option key={p.id} value={p.id}>
                              {p.userName}
                            </option>
                          ))}
                      </select>
                    </label>
                    <Field title="Основная заявка для дубля" name="duplicate" type="number" />
                    <Check name="identity" optional>
                      Личность проверена
                    </Check>
                    <Check name="consent" optional>
                      Согласие подтверждено
                    </Check>
                  </>
                )}
                <Check name="confirm">Подтверждаю выбранное действие</Check>
              </Form>
            )}
          </div>
          <div>
            {record && (
              <>
                <h2 data-review-open>
                  Заявка № {id}　 /　 {label(record.status)}
                </h2>
                {record.vehicleText}
                <p>{record.comment}</p>
                {!privacy && (
                  <>
                    <button
                      className="crm-btn secondary"
                      aria-expanded={quotes}
                      onClick={() => view(!quotes)}
                    >
                      {quotes ? 'Скрыть сметы' : 'Просмотреть сметы'}
                    </button>
                    {quotes && <ReviewQuotes id={record.requestId} reason={reason} />}
                  </>
                )}
                {record.history.map((e) => (
                  <div className="crm-list" key={e.id}>
                    {stamp(e.occurredAt)}
                    <span>
                      {label(e.kind)}
                      <small>{e.note}</small>
                    </span>
                  </div>
                ))}
              </>
            )}
          </div>
        </div>
      )}
    </>
  )
}
