import { lazy, Suspense, useState, useEffect } from 'react'
import { Link, Navigate, useNavigate, useParams } from 'react-router'
import { api, SessionExpired, type Profile } from './api'
import { Login, Brand } from './Login'
import { menus, roles, home, Title, Form, Field, stamp } from './shared'
import { Requests, CustomerSearch, Request } from './Requests'
import { Planner } from './Week'
import { Calendar, Tasks, Booking, Visit } from './Calendar'
import { Management } from './Management'
import { QuoteList, HandoverList } from './Lists'
import { Quotes } from './Quotes'
import { LiveScreen } from './LiveScreen'
import './crm.css'
const Demo = lazy(() => import('./Demo'))

export default function Crm() {
  const path = useParams()['*'] ?? ''
  const [part, id] = path.split('/')
  const page = Number(id)
  return (
    <main className="crm">
      <meta name="robots" content="noindex,nofollow" />
      {part === 'demo' ? (
        <Suspense>
          <Demo key={page} page={Number.isInteger(page) && page >= 1 && page <= 105 ? page : 1} />
        </Suspense>
      ) : (
        <Session path={path} />
      )}
    </main>
  )
}

function Session({ path }: { path: string }) {
  const [user, set] = useState<Profile | null>(null)
  const [expired, expire] = useState(false)
  const [checking, check] = useState(true)
  useEffect(() => {
    if (!user) return
    function verify() {
      if (document.visibilityState === 'visible')
        api('GET /auth/me', undefined)
          .then((current) => {
            if (current.id !== user?.id) {
              set(null)
              expire(true)
            }
          })
          .catch((error) => {
            if (error instanceof SessionExpired) {
              set(null)
              expire(true)
            }
          })
    }
    const timer = window.setInterval(verify, 60000)
    document.addEventListener('visibilitychange', verify)
    return () => {
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', verify)
    }
  }, [user])
  const go = useNavigate()
  useEffect(() => {
    let active = true
    Promise.resolve()
      .then(() => (active ? api('GET /auth/me', undefined) : null))
      .then((profile) => {
        if (active) set(profile)
      })
      .catch(() => {})
      .finally(() => {
        if (active) check(false)
      })
    function end() {
      active = false
      set(null)
      expire(true)
    }
    window.addEventListener('staff-expired', end)
    return () => {
      active = false
      window.removeEventListener('staff-expired', end)
    }
  }, [])
  if (checking) return <div className="crm-login" aria-busy="true" />
  if (!user)
    return (
      <>
        <title>Вход в CRM</title>
        <Login
          key={String(expired)}
          expired={expired}
          submit={async (userName, password) => {
            if (expired) {
              expire(false)
              go('/crm', { replace: true })
              return
            }
            const profile = await api('POST /auth/login', { userName, password })
            set(profile)
            go(home(profile), { replace: true })
          }}
        />
      </>
    )
  const [part = '', id, section] = path.split('/')
  const menu = menus[user.role]
  const selected = part === 'visit' ? 'calendar' : part
  const route = '/crm/requests/' + Number(id)
  const screen = () => {
    if (part === 'profile')
      return (
        <Account
          user={user}
          end={() => {
            set(null)
            expire(true)
            go('/crm', { replace: true })
          }}
        />
      )
    if (!Object.hasOwn(menu, selected)) return <Navigate replace to={home(user)} />
    if (part === 'visit' && user.role === 'Master' && id && section)
      return <Visit id={+id} visitId={section} />
    if (part === 'calendar' && user.role === 'Manager') return <Planner />
    if (['calendar', 'photos', 'work'].includes(part)) return <Calendar user={user} part={part} />
    if (user.role === 'Director') return <Management part={part} user={user} />
    if (user.role === 'Manager') {
      if (part === 'quotes') return <QuoteList />
      if (part === 'handover') return <HandoverList />
      if (part === 'tasks') return <Tasks />
      if (part === 'clients') return <CustomerSearch />
      if (part === 'requests' && id && Number.isSafeInteger(+id)) {
        if (section === 'quotes') return <Quotes id={+id} route={route} />
        if (section === 'booking') return <Booking id={+id} route={route} />
        return <Request id={+id} section={section} route={route} />
      }
      return <Requests />
    }
    return <Navigate replace to={home(user)} />
  }
  return (
    <div className="crm-app">
      <title>{'CRM · ' + roles[user.role]}</title>
      <Bar user={user} selected={selected} />
      <LiveScreen user={user} path={path}>
        {screen()}
      </LiveScreen>
    </div>
  )
}

function Bar({ user, selected }: { user: Profile; selected: string }) {
  const [open, toggle] = useState(false)
  const [now, tick] = useState(new Date())
  useEffect(() => {
    const t = setInterval(() => tick(new Date()), 10000)
    return () => clearInterval(t)
  }, [])
  return (
    <header className="crm-top">
      <div>
        <Link to={home(user)}>
          <Brand />
        </Link>
        <nav className={open ? 'open' : ''} onClick={() => toggle(false)}>
          {Object.entries(menus[user.role]).map(([path, label]) => (
            <Link aria-current={path === selected ? 'page' : undefined} key={path} to={'/crm/' + path}>
              {label}
            </Link>
          ))}
        </nav>
        <time>{stamp(now.toISOString()).replace(/\.?, /, '   /   ')}</time>
        <Link className="crm-profile" to="/crm/profile" onClick={() => toggle(false)}>
          {roles[user.role]}
        </Link>
        <button aria-expanded={open} aria-label="Меню" onClick={() => toggle(!open)}>
          {open ? '×' : '☰'}
        </button>
      </div>
    </header>
  )
}
function Account({ user, end }: { user: Profile; end: () => void }) {
  return (
    <>
      <Title path="Учетная запись">Профиль сотрудника</Title>
      <div className="crm-columns">
        <div>
          <h2>{user.userName}</h2>
          <small>Роль</small>
          {roles[user.role]}
          <small>Группа</small>
          {user.groupCode === 'main' ? 'Основная' : user.groupCode}
          <Form
            action="Завершить сеанс"
            submit={async () => {
              await api('POST /auth/logout', undefined)
              end()
            }}
          />
        </div>
        <Form
          cancel={home(user)}
          action="Сменить пароль"
          submit={async (data) => {
            const newPassword = String(data.get('newPassword'))
            if (newPassword !== data.get('repeat')) throw Error('Пароли не совпадают')
            await api('POST /auth/password', {
              currentPassword: String(data.get('currentPassword')),
              newPassword,
            })
            end()
          }}
        >
          <h2>Смена пароля</h2>
          <Field
            title="Текущий пароль"
            type="password"
            autoComplete="current-password"
            name="currentPassword"
            required
          />
          <Field
            title="Новый пароль"
            type="password"
            autoComplete="new-password"
            name="newPassword"
            minLength={12}
            required
          />
          <Field
            title="Повторите пароль"
            type="password"
            autoComplete="new-password"
            name="repeat"
            required
          />
        </Form>
      </div>
    </>
  )
}
