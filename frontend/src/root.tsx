import type { ReactNode } from 'react'
import { useMatch, Links, Meta, Outlet, Scripts, ScrollRestoration } from 'react-router'
import '@fontsource-variable/montserrat'
import './theme.css'
import { Header, Footer } from './ui/Shell'
import { useBookingState } from './booking'

export function Layout({ children }: { children: ReactNode }) {
  return (
    <html lang="ru">
      <head>
        <meta charSet="utf-8" />
        <meta name="viewport" content="width=device-width, initial-scale=1" />
        <meta name="theme-color" content="#080808" />
        <link rel="icon" href="/moon.svg" />
        <Meta />
        <Links />
      </head>
      <body>
        {children}
        <ScrollRestoration />
        <Scripts />
      </body>
    </html>
  )
}

export default function App() {
  const booking = useBookingState()
  if (useMatch('/crm/*')) return <Outlet />
  return (
    <>
      <a className="skip" href="#main">К содержанию</a>
      <Header />
      <main id="main" tabIndex={-1}><Outlet context={booking} /></main>
      <Footer />
    </>
  )
}
