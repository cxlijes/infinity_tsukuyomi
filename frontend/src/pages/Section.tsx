import { Link, useLocation } from 'react-router'
import { documents } from '../site'
import { policies } from '../studio'
import styles from './Section.module.css'

export default function Document() {
  const consent = useLocation().pathname.startsWith('/consent')
  const title = documents[consent ? '/consent' : '/privacy']
  const content = policies[consent ? 'consent' : 'privacy']
  const back = <Link className="text-link" to="/request">← Вернуться к форме</Link>

  return (
    <section className="paper">
      <article className={styles.document}>
        <title>{title + ' — Infinity Tsukuyomi'}</title>
        <meta name="robots" content="noindex" />
        {back}
        <h1 className="heading">{title}</h1>
        {content.revision && <p>Редакция от {content.revision}</p>}
        {!content.sections.length && (
          <p>{consent
            ? 'Отметка в форме используется только для проверки черновика. Заявка и согласие не передаются в студию.'
            : 'Данные формы остаются в памяти открытой страницы. Они удаляются при очистке черновика или перезагрузке страницы. Сайт не отправляет их в студию.'}</p>
        )}
        {!consent && content.sections.map(({ title }, i) => <a key={i} href={'#part-' + i}>{title}</a>)}
        {content.sections.map(({ title, text }, i) => (
          <section id={'part-' + i} key={i}>
            <h2>{title}</h2><p>{text}</p>
          </section>
        ))}
        {content.sections.length > 0 && back}
      </article>
    </section>
  )
}
