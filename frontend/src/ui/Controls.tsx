import { useId, type ComponentProps } from 'react'
import { Link } from 'react-router'
import styles from './Controls.module.css'

type ActionProps = Omit<ComponentProps<typeof Link>, 'className'> & {
  variant?: 'solid' | 'outline'
  compact?: boolean
}

export function Action({ variant = 'solid', compact, ...props }: ActionProps) {
  const classes = [
    styles.button,
    variant === 'outline' && styles.buttonOutline,
    compact && styles.buttonSmall,
  ]
  return <Link className={classes.filter(Boolean).join(' ')} {...props} />
}

type FieldProps = Omit<ComponentProps<'input'>, 'id'> & { label: string; error?: string }

export function TextField({ label, error, ...props }: FieldProps) {
  const id = useId()
  return (
    <div className={styles.field}>
      <label htmlFor={id}>{label}</label>
      <input {...props} id={id} aria-invalid={!!error} aria-describedby={error ? id + '-error' : undefined} />
      {error && <span id={id + '-error'} role="alert">{error}</span>}
    </div>
  )
}
