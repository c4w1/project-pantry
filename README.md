# Project Pantry

An AI-assisted desktop pantry and meal-planning app for people who shop first and decide what to cook later. Project Pantry tracks what is actually in the kitchen, turns grocery receipts into inventory, and suggests meals based on what you already have instead of a generic recipe database.

**WinUI 3 · C# / .NET 10 · MVVM · SQLite**

[![CI](https://github.com/c4w1/project-pantry/actions/workflows/ci.yml/badge.svg)](https://github.com/c4w1/project-pantry/actions/workflows/ci.yml)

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
| Navigation | `NavigationView` shell + `INavigationService`, routed by ViewModel type |
| Database | SQLite via EF Core, local to the machine |
| Testing | xUnit |
| OCR | Tesseract, run locally (x64 only; see [ARM64](#arm64)) |
| AI support | Optional, with the user's own API key: recipe generation through Anthropic, OpenAI or Google Gemini, and receipt reading through Anthropic |

This is a **local desktop application**. There is no server, no account system, and no cloud database — user data lives in a SQLite file on their own machine.

> **Note:** earlier planning documents described a Vite / TypeScript / Cloudflare Workers / D1 web stack. That is no longer the architecture. Anything referencing `npm run dev`, Hono, or D1 is out of date.

---

## Solution layout

| Project | What goes here | Builds on |
|---|---|---|
| `src/ProjectPantry.App` | WinUI 3 Views — XAML pages, windows, converters, styles, WinUI-dependent service implementations | Windows only |
| `src/ProjectPantry.Core` | ViewModels, Models, Services + all service interfaces, Data — no UI code | Any OS |
| `tests/ProjectPantry.Tests` | xUnit tests for Core | Any OS |

```
project-pantry/
├── ProjectPantry.sln
├── Dockerfile                      # builds + tests Core on Linux (CI check)
├── src/
│   ├── ProjectPantry.App/
│   │   ├── Assets/  Converters/  Styles/
│   │   ├── Services/               # NavigationService, ViewRegistry and other services that need Microsoft.UI.* or WinRT
│   │   ├── Views/                  # ShellPage plus one page per destination (pantry, receipts, recipes, settings)
│   │   ├── App.xaml(.cs)           # composition root — DI container
│   │   └── MainWindow.xaml(.cs)    # hosts ShellPage in a root Frame
│   └── ProjectPantry.Core/
│       ├── Data/                   # DbContext, Entities/, Repositories/
│       ├── Helpers/                # AppPaths, small stateless utilities
│       ├── Models/                 # domain models the UI binds to
│       ├── Services/               # DatabaseService, INavigationService, receipt and AI services
│       └── ViewModels/             # all ViewModels — never in App
└── tests/ProjectPantry.Tests/
```

**Rule of thumb: if it needs `Microsoft.UI.*`, it goes in App. Everything else goes in Core so it can be tested.**

Namespaces mirror project + folder path, including the `.Core` segment — a file in `Core/Services/` is `ProjectPantry.Core.Services`. If a file's namespace and its folder disagree, the namespace is right and the file is in the wrong project.

### Architecture notes

- **`App.xaml.cs` is the single composition root.** Services and ViewModels are resolved from the DI container, never newed up inline. Services are registered as singletons, ViewModels as transients. Registrations happen in exactly one place: `ConfigureServices()`.
- **ViewModels take dependencies through the constructor.** Nothing in Core references the App project, which is what makes ViewModels unit-testable with fakes.
- **Service constructors stay cheap.** The provider is built with `ValidateOnBuild = true`, which checks at startup that every registration can be resolved. It does not construct anything: a singleton is created the first time something asks for it, which for most services is during startup or the first navigation. Real work (opening the database, running migrations) goes in `InitializeAsync()`, awaited from `OnLaunched` before the first window appears.
- **Navigation goes through `INavigationService` and is requested by ViewModel type**, never by page type or string. `ShellPage` owns the `NavigationView` and the content `Frame`; the frame is private to the service. ViewModel-to-Page pairs are declared in one place, `App/Services/ViewRegistry.cs`, one line per destination. The interface is Core-side and `Frame`-free so ViewModels stay testable; the implementation is App-side because it holds the frame.
- **Pages resolve their own ViewModel** via `App.GetService<T>()`, *before* `InitializeComponent()` — WinUI builds pages with a parameterless constructor during `Frame.Navigate`, so constructor injection isn't available to them. This is the one sanctioned exception to the DI rules.
- **The database initializes itself on first run** at `%LOCALAPPDATA%\ProjectPantry\pantry.db`, applying EF Core migrations.

Full conventions are in [CONTRIBUTING.MD](CONTRIBUTING.MD).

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
dotnet build src\ProjectPantry.App -p:Platform=x64
dotnet run   --project src\ProjectPantry.App -p:Platform=x64
```

Or open `ProjectPantry.sln`, set **ProjectPantry.App** as the startup project, platform **x64**, and run.

WinUI requires a concrete architecture — `Any CPU` will not build. If the platform dropdown says `Any CPU`, change it to `x64` (or `ARM64` on ARM hardware).

Pass `-p:Platform=x64` on **both** commands. Omitting it changes where output lands, and `dotnet run` can then look for an app host that isn't there and fail even though the build succeeded. Running the built exe directly always works:

```powershell
.\src\ProjectPantry.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\ProjectPantry.App.exe
```

### Run the tests (any OS)

```bash
dotnet test tests/ProjectPantry.Tests
```

Or in Docker — same result on every machine, and the image build fails if a test fails:

```bash
docker build -t pantry-tests .
```

### Continuous integration

Every pull request, whatever branch it targets, and every push to `master` runs [`.github/workflows/ci.yml`](.github/workflows/ci.yml) on GitHub Actions:

| Job | What it checks |
|---|---|
| **Tests (Linux)** | The full test suite on Ubuntu |
| **Build app + tests (Windows)** | The WinUI 3 app compiles for x64 and ARM64 (catches XAML / `x:Bind` errors) and the tests pass on Windows |
| **Docker test image** | `docker build` still succeeds, so the Dockerfile and devcontainer keep working |

Results show up as checks on the PR and on the **Actions** tab. A red check means don't merge yet.

---

## Platform support

`ProjectPantry.App` **cannot be built on Linux or macOS.** The WinUI XAML markup compiler is a Windows executable; `EnableWindowsTargeting=true` gets past the framework-reference check but the build still fails at the markup compiler.

`ProjectPantry.Core` and `ProjectPantry.Tests` target plain `net10.0` and work anywhere. On a non-Windows machine:

```bash
dotnet build src/ProjectPantry.Core
dotnet test  tests/ProjectPantry.Tests
```

That covers most of the codebase — ViewModels, services, repositories, and entities all live in Core. Only Views and the navigation *implementation* require Windows.

### ARM64

The app builds and runs on ARM64, but **receipt scanning on the PC isn't supported there yet.** The Tesseract package ships x86 and x64 native libraries only, so an ARM64 build can't load the OCR engine. Scanning a receipt shows "Receipt scanning isn't supported on ARM64 yet" instead of a generic error. Reading receipts with AI (the **Read receipts with AI** switch in Settings) doesn't use Tesseract and works on ARM64. Everything else in the app is unaffected.

Build Core on its own before pushing even on Windows. It's the only check that catches a WinUI type leaking into Core; building App alone won't, because App supplies the WinUI assemblies to its project reference.

Avoid building the same working tree from both a Linux container and Windows; the `obj/` folders end up with conflicting runtime identifiers. `git clean -xdf src tests` clears it.

### Troubleshooting

| Symptom | Cause |
|---|---|
| `NETSDK1100: set the EnableWindowsTargeting property` | Building the App project on a non-Windows OS. Use Core + Tests instead. |
| `XamlCompiler ... output.json was not created` | Same — the markup compiler can't run outside Windows. |
| `CS0234: 'UI' does not exist in the namespace 'Microsoft'` when building Core | An App-side file is in the Core project. Compare each file's `namespace` to its folder and `git mv` it. Don't add a WinUI reference to Core. |
| `WMC1509` + `WMC9999: Object reference not set` | Usually a cascade from a failed C# compile — fix the `CS####` errors above it. If it survives a clean compile, stale `obj/`: `git clean -xdf src tests`. |
| Exit code `-1073741189` (`0xC000027B`), no window, nothing in Event Viewer | Stowed exception: a managed throw inside a `Page` constructor during `Frame.Navigate`. Usually a DI resolve failing in `ShellPage`. Debug with F5 and CLR exceptions enabled. |
| Builds fine, no window appears, dies instantly | Exception in the `App` constructor, often a DI registration error caught by `ValidateOnBuild`. Run under the debugger (F5). |
| Builds fine, dies after several seconds | Past the constructor — look at `InitializeAsync()` migrations or shell construction. Rename `%LOCALAPPDATA%\ProjectPantry` to rule out bad database state. |
| `dotnet build` succeeds but `dotnet run` fails immediately | Platform mismatch. Add `-p:Platform=x64` to both, or launch the exe directly. |
| VS Code shows missing-assembly errors in `ProjectPantry.App` while `dotnet build` succeeds | Expected. The C# language server skips the XAML markup compiler, so it never sees the generated partial classes. `dotnet build` is authoritative. |

---

## Current status

Sprint 3 — AI-assisted features on top of the pantry and the receipt pipeline.

Built:

- **App shell.** `NavigationView` with Home, Pantry, Recipes, Receipt Import, Receipt History and Settings; DI container in `App.xaml.cs`; logging to `%LOCALAPPDATA%\ProjectPantry\logs`
- **Pantry.** Add, edit and delete ingredients and pantry entries; search, category filter and quantity sort; a Home summary
- **Database.** SQLite + EF Core, created and migrated at startup
- **Receipts.** Upload a JPG, PNG, WebP or HEIC photo; local OCR with Tesseract; rule-based ingredient classification with a review step; import into the pantry; purchase history and retailer detection
- **Alias learning.** Corrections made during review are remembered for the next receipt
- **AI, optional.** Recipe generation from what is in the pantry, soonest-to-expire first, through Anthropic, OpenAI or Google Gemini; receipt reading through Anthropic instead of local OCR
- **Tests.** xUnit tests for Core, run with `dotnet test` or the Docker image

Not built yet:

- dietary and cooking-time filters
- meal completion tracking that deducts what was cooked from the pantry
- cooking history and nutrition estimates, deferred with the reasons in [`docs/sprint4/recipe-details.md`](docs/sprint4/recipe-details.md)
- waste reporting

The design notes for each lane are in [`docs/`](docs/).

## Roadmap

1. **Sprint 1** — app shell, navigation, SQLite database, manual pantry inventory
2. **Sprint 2** — receipt pipeline: OCR, ingredient classification, review and import into the pantry, purchase history
3. **Sprint 3** — recipes from what's on hand and what's expiring soon, alias learning, AI receipt reading
4. **Later** — dietary and cooking-time filters, usage tracking, waste reporting

---

## Contributing

See [CONTRIBUTING.MD](CONTRIBUTING.MD) for branch naming, the review workflow, folder and namespace rules, the MVVM / DI / navigation conventions, and how to diagnose WinUI's less helpful build and startup errors. Every change needs review from at least one other contributor before merge.

## License

Currently unlicensed unless otherwise specified.

## Notes

Project Pantry is intentionally focused on a small, everyday problem: reducing grocery waste and making dinner planning less frustrating. The aim is not to replace every recipe site, but to help people make better use of what they already own.
