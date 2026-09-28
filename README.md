# Project Pantry

Project Pantry is a mobile-first grocery and meal-planning app designed for people who shop first and decide what to cook later. The app tracks what is actually in the kitchen, turns grocery receipts into inventory, and suggests meals based on what the user already has instead of a generic recipe database.

## Overview

Most home cooks deal with the same frustrating problem: ingredients pile up, half-used items get forgotten, and meal planning starts from scratch each week. Project Pantry solves that by combining three pieces:

- automatic inventory tracking from receipts
- a live view of what is currently available
- meal suggestions that prioritize ingredients already on hand

This makes it easier to reduce food waste, save time, and make more practical dinner decisions based on real groceries instead of random recipe inspiration.

## Problem it solves

Traditional recipe apps assume users plan meals before shopping. In reality, many people buy groceries first and then improvise. That creates a gap between what is in the pantry and what is recommended by recipe platforms.

Project Pantry closes that gap by helping people:

- scan a grocery receipt or forwarded grocery email
- keep an accurate running inventory of items in the kitchen
- track what gets used during cooking
- receive meal suggestions based on current inventory
- prioritize ingredients that are close to expiration or low in stock

## Core features

- Receipt scanning that converts grocery text or photos into structured inventory items
- Real-time inventory updates when receipts are added or meals are logged
- Meal recommendations that use ingredients already owned by the user
- Filtering for dietary preferences, cooking time, and ingredient availability
- Expiration-aware suggestions to help reduce food waste
- Simple meal completion tracking so the inventory updates automatically

## Target users

Project Pantry is designed for:

- students and young adults cooking on a budget
- people living alone or in small households
- busy professionals who need practical meal ideas
- anyone who wants to cook with what they already have instead of buying more ingredients

## Tech stack

The project is planned around a lightweight, affordable architecture suitable for a semester-long application:

- Frontend: Vite + TypeScript
- Backend: Cloudflare Workers with Hono
- Database: Cloudflare D1
- AI/ML support: Claude API for parsing receipt data and generating constrained meal suggestions

## Getting started

### Prerequisites

- Node.js 18+
- npm
- others as needed

### Install dependencies

```bash
npm install
```

### Run the app locally

```bash
npm run dev
```

Then open the local URL shown in the terminal in your browser.

### Build for production

```bash
npm run build
```

### Preview the production build

```bash
npm run preview
```

## Current status



## Roadmap

1. TBD

## License

This project is currently unlicensed unless otherwise specified.

## Notes

Project Pantry is intentionally focused on a small, everyday problem: reducing grocery waste and making dinner planning less frustrating. The aim is not to replace every recipe site, but to help users make better use of what they already own.
AI-assisted desktop pantry and recipe app — WinUI 3 + C# (.NET 10), MVVM.

## Solution layout

| Project | What goes here | Builds on |
|---|---|---|
| `src/ProjectPantry.App` | WinUI 3 **Views** (XAML pages, windows) | Windows only |
| `src/ProjectPantry.Core` | **ViewModels**, Models, Services — no UI code | Any OS |
| `tests/ProjectPantry.Tests` | xUnit tests for Core | Any OS |

MVVM uses [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/):
ViewModels inherit `ViewModelBase`, declare state with `[ObservableProperty]` and actions with
`[RelayCommand]`. Views bind with `x:Bind ViewModel.Property`. See `MainViewModel` / `MainPage` for the pattern.

Rule of thumb: if it needs `Microsoft.UI.*`, it goes in App; everything else goes in Core so it can be tested.

## Run the app (Windows)

Open `ProjectPantry.sln` in Rider or Visual Studio, set **ProjectPantry.App** as the startup project, platform **x64**, and run. Or:

```
dotnet run --project src/ProjectPantry.App
```

## Run the tests

```
dotnet test tests/ProjectPantry.Tests
```

or in Docker (same result on every machine; the build fails if a test fails):

```
docker build -t pantry-tests .
```
