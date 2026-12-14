import { Link } from 'react-router'
import { Photo } from '../ui/Photo'
import { Action } from '../ui/Controls'
import styles from './Studio.module.css'

const scenes = [
  ['Приемка', 'Вместе с владельцем отмечаем на фото рамки окон G-Класса и детали, которые останутся в хроме.'],
  ['Осмотр под светом', 'Мастер ведет свет вдоль рамки и проверяет, нет ли сколов или отслоений на кромках.'],
  ['Оклейка', 'Подгоняем пленку в углах и следим за тем, чтобы у уплотнителя не осталось складок.'],
  ['Перед выдачей', 'Открываем двери, проверяем стыки и показываем владельцу, как ухаживать за пленкой.'],
]
export default function Studio() {
  return (
    <>
      <title>Студия — Infinity Tsukuyomi</title>
      <div className={styles.studioHero}>
        <Photo sheet="workshop" index={0} />
        <h1>Студия</h1>
      </div>
      <section className="paper">
        <div className={`container ${styles.studio}`}>
          <p>Мы занимаемся детейлингом и стайлингом Mercedes-Benz. Перед работой смотрим, как свет ложится на лак, проверяем кромки и вместе выбираем, какие детали стоит изменить.</p>
          <h2 className="heading">Один автомобиль в студии</h2>
          <div className={styles.scenes}>
            {scenes.map(([name, text], index) => (
              <figure key={name}>
                <Photo sheet="day" index={index} />
                <figcaption><h3>{name}</h3>{text}</figcaption>
              </figure>
            ))}
          </div>
        </div>
      </section>
      <section className={`container ${styles.terms}`}>
        <h2 className="heading">Что согласуем до начала работ</h2>
        <dl>
          <div><dt>Состав</dt><dd>Какие детали обрабатываем, что сохраняем и какой материал используем.</dd></div>
          <div><dt>Цена и срок</dt><dd>Сколько стоят согласованные работы и когда можно забрать машину.</dd></div>
          <div><dt>Изменения</dt><dd>Если при осмотре обнаружится еще один дефект, обсудим его отдельно. Дополнительные работы начнем только с вашего согласия.</dd></div>
        </dl>
        <Action to="/request">Записаться</Action>
        <Link className="text-link" to="/contacts">Как добраться</Link>
      </section>
    </>
  )
}
