/**
 * Project Pantry: Hello Plus (Refined)
 * This version demonstrates the core architecture rules:
 * 1. Append-only ledger (PantryEvent)
 * 2. Normalization to grams/milliliters (_g_or_ml)
 */

type EventReason = 'purchase' | 'cook' | 'waste' | 'expire' | 'manual_adjust';

interface PantryEvent {
    id: string;
    ingredient_id: string;
    amount_g_or_ml: number;
    reason: EventReason;
    created_at: Date;
}

interface Ingredient {
    id: string;
    name: string;
    density_g_per_ml: number | null;
}

// Mock Database State
const ingredients: Ingredient[] = [
    { id: 'ing_1', name: 'Flour', density_g_per_ml: 0.53 },
    { id: 'ing_2', name: 'Water', density_g_per_ml: 1.0 },
    { id: 'ing_3', name: 'Olive Oil', density_g_per_ml: 0.92 },
    { id: 'ing_4', name: 'Honey', density_g_per_ml: 1.42 },
];

const eventLedger: PantryEvent[] = [];

function recordEvent(ingredient_id: string, amount: number, reason: EventReason) {
    const event: PantryEvent = {
        id: Math.random().toString(36).substr(2, 9),
        ingredient_id,
        amount_g_or_ml: amount,
        reason,
        created_at: new Date()
    };
    eventLedger.push(event);
    console.log(`[Ledger] Added event: ${reason} for ${ingredient_id}, amount: ${amount}g/ml`);
}

function calculateStock(ingredient_id: string): number {
    return eventLedger
        .filter(e => e.ingredient_id === ingredient_id)
        .reduce((sum, e) => sum + e.amount_g_or_ml, 0);
}

console.log("--- Welcome to Project Pantry (Ledger Demo) ---");

// Simulate some activity
recordEvent('ing_1', 1000, 'purchase'); // Bought 1kg flour
recordEvent('ing_1', -250, 'cook');     // Used 250g for bread
recordEvent('ing_2', 500, 'purchase');  // Bought 500ml water
recordEvent('ing_2', -200, 'cook');     // Used 200ml for bread
recordEvent('ing_1', -50, 'waste');     // Spilled some flour

console.log("\n--- Current Inventory Status ---");
ingredients.forEach(ing => {
    const stock = calculateStock(ing.id);
    if (stock !== 0) {
        console.log(`${ing.name}: ${stock} g/ml`);
    }
});

console.log("\nFull Ledger History:");
console.table(eventLedger);
console.log("--------------------------------------------");
