import { usePageLocation } from '../navigation'
import { Link } from 'react-router'
import { catalog } from '../catalog'
import { concepts } from '../content'
import { useBooking } from '../booking'
import { Action } from '../ui/Controls'
import { Photo } from '../ui/Photo'
import { Faq } from '../ui/Faq'
import styles from './Service.module.css'

export default function Service() {
  const { pathname, state } = usePageLocation()
  const service = catalog.find(item => item.path === pathname.replace(/\/$/, ''))!
  const { form, selectService, toggleVariant } = useBooking()
  const selected = form.serviceId === service.id ? form.variantIds : []
  const labels = service.variants.filter(item => selected.includes(item.code)).map(item => item.label)
  const example = service.variants.find(item => item.code === (selected.at(-1) ?? service.example))!
  const group = state?.group
  const back = group && group !== 'Все' ? '/services?group=' + encodeURIComponent(group) : '/services'
  const project = concepts.find(item => item.serviceId === (service.id === 'vinyl' ? 'chrome-delete' : service.id))
  const estimate = (
    <Action to="/request" onClick={() => selectService(service.id, selected)}>Узнать стоимость</Action>
  )
  const stepSheet = (['steps', 'steps2', 'steps3'] as const)[Math.floor(service.index / 2)]!

  return (
    <>
      <title>{service.title + ' — Infinity Tsukuyomi'}</title>
      <section className={`container ${styles.service}`}>
        <div className={styles.intro}>
          <Link className="text-link" to={back}>Все услуги</Link>
          <h1>{service.title}</h1>
          <p>{service.question}</p>
        </div>
        <div className={styles.servicePhoto}>
          <Photo sheet={service.id === 'vinyl' ? 'catalog' : 'services'} index={service.index} />
        </div>
        <div className={styles.serviceLinks}>
          {estimate}
          <Link className="text-link" to={'/works?service=' + service.id}>Работы студии</Link>
        </div>
      </section>
      <section className="paper">
        <div className={`container ${styles.options}`}>
          <h2 className="heading">Что входит в работу</h2>
          <div className="tabs" role="group" aria-label="Выберите пожелание">
            {service.variants.map(item => (
              <button key={item.code} aria-pressed={selected.includes(item.code)}
                className={item === example ? styles.example : undefined}
                onClick={() => toggleVariant(service.id, item.code, service.multiple)}>
                {item.label}
              </button>
            ))}
          </div>
          <p aria-live="polite">{example.text}</p>
          <div className={styles.selection}>
            {selected.length ? (
              <>
                <strong>Ваше пожелание · {labels.join(', ')}</strong>
                <button className="text-link" onClick={() => selectService(service.id)}>Убрать</button>
              </>
            ) : <span>Выберите вариант, чтобы добавить пожелание к заявке.</span>}
          </div>
          <h2 className="heading">Этапы работы</h2>
          <div className={styles.steps}>
            {service.steps.map((step, index) => (
              <figure key={step}>
                <Photo sheet={stepSheet} index={service.index % 2 * 3 + index} />
                <figcaption>{step}</figcaption>
              </figure>
            ))}
          </div>
          <h2 className="heading">Стоимость после оценки</h2>
          <p>На оценку влияют {service.price.charAt(0).toLowerCase() + service.price.slice(1)}</p>
          <strong>Срок уточним после осмотра</strong>
        </div>
        {project && (
          <Link className={styles.serviceProject} to={'/works/' + project.id} state={{ source: service.id }}>
            <div>
              <small>Концепт проекта{service.id === 'vinyl' && ' · Антихром'}</small>
              <h2>{project.model} · {project.title}</h2>
              <span className="text-link">Смотреть проект</span>
            </div>
            <Photo sheet="finish" index={[0, 0, 1, 0, 2, 3][service.index]!} />
          </Link>
        )}
        <div className="container"><Faq items={service.faq} /></div>
      </section>
      <div className={styles.estimate}>
        <h2>Обсудим ваш автомобиль?</h2>
        {estimate}
      </div>
    </>
  )
}
