# Building KrosPlus

Three parts: the mod (`mod/`, the DLL the game loads), the installer (`cli/`, the `krosplus`
program, which carries a copy of the mod inside), and the simulator (`sim/`), compiled into both
([The simulator](simulator.md)). A change in `sim/` therefore needs both built again.

## The installer

Needs the [.NET 7 SDK](https://dotnet.microsoft.com/download) or later.

```sh
dotnet test cli.tests        # installer (a fake game folder; the real game is not touched) and simulator
./publish.sh                 # dist/release/krosplus-{macos-arm64,macos-x64,windows-x64.exe}
```

Each file is self-contained: users need nothing else installed. The mod it installs is
`mod/prebuilt/KrosPlus.dll`, embedded at build time.

## The mod

The mod compiles against the game's own assemblies, so it needs Krosmaga installed. Those
assemblies are Ankama's: they are never copied into this repository.

```sh
mod/build.sh                                  # macOS; KROSMAGA_MANAGED=<Managed folder> to override
pwsh mod/build.ps1 -Managed "<...>\Krosmaga_Data\Managed"   # Windows
```

Both use the C# compiler that comes with the .NET SDK and write `mod/build/KrosPlus.dll`, stamped
with `<Version>` from `cli/KrosPlus.Cli.csproj`: the one place the version is set, for the
installer and the mod alike (each match saves it as `krosplus_version`). To release a new mod
version, copy it to `mod/prebuilt/KrosPlus.dll`, commit it, then rebuild the installer. A test
fails when the bundled mod is not the build of the installer's version.

## Changing the match history tables

Players keep their `matches.db` across versions, so a release never rebuilds it. To change the
tables, in `mod/src/HistorySchema.cs`:

1. raise `Version`;
2. append to `Upgrades` the SQL that takes a file of the previous version to the new one (it runs
   in one transaction when the game starts);
3. change `Sql` the same way, for new files;
4. update `docs/match-history.md`, and `SCHEMA` in `analysis/history.py` with the scripts that
   read the new tables.

The tests check that there is one upgrade per version and that the scripts know the mod's
version. A file from a newer KrosPlus is never written by an older one.

To try a mod build without the installer: quit the game, copy `mod/build/KrosPlus.dll` over the
installed one in the game's `Managed/` folder, start the game.

## Releasing

Push a tag `v<version>` (matching `<Version>` in `cli/KrosPlus.Cli.csproj`). The GitHub workflow
runs the tests on macOS and Windows, builds the three executables and attaches them to a GitHub
release for that tag. The macOS jobs use Intel runners (`macos-15-intel`): the Apple Silicon ones
were often too busy to start a job.
