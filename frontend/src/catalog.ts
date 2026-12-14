import { services } from './site'
import { serviceContent } from './content'

type Service = {
  group: string
  description: string
  question: string
  example: string
  variants: Record<string, [string, string]>
}

const details = {
  ppf: {
    group: 'Защита', description: 'Защита кузова от сколов', question: 'Какие зоны кузова защитить?',
    example: 'front',
    variants: {
      zones: ['Отдельные зоны', 'Выберите детали, которые чаще всего задеваете. Например, пороги или зоны под ручками.'],
      front: ['Передняя часть', 'Для трассы начните с бампера, капота, крыльев и зеркал.'],
      body: ['Весь кузов', 'Закроем окрашенные панели кузова. Перед оклейкой согласуем границы пленки на каждой детали.'],
    },
  },
  ceramic: {
    group: 'Защита', description: 'Блеск и более простая мойка', question: 'Как сохранить блеск после полировки?',
    example: 'body',
    variants: {
      body: ['Кузов', 'Керамика облегчает уход за лаком. Для защиты от сколов выбирайте пленку.'],
      wheels: ['Диски', 'Обработаем поверхность дисков, чтобы было проще смывать дорожную грязь.'],
      both: ['Кузов и диски', 'Подберем отдельные составы для лака и дисков.'],
    },
  },
  polishing: {
    group: 'Восстановление', description: 'Коррекция мелких следов мойки', question: 'Что видно под направленным светом?',
    example: 'swirls',
    variants: {
      haze: ['Тусклость', 'Очистим поверхность и проверим, как изменился блеск.'],
      swirls: ['Паутинка', 'Мелкие круговые риски оценим под лампой и на пробном участке.'],
      scratches: ['Глубокие царапины', 'Проверим толщину лака и обсудим, какие следы можно убрать полировкой.'],
    },
  },
  interior: {
    group: 'Салон', description: 'Уход за кожей, текстилем и декором', question: 'Каким поверхностям нужен уход?',
    example: 'seats',
    variants: {
      seats: ['Сиденья', 'Для перфорированной кожи подбираем состав и щетку на скрытом участке.'],
      wheel: ['Руль', 'Проверим состояние кожи и швов перед очисткой.'],
      textile: ['Текстиль', 'Подберем способ очистки обивки и учтем время сушки.'],
      trim: ['Декор', 'Подберем уход под материал вставок и панелей.'],
    },
  },
  vinyl: {
    group: 'Стайлинг', description: 'Новый цвет или фактура кузова', question: 'Как изменится силуэт в другом финише?',
    example: 'satin',
    variants: {
      gloss: ['Глянец', 'Глянцевая поверхность дает четкие отражения.'],
      satin: ['Сатин', 'Сатин смягчает отражения и сохраняет световой контур на изгибах кузова.'],
      matte: ['Матовый', 'Матовая поверхность подчеркивает силуэт без ярких бликов.'],
    },
  },
  'chrome-delete': {
    group: 'Стайлинг', description: 'Темная отделка отдельных деталей', question: 'Какие акценты оставить?',
    example: 'windows',
    variants: {
      trim: ['Молдинги', 'Отметим на фото, какие молдинги затемнить.'],
      windows: ['Окантовка окон', 'Начните с рамок окон, если хотите подчеркнуть боковую линию кузова.'],
      grille: ['Решетка', 'Согласуем отделку решетки и детали, которые останутся светлыми.'],
    },
  },
} satisfies Record<keyof typeof services extends `/services/${infer Id}` ? Id : never, Service>

export const catalog = Object.entries(details).map(([id, info], index) => {
  const path = `/services/${id}` as keyof typeof services
  const variants = Object.entries(info.variants).map(([code, [label, text]]) => ({ code, label, text }))
  const multiple = ['polishing', 'interior', 'chrome-delete'].includes(id)
  return { ...info, ...serviceContent[id as keyof typeof serviceContent], id, index, path, title: services[path], variants, multiple }
})

export function getService(id: string) {
  return catalog.find(item => item.id === id)
}
