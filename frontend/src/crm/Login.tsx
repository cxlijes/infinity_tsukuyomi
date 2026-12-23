import { useState } from 'react'
import car from '../assets/full/cars-0.webp'
import exit from '../assets/crm-exit.webp'
export function Brand() {
  return <span className="crm-brand">INFINITY TSUKUYOMI</span>
}

export function Login({
  expired,
  submit,
  demo,
}: {
  expired: boolean
  demo?: number
  submit: (user: string, password: string) => Promise<void>
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(demo === 2 ? 'Неверный логин или пароль' : '')
  return (
    <div className={'crm-login' + (expired ? ' expired' : '') + (error ? ' failed' : '')}>
      <img src={expired ? exit : car} alt="" />
      <section>
        <Brand />
        <form
          onSubmit={async (e) => {
            e.preventDefault()
            if (busy) return
            const data = new FormData(e.currentTarget)
            setBusy(true)
            try {
              await submit(String(data.get('login')).trim(), String(data.get('password')))
            } catch (err) {
              setError((err as Error).message)
              setBusy(false)
            }
          }}
        >
          <h1>{expired ? 'Сеанс завершен' : 'Вход в CRM'}</h1>
          {error && <p role="alert">{error}</p>}
          {!expired && (
            <>
              <label>
                Логин
                <input
                  name="login"
                  autoComplete={demo ? 'off' : 'username'}
                  required={!demo}
                  defaultValue={demo ? 'manager.01' : ''}
                  placeholder="manager.01"
                />
              </label>
              <label>
                Пароль
                <input
                  name="password"
                  type="password"
                  autoComplete={demo ? 'off' : 'current-password'}
                  required={!demo}
                  placeholder={error ? '' : '• • • • • • • • • •'}
                />
              </label>
            </>
          )}
          <button disabled={busy}>
            {busy ? 'Вход…' : expired ? 'Войти снова' : error ? 'Повторить вход' : 'Войти'}
            <svg
              width="20"
              height="18"
              viewBox="0 0 20 18"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.6"
            >
              <path d="M1 9H18M11 2L18 9L11 16" />
            </svg>
          </button>
        </form>
      </section>
    </div>
  )
}
