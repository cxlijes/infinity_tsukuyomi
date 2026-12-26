import { useState } from 'react'
import { api, type Profile } from './api'
import { Form, useLoad, label, service, stamp, str } from './shared'
import { QuoteSummary } from './Quotes'

export function Reason() {
  return (
    <label>
      Причина доступа
      <select name="reason" required>
        <option value="">Выберите основание</option>
        <option value="quality_review">Контроль качества</option>
        <option value="complaint">Жалоба</option>
        <option value="reassignment">Смена ответственного</option>
      </select>
    </label>
  )
}

export function DirectorQueue({ employees, open }: { employees: Profile[]; open: (id: number) => void }) {
  const summary = useLoad(() => api('GET /requests/summary', undefined))
  const [reason, set] = useState('')
  return (
    <>
      {summary.status}
      {summary.value && (
        <div className="crm-table">
          <div className="crm-table-head">
            <span>Группа</span>
            <span>Активные</span>
            <span>Свободные</span>
            <span>Просрочено</span>
            <span>Срок близко</span>
            <span>До смены</span>
          </div>
          {summary.value.map((g) => (
            <div key={g.groupCode} className="crm-group-row">
              <strong>{g.groupCode === 'main' ? 'Основная' : g.groupCode}</strong>
              <span>{g.active} в работе и новых</span>
              <span>{g.unassigned} без назначения</span>
              <span className={g.overdue ? 'urgent' : ''}>{g.overdue} просрочено</span>
              <span>{g.dueSoon} скоро</span>
              <span>{g.beforeNextShift} до смены</span>
            </div>
          ))}
          {!summary.value.length && <p>Нет активных заявок</p>}
        </div>
      )}
      {reason ? (
        <>
          <div className="crm-sync">
            <span>Основание просмотра · {label(reason)}</span>
            <button className="crm-btn secondary" onClick={() => set('')}>
              Закрыть список
            </button>
          </div>
          <Rows reason={reason} employees={employees} open={open} />
        </>
      ) : (
        <Form action="Показать заявки" submit={async (d) => set(str(d, 'reason'))}>
          <Reason />
        </Form>
      )}
    </>
  )
}

function Rows({
  reason,
  employees,
  open,
}: {
  reason: string
  employees: Profile[]
  open: (id: number) => void
}) {
  const [filter, select] = useState('')
  const [late, overdue] = useState(false)
  const [offset, page] = useState(0)
  const query = { offset: String(offset), overdueOnly: String(late), ...(filter ? { status: filter } : {}) }
  const { value, status } = useLoad(
    () => api('POST /requests/review', { reason }, { query }),
    JSON.stringify(query),
  )
  return (
    <>
      <div className="crm-tabs">
        {Object.entries({ '': 'Активные', new: 'Новые', in_progress: 'В работе', closed: 'Закрытые' }).map(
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
              {value && ' ' + value.counts[key || 'active']}
            </button>
          ),
        )}
        <label className="crm-check">
          <input
            type="checkbox"
            checked={late}
            onChange={(e) => {
              overdue(e.target.checked)
              page(0)
            }}
          />
          Только просроченные
        </label>
      </div>
      {status}
      {value && (
        <>
          <div className="crm-table">
            <div className="crm-table-head">
              <span>Заявка</span>
              <span>Услуга</span>
              <span>Телефон</span>
              <span>Ответственный</span>
              <span>Группа</span>
              <span>Срок</span>
            </div>
            {value.items.map((r) => (
              <button key={r.requestId} onClick={() => open(r.requestId)}>
                <strong>№ {r.requestId}</strong>
                <span>{service(r.serviceId)}</span>
                <span>{r.maskedPhone ?? '—'}</span>
                <span>
                  {employees.find((u) => u.id === r.assignedManagerId)?.userName ??
                    (r.assignedManagerId ? 'Назначен' : 'Не назначен')}
                </span>
                <span>{r.groupCode === 'main' ? 'Основная' : r.groupCode}</span>
                <span className={r.overdue ? 'urgent' : ''}>
                  {r.dueAt ? stamp(r.dueAt) : label(r.status)} →
                </span>
              </button>
            ))}
            {!value.items.length && <p>Нет заявок по выбранным условиям</p>}
          </div>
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

export function ReviewQuotes({ id, reason }: { id: number; reason: string }) {
  const { value, status } = useLoad(
    () => api('POST /requests/{id}/quotes/review', { reason }, { params: { id } }),
    id + '/' + reason,
  )
  return (
    <>
      {status}
      {value?.quotes.map((q) => (
        <section className="crm-version" key={q.number}>
          <QuoteSummary q={q} />
        </section>
      ))}
      {value && !value.quotes.length && <p>Смет пока нет</p>}
      {value?.inspections
        .flatMap((i) => i.inspection.reports)
        .map((r, i) => (
          <p key={i}>
            {r.findings}
            <br />
            {r.recommendation}
          </p>
        ))}
    </>
  )
}
