import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { useBooking } from '../booking'
import { catalog, getService } from '../catalog'
import { TextField } from '../ui/Controls'
import { concepts } from '../content'
import { Photo } from '../ui/Photo'
import styles from './Request.module.css'

function validPhone(value: string) {
  const clean = value.trim().replace(/[\s()-]/g, '')
  if (/^(\+?7|8)\d{10}$/.test(clean)) return true
  return /^\+[1-689]\d{7,14}$/.test(clean)
}

export default function Request() {
  const { form, update, selectService, toggleVariant, setReview } = useBooking()
  const service = getService(form.serviceId)
  const [submitted, setSubmitted] = useState(false)
  const concept = concepts.find(item => item.id === form.projectId)
  const navigate = useNavigate()
  const phoneError = !validPhone(form.phone)

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSubmitted(true)
    if (phoneError || !form.consent) {
      event.currentTarget.querySelector<HTMLInputElement>(phoneError ? 'input[type=tel]' : 'input[type=checkbox][required]')?.focus()
      return
    }
    setReview(true)
    void navigate('/request/receipt')
  }

  return (
    <section className={styles.request}>
      <title>Запись в студию — Infinity Tsukuyomi</title>
      <meta name="robots" content="noindex" />
      <div className={styles.requestIntro}>
        <h1 className="heading">Запись в студию</h1>
        <p>Укажите, что хотите изменить. Проверьте детали перед согласованием визита.</p>
        {service && <div className={styles.requestPhoto}><Photo sheet="catalog" index={service.index} /></div>}
      </div>
      <div className={`paper ${styles.requestBody}`}>
        <form onSubmit={submit} noValidate autoComplete="off">
          <fieldset>
            <label>
              Что вас интересует?
              <select value={form.serviceId} onChange={event => selectService(event.target.value)}>
                <option value="">Нужна консультация</option>
                {catalog.map(item => <option value={item.id} key={item.id}>{item.title}</option>)}
              </select>
            </label>
            {concept && (
              <div className={styles.reference}>
                <Link className="text-link" to={'/works/' + concept.id}>{concept.model} · {concept.title}</Link>
                <button type="button" className="text-link" onClick={() => update({ projectId: '' })}>Убрать пример</button>
              </div>
            )}
            {form.topic && (
              <div className={styles.reference}>
                <span>Тема · {form.topic}</span>
                <button type="button" className="text-link" onClick={() => update({ topic: '' })}>Убрать</button>
              </div>
            )}
            {service?.multiple ? (
              <div role="group" aria-label="Пожелания">
                <strong>Пожелания · необязательно</strong>
                {service.variants.map(item => (
                  <label key={item.code} className={styles.agreement}>
                    <input type="checkbox" checked={form.variantIds.includes(item.code)}
                      onChange={() => toggleVariant(service.id, item.code, true)} />
                    {item.label}
                  </label>
                ))}
              </div>
            ) : service && (
              <div className={styles.preference}>
                <label>
                  Пожелание · необязательно
                  <select value={form.variantIds[0] ?? ''} onChange={event => update({ variantIds: event.target.value ? [event.target.value] : [] })}>
                    <option value="">Без пожелания</option>
                    {service.variants.map(item => <option key={item.code} value={item.code}>{item.label}</option>)}
                  </select>
                </label>
                {form.variantIds.length > 0 && <button className="text-link" type="button" onClick={() => update({ variantIds: [] })}>Убрать</button>}
              </div>
            )}
            <TextField label="Ваш Mercedes · необязательно" placeholder="Модель и год"
              value={form.vehicleText} onChange={e => update({ vehicleText: e.target.value })} />
            <label>Комментарий · необязательно
              <textarea rows={3} placeholder="Что хотелось бы изменить?" value={form.comment}
                onChange={e => update({ comment: e.target.value })} />
            </label>
            <TextField label="Ваше имя · необязательно" placeholder="Имя" value={form.name}
              onChange={e => update({ name: e.target.value })} />
            <TextField label="Телефон *" type="tel" placeholder="Номер с кодом страны" required
              value={form.phone} onChange={e => update({ phone: e.target.value })}
              error={submitted && phoneError ? 'Проверьте номер вместе с кодом страны' : undefined} />
            <div>
              <label className={styles.agreement}>
                <input type="checkbox" required checked={form.consent}
                  aria-invalid={submitted && !form.consent}
                  aria-describedby={submitted && !form.consent ? 'consent-error' : undefined}
                  onChange={e => update({ consent: e.target.checked })} />
                Даю согласие на обработку персональных данных *
              </label>
              {submitted && !form.consent && <p id="consent-error" role="alert">Подтвердите согласие</p>}
            </div>
            <div className={styles.documents}>
              <Link className="text-link" to="/consent">Текст согласия</Link>
              <Link className="text-link" to="/privacy">Политика конфиденциальности</Link>
            </div>
            <button type="submit" className="button">Проверить заявку</button>
            <p>* Обязательные поля. Данные остаются в этой вкладке.</p>
          </fieldset>
        </form>
      </div>
    </section>
  )
}
