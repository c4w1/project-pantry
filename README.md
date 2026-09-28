# Project Pantry

An AI-assisted desktop pantry and meal-planning app for people who shop first and decide what to cook later. Project Pantry tracks what is actually in the kitchen, turns grocery receipts into inventory, and suggests meals based on what you already have instead of a generic recipe database.

**WinUI 3 · C# / .NET 10 · MVVM · SQLite**

---

## Overview

Most home cooks deal with the same problem: ingredients pile up, half-used items get forgotten, and meal planning starts from scratch every week. Traditional recipe apps assume you plan meals *before* shopping. In reality many people buy groceries first and then improvise, which leaves a gap between what's in the pantry and what recipe platforms recommend.

Project Pantry closes that gap by combining three pieces:

- automatic inventory tracking from receipts
- a live view of what's currently available
- meal suggestions that prioritize ingredients already on hand

The aim is to reduce food waste, save time, and make dinner decisions based on real groceries rather than random recipe inspiration.

## Core features

- Receipt scanning that converts grocery text or photos into structured inventory items
- Real-time inventory updates when receipts are added or meals are logged
- Meal recommendations built from ingredients already owned
- Filtering for dietary preferences, cooking time, and ingredient availability
- Expiration-aware suggestions to reduce waste
- Simple meal completion tracking so inventory updates automatically

## Target users

- students and young adults cooking on a budget
- people living alone or in small households
- busy professionals who need practical meal ideas
- anyone who wants to cook with what they already have

---

## Tech stack

| Layer | Technology |
|---|---|
| UI | WinUI 3 (Windows App SDK 1.8), XAML |
| Language / runtime | C# on .NET 10 |
| Pattern | MVVM via [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/) |
| Dependency injection | `Microsoft.Extensions.DependencyInjection` |
| Database | SQLite via EF Core, local to the machine |
| Testing | xUnit |
| AI/ML support | Claude API for parsing receipt data and generating constrained meal suggestions |

This is a **local desktop application**. There is no server, no account system, and no cloud database — user data lives in a SQLite file on their own machine.

> **Note:** earlier planning documents described a Vite / TypeScript / Cloudflare Workers / D1 web stack. That is no longer the architecture. Anything referencing `npm run dev`, Hono, or D1 is out of date.

---

## Solution layout

| Project | What goes here | Builds on |
|---|---|---|
| `src/ProjectPantry.App` | WinUI 3 Views — XAML pages, windows, converters, styles | Windows only |
| `src/ProjectPantry.Core` | ViewModels, Models, Services, Data — no UI code | Any OS |
| `tests/ProjectPantry.Tests` | xUnit tests for Core | Any OS |

```
project-pantry/
├── ProjectPantry.sln
├── Dockerfile                      # builds + tests Core on Linux (CI check)
├── src/
│   ├── ProjectPantry.App/
│   │   ├── Assets/  Converters/  Styles/  Views/
│   │   ├── App.xaml(.cs)           # composition root — DI container
│   │   └── MainWindow.xaml(.cs)
│   └── ProjectPantry.Core/
│       ├── Data/                   # DbContext, Entities/, Repositories/
│       ├── Helpers/                # AppPaths, small stateless utilities
│       ├── Models/                 # domain models the UI binds to
│       ├── Services/               # DatabaseService, AppInfoService
│       └── ViewModels/
└── tests/ProjectPantry.Tests/
```

**Rule of thumb: if it needs `Microsoft.UI.*`, it goes in App. Everything else goes in Core so it can be tested.**

Namespaces mirror project + folder path, including the `.Core` segment — a file in `Core/Services/` is `ProjectPantry.Core.Services`.

### Architecture notes

- **`App.xaml.cs` is the single composition root.** Services and ViewModels are resolved from the DI container, never newed up inline. Services are registered as singletons, ViewModels as transients. Registrations happen in exactly one place: `ConfigureServices()`.
- **ViewModels take dependencies through the constructor.** Nothing in Core references the App project, which is what makes ViewModels unit-testable with fakes.
- **Service constructors stay cheap.** The provider is built with `ValidateOnBuild = true`, so the whole object graph is constructed at startup. Real work (opening the database, running migrations) goes in `InitializeAsync()`, awaited from `OnLaunched` before the first window appears.
- **The database initializes itself on first run** at `%LOCALAPPDATA%\ProjectPantry\pantry.db`, applying EF Core migrations.

Full conventions are in [CONTRIBUTING.md](CONTRIBUTING.md).

---

## Getting started

### Prerequisites

| Need | For |
|---|---|
| [.NET 10 SDK](https://dotnet.microsoft.com/download) | Everything |
| Windows 10 version 1809 (build 17763) or later | Running the app |
| Visual Studio 2022 or JetBrains Rider, with the **Windows application development** workload | Running / debugging the app |
| Docker (optional) | Reproducing the CI test run |

The app is unpackaged and self-contained (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`), so there's no MSIX packaging step and no separate Windows App SDK runtime install.

### Run the app (Windows)

```powershell
dotnet run --project src\ProjectPantry.App
```

Or open `ProjectPantry.sln`, set **ProjectPantry.App** as the startup project, platform **x64**, and run.

WinUI requires a concrete architecture — `Any CPU` will not build. If the platform dropdown says `Any CPU`, change it to `x64` (or `ARM64` on ARM hardware).

### Run the tests (any OS)

```bash
dotnet test tests/ProjectPantry.Tests
```

Or in Docker — same result on every machine, and the image build fails if a test fails:

```bash
docker build -t pantry-tests .
```

---

## Platform support

`ProjectPantry.App` **cannot be built on Linux or macOS.** The WinUI XAML markup compiler is a Windows executable; `EnableWindowsTargeting=true` gets past the framework-reference check but the build still fails at the markup compiler.

`ProjectPantry.Core` and `ProjectPantry.Tests` target plain `net10.0` and work anywhere. On a non-Windows machine:

```bash
dotnet build src/ProjectPantry.Core
dotnet test  tests/ProjectPantry.Tests
```

That covers most of the codebase — ViewModels, services, repositories, and entities all live in Core. Only Views and navigation require Windows.

Avoid building the same working tree from both a Linux container and Windows; the `obj/` folders end up with conflicting runtime identifiers. `git clean -xdf src tests` clears it.

### Troubleshooting

| Symptom | Cause |
|---|---|
| `NETSDK1100: set the EnableWindowsTargeting property` | Building the App project on a non-Windows OS. Use Core + Tests instead. |
| `XamlCompiler ... output.json was not created` | Same — the markup compiler can't run outside Windows. |
| Builds fine, no window appears | Likely an exception in the `App` constructor before any UI exists, often a DI registration error caught by `ValidateOnBuild`. Run under the debugger (F5) to see it. |
| VS Code shows missing-assembly errors in `ProjectPantry.App` while `dotnet build` succeeds | Expected. The C# language server skips the XAML markup compiler, so it never sees the generated partial classes. `dotnet build` is authoritative. |

---

## Current status

Sprint 1 — application shell, local database, and pantry inventory.

Landed:

- WinUI 3 solution with the App / Core / Tests split
- MVVM baseline (`ViewModelBase`, `MainViewModel`, `MainPage`)
- DI container in `App.xaml.cs` with documented lifetime conventions *(APP-04)*
- SQLite + EF Core database with startup migration *(DB-02, DB-06)*
- xUnit test project running in CI via Docker

In progress: entity and repository layer, navigation service, pantry inventory UI.

## Roadmap

1. **Sprint 1** — app shell, navigation, SQLite database, manual pantry inventory
2. **Sprint 2** — receipt pipeline: parse receipt text and photos into inventory items via the Claude API
3. **Sprint 3** — meal suggestions ranked by what's on hand and what's expiring soon
4. **Later** — dietary and cooking-time filters, usage tracking, waste reporting

---

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for branch naming, the review workflow, folder and namespace rules, and the MVVM / DI conventions. Every change needs review from at least one other contributor before merge.

## License

Currently unlicensed unless otherwise specified.

## Notes

Project Pantry is intentionally focused on a small, everyday problem: reducing grocery waste and making dinner planning less frustrating. The aim is not to replace every recipe site, but to help people make better use of what they already own.
