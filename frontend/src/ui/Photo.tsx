import studio from '../assets/studio.webp'
import services from '../assets/services.webp'
import catalog from '../assets/catalog.webp'
import finish from '../assets/finish.webp'
import steps from '../assets/steps.webp'
import steps2 from '../assets/steps2.webp'
import steps3 from '../assets/steps3.webp'
import cars from '../assets/cars.webp'
import workshop from '../assets/workshop.webp'
import day from '../assets/day.webp'
import gClass from '../assets/g-class.webp'
import sClass from '../assets/s-class.webp'
import gle from '../assets/gle.webp'

// The design sources are contact sheets. The viewBox selects one full photo.
const sheets = {
  cars: { url: cars, width: 1536, height: 1024, columns: 2, rows: 2 },
  workshop: { url: workshop, width: 1536, height: 1024, columns: 2, rows: 2 },
  day: { url: day, width: 1536, height: 1024, columns: 2, rows: 2 },
  'g-class': { url: gClass, width: 1254, height: 1254, columns: 2, rows: 3 },
  's-class': { url: sClass, width: 1536, height: 1024, columns: 2, rows: 3 },
  gle: { url: gle, width: 1254, height: 1254, columns: 2, rows: 3 },
  steps2: { url: steps2, width: 1254, height: 1254, columns: 2, rows: 3 },
  steps3: { url: steps3, width: 1254, height: 1254, columns: 2, rows: 3 },
  studio: { url: studio, width: 1536, height: 1024, columns: 2, rows: 2 },
  services: { url: services, width: 1536, height: 1024, columns: 3, rows: 2 },
  catalog: { url: catalog, width: 1254, height: 1254, columns: 2, rows: 3 },
  finish: { url: finish, width: 1254, height: 1254, columns: 2, rows: 3 },
  steps: { url: steps, width: 1254, height: 1254, columns: 2, rows: 3 },
}

export function Photo({ sheet, index, fit = 'slice' }: { sheet: keyof typeof sheets; index: number; fit?: 'slice' | 'meet' }) {
  const { url, width, height, columns, rows } = sheets[sheet]
  const w = width / columns
  const h = height / rows
  const x = index % columns * w
  const y = Math.floor(index / columns) * h
  return (
    <svg aria-hidden="true" width="100%" height="100%" display="block" overflow="hidden"
      viewBox={`0 0 ${w - 14} ${h - 14}`} preserveAspectRatio={`xMidYMid ${fit}`}>
      <svg width={w - 14} height={h - 14} overflow="hidden">
        <image href={url} width={width} height={height} x={-x - 7} y={-y - 7} />
      </svg>
    </svg>
  )
}
