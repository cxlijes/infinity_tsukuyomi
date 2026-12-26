import { useState } from 'react'
import { Link } from 'react-router'
import { api, type Quote } from './api'
import { Check, Form, Title, Field, useLoad, str, stamp, label, instant } from './shared'
export function Quotes({ id, route }: { id: number; route: string }) {
  const params = { id }
  const { value, status, refresh } = useLoad(() => api('GET /requests/{id}/quotes', undefined, { params }))
  const [count, resize] = useState(1)
  if (!value) return status
  const { version, quotes, currentReportId } = value
  const active = quotes.find((q) => q.status === 'accepted')
  return (
    <>
      <Title path={<Link to={route}>Заявка　 /　 № {id}</Link>}>Смета № {id}</Title>
      <div className="crm-columns">
        <div>
          <h2>Заключение по осмотру</h2>
          {value.inspections
            .flatMap((i) => i.inspection.reports)
            .map((r, k) => (
              <p key={k}>
                {r.findings}
                <br />
                {r.recommendation}
              </p>
            ))}
          {!value.inspections.length && 'Осмотра ещё не было'}
          {quotes.map((q) => (
            <Version key={q.number} q={q} version={version} id={id} route={route} refresh={refresh} />
          ))}
        </div>
        <div>
          {currentReportId && !quotes.some((q) => q.status === 'offered') && (
            <Form
              action="Выпустить предложение"
              cancel={route}
              submit={async (d) => {
                const lines = Array.from({ length: count }, (_, i) => ({
                  work: str(d, 'work' + i),
                  materials: str(d, 'materials' + i),
                  quantity: Number(d.get('quantity' + i)),
                  unitPrice: Number(d.get('price' + i)),
                }))
                await api(
                  'POST /requests/{id}/quotes',
                  {
                    version,
                    reportId: currentReportId,
                    baseNumber: active?.number,
                    changes: str(d, 'changes') || null,
                    applicability: str(d, 'applicability'),
                    currency: str(d, 'currency'),
                    lines,
                    durationMinutes: Number(d.get('duration')),
                    finishBy: instant(d, 'finish'),
                    validUntil: instant(d, 'until'),
                  },
                  { params },
                )
                refresh()
              }}
            >
              <h2>Новая версия сметы</h2>
              {active && <Field title={'Изменения к версии ' + active.number} name="changes" required />}
              <Field title="Условия применимости" name="applicability" required />
              {Array.from({ length: count }, (_, i) => (
                <div className="crm-pairs" key={i}>
                  <Field title="Работа" name={'work' + i} required />
                  <Field title="Материалы" name={'materials' + i} required />
                  <Field
                    title="Количество"
                    type="number"
                    min={1}
                    name={'quantity' + i}
                    defaultValue={1}
                    required
                  />
                  <Field
                    title="Цена за единицу"
                    type="number"
                    min={0}
                    step="0.01"
                    name={'price' + i}
                    required
                  />
                </div>
              ))}
              <div>
                <button type="button" onClick={() => resize(count + 1)}>
                  + Добавить позицию
                </button>
                {count > 1 && (
                  <button type="button" onClick={() => resize(count - 1)}>
                    Удалить последнюю
                  </button>
                )}
              </div>
              <div className="crm-pairs">
                <Field title="Валюта" name="currency" defaultValue="RUB" pattern="[A-Z]{3}" required />
                <Field title="Длительность, мин" name="duration" type="number" min={1} required />
              </div>
              <Field title="Предложение действует до" type="datetime-local" name="until" required />
              <Field title="Завершить до" type="datetime-local" name="finish" required />
            </Form>
          )}
        </div>
      </div>
    </>
  )
}
export function QuoteSummary({ q }: { q: Quote }) {
  return (
    <>
      <h2>
        Версия {q.number}　 /　 {label(q.status)}
      </h2>
      <p>{q.applicability}</p>
      {q.lines.map((l, i) => (
        <div className="crm-list" key={i}>
          <span>
            {l.work}
            <small>{l.materials}</small>
          </span>
          <span>
            {l.quantity} × {l.unitPrice}
          </span>
        </div>
      ))}
      <h2>
        Итого　{q.total} {q.currency}
      </h2>
      <p>
        {q.durationMinutes} мин. Завершить до {stamp(q.finishBy)}
      </p>
      {q.status === 'offered' && <small>Действует до {stamp(q.validUntil)}</small>}
    </>
  )
}
function Version({
  q,
  version,
  id,
  route,
  refresh,
}: {
  q: Quote
  version: number
  id: number
  route: string
  refresh: () => void
}) {
  const options = { params: { id } },
    number = q.number
  return (
    <section className="crm-version">
      <QuoteSummary q={q} />
      {q.status === 'offered' && (
        <>
          <Form
            action="Зафиксировать ответ"
            submit={async (d) => {
              await api(
                'POST /requests/{id}/quotes/decisions',
                {
                  version,
                  number,
                  decision: str(d, 'decision'),
                  channel: str(d, 'channel'),
                  evidence: str(d, 'evidence'),
                  identityConfirmed: d.has('identity'),
                  termsConfirmed: d.has('terms'),
                  applicabilityChecked: d.has('applicability'),
                  planConfirmed: d.has('plan'),
                },
                options,
              )
              refresh()
            }}
          >
            <label>
              Ответ клиента
              <select required name="decision">
                <option value="">Выберите ответ</option>
                <option value="accept">Принял</option>
                <option value="decline">Отказался</option>
              </select>
            </label>
            <label>
              Канал
              <select name="channel">
                <option value="phone">Звонок</option>
                <option value="chat">Чат</option>
                <option value="in_person">В студии</option>
              </select>
            </label>
            <Field title="Подтверждение ответа" name="evidence" required />
            <Check name="identity">Личность проверена</Check>
            <Check name="terms">Условия переданы</Check>
            <Check name="applicability">Применимость проверена</Check>
            <Check name="plan" optional>
              План работ подтверждён
            </Check>
          </Form>
        </>
      )}
      {q.status === 'accepted' && (
        <Link className="crm-btn" to={route + '/booking?quote=' + number}>
          Записать на работу
        </Link>
      )}
      {['offered', 'accepted'].includes(q.status) && (
        <details>
          <summary>{q.status === 'offered' ? 'Отозвать предложение' : 'Прекратить смету'}</summary>
          <Form
            action="Подтвердить"
            submit={async (d) => {
              const reason = str(d, 'reason')
              if (q.status === 'offered')
                await api('POST /requests/{id}/quotes/withdraw', { version, number, reason }, options)
              else
                await api(
                  'POST /requests/{id}/quotes/terminate',
                  { version, number, reason, clientAgreed: d.has('consent'), settled: d.has('settled') },
                  options,
                )
              refresh()
            }}
          >
            <Field title="Причина" name="reason" required />
            {q.status === 'accepted' && (
              <>
                <Check name="consent">Клиент согласен</Check>
                <Check name="settled">Обязательства урегулированы</Check>
              </>
            )}
          </Form>
        </details>
      )}
    </section>
  )
}
