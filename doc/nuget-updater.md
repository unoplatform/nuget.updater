---
uid: uno.tools.nuget.updater
---

## About

NuGet.Updater allows batch updates of NuGet packages found in solutions.

## Getting Started

The NuGet Updater can be installed as a standalone .Net Core tool using the following command:
`dotnet tool install -g unoplatform.NuGet.Updater.Tool`

Help can be found with :
`nugetupdater --help`

The NuGet Updater can also be used as part of the NvGet library

## Sample commands

- Update all packages in the current folder (and its subfolders) to the latest stable version found on NuGet.org
```
nugetupdater --useNuGetorg
```
This can also be achieved using the following command
```
nugetupdater --feed=https://api.nuget.org/v3/index.json
```

- Update all packages in `MySolution.sln` to the latest stable version available on NuGet.org
```
nugetupdater --solution=MySolution.sln -n
```

- Update packages to either beta, stable or alpha (whichever's the highest)
```
nugetupdater -s=MySolution.sln -n --version=beta -v=alpha
```

- Update packages to the latest beta version available on a private feed
```
nugetupdater -s=MySolution.sln --feed=https://pkgs.dev.azure.com/account/_packaging/feed/nuget/v3/index.json|personalaccesstoken --version=beta
```

- Update packages from `unoplatform` from NuGet.org, except for `PackageA` and `PackageB`
```
nugetupdater -s=MySolution.sln -n --packageAuthor=unoplatform --ignore=PackageA -i=PackageB
```

- Update packages from `unoplatform` and `microsoft` from NuGet.org, except for `PackageA` and `PackageB`
```
nugetupdater -s=MySolution.sln -n --packageAuthor=unoplatform,microsoft --ignore=PackageA -i=PackageB
```

- Update only `PackageA` and `PackageB` from NuGet.org and a private feed
```
nugetupdater -s=MySolution.sln -n -f=https://pkgs.dev.azure.com/account/_packaging/feed/nuget/v3/index.json|personalaccesstoken --update=PackageA -u=PackageB
```

- Update packages to latest stable, even if a higher version is already found in the solution
```
nugetupdater -s=MySolution.sln -n --allowDowngrade
```

- Update packages to specific versions (forcefully and/or with nuget version ranges). See : https://docs.microsoft.com/en-us/nuget/concepts/package-versioning#version-ranges
```
nugetupdater -s=MySolution.sln -n -v=dev -v=stable --allowDowngrade --versionOverrides=versions.json
```
versions.json example:
```
[
  {
    "PackageId": "Uno.UI",
    "UpdatedVersion": "2.3.0-dev.76" -> Force 2.3.0-dev.76
  },
  {
    "PackageId": "Uno.Wasm.Bootstrap",
    "UpdatedVersion": "(,1.2.0-dev.18]" -> Resolves 1.2.0-dev.18 (-v=dev + -v=stable), 1.0.10 (-v=stable)
  },
  {
    "PackageId": "Uno.WinUI",
    "UpgradePolicy": "Minor" -> Only upgrades when a minor version of the same major is available
  },
  {
    "PackageId": "Uno.Core",
    "UpgradePolicy": "Major" -> Always upgrades
  },
  {
    "PackageId": "Uno.Core.Extensions",
    "UpgradePolicy": "Patch" -> Only upgrades when a patch version of the same major,minor is available
  }
]
```

- Update versions tracked in project properties. eg:
```xml
<UnoVersion>4.9.26</UnoVersion>
```

```
nugetupdater -s=MySolution.sln -n -v=dev -v=stable --allowDowngrade --updateProperties=properties.json
```
properties.json example:
```
[
  {
    "PropertyName": "UnoVersion",
    "PackageId": "Uno.UI"
  }
]
```
In this case the `UnoVersion` property will be updated to the latest version of `Uno.UI` found in the solution.

- Exclude paths from the updater:
```
nugetupdater -x "sub_path1" -x "sub_path2"
```

## Supported types of updates

The nuget updater supports updating:
- `.csproj`, `Directory.Build.props`, `Directory.Build.targets` and `Directory.Packages.props`
    For this type of files, the tool will update:
    - `PackageReference` and `PackageVersion` items
    - MSBuild properties named with the `Uno<PackageId>Version` convention (e.g. `UnoWinuiVersion`, `UnoExtensionsNavigationVersion`). The package ID is derived from the property name as described in [Property → package resolution](#property--package-resolution) below.
- `.nuspec`
  For this type of files, the tool will update `reference` entries.
- `global.json`
  For this type of files, the tool will update `msbuild-sdk` entries

## Property → package resolution

When a version is tracked via an MSBuild property (e.g. `<UnoMaterialVersion>7.0.0-dev.28</UnoMaterialVersion>`), the updater resolves the corresponding NuGet package ID as follows; the first step that gives a package wins:

1. **Explicit mapping (recommended for repo-specific cases).** Pass a JSON file via `--updateProperties=` listing `(PropertyName, PackageId)` pairs. See the `properties.json` example above. This is the authoritative path — the updater will treat the property's value as the version of the named package and update both in lockstep. A property listed there is resolved only through the listed package: steps 2 and 3 don't apply to it, so it is written once. It is also the place for any property→package pair the tool doesn't know (see [Migrating from 1.x](#migrating-from-1x)).

2. **Name-derivation heuristic.** When no explicit mapping is provided, the updater derives a package ID from the property name by stripping the trailing `Version`, splitting at lowercase→uppercase boundaries, lowercasing, and joining with dots:

   | Property | Derived package ID |
   |---|---|
   | `UnoWinuiVersion` | `uno.winui` |
   | `UnoToolkitVersion` | `uno.toolkit` |
   | `UnoMaterialVersion` | `uno.material` |
   | `UnoExtensionsVersion` | `uno.extensions` |

   **Property name casing matters.** The split happens at every lowercase→uppercase transition, so adjacent uppercase letters (acronyms) produce different IDs: `UnoWinuiVersion` derives to `uno.winui`, but `UnoWinUIVersion` derives to `uno.win.ui`. The lowercase-acronym form (`UnoWinuiVersion`) is what the modern Uno packages publish on NuGet.org and is the established convention across `unoplatform/*` repos. Several of them document it inline in `Directory.Build.props`:

   ```xml
   <!--
   IMPORTANT: The `UnoWinuiVersion` and `UnoSettingsVersion` property
   names follow a convention expected by the uno.nugetupdater. The casing
   is significant in order for the package lookup to be performed properly
   (e.g. UnoWinuiVersion instead of UnoWinUIVersion).
   -->
   ```

   If your property uses acronym casing and the derived ID doesn't match a real package, prefer the lowercase-acronym form or use the explicit `--updateProperties=` override above.

   When the derived ID returns a version at least as new as the property's, it is used. Step 3 is only consulted when it returns nothing or an older version; its package's version is then used when it is newer than the derived ID's, or when it is pinned (see below).

3. **Uno.Sdk property mappings (`uno.*` properties only).** For a derived ID starting with `uno.`, the updater reads the `versionProperty` field of each group in the `packages.json` of the latest `Uno.Sdk.Private` on the configured feeds (once per run, the first time it's needed) and looks up the group's first package. New Uno.Sdk properties are therefore handled without an updater change. Only groups of `Uno.*` packages are used. The run log has one line saying how many mappings were read and from which `Uno.Sdk.Private`; when they can't be read, a `Warning:` line gives the reason. The same line goes in the run summary (`--outputFile=`), and in an Azure Pipelines job the warning is also raised on the pipeline run. See [`specs/uno-sdk-property-mappings/spec.md`](https://github.com/unoplatform/nuget.updater/blob/main/specs/uno-sdk-property-mappings/spec.md).

   | Property | Derived package ID | Package the Uno.Sdk maps it to |
   |---|---|---|
   | `UnoCSharpMarkupVersion` | `uno.csharp.markup` (no such package) | `Uno.WinUI.Markup` |
   | `UnoLoggingVersion` | `uno.logging` (no such package) | `Uno.Extensions.Logging.OSLog` |
   | `UnoThemesVersion` | `uno.themes` (stale UWP-era 5.x) | `Uno.Material.WinUI` |
   | `UnoExtensionsVersion` | `uno.extensions` (stale umbrella) | `Uno.Extensions.Authentication.WinUI` |

Otherwise the derived ID's result stands: when it found nothing, the property is skipped. Step 3 needs no flag. For a property the Uno.Sdk doesn't map, or to get a different package for a property in a specific repository, declare the `(PropertyName, PackageId)` you want with `--updateProperties=` (step 1).

A version override (`--versionOverrides`) on the package a property is mapped to in step 3 also applies to the property, unless the property's own derived ID has one. A plain `"UpdatedVersion"` is an exact pin, not a cap: `{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }` sets `UnoLoggingVersion` to 1.7.0.

See [`specs/uno-sdk-property-mappings/spec.md`](https://github.com/unoplatform/nuget.updater/blob/main/specs/uno-sdk-property-mappings/spec.md) for the full design rationale and rollout plan. (Absolute link so the reference resolves from both the repo and a rendered docs site, since the `specs/` folder lives outside the docfx tree.)

## Migrating from 1.x

2.0 removes the built-in property→package list, which 1.3.x shipped with 3 rows (added in 1.3.1). The tool no longer carries Uno-specific pairs: the `--updateProperties=` file (`useUpdateProperties: true` + `updatePropertiesFile:` in the Azure DevOps task) is where a repository declares them:

| Property | 1.3.x (built in) | 2.0 |
|---|---|---|
| `UnoMaterialVersion` | `Uno.Material.WinUI` | Not an Uno.Sdk property: list it in `--updateProperties=`. |
| `UnoThemesVersion` | `Uno.Themes.WinUI` | Uno.Sdk property: `Uno.Material.WinUI` (step 3). |
| `UnoExtensionsVersion` | `Uno.Extensions.Core` | Uno.Sdk property: `Uno.Extensions.Authentication.WinUI` (step 3). |

For example, to keep updating `UnoMaterialVersion` as 1.3.x did:

```json
[
  {
    "PropertyName": "UnoMaterialVersion",
    "PackageId": "Uno.Material.WinUI"
  }
]
```

Also check:

- **Properties 1.x skipped now move.** The Uno.Sdk properties whose derived ID matches no package (`UnoCSharpMarkupVersion`, `UnoLoggingVersion`, `UnoSettingsVersion`…, see step 3) are updated to the latest version of the package the Uno.Sdk maps them to. Check the versions the first 2.x run writes, and pin a mapped package whose newest build is not the one to use: `UnoLoggingVersion` maps to `Uno.Extensions.Logging.OSLog`, whose newest build (1.9.0-dev.2) is stale older work, so pin it with `{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }`.
- **`--updateProperties=` is exclusive.** A property listed there is now updated only through its listed package. 1.x also updated it through the package ID derived from its name, which could overwrite it with that package's version.
- **A run that reads an Uno.Sdk without the `versionProperty` field** (a forced `Uno.Sdk.Private` override on an older version, or a feed that only has older ones) maps no Uno.Sdk property: list the properties it needs in `--updateProperties=`, for example `UnoCSharpMarkupVersion` → `Uno.WinUI.Markup`.
- **Version overrides** on the package a property is mapped to now apply to the property (see above), so an existing pin on one of these packages now also pins its property. To pin `UnoExtensionsVersion` or `UnoThemesVersion` that way, name `Uno.Extensions.Authentication.WinUI` or `Uno.Material.WinUI`, not 1.3.x's `Uno.Extensions.Core` or `Uno.Themes.WinUI`.
- **`--allowDowngrade`:** a property nothing maps keeps the derived ID's result. When that ID is an older package line (`uno.material` 5.x), the property is left as is, and with `--allowDowngrade` it is moved down to that older version, as before 1.3.1. List such properties in `--updateProperties=`. The same goes for `UnoThemesVersion` and `UnoExtensionsVersion` in a run that can't read the Uno.Sdk mappings (see the warning above).
- **Pinned tool versions:** a pipeline that pins the tool to 1.x (`nugetUpdaterVersion` in the Azure DevOps task, `--version` of `dotnet tool install`) keeps 1.x and is not affected until it moves to 2.x. The task's own version follows the tool's major: releasing 2.0 publishes it as `unoplatformCanaryUpdater@2`, with the same inputs. An organization that already has the extension keeps the earlier task versions next to it, so `@1` pipelines go on running 1.x of the task. In `@2`, `nugetUpdaterVersion` defaults to `2.*` (the latest 2.x release on the feeds) instead of `1.0.0`.
