# Property → Package Fallback Mappings

> **Removed in 2.0.** The built-in list this spec describes shipped in 1.3.1 and is removed in 2.0. It is replaced by [`uno-sdk-property-mappings`](../uno-sdk-property-mappings/spec.md): Uno.Sdk properties are mapped through the Uno.Sdk's own `packages.json`, and any other pair goes in the `--updateProperties=` file. This page keeps the suspicion gate, which 2.0 keeps; the full 1.3.1 design, with its evidence and audit, is in [its 1.3.1 version](https://github.com/unoplatform/nuget.updater/blob/7e56f71607d39841fbf6d70263d414ae03064caf/specs/property-package-fallback-mappings/spec.md).

## Status
Superseded by [`uno-sdk-property-mappings`](../uno-sdk-property-mappings/spec.md). Shipped in 1.3.1, removed in 2.0.

## What 1.3.x did
The updater turns a version property into a package ID from its name (`<UnoMaterialVersion>` → `uno.material`). For three properties that ID is a stale UWP-era package whose versions are older than the property's, so the updater skipped the property and it drifted until a newer package raised a floor (`NU1605`).

1.3.1 added a built-in table, the public `PropertyPackageMappings` class with its `TryGetFallbackMapping` method, consulted in `UpdaterParametersExtension.GetLatestVersion` after the name lookup:

| Property | Name-derived ID | Mapped to |
|---|---|---|
| `UnoMaterialVersion` | `uno.material` (5.x) | `Uno.Material.WinUI` |
| `UnoThemesVersion` | `uno.themes` (5.x) | `Uno.Themes.WinUI` |
| `UnoExtensionsVersion` | `uno.extensions` (3.0.0-dev) | `Uno.Extensions.Core` |

The mapped package's version was used when it was newer than the name-derived result.

## The suspicion gate (kept in 2.0)
The mapping is only consulted when the name lookup looks broken: it returned nothing, or a version *older* than the property's.

```
result := latest version of the name-derived ID
if result is null or reference.Version > result.Version:
  mapped := latest version of the package the property maps to
  if mapped is not null and (result is null or mapped.Version > result.Version):
    result := mapped
```

The gate keeps direct references to a legacy ID safe. A repository that references `<PackageVersion Include="Uno.Material" Version="5.0.13" />` is *behind* the latest `uno.material`, so the gate stays closed and the reference moves within its own line, instead of being given a `Uno.Material.WinUI` 7.x version that doesn't exist for `Uno.Material` and would break the restore. The gate is strict: a property equal to the name-derived result keeps it.

2.0 applies the same gate before reading the Uno.Sdk's mappings.

## Why it was removed
- A list in the code bakes Uno-specific pairs into a public tool. Review of [#46](https://github.com/unoplatform/nuget.updater/pull/46) asked that such pairs be passed in by argument or file rather than built in.
- A list in the code doesn't keep up with the Uno.Sdk, which adds properties regularly: each row needs an updater release and a tool version bump in every pipeline. The Uno.Sdk now publishes its pairs ([`uno-sdk-property-mappings`](../uno-sdk-property-mappings/spec.md)).

In 2.0:

- `UnoThemesVersion` and `UnoExtensionsVersion` are Uno.Sdk properties: the Uno.Sdk maps them to the first package of their group, `Uno.Material.WinUI` and `Uno.Extensions.Authentication.WinUI`. A version override must name those packages.
- `UnoMaterialVersion` is not an Uno.Sdk property: a repository that sets it lists the pair in its `--updateProperties=` file (`useUpdateProperties` + `updatePropertiesFile` in the Azure DevOps task):

  ```json
  [
    {
      "PropertyName": "UnoMaterialVersion",
      "PackageId": "Uno.Material.WinUI"
    }
  ]
  ```

  Without it, the property is left as is, as before 1.3.1; with `--allowDowngrade` it is moved down to `uno.material` 5.x.

See [Migrating from 1.x](https://github.com/unoplatform/nuget.updater/blob/main/doc/nuget-updater.md#migrating-from-1x) in the user docs.
