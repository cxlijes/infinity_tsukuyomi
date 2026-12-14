export function Faq({ items }: { items: readonly (readonly [string, string])[] }) {
  return (
    <section className="faq">
      <h2 className="heading">Частые вопросы</h2>
      <div>
        {items.map(([question, answer], i) => (
          <details key={question} open={i === 0}>
            <summary>{question}</summary>
            <p>{answer}</p>
          </details>
        ))}
      </div>
    </section>
  )
}
