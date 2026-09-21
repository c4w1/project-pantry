# Hello Plus — vguo1

## Project Overview

This is a small local web server for Project Pantry built with **Hono**, the framework planned for the team's backend. It extends the append-only event ledger pattern from the earlier Hello Plus scripts into an actual HTTP API: every purchase, cook, or waste action is appended to an in-memory list of events, and current inventory is always recalculated from that history rather than stored directly. Quantities are normalized with the shared `amount_g_or_ml` field, matching the convention the rest of the team already established. It runs as a plain local Node server, so there's no account, login, or database setup required to try it. Use WSL or linux for this.

## Routes

- `GET /` — lists the available routes
- `POST /events` — record a purchase, cook, or waste event, e.g. `{ "ingredient": "flour", "event_type": "purchase", "amount_g_or_ml": 500 }`
- `GET /events` — full event history, most recent first
- `GET /inventory` — current inventory computed from the event history, plus a `restock_alerts` list for ingredients at or below the restock threshold

## How to Run

From this directory:

```bash
npm install
npm run dev
```

This starts a local server at `http://localhost:8787`. Open that URL in a browser to see the route list, or try:

```bash
curl http://localhost:8787/inventory 
echo
```

```bash
curl -X POST http://localhost:8787/events \
  -H "Content-Type: application/json" \
  -d '{"ingredient":"flour","event_type":"cook","amount_g_or_ml":400}' 
echo
```

Note: the event list resets each time the server restarts, since it's stored in memory rather than a database.

## Project Relevance

Hono is Project Pantry's planned backend framework, so this is direct practice with the routing and request/response patterns the team will use in Sprint 1. Swapping the in-memory array for Cloudflare D1 later is a small change — the route logic and the ledger-based inventory calculation stay the same, which is exactly the kind of API shape the app's meal-suggestion features will eventually build on.
