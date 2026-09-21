/**
 * Copilot prompt: Create an append-only TypeScript pantry ledger that records
 * purchases, cooking, and waste, then summarizes inventory and restock alerts.
 */

type EventReason = "purchase" | "cook" | "waste";

interface PantryEvent {
  id: string;
  ingredient: string;
  amount_g_or_ml: number;
  reason: EventReason;
  created_at: Date;
}

const LOW_STOCK_THRESHOLD_G_OR_ML = 300;
const eventLedger: PantryEvent[] = [];

function recordEvent(
  ingredient: string,
  amount_g_or_ml: number,
  reason: EventReason,
): void {
  eventLedger.push({
    id: `event-${eventLedger.length + 1}`,
    ingredient,
    amount_g_or_ml,
    reason,
    created_at: new Date(),
  });
}

function calculateInventory(events: PantryEvent[]): Map<string, number> {
  const inventory = new Map<string, number>();

  for (const event of events) {
    const currentAmount = inventory.get(event.ingredient) ?? 0;
    inventory.set(event.ingredient, currentAmount + event.amount_g_or_ml);
  }

  return inventory;
}

function printPantrySummary(events: PantryEvent[]): void {
  console.log("Project Pantry — Hello Plus");
  console.log("================================");
  console.log(`Recorded ${events.length} immutable ledger events.\n`);

  for (const [ingredient, amount] of calculateInventory(events)) {
    const alert = amount <= LOW_STOCK_THRESHOLD_G_OR_ML ? "  ⚠ Restock soon" : "";
    console.log(`${ingredient}: ${amount} g/ml${alert}`);
  }

  console.log("\nEvent history:");
  console.table(
    events.map(({ id, ingredient, amount_g_or_ml, reason }) => ({
      id,
      ingredient,
      amount_g_or_ml,
      reason,
    })),
  );
}

// Every inventory change is added as a new ledger event; no prior record changes.
recordEvent("Flour", 1000, "purchase");
recordEvent("Water", 750, "purchase");
recordEvent("Flour", -650, "cook");
recordEvent("Water", -500, "cook");
recordEvent("Flour", -100, "waste");

printPantrySummary(eventLedger);
