// Only populate with approved studio information.
export const contacts: {
  city?: string
  address?: string
  hours?: string
  phone?: string
  directions?: string
  mapUrl?: string
  messenger?: string
} = {}

type DocumentContent = {
  revision?: string
  sections: { title: string; text: string }[]
}

export const policies: Record<'privacy' | 'consent', DocumentContent> = {
  privacy: { sections: [] },
  consent: { sections: [] },
}
