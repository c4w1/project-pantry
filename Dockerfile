# Builds ProjectPantry.Core and runs its unit tests in a Linux container.
# The WinUI 3 app (src/ProjectPantry.App) is Windows-only and is NOT built here.
#
#   docker build -t pantry-tests .
#
# The build fails if any test fails, so this doubles as a CI check.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS test
WORKDIR /src

# Restore first (cached until a .csproj changes)
COPY src/ProjectPantry.Core/ProjectPantry.Core.csproj src/ProjectPantry.Core/
COPY tests/ProjectPantry.Tests/ProjectPantry.Tests.csproj tests/ProjectPantry.Tests/
RUN dotnet restore tests/ProjectPantry.Tests/ProjectPantry.Tests.csproj

# Then copy sources and test
COPY src/ProjectPantry.Core/ src/ProjectPantry.Core/
COPY tests/ProjectPantry.Tests/ tests/ProjectPantry.Tests/
RUN dotnet test tests/ProjectPantry.Tests/ProjectPantry.Tests.csproj \
      --configuration Release --no-restore --logger "console;verbosity=normal"
