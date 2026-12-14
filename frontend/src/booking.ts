import { useState } from 'react'
import { useOutletContext } from 'react-router'
import type { components } from './api/schema'

export type Receipt = components['schemas']['Receipt']

const emptyForm = {
  serviceId: '', variantIds: [] as string[], projectId: '', topic: '', vehicleText: '', comment: '', name: '', phone: '', consent: false,
}

// The root route stays mounted while a visitor reads the documents.
// Keep contact data out of URLs, history and persistent browser storage.
export function useBookingState() {
  const [form, setForm] = useState(emptyForm)
  const [review, setReview] = useState(false)
  function update(patch: Partial<typeof emptyForm>) {
    setReview(false)
    setForm(current => ({ ...current, ...patch }))
  }
  function selectService(serviceId: string, variantIds: string[] = []) {
    update({ serviceId, variantIds, projectId: '', topic: '' })
  }
  function toggleVariant(serviceId: string, code: string, multiple: boolean) {
    const current = form.serviceId === serviceId ? form.variantIds : []
    const variants = current.includes(code) ? current.filter(id => id !== code) : [...current, code]
    update({ serviceId, variantIds: multiple ? variants : [code], topic: '',
      projectId: form.serviceId === serviceId ? form.projectId : '' })
  }
  return { form, update, selectService, toggleVariant, review, setReview, reset: () => update(emptyForm) }
}

export function useBooking() {
  return useOutletContext<ReturnType<typeof useBookingState>>()
}
