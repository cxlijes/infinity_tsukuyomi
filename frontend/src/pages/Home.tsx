import { Action } from '../ui/Controls'
import mobile from '../assets/mobile.webp'
import desktop from '../assets/desktop.webp'
import styles from './Home.module.css'

export default function Home() {
  return (
    <>
      <title>Детейлинг и стайлинг Mercedes-Benz — Infinity Tsukuyomi</title>
      <section className={styles.hero}>
        <picture className={styles.scene}>
          <source media="(max-width: 599px)" srcSet={mobile} />
          <img alt="" src={desktop} fetchPriority="high" />
        </picture>
        <h1>Детейлинг и стайлинг Mercedes-Benz</h1>
        <div className={styles.actions}>
          <Action to="/services">Выбрать услугу</Action>
          <Action to="/works" variant="outline">Наши работы</Action>
        </div>
      </section>
    </>
  )
}
