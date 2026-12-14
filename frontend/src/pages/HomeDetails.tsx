import { useState } from 'react'
import { Link } from 'react-router'
import { concepts } from '../content'
import { Action } from '../ui/Controls'
import { Photo } from '../ui/Photo'
import { Faq } from '../ui/Faq'
import styles from './HomeDetails.module.css'

const questions = [
  ['Как узнать стоимость?', 'Для предварительной оценки укажите модель и опишите задачу. Точный объем работ мастер согласует с вами после осмотра.'],
  ['Сколько времени займут работы?', 'Срок зависит от состояния автомобиля и выбранных зон. Его согласуем до начала работ.'],
  ['Как подготовить автомобиль?', 'Для детейлинга салона уберите личные вещи. Подготовку кузова перед полировкой или оклейкой обсудим при записи.'],
  ['Как ухаживать за кузовом?', 'Уход зависит от покрытия. При выдаче мастер объяснит, когда можно мыть автомобиль и какие средства подойдут.'],
] as const

export function HomeDetails() {
  const [split, setSplit] = useState(50)
  return (
    <>
      <section className={styles.featured} aria-label="Работы студии">
        {concepts.map((concept, i) => (
          <Link to={'/works/' + concept.id} key={concept.id}>
            <Photo sheet="cars" index={i} />
            <div>
              <small>Концепт проекта</small>
              <h2>{concept.model} · {['Антихром', 'Полировка', 'Защита передней части'][i]}</h2>
              <span className="text-link">Смотреть проект</span>
            </div>
          </Link>
        ))}
      </section>
      <div className={styles.allWorks}><Link className="text-link" to="/works">Все работы</Link></div>
      <div className="paper">
        <div className="container">
          <section className={styles.inspection}>
            <div className={styles.compare}>
              <Photo sheet="s-class" index={4} />
              <div style={{ clipPath: 'inset(0 ' + (100 - split) + '% 0 0)' }}>
                <Photo sheet="s-class" index={2} />
              </div>
              <span>До</span><span>После</span>
              <i style={{ left: split + '%' }} aria-hidden="true" />
              <input aria-label="Сравнить до и после" type="range" min="0" max="100"
                value={split} onChange={event => setSplit(event.target.valueAsNumber)} />
            </div>
            <div>
              <h2 className="heading">Посмотрите на отражение</h2>
              <p>Обратите внимание на ореол вокруг лампы.</p>
              <small>Иллюстрация на примере концепта S-Класса</small>
            </div>
          </section>
          <section className={styles.inspection}>
            <Photo sheet="cars" index={3} />
            <div>
              <h2 className="heading">Что покажет осмотр кузова?</h2>
              <h3>Мелкие круги вокруг блика</h3>
              <p>На небольшом участке проверим, как полировка убирает следы мойки.</p>
              <h3>Сколы на капоте</h3>
              <p>Пленка не скроет сколы. Сначала оценим, нужна ли локальная подкраска.</p>
              <h3>Частые поездки по трассе</h3>
              <p>Если лак цел, можно закрыть пленкой только бампер, капот и зеркала.</p>
              <Link className="text-link" to="/studio">О студии</Link>
            </div>
          </section>
          <Faq items={questions} />
        </div>
      </div>
      <div className={styles.closing}>
        <Photo sheet="studio" index={3} />
        <p>Что хотите сделать?</p>
        <Action to="/request">Записаться</Action>
      </div>
    </>
  )
}
