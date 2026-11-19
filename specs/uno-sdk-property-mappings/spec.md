# Uno.Sdk Property Mappings

## Status
Implemented in 2.0.0. Tracking issue: [#45](https://github.com/unoplatform/nuget.updater/issues/45).

## Summary
Read the version property → package pairs from the Uno.Sdk itself, so a property the Uno.Sdk adds later is updated by the canaries without an updater change. The built-in list from [`property-package-fallback-mappings`](../property-package-fallback-mappings/spec.md) is removed: the tool carries no Uno-specific pairs, and a repository declares any other pair in its `--updateProperties=` file. Removing a public type and a behavior 1.3.x shipped makes this 2.0.0.

## Motivation

The updater turns a version property into a package ID from its name (`UnoCSharpMarkupVersion` → `uno.csharp.markup`). For 11 Uno.Sdk properties that ID matches no package, so the updater logs `Skipping [uno.csharp.markup]: no dev or stable version found.` and the property never moves:

| Property | Name-derived ID | Package it controls |
|---|---|---|
| `UnoCSharpMarkupVersion` | `uno.csharp.markup` | `Uno.WinUI.Markup` (+ `Uno.Extensions.Markup.Generators`) |
| `UnoCoreLoggingSingletonVersion` | `uno.core.logging.singleton` | `Uno.Core.Extensions.Logging.Singleton` |
| `UnoFontsVersion` | `uno.fonts` | `Uno.Fonts.OpenSans` (+ `.Fluent`, `.Roboto`) |
| `UnoHotDesignVersion` | `uno.hot.design` | `Uno.UI.HotDesign` |
| `UnoHotTestingVersion` | `uno.hot.testing` | `Uno.HotTesting` (+ `Uno.HotTesting.Extensions`) |
| `UnoLoggingVersion` | `uno.logging` | `Uno.Extensions.Logging.OSLog` (+ `.WebAssembly.Console`) |
| `UnoMauiVersion` | `uno.maui` | `Uno.Maui.Embedding` (+ `.Handlers`) |
| `UnoReactorVersion` | `uno.reactor` | `Uno.Microsoft.UI.Reactor` |
| `UnoRetargetVersion` | `uno.retarget` | `Uno.WinUI.Retarget` |
| `UnoSettingsVersion` | `uno.settings` | `Uno.Settings.DevServer` |
| `UnoAppMcpVersion` | `uno.app.mcp` | `Uno.UI.App.Mcp` |

Pins the canaries left behind because of this: `UnoCSharpMarkupVersion` 6.3.19 in a private repository (the uno.extensions MauiEmbedding sample's 5.2.14 pin is commented out now).

Adding names to a list in the code doesn't keep up: the Uno.Sdk adds properties regularly, and each fix needs an updater release plus a `nugetUpdaterVersion` bump in every canary pipeline. It also bakes Uno-specific pairs into a public tool, which review of [#46](https://github.com/unoplatform/nuget.updater/pull/46) asked to avoid: a pair belongs to the Uno.Sdk, which publishes it, or to the repository, which lists it in `--updateProperties=`.

## Design

### Source of truth
The Uno.Sdk owns the pairing (`ImplicitPackagesResolver` in unoplatform/uno). [unoplatform/uno#26611](https://github.com/unoplatform/uno/pull/26611) writes it into each group of `packages.json`, with a CI check that keeps it in sync with the code:

```json
{ "group": "CSharpMarkup", "version": "7.0.1", "packages": [ "Uno.WinUI.Markup", "Uno.Extensions.Markup.Generators" ], "versionProperty": "UnoCSharpMarkupVersion" }
```

[unoplatform/uno.templates#2444](https://github.com/unoplatform/uno.templates/pull/2444) keeps the field in the public `Uno.Sdk`'s `packages.json`.

### Precedence
For a version property, the first of these that gives a package wins:

1. **`--updateProperties=`.** A property listed there is resolved only through the listed package: the updater doesn't create a name-derived reference for it, so nothing below applies and the property is written once.
2. **The name-derived ID**, when it returns a version at least as new as the property's (unchanged from 1.x).
3. Only when it returns nothing or an older version (the suspicion gate of `UpdaterParametersExtension.GetLatestVersion`), **the Uno.Sdk table** (`UnoSdkPropertyMappings`), for `uno.*` IDs only. A property maps to the first package of its group; groups of one Uno.Sdk release ship together.
4. Otherwise the name-derived result stands: the property is skipped when it found nothing, as in 1.x.

The mapped package's version is used when it is newer than what the name-derived ID returned, or when it is pinned (see below).

### Which Uno.Sdk is read
The latest `Uno.Sdk.Private` on the configured feeds that matches the run's target versions (`dev`, `stable`…), not the version the project uses:

- The same run moves `global.json` to that latest `Uno.Sdk.Private`, so its table describes the Uno.Sdk the project builds with after the run.
- The table only supplies package IDs. The ID behind a property doesn't differ between Uno.Sdk lines today, so the latest table serves every line, including projects on a line without the field.
- One download per run, whatever the number of projects or lines in the repository.

A forced override on `Uno.Sdk.Private` (`"UpdatedVersion": "7.0.29"`) reads that version instead, and a version range on it limits the choice. An `UpgradePolicy` on it is ignored: the lookup has no current version to apply it to.

When that `Uno.Sdk.Private` has no `versionProperty` field (for example a canary that forces an older one) or can't be read, no property is mapped: a `Warning:` line says so, and the properties the name lookup can't resolve are skipped. Such a canary lists the Uno.Sdk properties it needs in `--updateProperties=`.

### When it is read
Once per run, the first time a version property whose ID starts with `uno.` fails the name lookup. A property's ID is all lowercase (`uno.csharp.markup`), while a package reference keeps its casing, so only an all-lowercase `uno.` ID counts. Other unresolved references (`application.display`, packages removed by `--packageAuthor`, `Uno.ShowMeTheXAML` included) never download it. Every later reference of the run uses the same table; the load runs on its own 5-minute timeout, not on the token of the reference that started it, so a cancelled caller doesn't leave an empty table behind.

Only groups whose first package starts with `Uno.` are used: third-party groups (SkiaSharp, Microsoft.WindowsAppSDK, AndroidX, MAUI…) are not floated by the canaries, and with an empty `--packageAuthor` they would otherwise start moving.

### Trust
`Uno.Sdk.Private` is trusted like every package the updater writes into a repository: it comes from the feeds the run is configured with. Within that:

- It is downloaded only from the feed that listed the chosen version, with no fallback to the other feeds (a forced version, which no feed chose: from the first configured feed that lists it).
- It goes to a new temporary folder (`Directory.CreateTempSubdirectory`), deleted afterwards.
- A `packages.json` entry larger than 1 MB is rejected (the Uno.Sdk's is about 10 KB); the size in the zip header is not trusted, the read stops at the limit.
- A group whose package ID is not a valid NuGet ID or whose property name doesn't match `^[A-Za-z_][A-Za-z0-9_]*$` is skipped, with a warning.

A tampered table can at worst point a `uno.*` property at another `Uno.*` package of the same feeds.

### Logging
Reading the Uno.Sdk never fails the run. Every outcome is one line in the run log:

- `Uno.Sdk property mappings: 12 from Uno.Sdk.Private 7.1.0-dev.500.`
- `Warning: Uno.Sdk property mappings: 0 from Uno.Sdk.Private 7.0.29 (no Uno group has a versionProperty). Unresolved uno.* properties are skipped unless --updateProperties= maps them.`
- `Warning: Uno.Sdk property mappings unavailable: <reason>. Unresolved uno.* properties are skipped unless --updateProperties= maps them.`, where the reason names the package and the feed, with the base exception message (no package found, download failed, no `packages.json`, entry too large, broken JSON, timeout).

A feed that fails to list `Uno.Sdk.Private` adds its own warning and doesn't stop the others. The logger prints messages without their level, hence the `Warning:` prefix. Each applied mapping names its source: `Applied property fallback mapping: uno.csharp.markup -> Uno.WinUI.Markup (UnoCSharpMarkupVersion controls Uno.WinUI.Markup. Source: Uno.Sdk.Private 7.1.0-dev.500.)`

The same line goes in the run summary (`--outputFile=`, the canaries' `Canary.md`) when the run needed the mappings, as `- Uno.Sdk property mappings: …`; a run that never looked them up keeps its summary as before. In an Azure Pipelines job (`TF_BUILD` is `True`), the two warnings above are also raised on the pipeline run (`##vso[task.logissue type=warning]`): the Azure DevOps task copies the tool's output as plain text, so without it a run that skips Uno.Sdk properties looks clean. The run still succeeds.

### Version overrides on the mapped package
A version override set on the mapped package ID now applies to the property too, unless the property's own ID has one. A plain version in a version overrides file is an exact pin (forced), not a cap, and a pin applies even when it is older than what the name-derived ID returned.

Example: uno.extensions pins `Uno.Extensions.Logging.OSLog` at 1.7.0 (`{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }`) because its newest build (1.9.0-dev.2) is stale older work. A repository that sets `UnoLoggingVersion` gets the same pin from the same entry.

The override must be on the package the property is mapped to: `UnoExtensionsVersion` maps to `Uno.Extensions.Authentication.WinUI` and `UnoThemesVersion` to `Uno.Material.WinUI` (the first package of their group), not to 1.3.x's built-in `Uno.Extensions.Core` and `Uno.Themes.WinUI`. Those packages ship in lockstep, so the version found is the same; only the package an override must name changes.

### The built-in list is removed
1.3.x shipped a built-in list (`PropertyPackageMappings`, public, with `TryGetFallbackMapping`) with 3 rows, from 1.3.1: `UnoMaterialVersion` → `Uno.Material.WinUI`, `UnoThemesVersion` → `Uno.Themes.WinUI`, `UnoExtensionsVersion` → `Uno.Extensions.Core`. 2.0 removes the list and its API, with no new argument: `--updateProperties=` already injects pairs, so it is the migration path.

- `UnoThemesVersion` and `UnoExtensionsVersion` are Uno.Sdk properties: the table maps them (to the packages above).
- `UnoMaterialVersion` is not: a repository that sets it lists `{ "PropertyName": "UnoMaterialVersion", "PackageId": "Uno.Material.WinUI" }` in its `--updateProperties=` file.
- Without a pair, a property whose name-derived ID is an older package line (`uno.material` 5.x) is left as is, as before 1.3.1; with `--allowDowngrade` it is moved down to that older version. The same goes for `UnoThemesVersion` and `UnoExtensionsVersion` in a run whose Uno.Sdk mappings are unavailable (see [Future work](#future-work)).

The user-facing steps are in [`doc/nuget-updater.md`](../../doc/nuget-updater.md#migrating-from-1x).

## Test plan
`src/NvGet.Tests/Tools/Updater/UnoSdkPropertyMappingsTests.cs`:
- each of the 11 properties, from the real property name through the name-derived ID to its package through the Uno.Sdk table (a fixture with the Uno groups of the real `packages.json`), the derived ID absent from the feed;
- `UnoThemesVersion` and `UnoExtensionsVersion`, whose derived IDs are stale packages, resolve to the first package of their group (`Uno.Material.WinUI`, `Uno.Extensions.Authentication.WinUI`);
- parsing: Uno groups only, groups without the field, a byte-order mark, the first of two groups sharing a property, malformed values skipped;
- precedence: a new property is resolved from the Uno.Sdk table; a property the table doesn't map (`UnoMaterialVersion`) is skipped; with an Uno.Sdk without the field, the property is skipped and the warning logged; a property nobody maps is still skipped;
- the suspicion gate: a current name-derived package wins, an equal one too; a mapped package older than the name-derived result doesn't replace it; nothing is found when neither package exists; a forced override on the property's own ID ends the lookup;
- no load for non-Uno references (an unknown property, author-filtered packages, `Uno.ShowMeTheXAML` included);
- overrides on the mapped package: pin, range, a pin older than the name-derived result, a pin on the group's first package for a stale derived ID, and the property's own override winning;
- loading: latest `Uno.Sdk.Private`, a forced override, a range, an upgrade policy ignored, never failing (no package, download error, broken JSON, no `packages.json`, oversized entry) with the warning lines, the package on the second feed only, no download from a feed that didn't list the version, a feed failing to list, one load per run, a cancelled first caller, the pipeline warning raised under Azure Pipelines only;
- the run summary: no line when no reference needed the mappings, the Uno.Sdk they came from, the reason they are unavailable.

`src/NvGet.Tests/Tools/Updater/NuGetUpdaterTests.cs`: a property listed in `--updateProperties=` is written by its listed package only; a property only `--updateProperties=` maps (`UnoMaterialVersion` → `Uno.Material.WinUI`) is updated through that package; a property the Uno.Sdk table maps (`UnoCSharpMarkupVersion` → `Uno.WinUI.Markup`) is written, and the summary file names the Uno.Sdk.

Canary simulation (2026-12-10, see the PR): 1.3.1 and the 2.0 build on all 14 canary configurations, each with its own pipeline arguments, against a feed holding a `Uno.Sdk.Private` with the field. 2.0 writes what 1.3.1 writes everywhere, except: one configuration gains 3 properties 1.3.1 skipped (`UnoLoggingVersion` stays at 1.7.0 with the pin of rollout step 2); one configuration that sets `UnoMaterialVersion` needs that pair in `--updateProperties=`, and with it writes exactly what 1.3.1 writes. Every mapping came from the Uno.Sdk table. With a `Uno.Sdk.Private` without the field, 4 configurations lose `UnoThemesVersion`, `UnoExtensionsVersion` or `UnoMaterialVersion`, hence the condition in rollout step 4.

Real feeds (2026-12-10): the 2.0 build on the `canaries/dev` branches of Uno.Themes, uno.toolkit.ui and Uno.Gallery, with their pipeline arguments and no local feed, read `Uno.Sdk.Private` 7.2.0-dev.140 from nuget.org and the dev feed (18 mappings, one per group led by an `Uno.*` package) and applied them; Uno.Gallery needed none.

## Rollout
1. Merge unoplatform/uno#26611, unoplatform/uno.templates#2444, then this.
2. Before a canary moves to 2.x:
   - a canary that sets `UnoLoggingVersion` gets the existing exact pin `{ "PackageId": "Uno.Extensions.Logging.OSLog", "UpdatedVersion": "1.7.0" }`. `UnoLoggingVersion` now resolves through `Uno.Extensions.Logging.OSLog`, whose newest build (1.9.0-dev.2) is stale older work;
   - a canary that used the built-in list adds the pair to its `--updateProperties=` file. Example: a repository that sets `UnoMaterialVersion` (not an Uno.Sdk property) lists `UnoMaterialVersion` → `Uno.Material.WinUI`. A canary that forces a `Uno.Sdk.Private` version without the field lists the Uno.Sdk properties it needs, for example `UnoCSharpMarkupVersion` → `Uno.WinUI.Markup`.
3. Release 2.0.0 (`version.json` on `main` is `2.0-dev.{height}`). The Azure DevOps task takes its major from the same version (`.github/workflows/main.yml`), so it is published as `unoplatformCanaryUpdater@2`, with unchanged inputs. An organization that already has the extension keeps the earlier task versions (in December 2026 the uno-platform organization lists task versions 1.3.1, 1.2.x and 1.1.0 side by side), so `@1` pipelines go on working. In `@2`, `nugetUpdaterVersion` defaults to `2.*`, so 2.0.0 must be on nuget.org before a pipeline uses `@2` without setting it. `dotnet tool install` takes a floating version (checked with `1.*`, which installs 1.3.1).
4. A canary moves to `nugetUpdaterVersion: '2.*'` once the `Uno.Sdk.Private` its own target versions select has the field. A canary that targets `dev` reads 7.2.0-dev.140 or later (on the dev feed and nuget.org). One limited to `stable` or to a feature tag reads a release without the field until one with it ships, and maps nothing until then: it lists the properties it needs in `--updateProperties=` (step 2). In December 2026 every canary targets `dev`, except one on a feature tag whose properties don't need the table. `'2.*'` floats, so later 2.x releases reach every canary without a pipeline change; a `nugetUpdaterVersion` pinned to 1.x never installs the 2.0 tool.
5. Rollback: nuget.org versions can't be replaced, so a 2.x release that writes wrong versions is unlisted and followed by a fixed 2.x, or the affected canaries pin the last good version meanwhile.

## Not covered
- Properties that are not Uno.Sdk properties (`_Uno_XamlMerge_Task_Version` in Uno.Themes): fix the name in the repository, or use `--updateProperties=`.
- Packages whose nuspec author is their own ID (`Uno.ShowMeTheXAML`, `Uno.UITest.*`): skipped by the `--packageAuthor` filter, not by the name lookup.

## Future work
Raised in review, left for a later 2.x:

- A run whose Uno.Sdk mappings are unavailable keeps the name-derived result for `UnoThemesVersion` and `UnoExtensionsVersion`, the stale `uno.themes` and `uno.extensions` lines: without `--allowDowngrade` the properties stay as they are, and the warning says why; with it, they are moved down. Refusing that older result for `uno.*` properties would also block a wanted move from a dev build to a stable one when the Uno.Sdk read has no field, so it needs a decision. In December 2026 no canary sets `allowDowngrade`.
- An ignore (`--ignore=`) on the mapped package doesn't stop its property: only the property's own derived ID is checked.
- An override applies to a property only when it names the group's first package, with that casing. Matching any package of the group would keep pins working if the Uno.Sdk reorders a group.
- The downloaded `Uno.Sdk.Private` package has no size limit (its `packages.json` entry has one).
- `--updateProperties=` read from a URL, rather than a file, is parsed into another shape and likely maps nothing; it also accepts `http://`. The Azure DevOps task passes a file.
