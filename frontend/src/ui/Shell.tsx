import { useEffect, useRef } from 'react'
import { Link, NavLink, useLocation } from 'react-router'
import { documents, navigation } from '../site'
import { Action } from './Controls'
import styles from './Shell.module.css'

function Brand() {
  return (
    <Link to="/" className={styles.brand} aria-label="Infinity Tsukuyomi — главная">
      <img src="/moon.svg" alt="" width="34" height="34" />
      <span>Infinity Tsukuyomi</span>
    </Link>
  )
}

function MenuLinks() {
  return Object.entries(navigation).map(([url, title]) =>
    <NavLink key={url} to={url}>{title}</NavLink>)
}

export function Header() {
  const menu = useRef<HTMLDialogElement>(null)
  const location = useLocation()
  useEffect(() => { menu.current?.close() }, [location])
  useEffect(() => {
    const wide = window.matchMedia('(min-width: 960px)')
    const close = () => menu.current?.close()
    wide.addEventListener('change', close)
    return () => wide.removeEventListener('change', close)
  }, [])

  return (
    <header className={styles.header}>
      <div className={styles.bar}>
        <Brand />
        <nav className={styles.desktop} aria-label="Главная навигация"><MenuLinks /></nav>
        <Action compact to="/request">Записаться</Action>
        <button className={styles.toggle} aria-label="Открыть меню" aria-haspopup="dialog"
          onClick={() => menu.current?.showModal()}>
          <svg width="24" height="16" viewBox="0 0 24 16" aria-hidden="true">
            <path d="M0 4h24M0 12h24" stroke="currentColor" strokeWidth="2" />
          </svg>
        </button>
      </div>
      <dialog className={styles.menu} ref={menu} aria-label="Меню">
        <div className={styles.bar}>
          <Brand />
          <button className={styles.toggle} aria-label="Закрыть меню" onClick={() => menu.current?.close()}>
            <svg width="24" height="24" aria-hidden="true">
              <path d="M3 3l18 18M3 21L21 3" stroke="currentColor" strokeWidth="2" />
            </svg>
          </button>
        </div>
        <nav className="container" aria-label="Разделы сайта">
          <MenuLinks />
          <Action to="/request">Записаться</Action>
        </nav>
      </dialog>
    </header>
  )
}

export function Footer() {
  return (
    <footer className={styles.footer}>
      <div className="container">
        <div className={styles.row}>
          <div>
            <Brand />
            <p>Независимая студия детейлинга</p>
          </div>
          <nav aria-label="Разделы в подвале"><MenuLinks /></nav>
        </div>
        <div className={styles.legal}>
          {Object.entries(documents).map(([to, title]) => <Link key={to} to={to}>{title}</Link>)}
        </div>
      </div>
    </footer>
  )
}
