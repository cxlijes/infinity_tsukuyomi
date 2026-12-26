import { useState, useEffect } from 'react'
import { Link, useSearchParams } from 'react-router'
import { api, type Profile, type Plan } from './api'
import { Check, Form, Title, Field, useLoad, str, date, time, stamp, label, instant, service } from './shared'
import { dayName, shiftDay } from './Week'
import { VehicleCover } from './shared'
import { Schedule } from './Management'
import { Deliveries } from './Deliveries'

export function Calendar({ user, part }: { user: Profile; part: string }) {
  const [day, change] = useState(date())
  const master = user.role === 'Master',
    director = user.role === 'Director'
  const { value, status, refresh } = useLoad(
    () => api('GET /calendar', undefined, { query: { date: day } }),
    day,
  )
  const rows = value?.entries.filter(({ plan }) => part !== 'work' || plan.purpose === 'work')
  return (
    <>
      <Title
        path={value?.zone}
        actions={<input aria-label="Дата" type="date" value={day} onChange={(e) => change(e.target.value)} />}
      >
        {director
          ? 'Смены и ресурсы'
          : !master
            ? 'Календарь'
            : part === 'photos'
              ? 'Фотографии'
              : part === 'work'
                ? 'Рабочие визиты'
                : 'Мои визиты'}
      </Title>
      {status}
      {value && (
        <>
          {!rows?.length && <p>На эту дату визитов нет</p>}
          {rows?.map(({ plan: p, serviceId, model }) => {
            const canOpen = master ? ['confirmed', 'arrived', 'completed'].includes(p.status) : !director
            const line = (
              <>
                <strong>
                  {time(p.startsAt)} – {time(p.endsAt)}
                </strong>
                <span>
                  № {p.requestId}　{label(p.purpose)}
                  {master && (
                    <small>{[model, serviceId && service(serviceId)].filter(Boolean).join(' · ')}</small>
                  )}
                  <small>{p.bay}</small>
                </span>
                <span>
                  {label(p.status)} {canOpen ? '　 →' : ''}
                </span>
              </>
            )
            return canOpen ? (
              <Link
                className="crm-list"
                key={p.planId}
                to={
                  master
                    ? '/crm/visit/' + p.requestId + '/' + p.visitId + (part === 'photos' ? '?photos=1' : '')
                    : '/crm/requests/' + p.requestId + '/booking'
                }
              >
                {line}
              </Link>
            ) : (
              <details key={p.planId}>
                <summary>
                  <span className="crm-list">{line}</span>
                </summary>
                <PhotoReview planId={p.planId} />
              </details>
            )
          })}
          {director && (
            <>
              <h2>Смены</h2>
              {value.shifts.map((s) => (
                <div key={s.id} className="crm-list">
                  {s.bay}
                  <span>
                    {time(s.startsAt)} – {time(s.endsAt)}
                  </span>
                </div>
              ))}
              <Schedule refresh={refresh} shifts={value.shifts} />
            </>
          )}
        </>
      )}
    </>
  )
}

export function Booking({ id, route }: { id: number; route: string }) {
  const [search] = useSearchParams()
  const [day, setDay] = useState(date()),
    [start, pick] = useState(date())
  const [slotKey, choose] = useState('')
  const [mode, show] = useState('')
  const params = { id }
  const { value, status, refresh } = useLoad(() => api('GET /requests/{id}/booking', undefined, { params }))
  const detail = useLoad(() => api('GET /requests/{id}', undefined, { params }))
  const contact = useLoad(() => api('GET /requests/{id}/contact', undefined, { params }))
  const hold = value?.plans.find((p) => p.status === 'held')
  const visit = value?.plans.find((p) => p.status === 'confirmed' || p.status === 'arrived')
  const quoteNumber = hold?.quoteNumber ?? visit?.quoteNumber ?? (Number(search.get('quote')) || undefined)
  const selecting = !!value && !hold && (!visit || mode === 'move')
  const slots = useLoad(
    async () =>
      selecting
        ? api('GET /requests/{id}/slots', undefined, {
            params,
            query: quoteNumber
              ? { date: day, purpose: 'work', quoteNumber: String(quoteNumber) }
              : { date: day },
          })
        : null,
    day + ':' + value?.version + ':' + quoteNumber + ':' + selecting,
  )
  if (!value) return status
  const version = value.version
  const selected = slots.value?.slots.find((s) => s.shiftId + s.startsAt === slotKey)
  const model = detail.value?.vehicleText
  const title = (quoteNumber ? 'Работа' : 'Осмотр') + ' ' + (model ?? '')
  const phone = contact.value?.phone ?? contact.status ?? '—'
  const cover = (view: number) => (
    <div className="crm-wide">
      <VehicleCover model={model} id={detail.value?.serviceId ?? null} view={view} />
    </div>
  )
  function reload() {
    choose('')
    show('')
    refresh()
  }
  return (
    <>
      <Title
        path={<Link to={route}>Заявка　 /　 № {id}</Link>}
        actions={
          selecting && (
            <input
              aria-label="Дата"
              type="date"
              value={day}
              min={date()}
              onChange={(e) => {
                if (e.target.value) {
                  setDay(e.target.value)
                  pick(e.target.value)
                  choose('')
                }
              }}
            />
          )
        }
      >
        {hold ? 'Подтверждение записи' : selecting ? 'Подобрать время' : title}
      </Title>
      {hold ? (
        <div className="crm-columns detail">
          <div>
            {cover(1)}
            <h2>
              {stamp(hold.startsAt)} – {time(hold.endsAt)}　 /　 {hold.bay}
            </h2>
          </div>
          <div>
            <h2>{title}</h2>
            {phone}
            <Countdown expires={hold.expiresAt} refresh={reload} />
            <Form
              action="Подтвердить запись"
              submit={async (d) => {
                await api(
                  'POST /requests/{id}/visits',
                  {
                    version,
                    holdId: hold.planId,
                    phone: contact.value?.phone,
                    clientConfirmed: d.has('confirmed'),
                    visitId: visit?.visitId,
                    visitVersion: visit?.visitVersion,
                    quoteNumber: hold.quoteNumber,
                    resourcesChecked: d.has('resources'),
                  },
                  { params },
                )
                reload()
              }}
            >
              {hold.quoteNumber && <Check name="resources">Пост, мастер и материалы проверены</Check>}
              <Check name="confirmed">Клиент подтвердил время и условия по телефону</Check>
            </Form>
            <Form
              action="Освободить время"
              submit={async () => {
                await api('POST /requests/{id}/holds/release', { version, holdId: hold.planId }, { params })
                reload()
              }}
            />
          </div>
        </div>
      ) : visit && !selecting ? (
        <div className="crm-columns">
          <div>
            {cover(1)}
            <h2>
              {stamp(visit.startsAt)} – {time(visit.endsAt)}
            </h2>
            <small>Пост</small>
            {visit.bay}
            <small>Клиент</small>
            {phone}
          </div>
          <div>
            <h2>План визита</h2>
            {visit.atRisk && (
              <p className="urgent">
                {visit.reviewReason ? label(visit.reviewReason) : 'Необходимо проверить возможность приёмки'}
              </p>
            )}
            <small>Условия</small>
            {label(visit.purpose)}　 /　 {label(visit.status)}
            {visit.status === 'confirmed' && (
              <button className="crm-list" onClick={() => show('move')}>
                Изменить время<span aria-hidden="true">→</span>
              </button>
            )}
            {(visit.status === 'confirmed' || (visit.quoteNumber && !visit.stopRequestedAt)) && (
              <details>
                <summary>{visit.status === 'confirmed' ? 'Отменить визит' : 'Остановить работы'}　 →</summary>
                <VisitActions visit={visit} version={version} refresh={reload} />
              </details>
            )}
            <div className="crm-actions">
              <Link className="crm-btn secondary" to="/crm/tasks">
                К задачам
              </Link>
              <Link className="crm-btn" to="/crm/calendar">
                Открыть календарь
              </Link>
            </div>
          </div>
        </div>
      ) : (
        <div className="crm-columns picker">
          <div>
            <div className="crm-dates">
              {Array.from({ length: 7 }, (_, i) => shiftDay(start, i)).map((d) => (
                <button
                  key={d}
                  aria-pressed={d === day}
                  onClick={() => {
                    setDay(d)
                    choose('')
                  }}
                >
                  {dayName(d, { weekday: 'short' })}
                  <strong>{Number(d.slice(8))}</strong>
                </button>
              ))}
            </div>
            <h2>Свободное время</h2>
            {slots.status}
            {slots.value && !slots.value.slots.length && <p>Свободного времени нет</p>}
            <div className="crm-times">
              {slots.value?.slots.map((s) => (
                <button
                  key={s.shiftId + s.startsAt}
                  aria-pressed={s === selected}
                  onClick={() => choose(s.shiftId + s.startsAt)}
                >
                  {time(s.startsAt)}
                  <small>{s.bay}</small>
                </button>
              ))}
            </div>
            <small>{detail.value?.comment}</small>
            {visit && (
              <button className="crm-btn secondary" onClick={() => show('')}>
                К визиту
              </button>
            )}
          </div>
          <div>
            <h2>{title}</h2>
            {cover(2)}
            {selected ? (
              <Form
                action="Удержать время"
                submit={async (d) => {
                  await api(
                    'POST /requests/{id}/holds',
                    {
                      version: slots.value!.version,
                      shiftId: selected.shiftId,
                      startsAt: selected.startsAt,
                      visitId: slots.value!.visitId,
                      visitVersion: slots.value!.visitVersion,
                      quoteNumber,
                      resourcesChecked: d.has('resources'),
                    },
                    { params },
                  )
                  reload()
                }}
              >
                <div>
                  <small>Выбрано</small>
                  {stamp(selected.startsAt)} – {time(selected.endsAt)}
                  <small>Ресурсы</small>
                  {selected.bay}
                </div>
                {quoteNumber && <Check name="resources">Ресурсы проверены</Check>}
              </Form>
            ) : (
              <p>Выберите свободное время</p>
            )}
          </div>
        </div>
      )}
    </>
  )
}
function Countdown({ expires, refresh }: { expires: string | null; refresh: () => void }) {
  const [now, tick] = useState(Date.now())
  useEffect(() => {
    const timer = setInterval(() => tick(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const seconds = Math.max(0, Math.ceil((Date.parse(expires ?? '') - now) / 1000))
  return seconds ? (
    <h2 className="urgent">
      Осталось　{Math.floor(seconds / 60)}:{String(seconds % 60).padStart(2, '0')}
    </h2>
  ) : (
    <button onClick={refresh}>Время истекло. Обновить</button>
  )
}
function VisitActions({ visit, version, refresh }: { visit: Plan; version: number; refresh: () => void }) {
  const { visitId, visitVersion, requestId: id } = visit
  const common = { version, visitId, visitVersion },
    opts = { params: { id } }
  return (
    <>
      <h2>
        {stamp(visit.startsAt)}　 /　 {visit.bay}
      </h2>
      {visit.status === 'confirmed' ? (
        <Form
          action="Отменить визит"
          submit={async (d) => {
            await api(
              'POST /requests/{id}/visits/cancel',
              { ...common, reason: str(d, 'reason'), confirmed: d.has('confirm') },
              opts,
            )
            refresh()
          }}
        >
          <label>
            Причина отмены
            <select name="reason">
              <option value="client_request">Просьба клиента</option>
              <option value="studio">Решение студии</option>
              <option value="resource_failure">Неисправность</option>
            </select>
          </label>
          <Check name="confirm">Подтверждаю отмену</Check>
        </Form>
      ) : visit.quoteNumber && !visit.stopRequestedAt ? (
        <Form
          action="Остановить работы"
          submit={async (d) => {
            await api(
              'POST /requests/{id}/visits/stop',
              {
                ...common,
                reason: str(d, 'reason'),
                clientAgreed: d.has('agreed'),
                consequencesSettled: d.has('settled'),
              },
              opts,
            )
            refresh()
          }}
        >
          <Field title="Причина" name="reason" required />
          <Check name="agreed">Клиент согласен</Check>
          <Check name="settled">Последствия урегулированы</Check>
        </Form>
      ) : (
        label(visit.status)
      )}
    </>
  )
}

function ContactTasks() {
  const [offset, page] = useState(0)
  const [filter, select] = useState('open')
  const query = { offset: String(offset), status: filter }
  const { value, status } = useLoad(
    () => api('GET /tasks/contacts', undefined, { query }),
    JSON.stringify(query),
  )
  return (
    <>
      <h2>Связаться с клиентом</h2>
      <div className="crm-tabs">
        {Object.entries({ open: 'Открытые', overdue: 'Просроченные', completed: 'Завершённые' }).map(
          ([key, title]) => (
            <button
              key={key}
              aria-pressed={key === filter}
              onClick={() => {
                select(key)
                page(0)
              }}
            >
              {title}
              {value && ' ' + value.counts[key]}
            </button>
          ),
        )}
      </div>
      {status}
      {value?.items.map((t) => (
        <Link
          className="crm-list"
          key={t.id}
          to={
            '/crm/requests/' + t.requestId + (t.finishedAt ? '' : t.contactAvailable ? '/call' : '/customer')
          }
        >
          <strong className={t.overdue ? 'urgent' : ''}>
            {stamp(t.finishedAt ?? t.dueAt)}
            {t.nextAttemptAt && <small>Повторить {stamp(t.nextAttemptAt)}</small>}
          </strong>
          <span>
            № {t.requestId}
            <small>{label(t.kind)}</small>
          </span>
          <span>
            {t.finishedAt ? 'Открыть' : t.contactAvailable ? label(t.replyVia) : 'Проверить контакт'}　→
          </span>
        </Link>
      ))}
      {value && !value.items.length && 'Задач нет'}
      <div className="crm-actions">
        {offset > 0 && <button onClick={() => page(offset - 30)}>Назад</button>}
        {value?.hasMore && <button onClick={() => page(offset + 30)}>Далее</button>}
      </div>
    </>
  )
}
export function Tasks() {
  const { value, status, refresh } = useLoad(() => api('GET /calendar/tasks', undefined))
  return (
    <>
      <Title path="Календарь">Задачи на сегодня</Title>
      {status}
      {value && (
        <div className="crm-columns">
          <div>
            <ContactTasks />
            <h2>Напоминания</h2>
            {!value.calls.length && !value.arrange.length && 'Нет напоминаний'}
            {[...value.calls, ...value.arrange].map((t) => {
              const plan = value.arrange.includes(t)
              return (
                <Form
                  key={t.planId + t.hoursBefore}
                  action={plan ? 'Согласовать время' : 'Сохранить звонок'}
                  submit={async (d) => {
                    const payload = { version: t.version, planId: t.planId, hoursBefore: t.hoursBefore },
                      options = { params: { id: t.requestId } }
                    if (plan)
                      await api(
                        'POST /requests/{id}/visits/reminders/plan',
                        {
                          ...payload,
                          skip: d.has('skip'),
                          agreedAt: instant(d, 'when'),
                          clientAgreed: d.has('agree'),
                        },
                        options,
                      )
                    else
                      await api(
                        'POST /requests/{id}/visits/reminders',
                        { ...payload, callResult: str(d, 'result') },
                        options,
                      )
                    refresh()
                  }}
                >
                  <Link to={'/crm/requests/' + t.requestId}>
                    № {t.requestId}　 /　 {stamp(t.startsAt)}　→
                  </Link>
                  {plan ? (
                    <>
                      <Field title="Время напоминания" name="when" type="datetime-local" />
                      <Check name="skip" optional>
                        Пропустить звонок
                      </Check>
                      <Check name="agree">Клиент согласен</Check>
                    </>
                  ) : (
                    <CallResult />
                  )}
                </Form>
              )
            })}
          </div>
          <div>
            <Deliveries />
            {!!value.reviews.length && (
              <>
                <h2>Требуют внимания</h2>
                {value.reviews.map((t) => (
                  <Link key={t.planId} className="crm-list" to={'/crm/requests/' + t.requestId + '/booking'}>
                    <strong>№ {t.requestId}</strong>
                    <span>
                      {t.reviewReason ? label(t.reviewReason) : 'Проверить визит'}
                      <small>
                        {label(t.status)} · {stamp(t.startsAt)}
                      </small>
                    </span>
                    <span>К визиту →</span>
                  </Link>
                ))}
              </>
            )}
            <h2>Проверка явки</h2>
            {!value.checks.length && 'Задач нет'}
            {value.checks.map((t) => (
              <Form
                key={t.planId}
                action="Сохранить решение"
                submit={async (d) => {
                  await api(
                    'POST /requests/{id}/visits/attendance',
                    {
                      version: t.version,
                      visitId: t.visitId,
                      visitVersion: t.visitVersion,
                      absenceChecked: d.has('checked'),
                      callResult: str(d, 'result'),
                      decision: str(d, 'decision'),
                      nextCheckAt: instant(d, 'when'),
                    },
                    { params: { id: t.requestId } },
                  )
                  refresh()
                }}
              >
                <Link to={'/crm/requests/' + t.requestId}>
                  № {t.requestId}　 /　 {stamp(t.startsAt)}　→
                </Link>
                <CallResult />
                <label>
                  Решение
                  <select name="decision">
                    <option value="wait">Подождать</option>
                    <option value="no_show">Неявка</option>
                  </select>
                </label>
                <Field title="Следующая проверка" name="when" type="datetime-local" />
                <Check name="checked">Отсутствие проверено</Check>
              </Form>
            ))}
          </div>
        </div>
      )}
    </>
  )
}
function CallResult() {
  return (
    <label>
      Результат звонка
      <select name="result">
        <option value="answered">Ответил</option>
        <option value="no_answer">Нет ответа</option>
      </select>
    </label>
  )
}

export function Visit({ id, visitId }: { id: number; visitId: string }) {
  const params = { id, visitId }
  const { value, status, refresh } = useLoad(() =>
    api('GET /requests/{id}/visits/{visitId}', undefined, { params }),
  )
  const [search] = useSearchParams()
  const [mode, change] = useState(search.has('photos') ? 'photos' : 'start')
  if (!value) return status
  const { plan: p, vehicle: v, inspection, scope } = value
  const common = { version: p.version, visitId, visitVersion: p.visitVersion }
  const work = p.purpose === 'work',
    previous = inspection?.reports.at(-1)
  const stages: { Kind: string; Minutes: number; Bay: string }[] = p.stageData ? JSON.parse(p.stageData) : []
  const next = stages[p.stageIndex + 1]
  function done() {
    change('result')
    refresh()
  }
  return (
    <>
      <Title path={<Link to="/crm/calendar">Мои визиты　 /　 № {id}</Link>}>
        {v?.model ?? label(p.purpose)}
      </Title>
      <div className="crm-columns">
        <div>
          <h2>
            {label(p.purpose)}　 /　 {label(p.status)}
          </h2>
          {v?.year}　{v?.distinguishingFeatures}
          {scope?.lines.map((l, i) => (
            <p key={i}>
              {l.work} · {l.materials} × {l.quantity}
            </p>
          ))}
          {previous && <p>{previous.findings}</p>}
          <div className="crm-actions">
            {p.status === 'arrived' &&
              Object.entries({
                start: 'Приёмка',
                result: work ? 'Контроль' : 'Заключение',
                release: 'Выдача',
              }).map(([m, title]) => (
                <button key={m} className="crm-btn secondary" onClick={() => change(m)}>
                  {title}
                </button>
              ))}
            <button className="crm-btn secondary" onClick={() => change('photos')}>
              Фотографии
            </button>
          </div>
        </div>
        <div key={mode}>
          {mode === 'photos' ? (
            <Photos planId={p.planId} upload={p.status === 'arrived'} />
          ) : p.status === 'confirmed' ? (
            <Form
              action="Отметить прибытие"
              submit={async (d) => {
                await api(
                  'POST /requests/{id}/visits/facts',
                  { ...common, fact: 'arrival', confirmed: d.has('ok') },
                  { params },
                )
                refresh()
              }}
            >
              <Check name="ok">Клиент прибыл</Check>
            </Form>
          ) : p.status === 'completed' && !(previous && mode === 'result') ? (
            previous ? (
              <button className="crm-btn" onClick={() => change('result')}>
                Исправить заключение
              </button>
            ) : (
              'Завершено'
            )
          ) : p.stopRequestedAt ? (
            <Form
              action="Вернуть автомобиль"
              submit={async (d) => {
                await api(
                  'POST /requests/{id}/visits/return',
                  {
                    ...common,
                    performed: str(d, 'performed'),
                    safe: d.has('safe'),
                    recipientChecked: d.has('recipient'),
                  },
                  { params },
                )
                refresh()
              }}
            >
              <Field title="Выполненные работы" name="performed" required />
              <Check name="safe">Возврат безопасен</Check>
              <Check name="recipient">Получатель проверен</Check>
            </Form>
          ) : mode === 'release' ? (
            <Form
              action="Подтвердить выдачу"
              submit={async (d) => {
                await api(
                  'POST /requests/{id}/visits/facts',
                  {
                    ...common,
                    fact: 'released',
                    confirmed: d.has('ok'),
                    recipientChecked: d.has('recipient'),
                    abortReason: str(d, 'abort') || null,
                  },
                  { params },
                )
                refresh()
              }}
            >
              <label>
                Итог
                <select name="abort">
                  <option value="">Визит состоялся</option>
                  <option value="wrong_vehicle">Другой автомобиль</option>
                  <option value="no_authority">Нет полномочий</option>
                  <option value="unsafe">Небезопасно</option>
                  <option value="resource_failure">Сбой оборудования</option>
                </select>
              </label>
              <Check name="recipient">Получатель проверен</Check>
              <Check name="ok">Автомобиль выдан</Check>
            </Form>
          ) : mode === 'start' ? (
            <Form
              action="Начать"
              submit={async (d) => {
                if (!v) throw Error('Менеджер должен выбрать автомобиль.')
                await api(
                  'POST /requests/{id}/visits/start',
                  {
                    ...common,
                    vehicleId: v.id,
                    vehicleVersion: v.version,
                    vehicleChecked: d.has('vehicle'),
                    authorityChecked: d.has('authority'),
                    safe: d.has('safe'),
                    materialsReady: d.has('ready'),
                    quoteNumber: p.quoteNumber,
                  },
                  { params },
                )
                done()
              }}
            >
              <Check name="vehicle">Автомобиль проверен</Check>
              <Check name="authority">Полномочия проверены</Check>
              <Check name="safe">Условия безопасны</Check>
              {work && <Check name="ready">Материалы готовы</Check>}
            </Form>
          ) : work ? (
            <>
              {next && (
                <Form
                  action="Завершить этап"
                  submit={async (d) => {
                    await api(
                      'POST /requests/{id}/visits/stage',
                      { ...common, stageIndex: p.stageIndex + 1, confirmed: d.has('confirmed') },
                      { params },
                    )
                    refresh()
                  }}
                >
                  <Check name="confirmed">Этап {p.stageIndex + 1} выполнен</Check>
                  <small>
                    Далее　{label(next.Kind)}　 /　 {next.Bay}　 /　 {next.Minutes} мин
                  </small>
                </Form>
              )}
              <Form
                action="Сохранить контроль"
                submit={async (d) => {
                  await api(
                    'POST /requests/{id}/visits/control',
                    {
                      ...common,
                      quoteNumber: p.quoteNumber!,
                      result: str(d, 'result'),
                      passed: d.has('pass'),
                    },
                    { params },
                  )
                  refresh()
                }}
              >
                <Field title="Результат проверки" name="result" required />
                <Check name="pass" optional>
                  Контроль пройден
                </Check>
              </Form>
            </>
          ) : (
            <Form
              action={previous ? 'Исправить заключение' : 'Завершить осмотр'}
              submit={async (d) => {
                await api(
                  'POST /requests/{id}/inspections',
                  {
                    ...common,
                    findings: str(d, 'findings'),
                    recommendation: str(d, 'recommendation'),
                    feasible: d.has('ok'),
                    corrects: previous?.id,
                    reason: str(d, 'reason') || null,
                  },
                  { params },
                )
                change('release')
                refresh()
              }}
            >
              <label>
                Результат осмотра
                <textarea name="findings" required />
              </label>
              <Field title="Рекомендации" name="recommendation" required />
              {previous && <Field title="Причина исправления" name="reason" required />}
              <Check name="ok" optional>
                Работы возможны
              </Check>
            </Form>
          )}
        </div>
      </div>
    </>
  )
}

function PhotoReview({ planId }: { planId: string }) {
  const [reason, open] = useState('')
  return (
    <>
      <Form action="Посмотреть фотографии" submit={async (d) => open(str(d, 'reason'))}>
        <label>
          Основание доступа
          <select required name="reason">
            <option value="">Выберите основание</option>
            <option value="quality_review">Контроль качества</option>
            <option value="complaint">Жалоба</option>
          </select>
        </label>
      </Form>
      {reason && <Photos key={reason} planId={planId} reason={reason} upload={false} />}
    </>
  )
}
function download(file: Blob, name: string) {
  const a = document.createElement('a')
  a.href = URL.createObjectURL(file)
  a.download = name
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 10000)
}
function Photos({ planId, upload, reason }: { planId: string; upload: boolean; reason?: string }) {
  const { value, status, refresh } = useLoad(() =>
    api('POST /photos/list/{planId}', { reason }, { params: { planId } }),
  )
  return (
    <>
      {status}
      {value?.map((p) => (
        <div key={p.id}>
          <Form
            action="Скачать фото"
            submit={async () => {
              const file = await api('POST /photos/{photoId}/read', { reason }, { params: { photoId: p.id } })
              download(file, 'photo-' + p.id)
            }}
          >
            {label(p.purpose)}　{stamp(p.createdAt)}
          </Form>
          {reason && (
            <>
              <details>
                <summary>Разрешение на публикацию</summary>
                <Form
                  action="Сохранить разрешение"
                  submit={async (d) => {
                    await api(
                      'POST /photos/{photoId}/permissions',
                      {
                        channel: str(d, 'channel'),
                        until: instant(d, 'until'),
                        evidence: str(d, 'proof'),
                        authorized: d.has('allowed'),
                        deidentified: d.has('safe'),
                      },
                      { params: { photoId: p.id } },
                    )
                    refresh()
                  }}
                >
                  <label>
                    Канал
                    <select name="channel">
                      <option value="website">Сайт</option>
                      <option value="portfolio">Портфолио</option>
                      <option value="social">Соцсети</option>
                    </select>
                  </label>
                  <Field title="До" name="until" type="datetime-local" required />
                  <Field title="Основание" name="proof" required />
                  <Check name="allowed">Согласие получено</Check>
                  <Check name="safe">Фото обезличено</Check>
                </Form>
              </details>
              {p.grants?.map((g) => (
                <div key={g.id}>
                  <Form
                    action="Проверить и скачать"
                    submit={async () =>
                      download(
                        await api('POST /photos/permissions/{grantId}/publication/{channel}', undefined, {
                          params: { grantId: g.id, channel: g.channel },
                        }),
                        'photo-' + p.id,
                      )
                    }
                  >
                    {g.channel}　 /　 до {stamp(g.until)}
                  </Form>
                  <Form
                    action="Отозвать разрешение"
                    submit={async () => {
                      await api('POST /photos/permissions/{grantId}/revoke', undefined, {
                        params: { grantId: g.id },
                      })
                      refresh()
                    }}
                  >
                    <Check name="confirm">Подтверждаю отзыв</Check>
                  </Form>
                </div>
              ))}
            </>
          )}
        </div>
      ))}
      {value && !value.length && <p>Нет фотографий</p>}
      {upload && (
        <Form
          action="Добавить фото"
          submit={async (d) => {
            const file = d.get('file')
            if (!(file instanceof File) || file.size > 5242880) throw Error('Выберите PNG или JPEG до 5 МБ.')
            await api('POST /photos/upload/{planId}', file, {
              params: { planId },
              headers: { 'X-Photo-Basis': str(d, 'basis'), 'X-Photo-Purpose': str(d, 'purpose') },
            })
            refresh()
          }}
        >
          <Field title="Фото до 5 МБ" name="file" type="file" accept="image/jpeg,image/png" required />
          <Field title="Основание съёмки" name="basis" required />
          <label>
            Цель
            <select name="purpose">
              <option value="inspection">Осмотр</option>
              <option value="control">Контроль</option>
              <option value="defect">Замечание</option>
            </select>
          </label>
        </Form>
      )}
    </>
  )
}
