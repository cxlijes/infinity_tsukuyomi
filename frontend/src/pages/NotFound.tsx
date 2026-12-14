import { Link } from 'react-router'
import { Action } from '../ui/Controls'
import { Photo } from '../ui/Photo'
import styles from './Section.module.css'

export default function NotFound() {
  return (
    <section className={styles.missing}>
      <title>404 — Infinity Tsukuyomi</title>
      <meta name="robots" content="noindex" />
      <Photo sheet="workshop" index={2} />
      <div>
        <h1>404</h1>
        <p>Такой страницы нет</p>
        <Action to="/">На главную</Action>
        <Link className="text-link" to="/services">Все услуги</Link>
      </div>
    </section>
  )
}
