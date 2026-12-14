import { useState } from 'react'
import { Action } from '../ui/Controls'
import { Photo } from '../ui/Photo'
import { contacts } from '../studio'
import styles from './Contacts.module.css'

export default function Contacts() {
  const { city, address, hours, phone, directions, mapUrl, messenger } = contacts
  const [copied, setCopied] = useState('')
  async function copyAddress() {
    try {
      await navigator.clipboard.writeText([city, address].filter(Boolean).join(', '))
      setCopied('Адрес скопирован')
    } catch { setCopied('Выделите адрес и скопируйте его вручную') }
  }
  return (
    <section className="paper">
      <title>Контакты — Infinity Tsukuyomi</title>
      <div className={`container ${styles.contacts}`}>
        <h1>Контакты</h1>
        <div className={styles.location}>
          <div>
            <h2>{city || 'Infinity Tsukuyomi'}</h2>
            {address && <><p>{address}</p><button className="text-link" onClick={copyAddress}>Скопировать адрес</button></>}
            {copied && <p role="status">{copied}</p>}
            {hours && <p>{hours}</p>}
            {phone && <a className="text-link" href={'tel:' + phone.replace(/[^+0-9]/g, '')}>{phone}</a>}
            {messenger && <a className="text-link" href={messenger}>Написать в мессенджере</a>}
            <p>Осмотр автомобиля и работы в студии — по предварительной записи.</p>
            <Action to="/request">Записаться</Action>
          </div>
          {mapUrl ? <a className={styles.map} href={mapUrl}><span className="button">Построить маршрут</span></a>
            : <div className={styles.contactPhoto}><Photo sheet="workshop" index={3} /></div>}
        </div>
        <h2 className="heading">Как найти въезд</h2>
        <figure>
          <Photo sheet="workshop" index={1} />
          <figcaption>Визуализация въезда</figcaption>
        </figure>
        {directions && <p>{directions}</p>}
      </div>
    </section>
  )
}
