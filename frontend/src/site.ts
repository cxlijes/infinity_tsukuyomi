export const services = {
  '/services/ppf': 'Антигравийная пленка',
  '/services/ceramic': 'Керамическое покрытие',
  '/services/polishing': 'Полировка кузова',
  '/services/interior': 'Детейлинг салона',
  '/services/vinyl': 'Оклейка винилом',
  '/services/chrome-delete': 'Антихром',
}

export const projects = {
  '/works/g-class': 'G-Класс · Антихром',
  '/works/s-class': 'S-Класс · Полировка',
  '/works/gle': 'GLE · Защита передней части',
}

export const navigation = {
  '/services': 'Услуги',
  '/works': 'Работы',
  '/studio': 'О студии',
  '/contacts': 'Контакты',
}

export const documents = {
  '/privacy': 'Политика конфиденциальности',
  '/consent': 'Согласие на обработку персональных данных',
}

export const pages = {
  ...navigation, ...services, ...projects, ...documents,
  '/request': 'Заявка',
  '/request/receipt': 'Прием заявки',
}
