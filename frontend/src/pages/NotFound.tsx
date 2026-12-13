import { Action } from '../ui/Controls'
import styles from './Section.module.css'

export default function NotFound() {
  return (
    <section className={styles.page}>
      <title>404 — Infinity Tsukuyomi</title>
      <meta name="robots" content="noindex" />
      <h1>Страница не найдена</h1>
      <Action to="/">На главную</Action>
    </section>
  )
}
