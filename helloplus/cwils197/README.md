# Hello Plus - cwils197

## Project Overview
This program is a refined pantry ledger demonstration built with TypeScript. It aligns with the **Project Pantry** architecture rules, specifically:
1. **Append-Only Ledger**: All pantry changes are recorded as events rather than mutating a stock level.
2. **Unified Units**: All quantities are normalized to grams or milliliters (`_g_or_ml`).

It demonstrates how the core loop of purchasing and consuming ingredients will be tracked via an event ledger to ensure data integrity.

## How to Run
Since this is a TypeScript file in a Vite environment, you can run it using `npx tsx`:

```bash
npx tsx helloplus/cwils197/hello_pantry.ts
```
