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

1. **Explicit mapping (recommended for repo-specific cases).** Pass a JSON file via `--updateProperties=` listing `(PropertyName, PackageId)` pairs. See the `properties.json` example above. This is the authoritative path — the updater will treat the property's value as the version of the named package and update both in lockstep. A property listed there is resolved only through the listed package: steps 2 to 5 don't apply to it, so its derived ID doesn't write it as well.

2. **Name-derivation heuristic.** When no explicit mapping is provided, the updater derives a package ID from the property name by stripping the trailing `Version`, splitting before each capital that follows a non-capital, lowercasing, and joining with dots:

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

   When the derived ID returns a version at least as new as the property's, it is used. Steps 3 to 5 are only consulted when it returns nothing or an older version; their package's version is then used when it is newer than the derived ID's, or when it is pinned (see below).

3. **Uno.Sdk property mappings (`uno.*` properties only).** For a derived ID starting with `uno.`, the updater reads the `versionProperty` field of each group in the `packages.json` of the latest `Uno.Sdk.Private` on the configured feeds (once per run, the first time it's needed) and looks up the group's first package. New Uno.Sdk properties are therefore handled without an updater change. Only groups of `Uno.*` packages are used. The run log has one line saying how many mappings were read and from which `Uno.Sdk.Private`; when they can't be read, a `Warning:` line gives the reason, and the run goes on with step 4. The same line goes in the run summary (`--outputFile=`), and in an Azure Pipelines job the warning is also raised on the pipeline run. See [`specs/uno-sdk-property-mappings/spec.md`](https://github.com/unoplatform/nuget.updater/blob/main/specs/uno-sdk-property-mappings/spec.md).

4. **Built-in fallback table (frozen).** For properties the Uno.Sdk table doesn't map, the updater consults a small built-in table. It is frozen: it only serves runs where the latest `Uno.Sdk.Private` doesn't publish the `versionProperty` field (or can't be read), and the legacy base packages. A property added to the Uno.Sdk later needs no row here; step 3 resolves it.

   | Property fragment | Falls back to | Reason |
   |---|---|---|
   | `UnoMaterial` | `Uno.Material.WinUI` | Legacy `uno.material` (UWP era) is at v5.x; modern consumers reference the WinUI 3 variant. |
   | `UnoThemes` | `Uno.Themes.WinUI` | Legacy `uno.themes` (UWP era) is at v5.x; modern consumers reference the WinUI 3 variant (and `Uno.Simple.WinUI` ships in lockstep). |
   | `UnoExtensions` | `Uno.Extensions.Core` | Legacy umbrella `uno.extensions` is at v2.x; modern consumers reference the `Uno.Extensions.*` family (in lockstep, so `.Core` is a canonical lookup). |
   | `UnoCSharpMarkup` | `Uno.WinUI.Markup` | `UnoCSharpMarkupVersion` derives to `uno.csharp.markup`, which isn't a package. |
   | `UnoCoreLoggingSingleton` | `Uno.Core.Extensions.Logging.Singleton` | `UnoCoreLoggingSingletonVersion` derives to `uno.core.logging.singleton`. |
   | `UnoFonts` | `Uno.Fonts.OpenSans` | `UnoFontsVersion` derives to `uno.fonts`; the `Uno.Fonts.*` packages ship together. |
   | `UnoHotDesign` | `Uno.UI.HotDesign` | `UnoHotDesignVersion` derives to `uno.hot.design`. |
   | `UnoHotTesting` | `Uno.HotTesting` | `UnoHotTestingVersion` derives to `uno.hot.testing`. |
   | `UnoLogging` | `Uno.Extensions.Logging.OSLog` | `UnoLoggingVersion` derives to `uno.logging`. |
   | `UnoMaui` | `Uno.Maui.Embedding` | `UnoMauiVersion` derives to `uno.maui`. |
   | `UnoReactor` | `Uno.Microsoft.UI.Reactor` | `UnoReactorVersion` derives to `uno.reactor`. |
   | `UnoRetarget` | `Uno.WinUI.Retarget` | `UnoRetargetVersion` derives to `uno.retarget`. |
   | `UnoSettings` | `Uno.Settings.DevServer` | `UnoSettingsVersion` derives to `uno.settings`. |
   | `UnoAppMcp` | `Uno.UI.App.Mcp` | `UnoAppMcpVersion` derives to `uno.app.mcp`. |

5. **The package the repository reads the property for.** When steps 3 and 4 don't map the property, the updater looks in the scanned files for a reference whose whole version is that property, and looks up its package:

   ```xml
   <_Uno_XamlMerge_Task_Version>1.32.0-dev.61</_Uno_XamlMerge_Task_Version>
   ...
   <PackageVersion Include="Uno.XamlMerge.Task" Version="$(_Uno_XamlMerge_Task_Version)" />
   ```

   The derived ID `_.uno_.xaml.merge_.task_` is no package, so the property is updated through `Uno.XamlMerge.Task`. The property and the reference can be in different files (`Directory.Build.props` and `Directory.Packages.props`). Only the property is written; the reference keeps `Version="$(...)"`.

   - It applies when exactly one package reads the property. When several do (two packages reading `$(UnoVersion)`), no package is mapped, and the run log names them.
   - Only a version made of the property alone counts: `[$(Name)]`, `$(Name)-dev` or `$(Major).$(Minor)` don't.
   - See [`specs/property-reader-mappings/spec.md`](https://github.com/unoplatform/nuget.updater/blob/main/specs/property-reader-mappings/spec.md).

Steps 3 to 5 need no flag. To get a different package for a property in a specific repository, declare the `(PropertyName, PackageId)` you want with `--updateProperties=` (step 1).

A version override (`--versionOverrides`) on the package a property is mapped to in steps 3 to 5 also applies to the property when those steps are consulted (the derived ID returns nothing or an older version), unless the property's own derived ID has one. A plain `"UpdatedVersion"` is an exact pin, not a cap: `{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }` sets `UnoLoggingVersion` to 1.7.0. The override must name the package the property is mapped to in that run: when the Uno.Sdk table is read, `UnoExtensionsVersion` maps to `Uno.Extensions.Authentication.WinUI` and `UnoThemesVersion` to `Uno.Material.WinUI`; when it can't be read, to the built-in list's `Uno.Extensions.Core` and `Uno.Themes.WinUI`.

See [`specs/property-package-fallback-mappings/spec.md`](https://github.com/unoplatform/nuget.updater/blob/main/specs/property-package-fallback-mappings/spec.md) for the full design rationale and rollout plan. (Absolute link so the reference resolves from both the repo and a rendered docs site, since the `specs/` folder lives outside the docfx tree.)
