import { Link } from 'react-router'
import { useBooking, type Receipt as Confirmation } from '../booking'
import { getService } from '../catalog'
import { concepts } from '../content'
import { Action } from '../ui/Controls'
import styles from './Receipt.module.css'

export default function Receipt() {
  const { review, form, reset } = useBooking()
  const service = getService(form.serviceId)
  const variants = service?.variants.filter(item => form.variantIds.includes(item.code))
  const concept = concepts.find(item => item.id === form.projectId)
  return (
    <section className="paper">
      <title>Ваша заявка — Infinity Tsukuyomi</title>
      <meta name="robots" content="noindex" />
      <div className={styles.receipt}>
        <svg viewBox="0 0 40 40" width="60" height="60" aria-hidden="true">
          <path fill="var(--moon)" d="M14 1A20 20 0 1 0 39 32 21 21 0 0 1 14 1Z" />
        </svg>
        {review ? (
          <>
            <h1>Проверьте заявку</h1>
            <p>Это черновик. Данные не отправлены в студию. Время визита не назначено.</p>
            <dl>
              <div><dt>Услуга</dt><dd>{service?.title ?? 'Консультация'}</dd></div>
              {form.topic && <div><dt>Тема</dt><dd>{form.topic}</dd></div>}
              {!!variants?.length && <div><dt>Пожелание</dt><dd>{variants.map(item => item.label).join(', ')}</dd></div>}
              {concept && <div><dt>Пример</dt><dd>{concept.model} · {concept.title}</dd></div>}
              {form.vehicleText && <div><dt>Автомобиль</dt><dd>{form.vehicleText}</dd></div>}
              {form.comment && <div><dt>Комментарий</dt><dd>{form.comment}</dd></div>}
              {form.name && <div><dt>Имя</dt><dd>{form.name}</dd></div>}
              <div><dt>Телефон</dt><dd>{form.phone}</dd></div>
            </dl>
            <div className={styles.receiptLinks}>
              <Action to="/request">Изменить</Action>
              <Link className="text-link" to="/request" onClick={reset}>Очистить черновик</Link>
            </div>
          </>
        ) : (
          <>
            <h1>Нет подтверждения</h1>
            <p>В этом сеансе нет подтвержденной отправки.</p>
            <Action to="/request">К форме</Action>
          </>
        )}
      </div>
    </section>
  )
}

// Render only when the server returns a verified receipt in the original session.
export function Accepted({ receipt }: { receipt: Confirmation }) {
  return (
    <>
      <h1>Заявка принята</h1>
      <strong>№ {receipt.number}</strong>
      <p>Мы позвоним, чтобы уточнить детали. Визит еще не подтвержден.</p>
      <dl>
        <div><dt>Услуга</dt><dd>{receipt.summary.service ?? 'Консультация'}</dd></div>
        {!!receipt.summary.variants?.length && <div><dt>Пожелание</dt><dd>{receipt.summary.variants.join(', ')}</dd></div>}
        <div><dt>Ответ</dt><dd>По телефону</dd></div>
      </dl>
      <div className={styles.receiptLinks}>
        <Action to="/">На главную</Action>
        <Link className="text-link" to="/works">Посмотреть работы</Link>
      </div>
    </>
  )
}
