import { useState } from 'react'
import { Link } from 'react-router'
import { api, type Delivery } from './api'
import { Check, Field, Form, instant, label, stamp, str, useLoad } from './shared'

export function Deliveries() {
  const { value, status, refresh } = useLoad(() => api('GET /deliveries', undefined))
  const [message, show] = useState('')
  return (
    <section>
      <h2>Уведомления клиентам{value && '　' + value.length}</h2>
      {status}
      {message && <p role="status">{message}</p>}
      {value && !value.length && <p>Нет ожидающих уведомлений</p>}
      {value?.map((item) => (
        <details key={item.id + '/' + item.version}>
          <summary>
            № {item.requestId}　{label(item.topic)}
            <small className={item.needsReconciliation ? 'urgent' : ''}>
              {label(item.status)} · {stamp(item.dueAt)}
            </small>
          </summary>
          <DeliveryAction
            item={item}
            done={(action) => {
              const messages: Record<string, string> = {
                begin: 'Звонок начат. Зафиксируйте результат после разговора.',
                retry: 'Повторный звонок запланирован.',
                unknown: 'Перед повтором сверьте результат звонка.',
                failed: 'Зафиксирована неудачная попытка.',
                skipped: 'Уведомление пропущено.',
                delivered: 'Клиент уведомлён.',
              }
              show('№ ' + item.requestId + ' · ' + messages[action])
              refresh()
            }}
          />
        </details>
      ))}
    </section>
  )
}

function DeliveryAction({ item, done }: { item: Delivery; done: (action: string) => void }) {
  const [action, choose] = useState('')
  const started = item.status === 'attempting' || item.status === 'unknown'
  const root = '/crm/requests/' + item.requestId
  return (
    <Form
      action={action === 'begin' ? 'Начать звонок' : 'Сохранить результат'}
      submit={async (data) => {
        const selected = str(data, 'action')
        await api(
          'POST /deliveries/{deliveryId}',
          {
            version: item.version,
            action: selected,
            attemptId: item.attemptId,
            contactChecked: data.has('contact'),
            reconciled: data.has('reconciled'),
            retryAt: instant(data, 'retryAt'),
          },
          { params: { deliveryId: item.id } },
        )
        done(selected === 'skip' ? 'skipped' : selected)
      }}
    >
      <Link to={root}>Открыть заявку № {item.requestId} →</Link>
      {item.contactCurrent && <CallContact id={item.requestId} />}
      {item.expiresAt && <span>Актуально до {stamp(item.expiresAt)}</span>}
      {!item.contactCurrent && (
        <Link className="urgent" to={root + '/customer'}>
          Контакт недоступен. Проверить данные →
        </Link>
      )}
      {started && <span>Попытка № {item.attempts}</span>}
      {item.needsReconciliation && <Check name="reconciled">Сверил результат предыдущей попытки</Check>}
      <label>
        {started ? 'Результат звонка' : 'Действие'}
        <select name="action" value={action} onChange={(e) => choose(e.target.value)} required>
          <option value="">Выберите действие</option>
          {started ? (
            <>
              <option value="delivered">Клиент уведомлён</option>
              <option value="failed">Не доставлено, завершить</option>
              {item.status !== 'unknown' && <option value="unknown">Исход неизвестен</option>}
              {item.canRetry && item.contactCurrent && <option value="retry">Запланировать повтор</option>}
            </>
          ) : (
            <>
              <option value="begin" disabled={!item.contactCurrent || !item.due}>
                Начать звонок
              </option>
              <option value="skip">Пропустить уведомление</option>
            </>
          )}
        </select>
      </label>
      {action === 'begin' && <Check name="contact">Проверил номер и актуальность уведомления</Check>}
      {action === 'skip' && <Check name="skip">Подтверждаю пропуск уведомления</Check>}
      {action === 'retry' && <Field type="datetime-local" title="Следующий звонок" name="retryAt" required />}
    </Form>
  )
}

function CallContact({ id }: { id: number }) {
  const [visible, show] = useState(false)
  return (
    <div>
      <button type="button" aria-expanded={visible} onClick={() => show(!visible)}>
        {visible ? 'Скрыть телефон' : 'Показать телефон'}
      </button>
      {visible && <Phone id={id} />}
    </div>
  )
}

function Phone({ id }: { id: number }) {
  const { value, status } = useLoad(() => api('GET /requests/{id}/contact', undefined, { params: { id } }))
  return status ?? <p>{value?.phone ?? 'Телефон недоступен'}</p>
}
