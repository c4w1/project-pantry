import { serve } from '@hono/node-server'
import { Hono } from 'hono'

type PantryEvent = {
  id: number
  ingredient: string
  event_type: 'purchase' | 'cook' | 'waste'
  amount_g_or_ml: number
}

const RESTOCK_THRESHOLD_G_OR_ML = 100

// In-memory ledger, seeded with a few starting events. Nothing here
// overwrites a stock number directly -- every action is appended, and
// current inventory is always recalculated from the full history.
const events: PantryEvent[] = [
  { id: 1, ingredient: 'flour', event_type: 'purchase', amount_g_or_ml: 1000 },
  { id: 2, ingredient: 'flour', event_type: 'cook', amount_g_or_ml: 250 },
  { id: 3, ingredient: 'eggs', event_type: 'purchase', amount_g_or_ml: 600 },
  { id: 4, ingredient: 'eggs', event_type: 'cook', amount_g_or_ml: 550 },
  { id: 5, ingredient: 'milk', event_type: 'purchase', amount_g_or_ml: 1000 },
  { id: 6, ingredient: 'milk', event_type: 'waste', amount_g_or_ml: 200 },
]

const app = new Hono()

app.get('/', (c) => {
  return c.json({
    message: 'Hello Pantry API is running',
    routes: {
      'POST /events': 'record a purchase, cook, or waste event',
      'GET /events': 'full event history, most recent first',
      'GET /inventory': 'current inventory computed from events, with restock alerts',
    },
  })
})

app.post('/events', async (c: { req: { json: () => { ingredient?: string; event_type?: string; amount_g_or_ml?: number } | PromiseLike<{ ingredient?: string; event_type?: string; amount_g_or_ml?: number }> }; json: (arg0: { error?: string; success?: boolean; event?: PantryEvent }, arg1: number) => any }) => {
  const body = (await c.req.json()) as {
    ingredient?: string
    event_type?: string
    amount_g_or_ml?: number
  }

  const { ingredient, event_type, amount_g_or_ml } = body

  if (!ingredient || !event_type || amount_g_or_ml === undefined) {
    return c.json({ error: 'ingredient, event_type, and amount_g_or_ml are required' }, 400)
  }

  if (!['purchase', 'cook', 'waste'].includes(event_type)) {
    return c.json({ error: 'event_type must be purchase, cook, or waste' }, 400)
  }

  if (amount_g_or_ml <= 0) {
    return c.json({ error: 'amount_g_or_ml must be a positive number' }, 400)
  }

  const newEvent: PantryEvent = {
    id: events.length + 1,
    ingredient,
    event_type: event_type as PantryEvent['event_type'],
    amount_g_or_ml,
  }
  events.push(newEvent)

  return c.json({ success: true, event: newEvent }, 201)
})

app.get('/events', (c: { json: (arg0: { events: PantryEvent[] }) => any }) => {
  return c.json({ events: [...events].reverse() })
})

// Inventory is never stored -- it's replayed from the event history
// every time this route is hit.
app.get('/inventory', (c: { json: (arg0: { inventory: { ingredient: string; amount_g_or_ml: number; low_stock: boolean }[]; restock_alerts: string[] }) => any }) => {
  const inventory = new Map<string, number>()

  for (const event of events) {
    const current = inventory.get(event.ingredient) ?? 0
    const delta = event.event_type === 'purchase' ? event.amount_g_or_ml : -event.amount_g_or_ml
    inventory.set(event.ingredient, current + delta)
  }

  const inventoryList = Array.from(inventory.entries()).map(([ingredient, amount_g_or_ml]) => ({
    ingredient,
    amount_g_or_ml,
    low_stock: amount_g_or_ml <= RESTOCK_THRESHOLD_G_OR_ML,
  }))

  return c.json({
    inventory: inventoryList,
    restock_alerts: inventoryList.filter((i) => i.low_stock).map((i) => i.ingredient),
  })
})

const port = 8787
console.log(`Hello Pantry API listening on http://localhost:${port}`)

serve({ fetch: app.fetch, port })
