import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { api } from './api'
import { Title, Back, label, service, stamp, time, useLoad } from './shared'
function Filters({
  options,
  current,
  choose,
}: {
  options: Record<string, string>
  current: string
  choose: (key: string) => void
}) {
  return (
    <div className="crm-tabs">
      {Object.entries(options).map(([key, title]) => (
        <button key={key} aria-pressed={key === current} onClick={() => choose(key)}>
          {title}
        </button>
      ))}
    </div>
  )
}
function List({
  headings,
  children,
  offset,
  more,
  move,
}: {
  headings: string[]
  children: ReactNode[]
  offset: number
  more: boolean
  move: (n: number) => void
}) {
  return (
    <>
      <div className="crm-table">
        <div className="crm-table-head">
          {headings.map((h) => (
            <span key={h}>{h}</span>
          ))}
        </div>
        {children.length ? children : <p>Записей нет</p>}
      </div>
      <div className="crm-actions">
        {offset > 0 && (
          <button className="crm-btn secondary" onClick={() => move(offset - 30)}>
            Назад
          </button>
        )}
        {more && (
          <button className="crm-btn" onClick={() => move(offset + 30)}>
            Далее
          </button>
        )}
      </div>
    </>
  )
}
export function QuoteList() {
  const [filter, choose] = useState(''),
    [offset, move] = useState(0)
  const query = { offset: String(offset), ...(filter ? { status: filter } : {}) }
  const { value, status } = useLoad(() => api('GET /quotes', undefined, { query }), JSON.stringify(query))
  return (
    <>
      <Title path="Сметы" actions={<Back to="/crm/requests">Новая смета</Back>}>
        Сметы
      </Title>
      <Filters
        options={{ '': 'Все', offered: 'Ждут ответа', accepted: 'Приняты', withdrawn: 'Отозваны' }}
        current={filter}
        choose={(key) => {
          choose(key)
          move(0)
        }}
      />
      {status}
      {value && (
        <List
          headings={['Заявка', 'Автомобиль и услуга', 'Версия', 'Сумма', 'Решение', 'Срок работ']}
          offset={offset}
          more={value.hasMore}
          move={move}
        >
          {value.items.map((q) => (
            <Link key={q.requestId + '-' + q.number} to={'/crm/requests/' + q.requestId + '/quotes'}>
              <strong>№ {q.requestId}</strong>
              <span>
                {q.vehicle}
                <small>{service(q.serviceId)}</small>
              </span>
              <span>{String(q.number).padStart(2, '0')}</span>
              <strong>
                {q.total.toLocaleString('ru')} {q.currency === 'RUB' ? '₽' : q.currency}
              </strong>
              <span>{label(q.status)}</span>
              <span>{stamp(q.finishBy)}</span>
            </Link>
          ))}
        </List>
      )}
    </>
  )
}
export function HandoverList() {
  const [offset, move] = useState(0)
  const [filter, choose] = useState('today')
  const query = { offset: String(offset), ...(filter ? { status: filter } : {}) }
  const { value, status } = useLoad(() => api('GET /handovers', undefined, { query }), JSON.stringify(query))
  return (
    <>
      <Title path="Выдача">Выдача автомобилей</Title>
      <Filters
        options={{
          today: 'Сегодня',
          pending: 'Ждут проверки',
          ready: 'К выдаче',
          delivered: 'Выданы',
          returned: 'Возвращены',
          '': 'Все',
        }}
        current={filter}
        choose={(key) => {
          choose(key)
          move(0)
        }}
      />
      {status}
      {value && (
        <List
          headings={['Заявка', 'Автомобиль', 'Пост', 'Мастер', 'Состояние', 'Выдача']}
          offset={offset}
          more={value.hasMore}
          move={move}
        >
          {value.items.map((p) => (
            <Link
              key={p.planId}
              to={
                '/crm/requests/' + p.requestId + (p.finishedAt && !p.closed && !p.abortReason ? '/close' : '')
              }
            >
              <strong>№ {p.requestId}</strong>
              <span>{p.vehicle ?? '—'}</span>
              <span>{p.bay}</span>
              <span>{p.master}</span>
              <span>
                {p.abortReason
                  ? 'Возвращён'
                  : p.finishedAt
                    ? 'Выдан'
                    : p.stopRequestedAt
                      ? 'Работы остановлены'
                      : p.state === 'ready'
                        ? 'Готов к выдаче'
                        : p.control === 'defect'
                          ? 'Есть замечание'
                          : 'В работе'}
              </span>
              <span>{time(p.finishedAt)}</span>
            </Link>
          ))}
        </List>
      )}
    </>
  )
}
export function Audit({ select }: { select: (id: number) => void }) {
  const [filter, choose] = useState(''),
    [pages, set] = useState<number[]>([])
  const before = pages.at(-1)
  const query = { ...(filter ? { filter } : {}), ...(before ? { before: String(before) } : {}) }
  const { value, status } = useLoad(() => api('GET /audit', undefined, { query }), JSON.stringify(query))
  return (
    <>
      <Filters
        options={{ '': 'Все события', read: 'Доступ к данным', change: 'Изменения', denied: 'Отказы' }}
        current={filter}
        choose={(key) => {
          choose(key)
          set([])
        }}
      />
      {status}
      {value && (
        <List
          headings={['Время', 'Сотрудник', 'Доступ', 'Событие', 'Объект', 'Основание']}
          offset={pages.length * 30}
          more={value.hasMore}
          move={(n) => set(n < pages.length * 30 ? pages.slice(0, -1) : [...pages, value.items.at(-1)!.id])}
        >
          {value.items.map((e) => (
            <button key={e.id} disabled={!e.requestId} onClick={() => select(e.requestId!)}>
              <span>{stamp(e.at)}</span>
              <span>{e.userName ?? '—'}</span>
              <span className={e.allowed ? '' : 'urgent'}>{e.allowed ? 'Да' : 'Отказ'}</span>
              <span>{e.action.startsWith('/') ? 'Доступ к данным' : label(e.action)}</span>
              <span>{e.requestId ? '№ ' + e.requestId : '—'}</span>
              <span>{label(e.reason)}</span>
            </button>
          ))}
        </List>
      )}
    </>
  )
}
