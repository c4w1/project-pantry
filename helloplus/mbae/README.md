# Hello Plus — mbae

## Project Overview

This TypeScript program demonstrates a basic pantry ledger for Project Pantry. Each purchase, cooking action, or waste event is appended to an immutable event list instead of directly changing a stored stock value. The program calculates current inventory from that history and highlights ingredients that are at or below a restock threshold. All amounts use the shared `amount_g_or_ml` field so quantities are normalized to grams or milliliters.

## How to Run

From the repository root, run:

```bash
npx tsx helloplus/mbae/hello_pantry.ts
```

The program prints the calculated inventory, a restock alert for low quantities, and the full event history.

## Project Relevance

Project Pantry can use an append-only ledger to preserve an audit trail, calculate available ingredients reliably, and power features such as restock alerts and usage analytics.
