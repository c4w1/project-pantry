# Contributing to Project Pantry

Thanks for helping improve Project Pantry.

If you are new to the repo, read this file top to bottom once. It is written to be
self-contained: together with [README.md](README.md) it should tell you what the project
is, how it is laid out, why it is laid out that way, and which conventions other
tickets will inherit from your PR.

## How to contribute

1. Create a feature branch from `master` (or fork the repository).
2. Make small, focused changes that relate to one topic or issue.
3. Keep commits clear and descriptive.
4. Open a pull request when your work is ready for review.

## Branch naming

Branch names should include the type of work, the topic or component, and the netID of the person making the change:

```
<type>/<topic>/<netID>
```

Types in use: `feature`, `fix` (older branches use `bugfix`), `chore`, `docs`.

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
- wait for the **CI** checks to pass (tests on Linux and Windows, WinUI build, Docker image). If CI is red, fix it before merging, even if a reviewer approved

Do not merge without review unless you have a genuinely good reason.

**Reference the ticket ID in the PR title** (e.g. `APP-04 — Set up dependency injection container`) and list which tickets it depends on and blocks. Sprint 1 has several tickets that hand conventions to each other; the dependency chain is the fastest way for a reviewer to understand why a PR is shaped the way it is.

**If your ticket blocks other people, publish the interface contract in the PR description.** Don't make three downstream contributors read your source to get started. APP-07 is the reference example: its PR states the exact line to copy into a page code-behind and the exact one-line registration for a new destination. Anything blocking two or more lanes should do the same.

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
│   │   ├── Services/               # WinUI-dependent service impls (APP-07)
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
│       ├── Services/               # DatabaseService (DB-02), IDatabaseService, INavigationService
│       └── ViewModels/             # MVVM view models
└── tests/
    └ ProjectPantry.Tests/          # xUnit tests for Core — mirror Core's folders
```

### Where new files go

| Folder | Project | What goes here |
|---|---|---|
| `Assets/` | App | Images, icons, static resources |
| `Converters/` | App | `IValueConverter` implementations used in XAML bindings |
| `Services/` | App | Service **implementations** that require `Microsoft.UI.*`, whose interface lives in `Core/Services/` (`NavigationService`, `ViewRegistry`) |
| `Styles/` | App | Shared `ResourceDictionary` files |
| `Views/` | App | XAML pages and user controls |
| `Data/Entities/` | Core | Types that map directly to SQLite tables |
| `Data/Repositories/` | Core | Repository classes that read/write those entities |
| `Helpers/` | Core | Small, stateless utility classes |
| `Models/` | Core | Domain models that ViewModels bind to |
| `Services/` | Core | App-level services and **all service interfaces** (`DatabaseService`, `IDatabaseService`, `INavigationService`) |
| `ViewModels/` | Core | MVVM view models — **always Core, never App** |

**Rule of thumb: if it needs `Microsoft.UI.*`, it goes in App. Everything else goes in Core so it can be tested.**

`INavigationService` (APP-07) is the documented split case: the **interface** is in
`Core/Services/` because ViewModels consume it, and the **implementation** is in
`App/Services/` because it holds a WinUI `Frame`. The split exists so Core keeps
building on Linux. See "Navigation" below.

> **The namespace is the source of truth for which folder a file belongs in.** If a
> file's `namespace` says `ProjectPantry.App.Services` and the file is sitting in
> `src/ProjectPantry.Core/Services/`, it is in the wrong project — and the error you
> get is a wall of `CS0234: The type or namespace name 'UI' does not exist in the
> namespace 'Microsoft'`, not anything that mentions folders. Check namespace against
> path first when you see that.

### ViewModels live in Core — this is now load-bearing

ViewModels must go in `Core/ViewModels/`, never `App/`. Two reasons, one of them new:

1. **Testability.** A ViewModel in App can only be verified by launching the app on
   Windows. In Core it runs in CI on every push.
2. **`ViewRegistry` references ViewModel types by name from the App project.** If a
   ViewModel is moved App-side, the App project still builds clean and nothing fails
   until someone tries to write a unit test for it — a silent break that surfaces days
   later. Moving a ViewModel out of Core is a breaking change; raise it in review.

### Namespaces

Namespaces mirror the **project plus folder path**, including the `.Core` segment:

| File | Namespace |
|---|---|
| `src/ProjectPantry.Core/Services/DatabaseService.cs` | `ProjectPantry.Core.Services` |
| `src/ProjectPantry.Core/Services/INavigationService.cs` | `ProjectPantry.Core.Services` |
| `src/ProjectPantry.Core/Data/Entities/PantryItem.cs` | `ProjectPantry.Core.Data.Entities` |
| `src/ProjectPantry.Core/ViewModels/DashboardViewModel.cs` | `ProjectPantry.Core.ViewModels` |
| `src/ProjectPantry.App/Services/NavigationService.cs` | `ProjectPantry.App.Services` |
| `src/ProjectPantry.App/Views/DashboardPage.xaml.cs` | `ProjectPantry.App.Views` |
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
- **Build Core on its own before you push:** `dotnet build src/ProjectPantry.Core`.
  This is the cheapest possible check that no `Microsoft.UI.*` type has drifted into
  Core. Building the App project alone will *not* catch it, because App references
  Core and supplies the WinUI assemblies. Core failing to build standalone is that
  guard working as designed, not a broken build.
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

See `DashboardViewModel` / `DashboardPage` for the reference pattern.

### New pages and shared UI theme

Every new page must use the app's shared theme resources. The dictionaries are merged
once in `src/ProjectPantry.App/App.xaml`; do not merge them again in a page or copy
their values into page-local resources. The shared definitions are in
`src/ProjectPantry.App/Styles/`:

| File | Use |
|---|---|
| `Colors.xaml` | Theme-aware semantic brushes for page backgrounds, text, cards, dividers, and status |
| `Spacing.xaml` | Shared page/card padding, spacing, widths, and corner radii |
| `Typography.xaml` | Page titles, subtitles, body text, captions, and status text |
| `Controls.xaml` | Shared card, button, and input-control styles |

Use `{ThemeResource ...}` for theme-dependent brushes so they update with Light, Dark,
and High Contrast. Use `{StaticResource ...}` for spacing and styles. Prefer semantic
resources such as `PantryPageBackgroundBrush` over inline colors, and use the shared
page and control styles instead of setting one-off fonts, margins, padding, or colors.

Start a page with the shared background, page padding, title, and action styles:

```xml
<Page
    x:Class="ProjectPantry.App.Views.ExamplePage"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    Background="{ThemeResource PantryPageBackgroundBrush}">
    <ScrollViewer>
        <StackPanel Padding="{StaticResource PagePadding}"
                    Spacing="{StaticResource SectionSpacing}">
            <TextBlock Text="Example"
                       Style="{StaticResource PantryPageTitleStyle}" />
            <TextBlock Text="Describe the purpose of this page."
                       Style="{StaticResource PantryPageSubtitleStyle}" />
            <TextBox Style="{StaticResource PantryTextBoxStyle}" />
            <StackPanel Orientation="Horizontal"
                        Spacing="{StaticResource StackSpacingDefault}">
                <Button Content="Save"
                        Style="{StaticResource PantryAccentButtonStyle}" />
                <Button Content="Cancel"
                        Style="{StaticResource PantryButtonStyle}" />
            </StackPanel>
        </StackPanel>
    </ScrollViewer>
</Page>
```

For inputs, use the matching shared style (`PantryTextBoxStyle`,
`PantryAutoSuggestBoxStyle`, `PantryComboBoxStyle`, `PantryNumberBoxStyle`,
`PantryDatePickerStyle`, `PantryCheckBoxStyle`, or `PantryPasswordBoxStyle`).
Use `PantrySubtleButtonStyle` for secondary low-emphasis actions,
`PantrySuggestionButtonStyle` for compact suggestion chips, and
`PantryCardButtonStyle` only when a real button is intentionally presented as a card.
Primary and standard action buttons use `PantryAccentButtonStyle` and
`PantryButtonStyle`, respectively; these share a baseline size and preserve WinUI's
built-in focus, keyboard, and interaction states.

Before review, check the page in Light, Dark, and High Contrast, at a narrow window
width, and with keyboard navigation. New UI should keep visible focus, readable labels,
and clear empty, loading, and error feedback where those states apply. Build the App
project on Windows to run the XAML markup compiler; Core tests do not validate page
appearance.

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
5. **Service constructors must stay cheap.** The provider is built with `ValidateOnBuild = true`, which checks during the `App` constructor that every registration can be resolved. It does not construct the services: a singleton is created the first time it is resolved, which for most is during startup or the first navigation. No file I/O, no opening connections, no migrations in a constructor — put that in a `Task InitializeAsync()` and await it from `OnLaunched` before the first window activates.
6. **Views are the one permanent exception**, and only for their own ViewModel. WinUI
   constructs pages through a parameterless constructor during `Frame.Navigate`, so a
   page cannot receive its ViewModel by constructor injection. Resolve it **before**
   `InitializeComponent()`, because `x:Bind` evaluates during initialization.
   APP-07 does not remove this exception — it depends on it.

**When one type must be resolvable by both its interface and its concrete type**, register
it in two lines that share one instance:

```csharp
services.AddSingleton<NavigationService>();
services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<NavigationService>());
```

`AddSingleton<INavigationService, NavigationService>()` on its own registers only the
*mapping*. Resolving the concrete type then builds a **second** instance with
independent state, and `ValidateOnBuild` will not complain. For `NavigationService`
that means the shell initializes one object while every ViewModel navigates through
another with a null frame.

### Navigation (APP-07)

The shell is a persistent `NavigationView` in `ShellPage` hosting a content `Frame`.
Navigation is requested **by ViewModel type**, never by page type or magic string, so
feature lanes never reference each other's `Page` classes.

| Piece | Location |
|---|---|
| `INavigationService`, `INavigationAware` | `Core/Services/INavigationService.cs` |
| `NavigationService` | `App/Services/NavigationService.cs` |
| `ViewRegistry` | `App/Services/ViewRegistry.cs` |
| `ShellPage` | `App/Views/ShellPage.xaml(.cs)` |

`Initialize(Frame)` and `Register<TViewModel, TPage>()` are on the **concrete class only**,
not the interface — `Frame` is a `Microsoft.UI.*` type and would drag WinUI into Core.
`ShellPage`'s constructor is the only sanctioned caller of either. The `Frame` is private
and is never exposed; if you find yourself wanting it, navigate through the service instead.

**How a page gets its ViewModel** — copy this shape, and keep the resolve above `InitializeComponent()`:

```csharp
public sealed partial class InventoryPage : Page
{
    public InventoryViewModel ViewModel { get; }

    public InventoryPage()
    {
        ViewModel = App.GetService<InventoryViewModel>();   // must come first
        InitializeComponent();
    }
}
```

**How to add a destination** — two lines, two files, no conditionals:

```csharp
// App/Services/ViewRegistry.cs, inside RegisterViews()
navigation.Register<MyViewModel, MyPage>();

// App.xaml.cs, inside ConfigureServices()
services.AddTransient<MyViewModel>();
```

Keep `RegisterViews()` a flat list of one-line registrations. A `switch` or `if/else`
chain here produces three-way merge conflicts when parallel lanes each add a
destination; adjacent single lines merge cleanly. Flag any conditional in review.

**Passing a parameter** — implement `INavigationAware` on the destination ViewModel and
the hosting page's `OnNavigatedTo` override forwards it:

```csharp
_navigation.NavigateTo<IngredientDetailViewModel>(ingredientId);

public void OnNavigatedTo(object? parameter)
{
    if (parameter is int ingredientId) { /* ... */ }
}
```

`NavigateTo` returns `false` for a genuine no-op — same page **and** same parameter —
which is what keeps a duplicate off the back stack when the current nav item is
re-selected. The parameter is part of that comparison on purpose: ingredient 4 to
ingredient 7 on the same detail page is a real navigation.

**Division of ownership:** APP-07 owns *reachability* of a destination; UI-03/UI-04 own
*presentation*. `IsSettingsVisible="False"` is deliberate — Settings is a real item in
the nav list, not the built-in `NavigationView` settings pane. A nav item's `Tag` string
is the coupling point between `ShellPage.xaml` and the tag-to-ViewModel map in its
code-behind; an item may be moved or restyled, but renaming a tag breaks navigation
silently at runtime.

### Database

- SQLite via EF Core. The database lives at `%LOCALAPPDATA%\ProjectPantry\pantry.db`.
- `IDatabaseService.InitializeAsync()` creates the file and applies pending migrations. It runs once, from `OnLaunched`, awaited before any window is created.
- Schema changes go through EF Core migrations — never edit the database by hand.
- Repositories (`Data/Repositories/`) take an `IDbContextFactory<PantryDbContext>` and create a context per operation.
- To force a clean first run, rename or delete `%LOCALAPPDATA%\ProjectPantry`. A
  partially-migrated or locked file there is a startup-crash cause that has nothing to
  do with your changes.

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
dotnet build src\ProjectPantry.App -p:Platform=x64
dotnet run   --project src\ProjectPantry.App -p:Platform=x64
```

Or open `ProjectPantry.sln`, set **ProjectPantry.App** as the startup project, platform **x64**, and run. WinUI needs a concrete architecture — `Any CPU` will not work.

**Pass `-p:Platform=x64` consistently.** Without it the platform resolves differently and
output lands in a different tree (`bin\Debug\net10.0\` vs `bin\x64\Debug\net10.0\`).
`dotnet run` then computes an app-host path that may not match what was just built, and
the launch fails even though the build succeeded. If in doubt, run the produced exe directly:

```powershell
.\src\ProjectPantry.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\ProjectPantry.App.exe
```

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

VS Code's C# language server does a design-time build that **skips the XAML markup compiler**, so it never sees the generated `App.g.i.cs` / `DashboardPage.g.i.cs` partials. It will report phantom missing-assembly and `InitializeComponent` errors in `ProjectPantry.App` even when `dotnet build` succeeds.

- `dotnet build` is authoritative; the Problems panel is advisory **for the App project only**
- Set `"dotnet.defaultSolution": "ProjectPantry.sln"` in `.vscode/settings.json` to reduce it
- Diagnostics for Core and Tests are trustworthy
- Visual Studio and Rider run the markup compiler during design-time build and show a clean editor

---

## Diagnosing build and startup failures

WinUI's error reporting is poor in three specific ways that have already cost time.
Recognise the signature and skip the search.

### `CS0234: 'UI' does not exist in the namespace 'Microsoft'` when building Core

An App-side file is sitting in the Core project. Compare each failing file's `namespace`
declaration against its folder path; the namespace is correct and the path is wrong.
`git mv` the file to the project its namespace names. Do not "fix" it by adding a WinUI
reference to Core — that defeats the split and breaks CI on Linux.

### `XamlCompiler warning WMC1509` + `Xaml Internal Error WMC9999: Object reference not set`

Almost always a **cascade, not a real error**. The C# compile failed, so no local
assembly exists for `MarkupCompilePass2` to resolve types against and the markup
compiler null-refs instead of reporting that. Fix the `CS####` errors above it and both
disappear. If `WMC9999` survives a clean C# compile, it's stale `obj/` —
`git clean -xdf src tests` and rebuild.

Related: create `.xaml` and `.xaml.cs` **as a pair** before building. An orphan of
either produces its own misleading markup-compiler error.

### Exit code `-1073741189` / `0xC000027B` — STATUS_STOWED_EXCEPTION

A managed exception was thrown across the WinRT/XAML boundary, so the CLR never reports
it: the exception is stowed in a COM error object and the XAML framework kills the
process. There is no console output and **nothing in Event Viewer**. In this codebase it
effectively always means *something threw inside a `Page` constructor during
`Frame.Navigate`* — the `MainWindow` → `ShellPage` → content-page chain.

Ranked causes:

1. A DI resolve or cast failing in `ShellPage`'s constructor — most often the
   `INavigationService` pair registered as one line instead of two.
2. `NavigationService.Initialize` throwing "already initialized", which means the shell
   was constructed twice. Grep `App.xaml.cs` for a duplicate `new MainWindow()` or a
   second `RootFrame.Navigate` left behind by a merge.
3. A missing `AddTransient<SomeViewModel>()` throwing one frame deeper, inside the
   content page's constructor.

**Stowed exceptions are only opaque outside a debugger.** F5 in Visual Studio with
**Debug → Windows → Exception Settings → Common Language Runtime Exceptions** ticked
stops at the throw site and makes all of the above immediate. Do that before
instrumenting anything.

### General notes on startup crashes

- **`ValidateOnBuild` failures are near-instant.** A crash several seconds in is
  downstream of the `App` constructor — usually `InitializeAsync()` migrations or shell
  construction. Timing narrows it for free.
- **`OnLaunched` is `async void`.** An exception thrown after the first `await` cannot be
  caught by the caller and tears down the process with no window and no output.
- Temporary crash-logging harnesses (`AppDomain.CurrentDomain.UnhandledException` writing
  to `%TEMP%`) are fine while debugging. **Strip them before opening the PR** — they are
  out of scope for whatever ticket you're on. Note that they do *not* catch stowed
  exceptions.

---

## Code expectations

- Keep changes scoped to the task being worked on. If you must touch an unrelated file to make the build work, call it out explicitly in the PR.
- Write readable, maintainable code
- Follow the conventions already in use
- Enable and respect nullable reference types — both projects build with `<Nullable>enable</Nullable>`
- **Test changes when possible.** Anything in Core should have an xUnit test; that's the main reason Core exists.
- Document significant decisions, especially conventions other tickets will inherit
- **If a ticket's proposed code sketch conflicts with this file, this file wins** — and
  say so in the PR. Ticket sketches are illustrative and have been wrong about
  namespaces and about which members belong on an interface. Deviations are expected;
  undocumented deviations are not.

### Tests

- `tests/ProjectPantry.Tests` mirrors Core's folder structure (`Data/`, `Services/`, `ViewModels/`)
- Test ViewModels by constructing them directly with fake dependencies — never through the DI container
- A ViewModel that depends on `INavigationService` is tested with a fake implementation
  of that interface. This is the payoff for keeping `Frame` off the interface — if you
  find yourself unable to fake a Core interface, a WinUI type has leaked into it.
- Database tests should use a temporary or in-memory SQLite database, never the real `%LOCALAPPDATA%` file

---

## Commit guidance

Use commit messages that explain what changed and why:

- `Add DI container and register MainViewModel (APP-04)`
- `Add NavigationView shell and NavigationService (APP-07)`
- `Fix inventory item duplication bug`
- `Update contribution workflow documentation`

Prefix with the ticket ID where one exists.

---

## Resolving merge conflicts

Sprint 1 has several tickets touching `App.xaml.cs` — it's the composition root, so DI, database, navigation, and logging all land there. Conflicts in that file are expected.

**Do not resolve them by accepting both sides.** That produces duplicate `using` directives, two `OnLaunched` declarations, and — worse — a service both registered in the container *and* newed up inline, which silently defeats the singleton. Read both sides, decide what the merged behavior should be, and write it.

When a conflict involves a service registration, the container wins. Move the incoming code into `ConfigureServices()` rather than leaving a parallel static field next to it.

Two specific traps in this file:

- **A duplicated `new MainWindow()` or `RootFrame.Navigate` is not a harmless
  duplicate.** It constructs the shell twice and crashes with a stowed exception
  (see above), because `NavigationService.Initialize` refuses a second call by design.
- **Never collapse the two-line `INavigationService` registration into one.** A
  resolver "simplifying" it to `AddSingleton<INavigationService, NavigationService>()`
  reintroduces the split-instance bug, and the build stays green.

`ViewRegistry.RegisterViews()` is intentionally conflict-tolerant: adjacent one-line
registrations from different lanes merge without intervention. Keep it that way.

---

## Questions

If you are unsure about a contribution or workflow, ask before making major changes. It is better to check early than to revise a large change later.

Conventions that affect more than one ticket — namespaces, lifetimes, where a folder lives — should be settled in review and written down here, not decided independently in two branches.
