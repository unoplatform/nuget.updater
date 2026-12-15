# Property Reader Mappings

## Status
Implemented (unreleased). Tracking issue: [#51](https://github.com/unoplatform/nuget.updater/issues/51). Related to [#49](https://github.com/unoplatform/nuget.updater/issues/49).

## Summary
When no table maps a version property, use the package the repository's own reference reads it for: `<PackageVersion Include="Uno.XamlMerge.Task" Version="$(_Uno_XamlMerge_Task_Version)" />` says the property is the version of `Uno.XamlMerge.Task`. It is the last mapping source, so it only changes properties that were skipped.

## Motivation

The updater turns a version property into a package ID from its name. Some names match no package, and neither the Uno.Sdk table ([`uno-sdk-property-mappings`](../uno-sdk-property-mappings/spec.md)) nor the frozen built-in list ([`property-package-fallback-mappings`](../property-package-fallback-mappings/spec.md)) maps them, because they are not Uno.Sdk properties:

| Repository | Property | Name-derived ID | Read by |
|---|---|---|---|
| Uno.Themes | `_Uno_XamlMerge_Task_Version` | `_.uno_.xaml.merge_.task_` | `Uno.XamlMerge.Task` |
| uno | `UnoXamlMergeTaskVersion` | `uno.xaml.merge.task` | `Uno.XamlMerge.Task` |

Each run logs `Skipping [_.uno_.xaml.merge_.task_]: no dev or stable version found.`: Uno.Themes has stayed on 1.32.0-dev.61 since September 2024, while 1.34.0-dev.3 is on the feed.

These repositories can't read the package through a plain reference: the build imports the package's targets by path (`$(NuGetPackageRoot)\uno.xamlmerge.task\$(Property)\build\…`), so the version has to be a property.

`--updateProperties=` fixes it one canary at a time. The repository already states the pair where it reads the property; this mapping reads it from there.

## Design

### Finding the readers
While scanning the files the updater already reads (`.csproj`, `Directory.Build.props/targets`, `Directory.Packages.props`), `XmlDocumentExtensions.GetVersionPropertyReaders` collects each `PackageReference`, `PackageVersion` or `DotNetCliToolReference` whose whole version is one property:

| Version | Reader? | Why |
|---|---|---|
| `$(Name)` (attribute or `<Version>` child) | Yes | |
| `[$(Name)]`, `$(Name)-dev`, `$(Major).$(Minor)` | No | The property is not the version. |
| `1.2.3` | No | No property. |

The item must name one package (`Include` or `Update`). A list (`A;B`), an item transform (`@(…)`) or a property (`$(Id)`) is ignored, and so is a `Remove` item.

The readers of all files are collected into one table (`PropertyReaderMappings`), so a property set in `Directory.Build.props` and read in `Directory.Packages.props` is found.

### Lookup
A property's reference ID finds its readers the way the updater writes the property back: the ID without its dots, followed by `Version`, compared case-insensitively. `_.uno_.xaml.merge_.task_` → `_uno_xamlmerge_task_Version` matches `_Uno_XamlMerge_Task_Version`. The table therefore only gives a package for the property the update then writes.

### Precedence
The mapping is step 3.3, after the Uno.Sdk table and the built-in list, under the same suspicion gate (the name-derived ID returns nothing or an older version):

1. `--updateProperties=` (the property gets no name-derived reference, so nothing below applies).
2. The name-derived ID.
3. Only when it returns nothing or an older version:
   1. The Uno.Sdk table (`uno.*` IDs).
   2. The built-in list.
   3. **The package the repository reads the property for**, when exactly one package reads it.

Rules:

- **One reader only.** When several packages read the property (`$(UnoVersion)` on `Uno.WinUI` and `Uno.WinUI.Lottie`), none of them says alone which version the property holds: no mapping, and the run log names the packages.
- **Properties only.** A package reference keeps its declared casing (`Uno.ShowMeTheXAML`); a property's ID is all lowercase. Like the Uno.Sdk table, the mapping only applies to an ID without capitals.
- **Pins apply.** A version override on the read package applies to the property, as for the other mappings.
- **The reader is not changed.** The reference keeps `Version="$(…)"`; only the property is written.

### Not breaking
- No public API change: the scan and the table are internal; `SolutionHelper.GetPackageReferences` keeps its signature and result.
- A property any earlier step resolves resolves the same way. Only properties that were skipped (or got an older version) can change.

## Test plan

- `VersionPropertyReadersTests`: which items are readers (attribute, `<Version>` child, `Update`, legacy MSBuild namespace) and which are not (ranges, suffixes, composed versions, literals, lists, transforms, `Remove`, `Reference`).
- `PropertyReaderMappingsTests`:
  - the table: the lookup matches the written property, case-insensitive grouping, several readers sorted, non-`Version` properties dropped;
  - resolution: the Uno.Themes case resolves to the newest `Uno.XamlMerge.Task`; the Uno.Sdk table and the built-in list win over a reader; a name-derived package that resolves is kept; two readers give no mapping (logged); a pin on the read package applies; a package reference gets no mapping.
- `NuGetUpdaterTests`:
  - end to end, property in `Directory.Build.props` and reader in `Directory.Packages.props`: the property is updated, the reader keeps `$(…)`; the end-to-end test fails without the change.
  - a property listed in `--updateProperties=` is written once, through its listed package.

## Rollout
No flag and no canary change: canaries on `nugetUpdaterVersion: '1.*'` get it with the next release.
