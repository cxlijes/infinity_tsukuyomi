import { useFilters } from '../navigation'
import { useState } from 'react'
import { Link } from 'react-router'
import { catalog } from '../catalog'
import { useBooking } from '../booking'
import { Action } from '../ui/Controls'
import { Photo } from '../ui/Photo'
import styles from './Catalog.module.css'

const filters = ['Все', 'Защита', 'Восстановление', 'Стайлинг', 'Салон']

export default function Catalog() {
  const [params, setParams] = useFilters()
  const { selectService } = useBooking()
  const group = params.get('group') ?? ''
  const active = filters.includes(group) ? group : 'Все'
  const items = catalog.filter(item => active === 'Все' || item.group === active)
  const [preview, setPreview] = useState(0)
  const current = items.find(item => item.index === preview) ?? items[0]!

  return (
    <>
      <title>Услуги для Mercedes-Benz — Infinity Tsukuyomi</title>
      <section className="paper">
        <div className={`container ${styles.catalog}`}>
          <h1>Услуги для Mercedes-Benz</h1>
          <p>Выберите задачу или расскажите, что вас беспокоит.</p>
          <div className={styles.filters} role="group" aria-label="Фильтр услуг">
            {filters.map(name => (
              <button key={name} aria-pressed={name === active} onClick={() => {
                setPreview(0)
                setParams(name === 'Все' ? {} : { group: name }, { preventScrollReset: true, replace: true })
              }}>{name}</button>
            ))}
          </div>
          <div className={styles.catalogBody}>
            <nav aria-label="Услуги">
              {items.map(item => (
                <Link key={item.id} to={item.path} state={{ group: active }}
                  onFocus={() => setPreview(item.index)} onMouseEnter={() => setPreview(item.index)}
                  className={item === current ? styles.highlight : undefined}>
                  <span className={styles.thumbnail}><Photo sheet="catalog" index={item.index} /></span>
                  <span><strong>{item.title}</strong><small>{item.description}</small></span>
                </Link>
              ))}
            </nav>
            <div className={styles.catalogPhoto}><Photo sheet="catalog" index={current.index} /></div>
          </div>
        </div>
      </section>
      <div className={styles.consult}>
        <h2>Не уверены в выборе?</h2>
        <Action to="/request" onClick={() => selectService('')}>Нужна консультация</Action>
      </div>
    </>
  )
}
