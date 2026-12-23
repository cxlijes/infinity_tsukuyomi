import { useState } from 'react'
import { Link } from 'react-router'
import { api, type Plan } from './api'
import { date, label, Title, useLoad } from './shared'

export function shiftDay(day: string, by: number) {
  const d = new Date(day + 'T12:00')
  d.setDate(d.getDate() + by)
  return d.toLocaleDateString('sv-SE')
}
export function dayName(
  day: string,
  options: Intl.DateTimeFormatOptions = { day: 'numeric', month: 'long' },
) {
  return new Date(day + 'T12:00').toLocaleDateString('ru', options)
}
function minutes(timestamp: string, day: string) {
  if (timestamp.slice(0, 10) < day) return 0
  if (timestamp.slice(0, 10) > day) return 1440
  return +timestamp.slice(11, 13) * 60 + +timestamp.slice(14, 16)
}
function lanes(entries: { plan: Plan }[], day: string) {
  const columns: number[] = []
  return entries.map(({ plan }) => {
    const start = minutes(plan.startsAt, day),
      end = minutes(plan.endsAt, day)
    let column = columns.findIndex((time) => time <= start)
    if (column < 0) column = columns.length
    columns[column] = Math.max(end, start + 30)
    return { plan, start, end, column, columns }
  })
}
export function Planner() {
  const [day, pick] = useState(date()),
    [week, view] = useState(true)
  const first = week ? shiftDay(day, -((new Date(day + 'T12:00').getDay() + 6) % 7)) : day
  const days = Array.from({ length: week ? 7 : 1 }, (_, i) => shiftDay(first, i))
  const { value, status } = useLoad(
    async () =>
      week
        ? api('GET /calendar/week', undefined, { query: { date: first } })
        : [await api('GET /calendar', undefined, { query: { date: first } })],
    days.join(),
  )
  const rows = value?.map((row, i) => lanes(row.entries, days[i]!)) ?? []
  const start = Math.floor(Math.min(600, ...rows.flat().map((r) => r.start)) / 60)
  const end = Math.ceil(Math.max(1080, ...rows.flat().map((r) => r.end)) / 60)
  const last = days.at(-1)!
  const range =
    (first.slice(0, 7) === last.slice(0, 7) ? Number(first.slice(8)) : dayName(first)) + ' – ' + dayName(last)
  return (
    <>
      <Title
        path={'Календарь　 /　 ' + dayName(day, { month: 'long', year: 'numeric' })}
        actions={
          <Link className="crm-btn" to="/crm/requests">
            Подобрать время
          </Link>
        }
      >
        {week ? range : dayName(day)}
      </Title>
      <div className="crm-tabs">
        <button aria-pressed={week} onClick={() => view(true)}>
          Неделя
        </button>
        <button aria-pressed={!week} onClick={() => view(false)}>
          День
        </button>
        <Link to="/crm/tasks">Напоминания</Link>
        <div className="crm-step">
          <button aria-label="Назад" onClick={() => pick(shiftDay(day, -days.length))}>
            ←
          </button>
          <button onClick={() => pick(date())}>Сегодня</button>
          <button aria-label="Вперёд" onClick={() => pick(shiftDay(day, days.length))}>
            →
          </button>
        </div>
      </div>
      {status}
      {value && (
        <div className="crm-week">
          <div
            style={{
              minWidth: week ? 850 : 300,
              gridTemplateColumns: '70px repeat(' + days.length + ',1fr)',
            }}
          >
            <div className="crm-hours">
              {Array.from({ length: end - start + 1 }, (_, i) => (
                <span key={i}>{String(start + i).padStart(2, '0')}:00</span>
              ))}
            </div>
            {days.map((d, i) => (
              <div key={d}>
                <button
                  className="crm-day"
                  aria-pressed={d === day}
                  onClick={() => {
                    pick(d)
                    view(false)
                  }}
                >
                  {dayName(d, { weekday: 'short', day: 'numeric' })}
                </button>
                <div className="crm-day-grid" style={{ height: (end - start) * 60 }}>
                  {rows[i]?.map(({ plan: p, start: from, end: to, column, columns }) => (
                    <Link
                      className="crm-event"
                      key={p.planId}
                      data-state={p.status}
                      to={'/crm/requests/' + p.requestId + '/booking'}
                      style={{
                        top: from - start * 60 + 2,
                        height: Math.max(26, to - from - 4),
                        width: 'calc(' + 100 / columns.length + '% - 6px)',
                        left: 'calc(' + (100 * column) / columns.length + '% + 3px)',
                      }}
                    >
                      № {p.requestId}　{p.startsAt.slice(11, 16)}
                      <br />
                      {label(p.purpose)}　{p.bay}
                    </Link>
                  ))}
                </div>
              </div>
            ))}
          </div>
        </div>
      )}
    </>
  )
}
