"use client";

import { useState } from "react";

export default function Home() {
  const [ingredient, setIngredient] = useState("");
  const [pantry, setPantry] = useState<string[]>([]);

  function addIngredient() {
    if (ingredient.trim() === "") return;

    setPantry([...pantry, ingredient.trim()]);
    setIngredient("");
  }

  return (
    <main>
      <h1>Project Pantry</h1>

      <p>Add an ingredient to your pantry:</p>

      <input
        value={ingredient}
        onChange={(event) => setIngredient(event.target.value)}
        placeholder="e.g. chicken"
      />

      <button onClick={addIngredient}>Add</button>

      <h2>Your Pantry</h2>

      {pantry.length === 0 ? (
        <p>Your pantry is empty.</p>
      ) : (
        <ul>
          {pantry.map((item, index) => (
            <li key={index}>{item}</li>
          ))}
        </ul>
      )}
    </main>
  );
}
