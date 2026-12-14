import { Action } from '../ui/Controls'
import { Link } from 'react-router'
import { catalog } from '../catalog'
import { useBooking } from '../booking'
import { HomeDetails } from './HomeDetails'
import { Photo } from '../ui/Photo'
import mobile from '../assets/mobile.webp'
import desktop from '../assets/desktop.webp'
import styles from './Home.module.css'

const goals = [
  { label: 'Защитить кузов', title: 'Защита', group: 'Защита', photo: 2 },
  { label: 'Вернуть блеск', title: 'Блеск', group: 'Восстановление', photo: 4 },
  { label: 'Изменить вид', title: 'Стиль', group: 'Стайлинг', photo: 5 },
]

export default function Home() {
  const { update, form } = useBooking()
  const goal = goals.find(item => item.label === form.topic) ?? goals[0]!
  return (
    <>
      <title>Детейлинг и стайлинг Mercedes-Benz — Infinity Tsukuyomi</title>
      <div className={styles.opening}>
        <div className={styles.scene}>
          <section className={styles.hero}>
            <picture className={styles.heroImage}>
              <source media="(max-width: 599px)" srcSet={mobile} width="1080" height="2340" />
              <img alt="" src={desktop} width="1920" height="1080" fetchPriority="high" />
            </picture>
            <h1>Детейлинг и стайлинг Mercedes-Benz</h1>
            <div className={styles.heroButtons}>
              <Action to="#choice">Выбрать услугу</Action>
              <Action to="/works" variant="outline">Наши работы</Action>
            </div>
          </section>
          <div className={styles.reflections}>
            <Photo sheet="studio" index={0} />
            <Photo sheet="studio" index={1} />
          </div>
        </div>
      </div>
      <section id="choice" className="paper">
        <div className={styles.banner}>
          {goals.map(item => (
            <div key={item.title} data-light={item.photo === 2} aria-hidden={item !== goal}>
              <Photo sheet={item.photo === 2 ? 'studio' : 'finish'} index={item.photo} />
              <strong>{item.title}</strong>
            </div>
          ))}
        </div>
        <div className={`container ${styles.choice}`}>
          <h2 className="heading">Что хотите изменить?</h2>
          <div className="tabs" role="group" aria-label="Задача">
            {goals.map(item => (
              <button key={item.title} aria-pressed={goal === item} onClick={() => {
                update({ topic: item.label, serviceId: '', variantIds: [], projectId: '' })
              }}>
                {item.label}
              </button>
            ))}
          </div>
          <nav key={goal.title} aria-label="Подходящие услуги" className={styles.matches}>
            {catalog.filter(item => item.group === goal.group).map(item =>
              <Link key={item.id} to={item.path}>{item.title}<span aria-hidden="true">↗</span></Link>)}
          </nav>
        </div>
      </section>
      <HomeDetails />
    </>
  )
}
