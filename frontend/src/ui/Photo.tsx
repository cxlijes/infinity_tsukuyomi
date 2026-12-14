const files = import.meta.glob<string>('../assets/{full,small}/*.webp', {
  eager: true,
  query: '?url',
  import: 'default',
})

type Collection = 'cars' | 'workshop' | 'day' | 'studio' | 'catalog' | 'services' | 'finish'
  | 'steps' | 'steps2' | 'steps3' | 'g-class' | 's-class' | 'gle'

type PhotoProps = {
  sheet: Collection
  index: number
  fit?: 'slice' | 'meet'
}

export function Photo({ sheet, index, fit = 'slice' }: PhotoProps) {
  const name = `${sheet}-${index}.webp`
  const full = files['../assets/full/' + name]
  const small = files['../assets/small/' + name]
  if (!full || !small) throw new Error('Missing photo: ' + name)

  const gallery = fit === 'meet'
  const width = sheet === 's-class' ? 2490 : 1920
  return (
    <img
      alt=""
      className="photo"
      src={full}
      srcSet={gallery ? undefined : `${small} 960w, ${full} ${width}w`}
      sizes={gallery ? undefined : 'auto, 100vw'}
      loading="lazy"
      decoding="async"
      style={{ objectFit: gallery ? 'contain' : 'cover' }}
    />
  )
}
