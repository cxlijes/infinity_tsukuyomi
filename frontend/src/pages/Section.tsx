import { Link, useLocation } from 'react-router'
import { pages, projects, services } from '../site'
import { Action } from '../ui/Controls'
import styles from './Section.module.css'

export default function Section() {
  const { pathname } = useLocation()
  const path = pathname.replace(/\/$/, '')
  const title = pages[path as keyof typeof pages]
  const entries = path === '/services' ? services : path === '/works' ? projects : null
  return (
    <section className={styles.page}>
      <title>{title + ' — Infinity Tsukuyomi'}</title>
      <meta name="robots" content="noindex" />
      <h1>{title}</h1>
      {entries ? (
        <nav aria-label={title}>
          {Object.entries(entries).map(([to, name]) =>
            <Link key={to} to={to}>{name}<span aria-hidden="true">↗</span></Link>)}
        </nav>
      ) : (
        <p>{path.startsWith('/request')
          ? 'Прием заявок на сайте пока закрыт.'
          : 'Раздел готовится к публикации.'}</p>
      )}
      <Action to="/" variant="outline">На главную</Action>
    </section>
  )
}
