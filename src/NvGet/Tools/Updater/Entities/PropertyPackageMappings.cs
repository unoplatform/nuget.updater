using System;
using System.Collections.Generic;

namespace NvGet.Tools.Updater.Entities
{
	/// <summary>
	/// Built-in fallback mappings for MSBuild version properties whose name-derived package ID is not
	/// the package the property controls.
	///
	/// Example: <c>&lt;UnoMaterialVersion&gt;</c> derives to <c>uno.material</c> (legacy UWP package),
	/// but the project actually consumes <c>Uno.Material.WinUI</c>; <c>&lt;UnoCSharpMarkupVersion&gt;</c>
	/// derives to <c>uno.csharp.markup</c>, which isn't a package at all. Without a fallback the updater
	/// silently skips the property.
	/// </summary>
	/// <remarks>
	/// The list is frozen. It only serves Uno.Sdk versions that don't publish the <c>versionProperty</c>
	/// field in their <c>packages.json</c>; when the latest Uno.Sdk.Private on the feeds does, its table
	/// (<see cref="UnoSdkPropertyMappings"/>) is consulted first and new Uno.Sdk properties come from it.
	/// A repository-specific mapping belongs in <c>--updateProperties=</c> (or the <c>useUpdateProperties</c> +
	/// <c>updatePropertiesFile</c> ADO task inputs), not here.
	/// </remarks>
	public static class PropertyPackageMappings
	{
		/// <summary>
		/// Property-fragment → fallback package mappings for Uno Platform packages.
		/// Key: property name with the trailing "Version" stripped (e.g. "UnoMaterial" for "UnoMaterialVersion"),
		/// compared case-insensitively. The updater rebuilds the key from the name-derived ID
		/// (<c>uno.csharp.markup</c> → <c>UnoCsharpMarkup</c>), which only differs from the property name in casing.
		/// Value: tuple of (canonical package ID to look up instead, human-readable reason for logs).
		/// </summary>
		/// <remarks>
		/// Kept private so the table is genuinely immutable from the outside; the only supported access
		/// path is <see cref="TryGetFallbackMapping(string, out string, out string)"/>. Frozen: see the class remarks.
		/// </remarks>
		private static readonly IReadOnlyDictionary<string, (string FallbackPackageId, string Reason)> WellKnownMappings =
			new Dictionary<string, (string, string)>(StringComparer.InvariantCultureIgnoreCase)
			{
				// Legacy `uno.material` (UWP-era) is at v5.x and stale.
				// Modern consumers reference `Uno.Material.WinUI` (currently 7.x).
				["UnoMaterial"] = ("Uno.Material.WinUI", "Base package Uno.Material is outdated; resolving against Uno.Material.WinUI."),

				// Legacy `uno.themes` (UWP-era) is at v5.x and stale.
				// Modern consumers reference `Uno.Themes.WinUI` (and the related `Uno.Simple.WinUI`,
				// which ships in lockstep with Themes.WinUI); using Uno.Themes.WinUI as the lookup.
				["UnoThemes"] = ("Uno.Themes.WinUI", "Base package Uno.Themes is outdated; resolving against Uno.Themes.WinUI."),

				// Legacy umbrella `uno.extensions` is at v2.x.
				// Modern consumers reference Uno.Extensions.* family packages (currently 7.x);
				// the family ships in lockstep so Uno.Extensions.Core is a safe canonical lookup.
				["UnoExtensions"] = ("Uno.Extensions.Core", "Base package Uno.Extensions is outdated; resolving against Uno.Extensions.Core."),

				// Uno.Sdk version properties whose name-derived ID matches no package at all. Newer Uno.Sdk
				// versions publish these pairs in packages.json ("versionProperty", read by
				// UnoSdkPropertyMappings, which wins over this list); these rows cover the Uno.Sdk versions without
				// the field.
				["UnoCSharpMarkup"] = ("Uno.WinUI.Markup", "UnoCSharpMarkupVersion controls the C# Markup packages; resolving against Uno.WinUI.Markup."),
				["UnoCoreLoggingSingleton"] = ("Uno.Core.Extensions.Logging.Singleton", "UnoCoreLoggingSingletonVersion controls Uno.Core.Extensions.Logging.Singleton."),
				["UnoFonts"] = ("Uno.Fonts.OpenSans", "UnoFontsVersion controls the Uno.Fonts packages; resolving against Uno.Fonts.OpenSans."),
				["UnoHotDesign"] = ("Uno.UI.HotDesign", "UnoHotDesignVersion controls Uno.UI.HotDesign."),
				["UnoHotTesting"] = ("Uno.HotTesting", "UnoHotTestingVersion controls the Uno.HotTesting packages; resolving against Uno.HotTesting."),
				["UnoLogging"] = ("Uno.Extensions.Logging.OSLog", "UnoLoggingVersion controls the Uno.Extensions.Logging packages; resolving against Uno.Extensions.Logging.OSLog."),
				["UnoMaui"] = ("Uno.Maui.Embedding", "UnoMauiVersion controls the Uno.Maui packages; resolving against Uno.Maui.Embedding."),
				["UnoReactor"] = ("Uno.Microsoft.UI.Reactor", "UnoReactorVersion controls Uno.Microsoft.UI.Reactor."),
				["UnoRetarget"] = ("Uno.WinUI.Retarget", "UnoRetargetVersion controls Uno.WinUI.Retarget."),
				["UnoSettings"] = ("Uno.Settings.DevServer", "UnoSettingsVersion controls Uno.Settings.DevServer."),
				["UnoAppMcp"] = ("Uno.UI.App.Mcp", "UnoAppMcpVersion controls Uno.UI.App.Mcp."),
			};

		/// <summary>
		/// Looks up a well-known fallback for a given property-fragment.
		/// </summary>
		/// <param name="propertyNameWithoutVersion">Property name with the "Version" suffix stripped (e.g. "UnoExtensions").</param>
		/// <param name="fallbackPackageId">The canonical package ID to look up instead, or <c>null</c> if no mapping exists.</param>
		/// <param name="reason">Human-readable reason for logs, or <c>null</c> if no mapping exists.</param>
		/// <returns><c>true</c> when a well-known mapping is registered for the given property fragment.</returns>
		public static bool TryGetFallbackMapping(
			string propertyNameWithoutVersion,
			out string fallbackPackageId,
			out string reason)
		{
			fallbackPackageId = null;
			reason = null;

			if (string.IsNullOrEmpty(propertyNameWithoutVersion))
			{
				return false;
			}

			if (WellKnownMappings.TryGetValue(propertyNameWithoutVersion, out var mapping))
			{
				fallbackPackageId = mapping.FallbackPackageId;
				reason = mapping.Reason;
				return true;
			}

			return false;
		}
	}
}
