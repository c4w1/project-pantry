# PantryPal (Project Pantry)

An AI-assisted Windows desktop app that keeps track of what's in your pantry, reads grocery receipts, and suggests recipes you can make with what you already have. The goal is less food waste, fewer duplicate purchases, and an easy answer to *"what can I make tonight?"*

COSC 340, Fall 2026, Team 1: Vincent, Cameron, Allen, Min Jae, John

## Features

| Area | What it does | Sprint |
|---|---|---|
| **Pantry management** | Add, edit, remove, search, and filter pantry items; track quantities | 1 |
| **Settings & API key** | Enter your own AI API key; stored locally and securely | 1 |
| **Receipt intelligence** | Upload a receipt, extract the ingredients, identify the store (Target, Walmart, Kroger, …), and update the pantry automatically | 2 |
| **AI recipe assistant** | Generate recipes from what's in the pantry, using up the ingredients that need it first; update inventory after cooking | 3 |
| **Personalization** | Learns which ingredient combinations you like from recipe feedback, so suggestions improve over time | 4 |

All data stays on your machine in a local SQLite database. The app calls the AI provider directly with **your** API key.

## Tech stack

- **UI:** WinUI 3 (Windows App SDK 1.8), .NET 10, C#
- **Architecture:** MVVM with [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/)
- **Storage:** SQLite with EF Core 10 (migrations)
- **Tests:** xUnit, runnable locally or in Docker

## Repository layout

```
ProjectPantry.sln
├── src/
│   ├── ProjectPantry.App/          WinUI 3 client (Windows only)
│   │   ├── Assets/                 images, icons, static resources
│   │   ├── Converters/             IValueConverter implementations for XAML bindings
│   │   ├── Styles/                 shared ResourceDictionary files
│   │   └── Views/                  XAML pages and user controls
│   └── ProjectPantry.Core/         everything that isn't UI (builds on any OS)
│       ├── Data/
│       │   ├── Entities/           types that map to SQLite tables
│       │   └── Repositories/       read/write those entities
│       ├── Helpers/                small, stateless utilities
│       ├── Models/                 domain models the ViewModels bind to
│       ├── Services/               app services (DatabaseService, NavigationService, AI client)
│       └── ViewModels/             MVVM view models
├── tests/
│   └── ProjectPantry.Tests/        xUnit tests for Core
└── Dockerfile                      builds Core and runs the tests in Linux
```

**Rule of thumb:** if it needs `Microsoft.UI.*` (XAML, controls, windows), it goes in **App**. Everything else goes in **Core**, so it can be unit-tested and built in Docker.

Namespaces follow the folders: `src/ProjectPantry.Core/Services/DatabaseService.cs` → `ProjectPantry.Core.Services`, and `src/ProjectPantry.App/Views/PantryPage.xaml` → `ProjectPantry.App.Views`. See [CONTRIBUTING.MD](CONTRIBUTING.MD) for branch naming and the review workflow.

## Getting started

### Prerequisites

- Windows 10 (1809) or later, or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (**x64**)
- JetBrains Rider or Visual Studio 2022+ (with the *Windows application development* workload)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (optional, only needed for the containerized test run)

You don't need to install the Windows App SDK runtime separately. The app is unpackaged and self-contained.

### Run the app

In Rider or Visual Studio: open `ProjectPantry.sln`, set **ProjectPantry.App** as the startup project with platform **x64**, and run.

Or from a terminal in the repo root:

```
dotnet run --project src/ProjectPantry.App
```

### Run the tests

```
dotnet test tests/ProjectPantry.Tests
```

Or in Docker, which gives the same result on every machine. Start Docker Desktop first. The build fails if any test fails:

```
docker build -t pantry-tests .
```

Run one of these before opening a pull request.

## Database

SQLite via EF Core. The app creates and upgrades the database on startup at `%LOCALAPPDATA%\ProjectPantry\pantry.db`. Delete that file to start fresh.

- Tables: `Ingredients`, `Inventory`, `UserSettings` (key/value; **never** secrets, since the API key goes in Windows Credential Locker)
- Entities: `src/ProjectPantry.Core/Data/Entities/`; context: `Data/PantryDbContext.cs`
- Access data only through the repositories in `Data/Repositories/` (`IIngredientRepository`, `IInventoryRepository`, `IUserSettingsRepository`)

**Changing the schema:** edit the entity or `PantryDbContext`, then add a migration and commit the generated files:

```
dotnet tool restore        # first time only; installs dotnet-ef from dotnet-tools.json
dotnet ef migrations add <DescriptiveName> --project src/ProjectPantry.Core --output-dir Data/Migrations
```

A test fails if the model changes without a migration, so you can't forget.

## How we write MVVM code

The worked example is `Core/ViewModels/MainViewModel.cs` + `App/Views/MainPage.xaml`.

- **ViewModels** inherit `ViewModelBase`, which provides `Title` and `IsBusy`/`IsNotBusy`.
- **Bindable state:** `[ObservableProperty] public partial string Name { get; set; }`. The toolkit generates the change notifications.
- **Actions:** put `[RelayCommand]` on a method `Save()` and a `SaveCommand` is generated for buttons to bind to. Use `CanExecute = nameof(CanSave)` to enable or disable it.
- **Views** only declare layout and bindings. Bind with `{x:Bind ViewModel.Name, Mode=TwoWay}`. `x:Bind` is checked at compile time, so typos fail the build.
- **No logic in code-behind** (`*.xaml.cs`) beyond `InitializeComponent()` and exposing the `ViewModel` property.
- **Models vs. Entities:** `Models/` is what the UI binds to; `Data/Entities/` is what SQLite maps to. Keep them separate even when they look alike.
- **Every ViewModel gets tests** in `tests/ProjectPantry.Tests/ViewModels/`.

### Adding a new page

1. `src/ProjectPantry.Core/ViewModels/FooViewModel.cs`: a `partial class FooViewModel : ViewModelBase`
2. `src/ProjectPantry.App/Views/FooPage.xaml` (+ `.xaml.cs` with `public FooViewModel ViewModel { get; } = new();`)
3. `tests/ProjectPantry.Tests/ViewModels/FooViewModelTests.cs`
4. Hook the page into navigation (once the app shell from APP-07 lands)

ViewModels are currently created directly in each page. When dependency injection is added (APP-05), they'll be resolved from the service provider instead.

## Troubleshooting

| Problem | Fix |
|---|---|
| `No .NET SDKs were found` | That terminal is probably using 32-bit `C:\Program Files (x86)\dotnet`. Run `where.exe dotnet` and make sure `C:\Program Files\dotnet\` comes first on your PATH. |
| `docker build` says `open //./pipe/dockerDesktopLinuxEngine` | Docker Desktop isn't running. Start it, wait for *Engine running*, and try again. |
| App build errors about `AnyCPU` / RuntimeIdentifier | Build the App project with platform **x64** (or ARM64), not Any CPU. |
| `bin/` or `obj/` shows up in `git status` | Build output should never be committed. Run `git rm -r --cached <folder>`; `.gitignore` already excludes these. |

## Package versions

Versions are pinned in the `.csproj` files so everyone builds the same thing: Windows App SDK `1.8.260921001`, CommunityToolkit.Mvvm `8.4.2`, xUnit `2.9.3`. Update them in one PR, and run the tests and the Docker build before merging.
