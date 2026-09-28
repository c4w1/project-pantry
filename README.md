# Project Pantry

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
