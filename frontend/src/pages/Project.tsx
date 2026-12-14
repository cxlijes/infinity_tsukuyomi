import { usePageLocation } from '../navigation'
import { useRef, useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { getService } from '../catalog'
import { concepts } from '../content'
import { useBooking } from '../booking'
import { Photo } from '../ui/Photo'
import styles from './Project.module.css'

export default function Project() {
  const { pathname, state } = usePageLocation()
  const navigate = useNavigate()
  const index = concepts.findIndex(item => '/works/' + item.id === pathname.replace(/\/$/, ''))
  const project = concepts[index]!
  const next = concepts[(index + 1) % concepts.length]!
  const service = getService(project.serviceId)!
  const { form, update } = useBooking()
  const gallery = useRef<HTMLDialogElement>(null)
  const confirm = useRef<HTMLDialogElement>(null)
  const [frame, setFrame] = useState(0)
  const start = useRef(0)
  const title = project.model + ' · ' + service.title
  const captions = [title, ...project.captions, project.title]
  function move(delta: number) {
    setFrame(current => (current + delta + captions.length) % captions.length)
  }
  function show(n: number) {
    setFrame(n)
    gallery.current?.showModal()
  }
  const previous = getService(form.serviceId || state?.source)
  function request(id: string) {
    update({ serviceId: id, projectId: project.id, variantIds: form.serviceId === id ? form.variantIds : [], topic: '' })
    confirm.current?.close()
    void navigate('/request')
  }

  return (
    <article>
      <title>{title + ' — Infinity Tsukuyomi'}</title>
      <div className={styles.projectHero}>
        <button className={styles.cover} onClick={() => show(0)} aria-label="Открыть галерею">
          <Photo sheet={project.id} index={1} />
        </button>
        <Link className="text-link" to={state?.filters ? '/works?' + state.filters : '/works'}>← Все работы</Link>
        <div><small>Концепт проекта</small><h1 className="heading">{title}</h1></div>
      </div>
      <div className="paper">
        <div className={`container ${styles.story}`}>
          <h2 className="heading">{project.title}</h2>
          <div className={styles.columns}>
            {['Задача владельца', 'Исходное состояние', 'Состав работ'].map((name, i) => (
              <div key={name}><h3>{name}</h3><p>{project.story[i]}</p></div>
            ))}
          </div>
          <Link className="text-link" to={service.path}>{service.title}</Link>
          <div className={styles.columns}>
            {project.captions.map((text, i) => (
              <button key={text} onClick={() => show(i + 1)}>
                <Photo sheet={project.id} index={i + 2} />
                {text}
              </button>
            ))}
          </div>
        </div>
      </div>
      <button className={styles.finalPhoto} onClick={() => show(4)} aria-label="Открыть итоговое фото">
        <Photo sheet={project.id} index={5} />
      </button>
      <div className={`container ${styles.projectEnd}`}>
        <button className="button" onClick={() => previous && previous.id !== project.serviceId
          ? confirm.current?.showModal() : request(project.serviceId)}>Хочу похожий результат</button>
        <Link to={'/works/' + next.id}>
          <small>Следующий проект</small>
          <span>{next.model} · {next.title}<span aria-hidden="true">→</span></span>
        </Link>
      </div>
      <dialog className={styles.transfer} ref={confirm} aria-label="Выбор услуги">
        <h2>Изменить услугу?</h2>
        <p>В этом проекте показана услуга «{service.title}». Какую услугу указать в заявке?</p>
        <button className="button" onClick={() => request(project.serviceId)}>Выбрать «{service.title}»</button>
        {previous && <button className="text-link" onClick={() => request(previous.id)}>Оставить «{previous.title}»</button>}
        <button onClick={() => confirm.current?.close()}>Отмена</button>
      </dialog>
      <dialog ref={gallery} className={styles.gallery} aria-label="Галерея проекта"
        onKeyDown={e => {
          if (e.key === 'ArrowLeft') move(-1)
          if (e.key === 'ArrowRight') move(1)
        }}
        onTouchStart={e => { start.current = e.touches[0]!.clientX }}
        onTouchEnd={e => {
          const delta = start.current - e.changedTouches[0]!.clientX
          if (Math.abs(delta) > 48) move(Math.sign(delta))
        }}>
        <div>
          <span aria-live="polite">{frame + 1} / {captions.length}</span>
          <button onClick={() => gallery.current?.close()} aria-label="Закрыть галерею">×</button>
        </div>
        <Photo sheet={project.id} index={frame + 1} fit="meet" />
        <div>
          <button onClick={() => move(-1)} aria-label="Предыдущий кадр">←</button>
          <p aria-live="polite">{captions[frame]}</p>
          <button onClick={() => move(1)} aria-label="Следующий кадр">→</button>
        </div>
      </dialog>
    </article>
  )
}
