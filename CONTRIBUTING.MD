# Contributing to Project Pantry

Thanks for helping improve Project Pantry.

## How to contribute

1. Fork the repository or create a feature branch from the main branch.
2. Make small, focused changes that relate to one topic or issue.
3. Keep commits clear and descriptive.
4. Open a pull request when your work is ready for review.

## Branch naming

Branch names should be clear and descriptive. They should include both the topic, the individual or component name, and the netID of the person making the change.

Use a format similar to:

- feature/login-page/netID
- bugfix/receipt-parser/netID
- chore/setup-eslint/netID
- docs/readme-update/netID

Examples:

- feature/pantry-inventory/vguo1
- bugfix/receipt-scan-validation/vguo1
- docs/contributing-guide/vguo1

The exact naming can be flexible, but it should still clearly communicate the purpose of the branch.

## Pull request workflow

Before a branch is merged into a pull request, someone else must review the code.

This means:

- your changes should be pushed to your branch
- a pull request should be opened
- at least one other contributor or teammate should review the code
- any requested changes should be addressed before merging

Do not merge a branch without review, unless you really have a good reason to.

## Code expectations

- Keep changes scoped to the task being worked on
- Write readable, maintainable code
- Follow the project style and conventions already in use
- **Test changes when possible**
- Document significant changes when relevant

## Commit guidance

Use commit messages that explain what changed and why. Good examples include:

- Add receipt parsing form UI
- Fix inventory item duplication bug
- Update contribution workflow documentation

## Project structure (WinUI 3 client)

The WinUI 3 client follows a fixed folder layout so five people can add files in parallel without merge conflicts or inconsistent namespaces. Namespaces mirror folder paths — a file in Services/ belongs to ProjectPantry.Services, a file in Data/Entities/ belongs to ProjectPantry.Data.Entities, and so on.

ProjectPantry/
├── Assets/
├── Converters/          # IValueConverter implementations
├── Data/
│   ├── Entities/        # DB-facing types (DB-03..DB-05)
│   └── Repositories/    # repository layer (DB-07)
├── Helpers/
├── Models/              # domain models (PAN-01, PAN-02, SET-02)
├── Services/            # DatabaseService (DB-02), NavigationService (APP-07)
├── Styles/              # ResourceDictionaries (UI-04)
├── ViewModels/
└── Views/

Where new files go:

Folder	What goes here
Assets/	Images, icons, and other static resources
Converters/	IValueConverter implementations used in XAML bindings
Data/Entities/	Types that map directly to SQLite tables
Data/Repositories/	Repository classes that read/write those entities
Helpers/	Small, stateless utility classes
Models/	Domain models that ViewModels bind to
Services/	App-level services (e.g. DatabaseService, NavigationService)
Styles/	Shared ResourceDictionary files
ViewModels/	MVVM view models
Views/	XAML pages and user controls

Models/ and Data/Entities/ are a deliberate split: Models/ is what the UI binds to, Data/Entities/ is what SQLite maps to. They may look nearly identical in Sprint 1 — keep them separate anyway so the Sprint 2 receipt pipeline doesn't force a refactor.

Don't add new files to the project root. Every folder above should exist in source control (with a .gitkeep if it's otherwise empty) and be reflected in the .csproj/solution explorer, not just on disk.

## Questions

If you are unsure about a contribution or workflow, ask before making major changes. It is better to check early than to revise a large change later.
