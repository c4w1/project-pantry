# Project Pantry

An AI-assisted desktop pantry and meal-planning app for people who shop first and decide what to cook later. Project Pantry helps track what's in the kitchen, guides users through reviewing grocery receipt scans before importing them, and suggests meals based on ingredients already on hand.

**WinUI 3 · C# / .NET 10 · MVVM · SQLite**

[![CI](https://github.com/c4w1/project-pantry/actions/workflows/ci.yml/badge.svg)](https://github.com/c4w1/project-pantry/actions/workflows/ci.yml)

---

## Overview

Most home cooks deal with the same problem: ingredients pile up, half-used items get forgotten, and meal planning starts from scratch every week. Traditional recipe apps assume you plan meals *before* shopping. In reality many people buy groceries first and then improvise, which leaves a gap between what's in the pantry and what recipe platforms recommend.

Project Pantry helps close that gap by combining three pieces:

- receipt-assisted inventory entry, with a review step before import
- a live view of what's currently available
- AI-generated meal ideas based on ingredients already on hand

The aim is to make it easier to keep track of groceries and decide what to cook. It is an early-stage project, so receipt recognition and AI suggestions need human review.

## Core features

- Maintain pantry ingredients and quantities manually, or start from a grocery receipt
- Scan JPG, PNG, WebP, or HEIC/HEIF receipt images up to 20 MB; review extracted lines and classified ingredients before importing
- Search, filter pantry items by category, and sort by quantity
- Generate recipes from pantry ingredients using your own Anthropic, OpenAI, or Google Gemini API key
- Choose recipe count, servings, meal type, and a maximum total cooking time
- Save recipes to revisit later
- Choose a System, Light, or Dark appearance

## Target users

Project Pantry is intended for people who want to track groceries at home and get meal ideas from ingredients they already have.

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

This is a **local desktop application**. There is no Project Pantry account, server, or cloud database. Pantry data lives in a SQLite file on the user's machine. When an AI feature is used, the relevant request is sent directly to an AI provider; recipe requests go to the selected provider, while AI receipt reading always uses Anthropic. See [AI setup and data handling](#ai-setup-and-data-handling).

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
| [.NET 10 SDK](https://dotnet.microsoft.com/download) | Building and running from source |
| Windows 10 version 1809 (build 17763) or later | Running the app |
| .NET 10 Runtime | Running a framework-dependent app build |
| Visual Studio 2022 or JetBrains Rider with Windows app development support | Optional IDE for running / debugging |
| Docker (optional) | Reproducing the CI test run |

The app is unpackaged and uses the self-contained Windows App SDK deployment (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`), so there's no MSIX step or separate Windows App SDK runtime install. The current build still requires the .NET 10 Runtime when run; it is not a self-contained .NET publish or a single-file executable.

### Build and run from source (Windows)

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

For ARM64 hardware, substitute `ARM64` for `x64`. The Windows app can run on ARM64, but local Tesseract receipt scanning is not supported there; see [known limitations](#known-limitations).

### First launch and basic use

On first launch, the app creates its local database and applies migrations. The main files are stored under `%LOCALAPPDATA%\ProjectPantry`:

- `pantry.db` — pantry, receipt history, saved recipes, and preferences
- `api-keys.dat` — API keys encrypted for the current Windows user with Windows DPAPI
- `logs\` — rolling diagnostic logs

Start by adding ingredients in **Pantry**, either manually or by importing a receipt. For a receipt, select or drop an image, scan it, review and correct the extracted lines, classify the items, then confirm the import. Items are not added until you complete the confirmation step.

To get recipe ideas, configure an AI provider in **Settings**, add ingredients to your pantry, then use **Recipes**. Generated recipes can be opened and saved; unsaved generated results are replaced when you generate again. The **Home** page summarizes the current pantry.

Choose **System**, **Light**, or **Dark** under **App theme** in Settings. The appearance changes immediately; select **Save Settings** to keep the choice after restarting.

### AI setup and data handling

AI is optional. Recipe generation and AI receipt reading require an API key from the corresponding provider and an internet connection. Create a key in the provider's account and billing console:

- [Anthropic API keys](https://console.anthropic.com/settings/keys)
- [OpenAI API keys](https://platform.openai.com/api-keys)
- [Google AI Studio API keys](https://aistudio.google.com/app/apikey)

In the app, open **Settings**:

1. Choose **Anthropic**, **OpenAI**, or **Google Gemini**.
2. Choose a model. The least expensive listed model is selected by default; check the provider's pricing and usage limits.
3. Paste that provider's API key into **API Key**.
4. Select **Save Settings**. **Test Connection** can check the key, but does not save it.
5. To use AI for receipt photos, separately turn on **Read receipts with AI (uses your API key)** and save. This feature uses the Anthropic key and Anthropic service regardless of the recipe provider selected above.

The app stores keys outside the SQLite database, encrypted with Windows DPAPI for the current Windows user. Do not share your key or commit it to source control. Recipe requests send the pantry information and recipe options needed to generate suggestions to the selected provider. With AI receipt reading enabled, the receipt image is sent to Anthropic. The provider may charge your account for these requests; review its terms, privacy policy, and pricing.

When AI receipt reading is off, the receipt is read on this PC. If AI receipt reading is enabled but cannot be used, the app attempts local reading and displays a review note. Review all extracted text and classifications before importing.

### Release build and installation status

There is not currently a downloadable installer or a GitHub Actions release artifact. To create a local x64 Release build:

```powershell
dotnet build src\ProjectPantry.App\ProjectPantry.App.csproj --configuration Release -p:Platform=x64
```

The executable is written to `src\ProjectPantry.App\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\`. Keep the complete build output together; do not copy or distribute only `ProjectPantry.App.exe`, because it depends on files alongside it. Running this build requires the .NET 10 Runtime. A clean-machine installation has not yet been verified.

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

The app builds and runs on ARM64, but **local receipt scanning isn't supported there yet.** The Tesseract package ships x86 and x64 native libraries only, so an ARM64 build can't load the local OCR engine. AI receipt reading can work on ARM64 when enabled in Settings and the Anthropic request succeeds; if it falls back to local OCR, that fallback is unsupported.

### Known limitations

- **Receipt recognition needs review.** OCR can omit or misread text, and ingredient classification and retailer identification use rules and matching heuristics. Check the extracted lines and classified ingredients before confirming an import. Corrections can help the app recognize later receipts, but do not guarantee a match.
- **HEIC/HEIF support depends on Windows codecs.** Reading these formats may require the HEIF and HEVC image extensions on the PC. If a photo cannot be decoded, export it as JPG and try again. Receipt images must be one of the supported formats and no larger than 20 MB.
- **Inventory units are not converted.** Quantities with different units remain separate (for example, 1 kg and 500 g are not combined). Keep quantities and units accurate when adding or correcting items.
- **Recipes are AI-generated suggestions, not verified instructions.** Review ingredient amounts, timing, substitutions, and food-safety guidance before cooking. Recipe requests require a working provider account, network access, and may incur provider charges.
- **Some planned workflows are not implemented.** The app does not yet track meals cooked against pantry stock, report food waste, or filter recipes by dietary restrictions.
- **No account, cloud sync, or built-in backup.** App data is stored in the current Windows user's local app-data folder. Back up `%LOCALAPPDATA%\ProjectPantry` using your normal backup process. API keys are separately encrypted for the current Windows user; moving `api-keys.dat` to another Windows account does not make that account able to decrypt the keys.
- **No installer or published release package yet.** The repository currently documents building from source; see [Release build and installation status](#release-build-and-installation-status).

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

- **App shell.** `NavigationView` with Home, Pantry, Receipt Import, Recipes, Saved Recipes, Receipt History and Settings; light, dark and system themes; logging to `%LOCALAPPDATA%\ProjectPantry\logs`
- **Pantry.** Add, edit and delete ingredients and pantry entries; search, category filter and quantity sort; a Home summary
- **Database.** SQLite + EF Core, created and migrated at startup
- **Receipts.** Upload a JPG, PNG, WebP or HEIC/HEIF photo up to 20 MB; local OCR with Tesseract; rule-based ingredient classification with a review step; import into the pantry; purchase history and retailer detection
- **Alias learning.** Corrections made during review are remembered for the next receipt
- **Recipes.** Generate AI recipes using pantry ingredients and options for servings, meal type, recipe count and maximum cooking time; open and save recipes
- **AI receipt reading, optional.** Attempt to read receipt images with Anthropic instead of local OCR; requires the separate opt-in setting and an Anthropic API key, and falls back to local OCR when possible
- **Tests.** xUnit tests for Core, run with `dotnet test` or the Docker image

Not built yet:

- dietary-restriction recipe filters
- meal completion tracking that deducts what was cooked from the pantry
- cooking history and nutrition estimates, deferred with the reasons in [`docs/sprint4/recipe-details.md`](docs/sprint4/recipe-details.md)
- waste reporting

The design notes for each lane are in [`docs/`](docs/).

## Roadmap

1. **Sprint 1** — app shell, navigation, SQLite database, manual pantry inventory
2. **Sprint 2** — receipt pipeline: OCR, ingredient classification, review and import into the pantry, purchase history
3. **Sprint 3** — recipes from what's on hand and what's expiring soon, alias learning, AI receipt reading
4. **Later** — dietary-restriction filters, meal usage tracking, waste reporting

---

## Contributing

See [CONTRIBUTING.MD](CONTRIBUTING.MD) for branch naming, the review workflow, folder and namespace rules, the MVVM / DI / navigation conventions, and how to diagnose WinUI's less helpful build and startup errors. Every change needs review from at least one other contributor before merge.

## License

Currently unlicensed unless otherwise specified.

## Notes

Project Pantry is intentionally focused on a small, everyday problem: reducing grocery waste and making dinner planning less frustrating. The aim is not to replace every recipe site, but to help people make better use of what they already own.
