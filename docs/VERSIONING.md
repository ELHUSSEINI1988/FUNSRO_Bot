# Versioning

`version.json` is the single source of truth. `build.ps1` reads it and passes the values to MSBuild,
so no `.csproj` contains a hard-coded version.

```json
{
  "version": "2.11.1",
  "productVersion": "0.1.0-beta.3",
  "engineCompatibilityVersion": "2.11.1",
  "buildVersion": "2.11.1.2",
  "configurationSchemaVersion": 1
}
```

## Why there are three numbers

| Field | Example | Used for | Rule |
|---|---|---|---|
| `version` | `2.11.1` | Release tag (`v2.11.1`), `AssemblyVersion` (`2.11.1.0`), release folder name, `engineCompatibilityVersion` | **Numeric `major.minor.patch` only.** The legacy launcher and the ZIP/EXE tooling parse it as a `System.Version`; a suffix or a fourth part breaks them. |
| `productVersion` | `0.1.0-beta.3` | What the user sees, `InformationalVersion`, `release.json`, update ordering | **SemVer 2.0**, including an optional `-prerelease` suffix. |
| `buildVersion` | `2.11.1.2` | Windows `FileVersion` (Explorer → Properties → Details) | **Four numeric parts.** Bump the last part for every build you hand out. |

`configurationSchemaVersion` is not a display version. It describes the layout of the user
configuration (`User/`); the updater refuses a package whose `ConfigSchema` differs from the running
build.

The engine compatibility version (`2.11.1`) is what the fork tracks from upstream FunSro/RSBot. It
changes only when the packet layer or plugin API changes in a way that older bots or configs cannot
follow.

## Normal workflow

1. Change the code.
2. Bump **`buildVersion`** only (for example `2.11.1.2` → `2.11.1.3`) for a private build.
3. Bump **`productVersion`** (`0.1.0-beta.3` → `0.1.0-beta.4`) for anything you give to another
   person. The updater will not install a version that is not strictly newer than both the running
   version and the installed version.
4. Bump **`version`** only when you cut a tagged GitHub release, and use the same value for the tag:

   ```powershell
   git tag v2.11.2      # version.json version must be 2.11.2
   git push origin v2.11.2
   ```

   `.github/workflows/release.yml` verifies that the tag equals `v$version` and fails otherwise.
5. Bump **`configurationSchemaVersion`** only when an existing `User/` directory can no longer be
   read as-is. A package with a new schema is expected to ship a migration delegate.

## Local release staging

`tools/funsro/New-Release.ps1` does not use Git tags. It creates:

```
dist/FunSRO-2.11.1-Release-<timestamp>/
  FunSRO Bot.exe          (copy of FunSro.exe)
  FunSro.exe               (compatibility alias)
  release.json            productVersion, engineCompatibilityVersion, buildVersion, coreApi,
                          configSchema, sourceCommit, sourceBranch, sourceDirty, packagedAtUtc
  manifest.json           path/size/sha256 of every shipped file
  CorrespondingSource.zip AGPL source snapshot taken before compiling
  SECURITY.md             security policy of the shipped build
  CHANGELOG.md            what changed in this build
  docs/USER_GUIDE_AR.md   Arabic user guide
  Data/                   plugins, botbases, languages, scripts
  User/                   empty
```

`release.json` is the machine-readable counterpart of `version.json` for a packaged build; when in
doubt about what a folder contains, read `release.json` from that folder, not `version.json` from
the source tree.

### Provenance

Every package records the exact source it was built from:

| Field | Meaning |
| --- | --- |
| `sourceCommit` | Full `HEAD` commit hash at packaging time |
| `sourceBranch` | Branch checked out at packaging time |
| `sourceDirty` | `true` when the working tree had uncommitted changes |
| `packagedAtUtc` | Packaging time, ISO-8601 UTC |

The same commit is printed in `README-FunSRO.txt`.

`New-Release.ps1 -FromCommit <rev>` builds the package from the tracked tree of that commit instead
of the working copy, so the shipped binaries, the source snapshot and `sourceCommit` always agree:

```powershell
powershell -ExecutionPolicy Bypass -File tools\funsro\New-Release.ps1 -FromCommit 36e5f87 -Name FunSRO-Bot-2.11.1-Release-20261111
```

The commit is exported with `git archive`, therefore untracked files are not part of such a package.

## Historical note

The inherited upstream README and `docs/UPDATER.md` describe the **upstream** updater, which used
`version` alone and fetched a feed from GitHub Releases. That updater is not connected in this fork
(see [SECURITY.md](../SECURITY.md#updates)); the two extra fields exist so that a local product
version can move without changing the numeric release tag the legacy tooling needs.
