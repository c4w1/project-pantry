# Contributing to Project Pantry

Thanks for helping improve Project Pantry.

## How to contribute

1. Create a feature branch from `main` (or fork the repository).
2. Make small, focused changes that relate to one topic or issue.
3. Keep commits clear and descriptive.
4. Open a pull request when your work is ready for review.

## Branch naming

Branch names should include the type of work, the topic or component, and the netID of the person making the change:

```
<type>/<topic>/<netID>
```

Types in use: `feature`, `bugfix`, `chore`, `docs`.

Examples:

- `feature/di-container/vguo1`
- `feature/pantry-inventory/vguo1`
- `bugfix/receipt-scan-validation/vguo1`
- `docs/readme-update/vguo1`

The exact naming can be flexible, but it should still clearly communicate the purpose of the branch.

## Pull request workflow

Before a branch is merged, someone else must review the code.

- push your changes to your branch
- open a pull request
- at least one other contributor reviews it
- address requested changes before merging

Do not merge without review unless you have a genuinely good reason.

**Reference the ticket ID in the PR title** (e.g. `APP-04 — Set up dependency injection container`) and list which tickets it depends on and blocks. Sprint 1 has several tickets that hand conventions to each other; the dependency chain is the fastest way for a reviewer to understand why a PR is shaped the way it is.

---

## Solution layout

This is a **WinUI 3 desktop app on .NET 10**, split across three projects. This split is load-bearing, not cosmetic — see "Why the split matters" below.

```
project-pantry/
├── ProjectPantry.sln
├── Dockerfile                      # builds + tests Core on Linux (CI check)
├── src/
│   ├── ProjectPantry.App/          # WinUI 3 — Windows only
│   │   ├── Assets/                 # images, icons, static resources
│   │   ├── Converters/             # IValueConverter implementations
│   │   ├── Styles/                 # shared ResourceDictionary files (UI-04)
│   │   ├── Views/                  # XAML pages and user controls
│   │   ├── App.xaml / App.xaml.cs  # composition root — DI container (APP-04)
│   │   ├── MainWindow.xaml(.cs)
│   │   └── app.manifest
│   └── ProjectPantry.Core/         # platform-independent — builds anywhere
│       ├── Data/
│       │   ├── Entities/           # types that map to SQLite tables (DB-03..DB-05)
│       │   └── Repositories/       # repository layer (DB-07)
│       ├── Helpers/                # small, stateless utilities (e.g. AppPaths)
│       ├── Models/                 # domain models the UI binds to (PAN-01, PAN-02, SET-02)
│       ├── Services/               # DatabaseService (DB-02), IAppInfoService
│       └── ViewModels/             # MVVM view models
└── tests/
    └ ProjectPantry.Tests/          # xUnit tests for Core — mirror Core's folders
```

### Where new files go

| Folder | Project | What goes here |
|---|---|---|
| `Assets/` | App | Images, icons, static resources |
| `Converters/` | App | `IValueConverter` implementations used in XAML bindings |
| `Styles/` | App | Shared `ResourceDictionary` files |
| `Views/` | App | XAML pages and user controls |
| `Data/Entities/` | Core | Types that map directly to SQLite tables |
| `Data/Repositories/` | Core | Repository classes that read/write those entities |
| `Helpers/` | Core | Small, stateless utility classes |
| `Models/` | Core | Domain models that ViewModels bind to |
| `Services/` | Core | App-level services (`DatabaseService`, `IAppInfoService`) |
| `ViewModels/` | Core | MVVM view models |

**Rule of thumb: if it needs `Microsoft.UI.*`, it goes in App. Everything else goes in Core so it can be tested.**

`INavigationService` (APP-07) is the known exception — it holds a WinUI `Frame`, so the implementation lives in App even though the interface belongs in Core.

### Namespaces

Namespaces mirror the **project plus folder path**, including the `.Core` segment:

| File | Namespace |
|---|---|
| `src/ProjectPantry.Core/Services/DatabaseService.cs` | `ProjectPantry.Core.Services` |
| `src/ProjectPantry.Core/Data/Entities/PantryItem.cs` | `ProjectPantry.Core.Data.Entities` |
| `src/ProjectPantry.Core/ViewModels/MainViewModel.cs` | `ProjectPantry.Core.ViewModels` |
| `src/ProjectPantry.App/Views/MainPage.xaml.cs` | `ProjectPantry.App.Views` |
| `src/ProjectPantry.App/App.xaml.cs` | `ProjectPantry.App` |

Do **not** drop the `.Core` segment. A file in `Core/Services/` is `ProjectPantry.Core.Services`, never `ProjectPantry.Services`.

Use file-scoped namespace declarations (`namespace ProjectPantry.Core.Services;`).

### Project root

Don't add new files to a project root. The only root-level files in `ProjectPantry.App` are `App.xaml(.cs)`, `MainWindow.xaml(.cs)`, `app.manifest`, and the `.csproj` — WinUI's generated partial classes expect them there.

Every folder above should exist in source control, with a `.gitkeep` if it's otherwise empty, so parallel tickets don't each invent a differently-named variant.

### Models/ vs Data/Entities/

A deliberate split: `Models/` is what the UI binds to, `Data/Entities/` is what SQLite maps to. They may look nearly identical in Sprint 1 — keep them separate anyway so the Sprint 2 receipt pipeline doesn't force a refactor.

---

## Why the split matters

`ProjectPantry.App` **cannot be built on Linux or macOS.** The WinUI XAML markup compiler is a Windows executable. Setting `EnableWindowsTargeting=true` gets past the framework-reference check but the build then dies at the markup compiler regardless.

`ProjectPantry.Core` and `ProjectPantry.Tests` target plain `net10.0` and build and test on any OS, including the Docker image in this repo.

Practical consequences:

- **Put logic in Core.** A ViewModel or service in Core is testable in CI on every push. The same code in App is only verifiable by someone launching the app on Windows.
- **Non-Windows contributors** can do most Sprint 1 work. Build Core, run the tests, review Core diffs.
- **Windows-only tickets** (APP-07's `NavigationService`, anything in `Views/`) need a Windows machine. Plan who owns those.
- **Don't build the same working tree from both a Linux container and Windows.** The `obj/` folders will end up with conflicting RIDs and asset files and produce errors that look like corruption. `git clean -xdf src tests` if it happens.

---

## Architecture conventions

### MVVM

MVVM uses [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/).

- ViewModels inherit `ViewModelBase`
- State is declared with `[ObservableProperty]`, actions with `[RelayCommand]`
- Use the **partial property** form, not the older backing-field form:

```csharp
[ObservableProperty]
public partial string Status { get; set; } = string.Empty;
```

- Views bind with `x:Bind ViewModel.Property` (add `Mode=OneWay` for anything that changes after load)

See `MainViewModel` / `MainPage` for the reference pattern.

### Dependency injection (APP-04)

`App.xaml.cs` is the **single composition root**. All registrations happen in `ConfigureServices()`.

**Lifetimes:**

| Kind | Lifetime | Why |
|---|---|---|
| Services | `AddSingleton` | Hold shared state (DB factory, nav frame, cache); must be safe to resolve anywhere |
| ViewModels | `AddTransient` | Fresh instance per navigation, so returning to a page gives clean state |
| Scoped | not used | There is no request scope in a desktop app. Raise it in review first |

**Rules:**

1. **Register services against their interface** — `AddSingleton<IDatabaseService, DatabaseService>()` — so tests can substitute a fake. Register ViewModels as their concrete type; they aren't abstracted.
2. **Register the type the consumer actually asks for.** `DatabaseService`'s constructor takes `IDbContextFactory<PantryDbContext>`, so that interface is what gets registered, not the concrete `PantryDbContextFactory`.
3. **No `new`'d services and no second `ServiceCollection`.** If you need a type injected, register it in `ConfigureServices`.
4. **Nothing in Core references `App`.** Never call `App.GetService<T>()` from a ViewModel or service — Core must not depend on the App project, and the tests construct ViewModels directly with fakes. Dependencies come through the constructor.
5. **Service constructors must stay cheap.** The provider is built with `ValidateOnBuild = true`, which constructs the whole graph during the `App` constructor. No file I/O, no opening connections, no migrations in a constructor — put that in a `Task InitializeAsync()` and await it from `OnLaunched` before the first window activates.
6. **Views are the one sanctioned exception** and only for their own ViewModel. WinUI constructs pages through a parameterless constructor during `Frame.Navigate`, so a page can't receive its ViewModel by constructor injection yet. Resolve it *before* `InitializeComponent()`, because `x:Bind` evaluates during initialization. APP-07 removes this exception.

### Database

- SQLite via EF Core. The database lives at `%LOCALAPPDATA%\ProjectPantry\pantry.db`.
- `IDatabaseService.InitializeAsync()` creates the file and applies pending migrations. It runs once, from `OnLaunched`, awaited before any window is created.
- Schema changes go through EF Core migrations — never edit the database by hand.
- Repositories (`Data/Repositories/`) take an `IDbContextFactory<PantryDbContext>` and create a context per operation.

---

## Building and running

### Prerequisites

| Need | For |
|---|---|
| .NET 10 SDK | Everything |
| Windows 10 1809 (build 17763) or later | Running the app |
| Visual Studio 2022 or Rider with the Windows app development workload | Running / debugging the app |
| Docker (optional) | Reproducing the CI test run |

### Run the app (Windows only)

```powershell
dotnet run --project src\ProjectPantry.App
```

Or open `ProjectPantry.sln`, set **ProjectPantry.App** as the startup project, platform **x64**, and run. WinUI needs a concrete architecture — `Any CPU` will not work.

### Build and test Core (any OS)

```bash
dotnet build src/ProjectPantry.Core
dotnet test  tests/ProjectPantry.Tests
```

Or in Docker, which is the same check CI runs:

```bash
docker build -t pantry-tests .
```

The image build fails if any test fails.

### Editor note

VS Code's C# language server does a design-time build that **skips the XAML markup compiler**, so it never sees the generated `App.g.i.cs` / `MainPage.g.i.cs` partials. It will report phantom missing-assembly and `InitializeComponent` errors in `ProjectPantry.App` even when `dotnet build` succeeds.

- `dotnet build` is authoritative; the Problems panel is advisory **for the App project only**
- Set `"dotnet.defaultSolution": "ProjectPantry.sln"` in `.vscode/settings.json` to reduce it
- Diagnostics for Core and Tests are trustworthy
- Visual Studio and Rider run the markup compiler during design-time build and show a clean editor

---

## Code expectations

- Keep changes scoped to the task being worked on. If you must touch an unrelated file to make the build work, call it out explicitly in the PR.
- Write readable, maintainable code
- Follow the conventions already in use
- Enable and respect nullable reference types — both projects build with `<Nullable>enable</Nullable>`
- **Test changes when possible.** Anything in Core should have an xUnit test; that's the main reason Core exists.
- Document significant decisions, especially conventions other tickets will inherit

### Tests

- `tests/ProjectPantry.Tests` mirrors Core's folder structure (`Data/`, `Services/`, `ViewModels/`)
- Test ViewModels by constructing them directly with fake dependencies — never through the DI container
- Database tests should use a temporary or in-memory SQLite database, never the real `%LOCALAPPDATA%` file

---

## Commit guidance

Use commit messages that explain what changed and why:

- `Add DI container and register MainViewModel (APP-04)`
- `Fix inventory item duplication bug`
- `Update contribution workflow documentation`

Prefix with the ticket ID where one exists.

---

## Resolving merge conflicts

Sprint 1 has several tickets touching `App.xaml.cs` — it's the composition root, so DI, database, navigation, and logging all land there. Conflicts in that file are expected.

**Do not resolve them by accepting both sides.** That produces duplicate `using` directives, two `OnLaunched` declarations, and — worse — a service both registered in the container *and* newed up inline, which silently defeats the singleton. Read both sides, decide what the merged behavior should be, and write it.

When a conflict involves a service registration, the container wins. Move the incoming code into `ConfigureServices()` rather than leaving a parallel static field next to it.

---

## Questions

If you are unsure about a contribution or workflow, ask before making major changes. It is better to check early than to revise a large change later.

Conventions that affect more than one ticket — namespaces, lifetimes, where a folder lives — should be settled in review and written down here, not decided independently in two branches.
