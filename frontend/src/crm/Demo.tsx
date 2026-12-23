import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router'
import data from './scenes.json'
import { Login } from './Login'

type Element =
  | ['box', number, number, number, number, string, number, number]
  | ['rule', number, number, number, number, number, string]
  | ['image', number, number, number, number, string, number, number, number, number]
  | ['text', number, number, number, number, string, string]
  | ['field', number, number, number, number, string, string]
  | ['check' | 'radio', number, number, string, boolean]
type Hotspot = [number, number, number, number, number, string]
type Scene = { title: string; nodes: Element[]; links: Hotspot[] }
const scenes = data as Scene[]
const photos = import.meta.glob<string>('../assets/{full/*,crm-exit}.webp', {
  eager: true,
  import: 'default',
})
const mobile = [8, 41, 69, 10, 30, 31, 21, 22, 23, 43, 46, 65, 53, 59, 71, 72, 75, 85]
const url = (n: number) => '/crm/demo/' + n

function Part({ item }: { item: Element }) {
  const [, left, top] = item
  const style = { left, top }
  switch (item[0]) {
    case 'box':
      return (
        <i
          className={item[3] === 1440 && item[7] < 1 ? 'crm-backdrop' : undefined}
          style={{
            ...style,
            width: item[3],
            height: item[4],
            background: item[5],
            borderRadius: item[6],
            opacity: item[7],
          }}
        />
      )
    case 'rule': {
      const dx = item[3] - left,
        dy = item[4] - top
      return (
        <i
          style={{
            ...style,
            top: top - item[5] / 2,
            width: Math.hypot(dx, dy),
            height: item[5],
            background: item[6],
            transformOrigin: 'left center',
            transform: 'rotate(' + Math.atan2(dy, dx) + 'rad)',
          }}
        />
      )
    }
    case 'image':
      return (
        <div style={{ ...style, width: item[3], height: item[4], overflow: 'hidden' }}>
          <img
            alt=""
            src={photos['../assets/' + item[5]]}
            style={{ position: 'absolute', left: item[6], top: item[7], width: item[8], height: item[9] }}
          />
        </div>
      )
    case 'text':
      return (
        <span style={{ ...style, fontSize: item[3], fontWeight: item[4], color: item[5] }}>{item[6]}</span>
      )
    case 'field':
      return (
        <input
          style={{ ...style, width: item[3], height: item[4] }}
          aria-label={item[5]}
          type={/пароль/i.test(item[5]) ? 'password' : 'text'}
          defaultValue={item[6]}
        />
      )
    default:
      return (
        <input
          type={item[0] === 'radio' ? 'radio' : 'checkbox'}
          name={item[0] === 'radio' ? 'option' : undefined}
          style={style}
          aria-label={item[3]}
          defaultChecked={item[4]}
        />
      )
  }
}

export default function Demo({ page }: { page: number }) {
  const go = useNavigate()
  const [width, resize] = useState(() => document.documentElement.clientWidth)
  const [menu, show] = useState(false)
  const [original, setOriginal] = useState(() => sessionStorage.getItem('crm-demo-original') === '1')
  const [panel, setPanel] = useState(0)
  useEffect(() => {
    function key(e: KeyboardEvent) {
      if (e.key === 'Escape') show(false)
      if (e.target instanceof HTMLInputElement || e.target instanceof HTMLSelectElement) return
      if (e.key === 'ArrowRight' && page < 105) go(url(page + 1))
      if (e.key === 'ArrowLeft' && page > 1) go(url(page - 1))
      if (e.code === 'KeyM') show(true)
    }
    function measure() {
      resize(document.documentElement.clientWidth)
    }
    window.addEventListener('keydown', key)
    window.addEventListener('resize', measure)
    return () => {
      window.removeEventListener('keydown', key)
      window.removeEventListener('resize', measure)
    }
  }, [page, go])
  const phone = width < 700
  const index = phone ? (page >= 100 ? (page - 100) * 3 + panel : mobile.indexOf(page)) : -1
  const current = index < 0 ? page : 100 + Math.floor(index / 3)
  const scene = scenes[current - 1]!
  const w = index < 0 ? 1440 : 390,
    h = index < 0 ? 910 : 822
  const desktop = width >= 1021
  const compact = desktop && !original
  const frameWidth = compact ? Math.min(width, 1260, Math.max(1120, width * 0.875)) : width
  const scale = frameWidth / w
  const header = 76 * scale + 'px'
  const background = current >= 100 ? '#dfdfdb' : `linear-gradient(#080808 ${header}, #f3f3f1 ${header})`
  const shift = index < 0 ? 0 : 87 + 438 * (index % 3)
  const login = [1, 2, 6].includes(page)
  const targets = scene.links.filter(([x, y]) => !(current === 8 && x < 500 && y === 195))
  if (current === 8)
    targets.push(
      [56, 195, 120, 48, 8, 'Активные'],
      [195, 195, 103, 48, 9, 'Новые'],
      [312, 195, 117, 48, 10, 'В работе'],
    )
  if (current === 31) targets.push([970, 733, 205, 40, 30, 'Освободить время'])
  if (current === 100)
    targets.push([107, 610, 350, 48, 12, 'Открыть'], [107, 794, 350, 48, 14, 'Взять в работу'])
  return (
    <section
      aria-label={'Демо CRM · ' + scene.title}
      className={compact ? 'crm-demo crm-compact' : 'crm-demo'}
    >
      <title>{'Демо · ' + scene.title}</title>
      {login ? (
        <Login
          expired={page === 6}
          demo={page}
          submit={async (user) =>
            go(url(page === 1 ? (user.startsWith('master') ? 43 : user.startsWith('director') ? 72 : 8) : 1))
          }
        />
      ) : (
        <div className="crm-frame" style={{ height: h * scale, background }}>
          <div
            className="crm-scene"
            style={{
              width: w,
              height: h,
              marginLeft: (width - frameWidth) / 2,
              transform: 'scale(' + scale + ')',
            }}
          >
            <div className="crm-sheet" style={{ left: -shift, top: index < 0 ? 0 : -44 }}>
              {scene.nodes.map(
                (item, k) =>
                  (index < 0 || (item[1] >= shift && item[1] < shift + w)) && <Part key={k} item={item} />,
              )}
              {targets.map(
                ([left, top, width, height, to, label], k) =>
                  (index < 0 || (left >= shift && left < shift + w)) && (
                    <Link key={k} aria-label={label} to={url(to)} style={{ left, top, width, height }} />
                  ),
              )}
              {current >= 100 &&
                [87, 525, 963]
                  .filter((x) => index < 0 || x === shift)
                  .map((x) => (
                    <button
                      key={x}
                      aria-label="Меню"
                      style={{ left: x + 318, top: 44, width: 72, height: 64 }}
                      onClick={() => show(true)}
                    />
                  ))}
            </div>
          </div>
        </div>
      )}
      <button className="crm-index" aria-label="Все экраны" onClick={() => show(!menu)}>
        ☰
      </button>
      {menu && (
        <nav className="crm-picker">
          <button onClick={() => show(false)}>Закрыть ×</button>
          <label>
            Демо · Экран {page} из 105
            <select
              value={page}
              onChange={(e) => {
                show(false)
                go(url(+e.target.value))
              }}
            >
              {scenes.map((s, i) => (
                <option value={i + 1} key={i}>
                  {i + 1}. {s.title}
                </option>
              ))}
            </select>
          </label>
          {desktop && (
            <label className="crm-scale">
              <input
                type="checkbox"
                checked={original}
                onChange={(e) => {
                  setOriginal(e.target.checked)
                  sessionStorage.setItem('crm-demo-original', e.target.checked ? '1' : '0')
                }}
              />
              Исходный масштаб
            </label>
          )}
          {phone &&
            page >= 100 &&
            [0, 1, 2].map((i) => (
              <button
                key={i}
                onClick={() => {
                  setPanel(i)
                  show(false)
                }}
              >
                Вариант {i + 1}
              </button>
            ))}
          <Link to={url(8)}>Менеджер</Link>
          <Link to={url(43)}>Мастер</Link>
          <Link to={url(72)}>Руководитель</Link>
          <Link to="/crm">Вход в CRM</Link>
        </nav>
      )}
    </section>
  )
}
