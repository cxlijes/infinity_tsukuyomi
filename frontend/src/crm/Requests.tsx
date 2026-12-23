import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { api, type Detail, type Row } from './api'
import {
  Back,
  Check,
  Cover,
  VehicleCover,
  Field,
  Form,
  Title,
  instant,
  label,
  service,
  stamp,
  str,
  time,
  useLoad,
} from './shared'
const root = '/crm/requests'
const tabs = { '': 'Активные', new: 'Новые', in_progress: 'В работе', closed: 'Закрытые' }

export function Requests() {
  const [filter, select] = useState('')
  const [late, setLate] = useState(false),
    [offset, page] = useState(0)
  const query = {
    offset: String(offset),
    limit: '30',
    overdueOnly: String(late),
    ...(filter ? { status: filter } : {}),
  }
  const { value, status, refresh } = useLoad(
    () => api('GET /requests', undefined, { query }),
    JSON.stringify(query),
  )
  return (
    <>
      <Title>Заявки</Title>
      <div className="crm-tabs">
        {Object.entries(tabs).map(([key, title]) => (
          <button
            key={key}
            aria-pressed={key === filter}
            onClick={() => {
              select(key)
              page(0)
            }}
          >
            {title}
            {value && '   ' + value.counts[key || 'active']}
          </button>
        ))}
        <label className="crm-check">
          <input
            type="checkbox"
            checked={late}
            onChange={(e) => {
              setLate(e.target.checked)
              page(0)
            }}
          />
          Только просроченные
        </label>
      </div>
      {status}
      {value && (
        <>
          <div className="crm-row crm-labels">
            {[
              'Номер',
              'Услуга и цель',
              'Телефон',
              'Ответственный',
              filter === 'closed' ? 'Статус' : 'Ответить до',
              'Действие',
            ].map((s) => (
              <span key={s}>{s}</span>
            ))}
          </div>
          {value.items.map((row) => (
            <QueueRow key={row.requestId} row={row} />
          ))}
          {!value.items.length && (
            <div className="crm-empty">
              <h2>{late ? 'Просроченных заявок нет' : 'Заявок нет'}</h2>
              <button className="crm-btn" onClick={refresh}>
                Обновить
              </button>
            </div>
          )}
          <div className="crm-actions">
            {offset > 0 && (
              <button className="crm-btn secondary" onClick={() => page(offset - 30)}>
                Назад
              </button>
            )}
            {value.hasMore && (
              <button className="crm-btn" onClick={() => page(offset + 30)}>
                Далее
              </button>
            )}
          </div>
        </>
      )}
    </>
  )
}

function QueueRow({ row: r }: { row: Row }) {
  const go = useNavigate()
  const [error, set] = useState(''),
    [busy, wait] = useState(false)
  const take = r.status === 'new' && !r.assignedManagerId
  async function open() {
    wait(true)
    try {
      if (take)
        await api('POST /requests/{id}/assignment', { version: r.version }, { params: { id: r.requestId } })
      go(root + '/' + r.requestId)
    } catch (err) {
      set((err as Error).message)
      wait(false)
    }
  }
  return (
    <>
      <div className="crm-row crm-record">
        <strong>№ {r.requestId}</strong>
        <div className="crm-service">
          <Cover id={r.serviceId} />
          <div>
            {service(r.serviceId)}
            <small>{label(r.intent)}</small>
          </div>
        </div>
        <span>{r.maskedPhone ?? '—'}</span>
        <span>{take ? 'Не назначен' : r.assignedManagerId ? 'Вы' : '—'}</span>
        <strong className={r.overdue || r.dueSoon ? 'urgent' : ''}>
          {r.status === 'closed' ? 'Закрыта' : time(r.dueAt)}
        </strong>
        <button disabled={busy} onClick={open}>
          {take ? 'Взять в работу' : 'Открыть'}
        </button>
      </div>
      {error && <p role="alert">{error}</p>}
    </>
  )
}

type Props = { route: string; id: number; section?: string }
export function Request({ id, section, route }: Props) {
  const { value: r, status } = useLoad(() => api('GET /requests/{id}', undefined, { params: { id } }))
  const contact = useLoad(() => api('GET /requests/{id}/contact', undefined, { params: { id } }))
  const managers = useLoad(async () =>
    section === 'transfer' ? api('GET /requests/managers', undefined) : [],
  )
  const [result, choose] = useState(section === 'missed' ? 'no_answer' : 'answered')
  const [outcome, setOutcome] = useState('')
  const [notes, filter] = useState(false)
  const go = useNavigate()
  if (!r) return status
  const version = r.version,
    options = { params: { id } }
  const active = r.status !== 'closed'
  const title = r.vehicleText || service(r.serviceId)
  const crumb = (
    <>
      <Link to={root}>Заявки</Link>　 /　 <Link to={route}>№ {id}</Link>　 /　 {label(r.status)}
    </>
  )
  if (section === 'customer') return <Customer route={route} id={id} />
  if (section)
    return (
      <>
        <Title path={crumb}>
          {section === 'transfer'
            ? 'Передача заявки'
            : section === 'close'
              ? 'Закрытие заявки'
              : section === 'notes'
                ? 'Заметки студии'
                : 'Результат звонка'}
        </Title>
        <div className="crm-columns">
          <div>
            <h2>{title}</h2>
            <small>Номер клиента</small>
            {contact.value?.phone ?? contact.status ?? '—'}
            <small>Услуга</small>
            {service(r.serviceId)}
            <small>Пожелание клиента</small>
            {r.comment ?? '—'}
          </div>
          {section === 'notes' ? (
            <Form
              action="Сохранить заметку"
              cancel={route}
              submit={async (d) => {
                await api('POST /requests/{id}/notes', { version, text: str(d, 'text') }, options)
                go(route)
              }}
            >
              <label>
                Внутренняя заметка
                <textarea name="text" required maxLength={2000} />
              </label>
            </Form>
          ) : section === 'transfer' ? (
            <Form
              action="Передать заявку"
              cancel={route}
              submit={async (d) => {
                await api(
                  'POST /requests/{id}/transfer',
                  { version, managerId: str(d, 'manager'), reason: str(d, 'reason') },
                  options,
                )
                go(root)
              }}
            >
              {managers.status}
              <label>
                Ответственный
                <select required name="manager">
                  <option value="">Выберите сотрудника</option>
                  {managers.value
                    ?.filter((m) => m.id !== r.assignedManagerId)
                    .map((m) => (
                      <option key={m.id} value={m.id}>
                        {m.userName}
                      </option>
                    ))}
                </select>
              </label>
              <label>
                Причина
                <select name="reason">
                  <option value="shift">Смена</option>
                  <option value="workload">Загрузка</option>
                  <option value="replacement">Замена</option>
                  <option value="correction">Исправление</option>
                </select>
              </label>
            </Form>
          ) : section === 'close' ? (
            <Form
              action="Закрыть заявку"
              cancel={route}
              submit={async (d) => {
                await api(
                  'POST /requests/{id}/close',
                  { version, outcome: str(d, 'outcome'), confirmed: d.has('confirmed') },
                  options,
                )
                go(root)
              }}
            >
              <label>
                Итог
                <select name="outcome">
                  <option value="completed">Работы завершены, автомобиль выдан</option>
                  <option value="consultation">Консультация завершена</option>
                  <option value="declined">Клиент отказался</option>
                  <option value="withdrawn">Клиент отозвал обращение</option>
                </select>
              </label>
              <Check name="confirmed">Подтверждаю закрытие</Check>
            </Form>
          ) : (
            <Form
              action="Сохранить результат"
              cancel={route}
              submit={async (d) => {
                await api(
                  'POST /requests/{id}/contacts',
                  {
                    version,
                    result,
                    identityConfirmed: d.has('verified'),
                    closeAs: outcome || null,
                    nextContactAt: instant(d, 'next'),
                  },
                  options,
                )
                go(route)
              }}
            >
              <h2>Результат звонка</h2>
              {['answered', 'no_answer', 'wrong_number'].map((v) => (
                <label className="crm-check" key={v}>
                  <input
                    type="radio"
                    name="result"
                    checked={v === result}
                    onChange={() => {
                      choose(v)
                      setOutcome('')
                    }}
                  />
                  {label(v)}
                </label>
              ))}
              {result === 'answered' && (
                <>
                  <Check name="verified">Подтверждена личность собеседника</Check>
                  <label>
                    Следующий шаг
                    <select value={outcome} onChange={(e) => setOutcome(e.target.value)}>
                      <option value="">Продолжить работу</option>
                      <option value="consultation">Консультация завершена</option>
                      <option value="declined">Клиент отказался</option>
                      <option value="withdrawn">Клиент отозвал обращение</option>
                    </select>
                  </label>
                </>
              )}
              {!outcome && <Field title="Следующая связь" name="next" type="datetime-local" required />}
            </Form>
          )}
        </div>
      </>
    )
  return (
    <>
      <Title
        path={crumb}
        actions={
          active && (
            <>
              <Back to={route + '/transfer'}>Передать</Back>
              <Link className="crm-btn" to={route + '/booking'}>
                Записать на осмотр
              </Link>
            </>
          )
        }
      >
        {title}
      </Title>
      <div className="crm-columns detail">
        <div>
          <div className="crm-summary">
            <VehicleCover model={r.vehicleText} id={r.serviceId} />
            <div>
              <small>Услуга</small>
              <h3>{service(r.serviceId)}</h3>
              <small>Пожелание клиента</small>
              <p>{r.comment || '—'}</p>
            </div>
          </div>
          <div className="crm-pairs">
            <div>
              <small>Телефон для ответа</small>
              {contact.value?.phone ?? contact.status ?? '—'}
            </div>
            <div>
              <small>Первый ответ до</small>
              {time(r.firstReplyDueAt)}
            </div>
            <div>
              <small>Источник</small>
              {label(r.source)}
            </div>
            <div>
              <small>Способ ответа</small>
              {label(r.replyVia)}
            </div>
            <div>
              <small>Ответственный</small>Вы
            </div>
            <div>
              <small>Цель обращения</small>
              {label(r.intent)}
            </div>
          </div>
          <div className="crm-actions">
            <Back to={route + '/customer'}>Клиент и автомобили</Back>
            <Back to={route + '/quotes'}>Сметы</Back>
            {active && <Back to={route + '/close'}>Закрыть заявку</Back>}
          </div>
        </div>
        <div>
          <div className="crm-tabs">
            <button aria-pressed={!notes} onClick={() => filter(false)}>
              История
            </button>
            <button aria-pressed={notes} onClick={() => filter(true)}>
              Заметки студии
            </button>
          </div>
          <History key={String(notes)} r={r} notes={notes} />
          {active && (
            <>
              <Link to={route + '/notes'}>Добавить внутреннюю заметку　 →</Link>
              <div className="crm-actions">
                <Back to={route + '/missed'}>Нет ответа</Back>
                <Link className="crm-btn" to={route + '/call'}>
                  Результат звонка
                </Link>
              </div>
            </>
          )}
        </div>
      </div>
    </>
  )
}

function History({ r, notes }: { r: Detail; notes: boolean }) {
  const [rows, set] = useState(r.history),
    [more, show] = useState(r.hasMoreHistory)
  return (
    <div className="crm-history">
      {rows
        .filter((e) => !notes || e.note)
        .map((e) => (
          <div key={e.id}>
            {stamp(e.occurredAt)}　{label(e.kind)}
            <small>{e.note ?? (e.outcome || e.reason ? label(e.outcome ?? e.reason) : null)}</small>
          </div>
        ))}
      {more && (
        <Form
          action="Показать ещё"
          submit={async () => {
            const data = await api('GET /requests/{id}', undefined, {
              params: { id: r.requestId },
              query: { beforeEventId: String(rows.at(-1)?.id) },
            })
            set([...rows, ...data.history])
            show(data.hasMoreHistory)
          }}
        />
      )}
    </div>
  )
}
export function CustomerSearch() {
  const [duplicates, toggle] = useState(false)
  type Match = Pick<Row, 'requestId' | 'status' | 'version' | 'acceptedAt'> & {
    serviceId?: string | null
    model?: string | null
  }
  const [rows, set] = useState<Match[]>()
  const go = useNavigate()
  return (
    <>
      <Title
        path="Клиенты"
        actions={
          <button
            className="crm-btn"
            onClick={() => {
              toggle(!duplicates)
              set(undefined)
            }}
          >
            {duplicates ? 'Поиск клиента' : 'Проверить дубли'}
          </button>
        }
      >
        {duplicates ? 'Возможные дубли' : 'Поиск клиента'}
      </Title>
      <div className="crm-columns">
        <Form
          action="Найти"
          submit={async (d) => {
            set(undefined)
            const phone = str(d, 'phone')
            if (duplicates)
              set(
                (await api('POST /customers/candidates', { phone })).map((row) => ({
                  ...row,
                  requestId: row.id,
                })),
              )
            else set((await api('POST /customers/search', { phone })).requests)
          }}
        >
          <Field title="Телефон" type="tel" name="phone" required />
        </Form>
        <div>
          {rows && !rows.length && 'Совпадений нет'}
          {rows?.map((r) => (
            <Form
              key={r.requestId}
              action={r.status === 'new' ? 'Взять в работу' : 'Открыть'}
              submit={async () => {
                if (r.status === 'new')
                  await api(
                    'POST /requests/{id}/assignment',
                    { version: r.version },
                    { params: { id: r.requestId } },
                  )
                go(root + '/' + r.requestId + '/customer')
              }}
            >
              № {r.requestId}　{stamp(r.acceptedAt)}　{label(r.status)}
              {r.serviceId !== undefined && (
                <small>{[r.model, service(r.serviceId)].filter(Boolean).join(' · ')}</small>
              )}
            </Form>
          ))}
        </div>
      </div>
    </>
  )
}
function Customer({ route, id }: Props) {
  const options = { params: { id } }
  const { value: c, status, refresh } = useLoad(() => api('GET /requests/{id}/customer', undefined, options))
  const [mode, edit] = useState('contact')
  if (!c) return status
  const version = c.version
  const vehicle = c.vehicles.find((v) => v.id === mode)
  return (
    <>
      <Title path={<Link to={route}>Заявка　 /　 № {id}</Link>}>Клиент и автомобили</Title>
      <div className="crm-columns">
        <div>
          <h2>{c.customer.name ?? c.contact.phone}</h2>
          <button onClick={() => edit('contact')}>{c.contact.phone}　 →</button>
          <details>
            <summary>Связать записи клиента</summary>
            <Form
              action="Связать"
              submit={async (d) => {
                const sourceRequestId = Number(d.get('source'))
                const source = await api('GET /requests/{id}/customer', undefined, {
                  params: { id: sourceRequestId },
                })
                if (str(d, 'kind') === 'car') {
                  if (!source.vehicleId) throw Error('В исходной заявке не выбран автомобиль.')
                  await api(
                    'POST /requests/{id}/vehicles/link',
                    {
                      version,
                      sourceRequestId,
                      vehicleId: source.vehicleId,
                      authorityConfirmed: d.has('confirmed'),
                    },
                    options,
                  )
                } else
                  await api(
                    'POST /requests/{id}/customer/link',
                    {
                      version,
                      sourceRequestId,
                      customerId: source.customer.id,
                      identityConfirmed: d.has('confirmed'),
                    },
                    options,
                  )
                edit('contact')
                refresh()
              }}
            >
              <Field title="Номер исходной заявки" type="number" min={1} name="source" required />
              <label>
                Связать
                <select name="kind">
                  <option value="client">Карточку клиента</option>
                  <option value="car">Автомобиль из заявки</option>
                </select>
              </label>
              <Check name="confirmed">Личность и полномочия проверены</Check>
            </Form>
          </details>
          <small>Автомобили</small>
          {c.vehicles.map((v) => (
            <Form
              key={v.id}
              action={v.id === c.vehicleId ? 'Снять выбор' : 'Выбрать для заявки'}
              submit={async () => {
                await api(
                  'PUT /requests/{id}/vehicle',
                  { version, vehicleId: v.id === c.vehicleId ? null : v.id },
                  options,
                )
                refresh()
              }}
            >
              <button type="button" onClick={() => edit(v.id)}>
                {v.model}　{v.year}　 →
              </button>
            </Form>
          ))}
          <button className="crm-btn secondary" onClick={() => edit('add')}>
            Добавить автомобиль
          </button>
          {vehicle && (
            <details>
              <summary>Завершить связь с автомобилем</summary>
              <Form
                action="Завершить связь"
                submit={async (d) => {
                  await api(
                    'POST /requests/{id}/vehicles/end',
                    { version, vehicleId: vehicle.id, reason: str(d, 'reason') },
                    options,
                  )
                  edit('contact')
                  refresh()
                }}
              >
                <label>
                  Причина
                  <select name="reason">
                    <option value="sold">Продажа</option>
                    <option value="authority_revoked">Отозваны полномочия</option>
                    <option value="correction">Ошибка</option>
                  </select>
                </label>
                <Check name="end">Завершить связь с {vehicle.model}</Check>
              </Form>
            </details>
          )}
        </div>
        {mode === 'contact' ? (
          <Form
            action="Сохранить"
            cancel={route}
            submit={async (d) => {
              await api(
                'PUT /requests/{id}/customer',
                {
                  version,
                  customerVersion: c.customer.version,
                  name: str(d, 'name'),
                  phone: str(d, 'phone'),
                  reason: str(d, 'reason'),
                  contactConfirmed: d.has('confirmed'),
                },
                options,
              )
              refresh()
            }}
          >
            <h2>Изменение контакта</h2>
            <Field title="Имя" name="name" defaultValue={c.customer.name ?? ''} />
            <Field title="Телефон" name="phone" defaultValue={c.contact.phone} required />
            <Reason />
            <Check name="confirmed">Контакт подтверждён</Check>
          </Form>
        ) : (
          <Form
            key={mode}
            cancel={route}
            action="Сохранить"
            submit={async (d) => {
              const values = {
                version,
                model: str(d, 'model'),
                year: Number(d.get('year')) || null,
                distinguishingFeatures: str(d, 'features'),
              }
              if (vehicle)
                await api(
                  'PUT /requests/{id}/vehicles',
                  {
                    ...values,
                    vehicleId: vehicle.id,
                    vehicleVersion: vehicle.version,
                    reason: str(d, 'reason'),
                  },
                  options,
                )
              else
                await api(
                  'POST /requests/{id}/vehicles',
                  { ...values, authorityConfirmed: d.has('confirmed') },
                  options,
                )
              edit('contact')
              refresh()
            }}
          >
            <h2>{vehicle ? 'Изменить автомобиль' : 'Добавить автомобиль'}</h2>
            <Field title="Марка и модель" name="model" defaultValue={vehicle?.model} required />
            <Field title="Год выпуска" name="year" type="number" defaultValue={vehicle?.year ?? ''} />
            <Field
              title="Отличительные признаки"
              name="features"
              defaultValue={vehicle?.distinguishingFeatures ?? ''}
            />
            {vehicle ? <Reason /> : <Check name="confirmed">Полномочия клиента проверены</Check>}
          </Form>
        )}
      </div>
    </>
  )
}
function Reason() {
  return (
    <label>
      Причина
      <select name="reason">
        <option value="correction">Исправление</option>
        <option value="customer_request">Просьба клиента</option>
      </select>
    </label>
  )
}
