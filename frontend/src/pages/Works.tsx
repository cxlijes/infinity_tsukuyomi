import { useFilters } from '../navigation'
import { useRef, useState } from 'react'
import { Link } from 'react-router'
import { catalog, getService } from '../catalog'
import { concepts } from '../content'
import { Photo } from '../ui/Photo'
import styles from './Works.module.css'

type Filter = { model: string; service: string }

function Filters({ value, change }: { value: Filter; change: (filter: Filter) => void }) {
  return (
    <div className={styles.workFilters}>
      <select aria-label="Модель" value={value.model} onChange={e => change({ ...value, model: e.target.value })}>
        <option value="">Все модели</option>
        {concepts.map(item => <option key={item.id} value={item.id}>{item.model}</option>)}
      </select>
      <select aria-label="Услуга" value={value.service} onChange={e => change({ ...value, service: e.target.value })}>
        <option value="">Все услуги</option>
        {catalog.map(item => <option key={item.id} value={item.id}>{item.title}</option>)}
      </select>
    </div>
  )
}

const empty = { model: '', service: '' }

export default function Works() {
  const [params, setParams] = useFilters()
  const applied = { model: params.get('model') ?? '', service: params.get('service') ?? '' }
  const [draft, setDraft] = useState(applied)
  const panel = useRef<HTMLDialogElement>(null)
  const count = Object.values(applied).filter(Boolean).length
  function apply(filter: Filter) {
    const next = new URLSearchParams()
    if (filter.service) next.set('service', filter.service)
    if (filter.model) next.set('model', filter.model)
    setParams(next, { preventScrollReset: true, replace: true })
  }
  const matches = concepts.filter(item =>
    (!applied.model || item.id === applied.model) && (!applied.service || item.serviceId === applied.service))

  return (
    <section className="paper">
      <title>Работы студии — Infinity Tsukuyomi</title>
      <div className={`container ${styles.works}`}>
        <h1>Работы студии</h1>
        <Filters value={applied} change={apply} />
        <button className={`button ${styles.filterButton}`} onClick={() => {
          setDraft(applied)
          panel.current?.showModal()
        }}>Фильтры{count > 0 && ' (' + count + ')'}</button>
        <dialog ref={panel} className={styles.filterPanel} aria-label="Фильтры">
          <div><h2>Фильтры</h2><button aria-label="Закрыть" onClick={() => panel.current?.close()}>×</button></div>
          <Filters value={draft} change={setDraft} />
          <button className="button" onClick={() => { apply(draft); panel.current?.close() }}>Показать</button>
          <button className="text-link" onClick={() => setDraft(empty)}>Сбросить</button>
        </dialog>
        {count > 0 && <button className="text-link" onClick={() => apply(empty)}>Сбросить фильтры</button>}
        {!matches.length && <p role="status">По этим параметрам нет работ. Попробуйте другую модель или услугу.</p>}
        <div className={styles.workList}>
          {matches.map(item => (
            <Link key={item.id} to={'/works/' + item.id} state={{ filters: params.toString() }}>
              <Photo sheet={item.id} index={0} />
              <small>Концепт проекта</small>
              <h2>{item.model} · {getService(item.serviceId)?.title}</h2>
              <span className="text-link">Смотреть проект</span>
            </Link>
          ))}
        </div>
      </div>
    </section>
  )
}
