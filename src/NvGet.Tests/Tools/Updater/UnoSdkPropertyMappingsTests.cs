using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NuGet.Frameworks;
using NuGet.Packaging.Core;
using NuGet.Versioning;
using NvGet.Contracts;
using NvGet.Entities;
using NvGet.Helpers;
using NvGet.Tools.Tests.Entities;
using NvGet.Tools.Updater.Entities;
using NvGet.Tools.Updater.Extensions;
using NvGet.Tools.Updater.Log;

namespace NvGet.Tests.Tools.Updater
{
	/// <summary>
	/// Version properties the name-based guess can't resolve: the built-in list for the current
	/// Uno.Sdk properties, and the "versionProperty" field the Uno.Sdk publishes for new ones.
	/// </summary>
	[TestClass]
	public class UnoSdkPropertyMappingsTests
	{
		// Shape of the Uno.Sdk packages.json with the versionProperty field (unoplatform/uno#26611).
		private const string SdkManifest = """
			[
				{ "group": "Core", "version": "DefaultUnoVersion", "packages": [ "Uno.WinUI" ] },
				{ "group": "CSharpMarkup", "version": "7.0.1", "packages": [ "Uno.WinUI.Markup", "Uno.Extensions.Markup.Generators" ], "versionProperty": "UnoCSharpMarkupVersion" },
				{ "group": "NewThing", "version": "1.0.0", "packages": [ "Uno.New.Thing" ], "versionProperty": "UnoNewThingVersion" },
				{ "group": "SkiaSharp", "version": "4.156.1", "packages": [ "SkiaSharp.Skottie" ], "versionProperty": "SkiaSharpVersion" },
				{ "group": "Maui", "version": "10.0.120", "packages": [ "Microsoft.Maui.Controls" ], "versionProperty": "MauiVersion" }
			]
			""";

		// An Uno.Sdk without the versionProperty field.
		private const string OldSdkManifest = """[ { "group": "CSharpMarkup", "version": "7.0.1", "packages": [ "Uno.WinUI.Markup" ] } ]""";

		// The Uno groups of the Uno.Sdk's packages.json with the field (unoplatform/uno#26611): group names,
		// property names and first packages as published; long package lists are cut after their first ones.
		// Third-party groups are left out (SdkManifest covers them).
		private const string UnoSdkManifest = """
			[
				{ "group": "WasmBootstrap", "packages": [ "Uno.Wasm.Bootstrap", "Uno.Wasm.Bootstrap.DevServer", "Uno.Wasm.Bootstrap.Server" ], "versionProperty": "UnoWasmBootstrapVersion" },
				{ "group": "OSLogging", "packages": [ "Uno.Extensions.Logging.OSLog", "Uno.Extensions.Logging.WebAssembly.Console" ], "versionProperty": "UnoLoggingVersion" },
				{ "group": "CoreLogging", "packages": [ "Uno.Core.Extensions.Logging.Singleton" ], "versionProperty": "UnoCoreLoggingSingletonVersion" },
				{ "group": "Dsp", "packages": [ "Uno.Dsp.Tasks" ], "versionProperty": "UnoDspTasksVersion" },
				{ "group": "Resizetizer", "packages": [ "Uno.Resizetizer" ], "versionProperty": "UnoResizetizerVersion" },
				{ "group": "sdkextras", "packages": [ "Uno.Sdk.Extras" ], "versionProperty": "UnoSdkExtrasVersion" },
				{ "group": "settings", "packages": [ "Uno.Settings.DevServer" ], "versionProperty": "UnoSettingsVersion" },
				{ "group": "hotdesign", "packages": [ "Uno.UI.HotDesign" ], "versionProperty": "UnoHotDesignVersion" },
				{ "group": "hottesting", "packages": [ "Uno.HotTesting", "Uno.HotTesting.Extensions" ], "versionProperty": "UnoHotTestingVersion" },
				{ "group": "Reactor", "packages": [ "Uno.Microsoft.UI.Reactor" ], "versionProperty": "UnoReactorVersion" },
				{ "group": "UnoFonts", "packages": [ "Uno.Fonts.OpenSans", "Uno.Fonts.Fluent", "Uno.Fonts.Roboto" ], "versionProperty": "UnoFontsVersion" },
				{ "group": "UnoMaui", "packages": [ "Uno.Maui.Embedding", "Uno.Maui.Handlers" ], "versionProperty": "UnoMauiVersion" },
				{ "group": "UnoRetarget", "packages": [ "Uno.WinUI.Retarget" ], "versionProperty": "UnoRetargetVersion" },
				{ "group": "CSharpMarkup", "packages": [ "Uno.WinUI.Markup", "Uno.Extensions.Markup.Generators" ], "versionProperty": "UnoCSharpMarkupVersion" },
				{ "group": "Extensions", "packages": [ "Uno.Extensions.Authentication.WinUI", "Uno.Extensions.Authentication.MSAL.WinUI", "Uno.Extensions.Core.WinUI" ], "versionProperty": "UnoExtensionsVersion" },
				{ "group": "Toolkit", "packages": [ "Uno.Toolkit.WinUI", "Uno.Toolkit.WinUI.Material" ], "versionProperty": "UnoToolkitVersion" },
				{ "group": "Themes", "packages": [ "Uno.Material.WinUI", "Uno.Material.WinUI.Markup", "Uno.Themes.WinUI.Markup", "Uno.Simple.WinUI" ], "versionProperty": "UnoThemesVersion" },
				{ "group": "AppMcp", "packages": [ "Uno.UI.App.Mcp" ], "versionProperty": "UnoAppMcpVersion" }
			]
			""";

		private const string UnoSdkSource = "Uno.Sdk.Private test";

		private static readonly Uri FirstFeedUri = new Uri("http://localhost/first");
		private static readonly Uri SecondFeedUri = new Uri("http://localhost/second");

		[DataTestMethod]
		// Every Uno.Sdk property whose name-derived ID matches no package (nuget.updater#45).
		[DataRow("UnoCSharpMarkupVersion", "uno.csharp.markup", "Uno.WinUI.Markup")]
		[DataRow("UnoCoreLoggingSingletonVersion", "uno.core.logging.singleton", "Uno.Core.Extensions.Logging.Singleton")]
		[DataRow("UnoFontsVersion", "uno.fonts", "Uno.Fonts.OpenSans")]
		[DataRow("UnoHotDesignVersion", "uno.hot.design", "Uno.UI.HotDesign")]
		[DataRow("UnoHotTestingVersion", "uno.hot.testing", "Uno.HotTesting")]
		[DataRow("UnoLoggingVersion", "uno.logging", "Uno.Extensions.Logging.OSLog")]
		[DataRow("UnoMauiVersion", "uno.maui", "Uno.Maui.Embedding")]
		[DataRow("UnoReactorVersion", "uno.reactor", "Uno.Microsoft.UI.Reactor")]
		[DataRow("UnoRetargetVersion", "uno.retarget", "Uno.WinUI.Retarget")]
		[DataRow("UnoSettingsVersion", "uno.settings", "Uno.Settings.DevServer")]
		[DataRow("UnoAppMcpVersion", "uno.app.mcp", "Uno.UI.App.Mcp")]
		public async Task GivenUnoSdkProperty_BuiltInMappingResolvesTheRealPackage(string propertyName, string derivedId, string packageId)
		{
			Assert.AreEqual(derivedId, VersionPropertyNames.ToPackageId(propertyName));

			// The derived ID doesn't exist; only the real package does.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ packageId, new[] { "1.0.0", "2.0.0-dev.5" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference(derivedId, "1.0.0"));

			Assert.IsNotNull(version, $"{propertyName} should resolve through {packageId}.");
			Assert.AreEqual(NuGetVersion.Parse("2.0.0-dev.5"), version.Version);
		}

		[DataTestMethod]
		// Every Uno.Sdk property whose name-derived ID matches no package (nuget.updater#45).
		[DataRow("UnoCSharpMarkupVersion", "uno.csharp.markup", "Uno.WinUI.Markup")]
		[DataRow("UnoCoreLoggingSingletonVersion", "uno.core.logging.singleton", "Uno.Core.Extensions.Logging.Singleton")]
		[DataRow("UnoFontsVersion", "uno.fonts", "Uno.Fonts.OpenSans")]
		[DataRow("UnoHotDesignVersion", "uno.hot.design", "Uno.UI.HotDesign")]
		[DataRow("UnoHotTestingVersion", "uno.hot.testing", "Uno.HotTesting")]
		[DataRow("UnoLoggingVersion", "uno.logging", "Uno.Extensions.Logging.OSLog")]
		[DataRow("UnoMauiVersion", "uno.maui", "Uno.Maui.Embedding")]
		[DataRow("UnoReactorVersion", "uno.reactor", "Uno.Microsoft.UI.Reactor")]
		[DataRow("UnoRetargetVersion", "uno.retarget", "Uno.WinUI.Retarget")]
		[DataRow("UnoSettingsVersion", "uno.settings", "Uno.Settings.DevServer")]
		[DataRow("UnoAppMcpVersion", "uno.app.mcp", "Uno.UI.App.Mcp")]
		public async Task GivenUnoSdkProperty_TheUnoSdkTableResolvesTheRealPackage(string propertyName, string derivedId, string packageId)
		{
			Assert.AreEqual(derivedId, VersionPropertyNames.ToPackageId(propertyName));

			// The derived ID doesn't exist; only the real package does.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ packageId, new[] { "1.0.0", "2.0.0-dev.5" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(UnoSdkManifest, UnoSdkSource),
			};

			var (version, log) = await CaptureLog(() => parameters.GetLatestVersion(CancellationToken.None, new PackageReference(derivedId, "1.0.0")));

			Assert.IsNotNull(version, $"{propertyName} should resolve through {packageId}.");
			Assert.AreEqual(NuGetVersion.Parse("2.0.0-dev.5"), version.Version);
			StringAssert.Contains(log, $"{derivedId} -> {packageId} ({propertyName} controls {packageId}. Source: {UnoSdkSource}.)");
		}

		[DataTestMethod]
		// The name-derived ID is a stale UWP-era package. The built-in list maps these properties to
		// Uno.Themes.WinUI and Uno.Extensions.Core; the Uno.Sdk table wins and maps them to the first package of
		// their group.
		[DataRow("UnoThemesVersion", "uno.themes", "5.8.0-dev.2", "Uno.Material.WinUI")]
		[DataRow("UnoExtensionsVersion", "uno.extensions", "3.0.0-dev.1957", "Uno.Extensions.Authentication.WinUI")]
		public async Task GivenStaleNameDerivedPackage_TheUnoSdkTableResolvesTheFirstPackageOfTheGroup(string propertyName, string derivedId, string staleVersion, string packageId)
		{
			Assert.AreEqual(derivedId, VersionPropertyNames.ToPackageId(propertyName));

			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ derivedId, new[] { staleVersion } },
				{ packageId, new[] { "7.0.17", "7.3.0-dev.78" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(UnoSdkManifest, UnoSdkSource),
			};

			var (version, log) = await CaptureLog(() => parameters.GetLatestVersion(CancellationToken.None, new PackageReference(derivedId, "7.0.17")));

			Assert.AreEqual(NuGetVersion.Parse("7.3.0-dev.78"), version?.Version);
			StringAssert.Contains(log, $"{derivedId} -> {packageId}");
		}

		[TestMethod]
		public void Parse_KeepsUnoGroupsThatNameTheirProperty()
		{
			var mappings = UnoSdkPropertyMappings.Parse(SdkManifest, "test");

			Assert.AreEqual(2, mappings.Count, "Core has no property; SkiaSharp and Maui are not Uno packages.");

			Assert.IsTrue(mappings.TryGetPackageId("uno.csharp.markup", out var packageId, out var propertyName));
			Assert.AreEqual("Uno.WinUI.Markup", packageId);
			Assert.AreEqual("UnoCSharpMarkupVersion", propertyName);

			Assert.IsTrue(mappings.TryGetPackageId("Uno.New.Thing".ToLowerInvariant(), out packageId, out _));
			Assert.AreEqual("Uno.New.Thing", packageId);

			Assert.IsFalse(mappings.TryGetPackageId("skia.sharp", out _, out _));
			Assert.IsFalse(mappings.TryGetPackageId("maui", out _, out _));
		}

		[TestMethod]
		public void Parse_OlderSdkWithoutTheField_IsEmpty()
		{
			var mappings = UnoSdkPropertyMappings.Parse(OldSdkManifest, "test");

			Assert.AreEqual(0, mappings.Count);
		}

		[TestMethod]
		public void Parse_AcceptsAByteOrderMark()
		{
			var mappings = UnoSdkPropertyMappings.Parse("\uFEFF" + SdkManifest, "test");

			Assert.AreEqual(2, mappings.Count);
		}

		[TestMethod]
		public void Parse_TwoUnoGroupsShareAProperty_TheFirstGroupWins()
		{
			const string manifest = """
				[
					{ "group": "UnoMaui", "packages": [ "Uno.Maui.Embedding" ], "versionProperty": "UnoMauiVersion" },
					{ "group": "UnoMauiExtra", "packages": [ "Uno.Maui.Extra" ], "versionProperty": "UnoMauiVersion" }
				]
				""";

			var mappings = UnoSdkPropertyMappings.Parse(manifest, "test");

			Assert.AreEqual(1, mappings.Count);
			Assert.IsTrue(mappings.TryGetPackageId("uno.maui", out var packageId, out _));
			Assert.AreEqual("Uno.Maui.Embedding", packageId);
		}

		[TestMethod]
		public void Parse_SkipsGroupsWithMalformedValues()
		{
			// The manifest comes from a feed: a value that isn't a property name or a package ID is not used.
			const string manifest = """
				[
					{ "group": "Good", "packages": [ "Uno.Good" ], "versionProperty": "UnoGoodVersion" },
					{ "group": "BadId", "packages": [ "Uno.Bad Id" ], "versionProperty": "UnoBadIdVersion" },
					{ "group": "BadName", "packages": [ "Uno.Bad.Name" ], "versionProperty": "Uno-Bad.NameVersion" },
					{ "group": "TrailingNewline", "packages": [ "Uno.Trailing" ], "versionProperty": "UnoTrailingVersion\n" }
				]
				""";

			var mappings = UnoSdkPropertyMappings.Parse(manifest, "test");

			Assert.AreEqual(1, mappings.Count);
			Assert.AreEqual(3, mappings.SkippedGroups);
			Assert.IsTrue(mappings.TryGetPackageId("uno.good", out _, out _));
		}

		[TestMethod]
		public async Task GivenNewSdkProperty_UnoSdkMappingResolvesIt_WithoutAnUpdaterChange()
		{
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "Uno.New.Thing", new[] { "1.0.0", "1.1.0-dev.3" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(SdkManifest, "Uno.Sdk.Private test"),
			};

			// <UnoNewThingVersion>1.0.0</UnoNewThingVersion> → uno.new.thing, which isn't a package.
			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.new.thing", "1.0.0"));

			Assert.IsNotNull(version);
			Assert.AreEqual(NuGetVersion.Parse("1.1.0-dev.3"), version.Version);
		}

		[TestMethod]
		public async Task GivenSdkTableAndBuiltInListDisagree_TheSdkTableWins()
		{
			// The built-in list maps UnoLoggingVersion to Uno.Extensions.Logging.OSLog; this Uno.Sdk lists
			// another package first.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "Uno.Extensions.Logging.WebAssembly.Console", new[] { "1.8.0-dev.4" } },
				{ "Uno.Extensions.Logging.OSLog", new[] { "1.9.0-dev.2" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = CreateMappings("OSLogging", "UnoLoggingVersion", "Uno.Extensions.Logging.WebAssembly.Console", "Uno.Extensions.Logging.OSLog"),
			};

			var (version, log) = await CaptureLog(() => parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.logging", "1.7.0")));

			Assert.AreEqual(NuGetVersion.Parse("1.8.0-dev.4"), version?.Version);
			StringAssert.Contains(log, "uno.logging -> Uno.Extensions.Logging.WebAssembly.Console");
			StringAssert.Contains(log, "Source: Uno.Sdk.Private test.");
		}

		[TestMethod]
		public async Task GivenOnlyTheBuiltInListMapsTheProperty_ItIsUsed()
		{
			// The Uno.Sdk table doesn't name UnoMaterialVersion: the built-in list still applies.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "Uno.Material.WinUI", new[] { "7.0.0-dev.33" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(SdkManifest, "Uno.Sdk.Private test"),
			};

			var (version, log) = await CaptureLog(() => parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.material", "7.0.0-dev.28")));

			Assert.AreEqual(NuGetVersion.Parse("7.0.0-dev.33"), version?.Version);
			StringAssert.Contains(log, "Source: built-in list.");
		}

		[TestMethod]
		public async Task GivenPropertyNobodyMaps_StillSkipped()
		{
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>());
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(SdkManifest, "test"),
			};

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("application.display", "1.0"));

			Assert.IsNull(version);
		}

		[DataTestMethod]
		// A dot before each capital that follows a non-capital; a run of capitals stays one word.
		[DataRow("UnoThemesVersion", "uno.themes")]
		[DataRow("UnoWinUIVersion", "uno.win.ui")]
		[DataRow("MicrosoftWebView2Version", "microsoft.web.view2")]
		[DataRow("Uno2DVersion", "uno2.d")]
		[DataRow("SkiaSharpVersion", "skia.sharp")]
		[DataRow("XVersion", "x")]
		[DataRow("", "")]
		public void ToPackageId_SplitsOnCapitalsAfterNonCapitals(string propertyName, string expected)
		{
			Assert.AreEqual(expected, VersionPropertyNames.ToPackageId(propertyName));
		}

		[TestMethod]
		public async Task GivenUnresolvedNonUnoReferences_TheUnoSdkIsNotLoaded()
		{
			// The Uno.Sdk only maps Uno properties: a property no package matches (application.display) and
			// packages the author filter removes (SkiaSharp, and Uno.ShowMeTheXAML, whose ID starts with Uno.)
			// must not trigger a download.
			var feed = new SdkPackageFeed(
				new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } },
				otherPackages: new Dictionary<string, string[]>
				{
					{ "SkiaSharp", new[] { "3.119.0" } },
					{ "Uno.ShowMeTheXAML", new[] { "2.0.0" } },
				},
				author: "Microsoft");
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "stable" },
				Feeds = { feed },
				PackageAuthors = "unoplatform",
			};

			Assert.IsNull(await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("application.display", "1.0")));
			Assert.IsNull(await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("SkiaSharp", "2.88.9")));
			Assert.IsNull(await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("Uno.ShowMeTheXAML", "1.0.0")));

			Assert.AreEqual(0, feed.SdkListings, "Uno.Sdk.Private must not be looked up.");
			Assert.AreEqual(0, feed.Downloads, "Uno.Sdk.Private must not be downloaded.");
		}

		[TestMethod]
		public async Task GivenNameDerivedPackageIsCurrent_MappingsAreNotConsulted()
		{
			// When the name-derived package exists and is not older than the property, it wins: the mappings
			// are only consulted when it returns nothing or an older version.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "uno.new.thing", new[] { "3.0.0-dev.1" } },
				{ "Uno.New.Thing", new[] { "9.0.0-dev.1" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(SdkManifest, "test"),
			};

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.new.thing", "2.0.0"));

			Assert.IsNotNull(version);
			Assert.AreEqual(NuGetVersion.Parse("3.0.0-dev.1"), version.Version);
		}

		[TestMethod]
		public async Task GivenNameDerivedPackageEqualsTheProperty_MappingsAreNotConsulted()
		{
			// Boundary of the suspicion gate: it is strict (property > name-derived result), so an equal version
			// keeps the name-derived package.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "uno.themes", new[] { "5.8.0-dev.2" } },
				{ "Uno.Material.WinUI", new[] { "7.0.0-dev.33" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(UnoSdkManifest, UnoSdkSource),
			};

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.themes", "5.8.0-dev.2"));

			Assert.AreEqual(NuGetVersion.Parse("5.8.0-dev.2"), version?.Version);
		}

		[TestMethod]
		public async Task GivenMappedPackageOlderThanTheNameDerivedOne_TheNameDerivedResultStands()
		{
			// The gate opens (the property is ahead of uno.themes), but the mapped package is older still and
			// not pinned: the higher version wins.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "uno.themes", new[] { "8.0.0-dev.10" } },
				{ "Uno.Material.WinUI", new[] { "7.0.0-dev.33" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(UnoSdkManifest, UnoSdkSource),
			};

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.themes", "9.0.0"));

			Assert.AreEqual(NuGetVersion.Parse("8.0.0-dev.10"), version?.Version);
		}

		[TestMethod]
		public async Task GivenNeitherTheNameDerivedNorTheMappedPackageExists_NothingIsFound()
		{
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "SomeOtherPackage", new[] { "1.0.0" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(UnoSdkManifest, UnoSdkSource),
			};

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.themes", "7.0.0-dev.28"));

			Assert.IsNull(version);
		}

		[TestMethod]
		public async Task GivenForcedOverrideOnThePropertysOwnId_TheMappingIsNotConsulted()
		{
			// A forced version on the property's own ID ends the lookup before the name-derived and mapped
			// packages are read.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "uno.themes", new[] { "5.8.0-dev.2" } },
				{ "Uno.Material.WinUI", new[] { "7.0.0-dev.33" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(UnoSdkManifest, UnoSdkSource),
			};
			parameters.VersionOverrides["uno.themes"] = (true, UpgradePolicy.Major, new VersionRange(NuGetVersion.Parse("6.6.6-pinned"), true, NuGetVersion.Parse("6.6.6-pinned"), true));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.themes", "7.0.0-dev.28"));

			Assert.AreEqual(NuGetVersion.Parse("6.6.6-pinned"), version?.Version);
		}

		[TestMethod]
		public async Task GivenOverrideOnTheMappedPackage_ItAppliesToTheProperty()
		{
			// Canaries pin packages by their real ID (uno.extensions pins Uno.Extensions.Logging.OSLog at 1.7.0
			// because 1.9.0-dev.2 is stale). A property mapped to that package must get the same pin.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "Uno.Extensions.Logging.OSLog", new[] { "1.7.0", "1.9.0-dev.2" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev", "stable" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};
			parameters.VersionOverrides["Uno.Extensions.Logging.OSLog"] = (true, UpgradePolicy.Major, new VersionRange(NuGetVersion.Parse("1.7.0")));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.logging", "1.6.0"));

			Assert.IsNotNull(version);
			Assert.AreEqual(NuGetVersion.Parse("1.7.0"), version.Version);
		}

		[TestMethod]
		public async Task GivenPinOnTheMappedPackage_ItWinsEvenWhenOlderThanTheNameDerivedPackage()
		{
			// The name-derived ID returns a version (1.8.0) older than the property's, so the mappings are
			// consulted, and the mapped package is pinned below it: a pin is a pin.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "uno.logging", new[] { "1.8.0" } },
				{ "Uno.Extensions.Logging.OSLog", new[] { "1.7.0", "1.9.0-dev.2" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev", "stable" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};
			parameters.VersionOverrides["Uno.Extensions.Logging.OSLog"] = (true, UpgradePolicy.Major, new VersionRange(NuGetVersion.Parse("1.7.0")));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.logging", "1.9.0-dev.2"));

			Assert.IsNotNull(version);
			Assert.AreEqual(NuGetVersion.Parse("1.7.0"), version.Version);
			Assert.IsTrue(version.IsOverride);
		}

		[TestMethod]
		public async Task GivenOverridesOnThePropertyAndTheMappedPackage_ThePropertysOwnWins()
		{
			// A range on the property's own ID (not forced, so the lookup still runs) wins over a pin on the
			// package it maps to.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "Uno.WinUI.Markup", new[] { "7.0.3", "7.1.0-dev.5", "8.0.0-dev.1" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev", "stable" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};
			parameters.VersionOverrides["uno.csharp.markup"] = (false, UpgradePolicy.Major, VersionRange.Parse("[7.0.0,7.1.0-dev)"));
			parameters.VersionOverrides["Uno.WinUI.Markup"] = (true, UpgradePolicy.Major, new VersionRange(NuGetVersion.Parse("8.0.0-dev.1")));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.csharp.markup", "7.0.1"));

			Assert.AreEqual(NuGetVersion.Parse("7.0.3"), version?.Version);
		}

		[TestMethod]
		public async Task GivenPinOnALegacyRowPackage_ItAppliesToTheProperty()
		{
			// Override propagation also covers the three legacy rows (UnoMaterial, UnoThemes, UnoExtensions).
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "uno.extensions", new[] { "3.0.0-dev.1957" } },
				{ "Uno.Extensions.Core", new[] { "7.0.17", "7.3.0-dev.78" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev", "stable" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};
			parameters.VersionOverrides["Uno.Extensions.Core"] = (true, UpgradePolicy.Major, new VersionRange(NuGetVersion.Parse("7.0.17")));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.extensions", "7.0.10"));

			Assert.AreEqual(NuGetVersion.Parse("7.0.17"), version?.Version);
		}

		[TestMethod]
		public async Task GivenPinOnTheGroupsFirstPackage_ItAppliesToAStaleNameDerivedProperty()
		{
			// UnoExtensionsVersion derives to the stale uno.extensions and maps to the Extensions group's first
			// package: a pin must name that package.
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "uno.extensions", new[] { "3.0.0-dev.1957" } },
				{ "Uno.Extensions.Authentication.WinUI", new[] { "7.0.17", "7.3.0-dev.78" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev", "stable" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(UnoSdkManifest, UnoSdkSource),
			};
			parameters.VersionOverrides["Uno.Extensions.Authentication.WinUI"] = (true, UpgradePolicy.Major, new VersionRange(NuGetVersion.Parse("7.0.17")));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.extensions", "7.0.10"));

			Assert.AreEqual(NuGetVersion.Parse("7.0.17"), version?.Version);
		}

		[TestMethod]
		public async Task GivenRangeOverrideOnTheMappedPackage_ItLimitsTheProperty()
		{
			var feed = new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>
			{
				{ "Uno.WinUI.Markup", new[] { "7.0.3", "7.1.0-dev.5", "8.0.0-dev.1" } },
			});
			var parameters = new UpdaterParameters
			{
				TargetVersions = { "dev", "stable" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};
			parameters.VersionOverrides["Uno.WinUI.Markup"] = (false, UpgradePolicy.Major, VersionRange.Parse("[7.0.0,8.0.0-dev)"));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.csharp.markup", "7.0.1"));

			Assert.IsNotNull(version);
			Assert.AreEqual(NuGetVersion.Parse("7.1.0-dev.5"), version.Version);
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_ReadsTheLatestUnoSdkPrivate()
		{
			var feed = new SdkPackageFeed(new Dictionary<string, string>
			{
				{ "7.1.0-dev.100", """[ { "group": "Old", "version": "1.0.0", "packages": [ "Uno.Old" ], "versionProperty": "UnoOldVersion" } ]""" },
				{ "7.1.0-dev.200", SdkManifest },
			});
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { feed } };

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual("Uno.Sdk.Private 7.1.0-dev.200", mappings.Source);
			Assert.IsTrue(mappings.TryGetPackageId("uno.new.thing", out var packageId, out _));
			Assert.AreEqual("Uno.New.Thing", packageId);
			Assert.IsFalse(mappings.TryGetPackageId("uno.old", out _, out _));
			StringAssert.Contains(log, "Uno.Sdk property mappings: 2 from Uno.Sdk.Private 7.1.0-dev.200.");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_FollowsAForcedUnoSdkPrivateOverride()
		{
			var feed = new SdkPackageFeed(new Dictionary<string, string>
			{
				{ "7.0.29", """[ { "group": "Old", "version": "1.0.0", "packages": [ "Uno.Old" ], "versionProperty": "UnoOldVersion" } ]""" },
				{ "7.1.0-dev.200", SdkManifest },
			});
			var parameters = new UpdaterParameters { TargetVersions = { "dev", "stable" }, Feeds = { feed } };
			parameters.VersionOverrides["Uno.Sdk.Private"] = (true, UpgradePolicy.Major, new VersionRange(NuGetVersion.Parse("7.0.29")));

			var mappings = await UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None);

			Assert.IsTrue(mappings.TryGetPackageId("uno.old", out _, out _));
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_IgnoresAnUpgradePolicyOnUnoSdkPrivate()
		{
			// The lookup has no current version to apply Minor or Patch to: it would reject every version.
			var feed = new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } });
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { feed } };
			parameters.VersionOverrides["Uno.Sdk.Private"] = (false, UpgradePolicy.Minor, null);

			var mappings = await UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None);

			Assert.AreEqual("Uno.Sdk.Private 7.1.0-dev.200", mappings.Source);
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_HonorsARangeOnUnoSdkPrivate()
		{
			var feed = new SdkPackageFeed(new Dictionary<string, string>
			{
				{ "7.0.29", OldSdkManifest },
				{ "7.1.0-dev.200", SdkManifest },
			});
			var parameters = new UpdaterParameters { TargetVersions = { "dev", "stable" }, Feeds = { feed } };
			parameters.VersionOverrides["Uno.Sdk.Private"] = (false, UpgradePolicy.Minor, VersionRange.Parse("[7.0.0,7.1.0-dev)"));

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual("Uno.Sdk.Private 7.0.29", mappings.Source);
			Assert.AreEqual(0, mappings.Count);
			StringAssert.Contains(log, "Warning: Uno.Sdk property mappings: 0 from Uno.Sdk.Private 7.0.29");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_NeverFails()
		{
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { new SdkPackageFeed(new Dictionary<string, string>(), failDownload: true) } };
			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));
			Assert.AreEqual(0, mappings.Count, "No Uno.Sdk.Private on the feed.");
			StringAssert.Contains(log, "Warning: Uno.Sdk property mappings unavailable: no Uno.Sdk.Private found");

			parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.1", SdkManifest } }, failDownload: true) } };
			(mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));
			Assert.AreEqual(0, mappings.Count, "Download throws.");
			StringAssert.Contains(log, "Warning: Uno.Sdk property mappings unavailable: could not read Uno.Sdk.Private 7.1.0-dev.1 (Feed unavailable.)");

			parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.1", "not json" } }) } };
			(mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));
			Assert.AreEqual(0, mappings.Count, "Broken packages.json.");
			StringAssert.Contains(log, "Warning: Uno.Sdk property mappings unavailable: could not read Uno.Sdk.Private 7.1.0-dev.1");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_PackageWithoutManifest_WarnsAndIsEmpty()
		{
			var feed = new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } }, withoutManifest: true);
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { feed } };

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual(0, mappings.Count);
			StringAssert.Contains(log, "Warning: Uno.Sdk property mappings unavailable: could not read Uno.Sdk.Private 7.1.0-dev.200 (Uno.Sdk.Private 7.1.0-dev.200 has no targets/netstandard2.0/packages.json)");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_RejectsAManifestLargerThanTheLimit()
		{
			var oversized = SdkManifest + new string(' ', UnoSdkPropertyMappings.MaxManifestBytes);
			var feed = new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", oversized } });
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { feed } };

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual(0, mappings.Count);
			StringAssert.Contains(log, "is larger than");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_PackageOnlyOnTheSecondFeed_IsReadFromIt()
		{
			var first = new SdkPackageFeed(new Dictionary<string, string>(), url: FirstFeedUri);
			var second = new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } }, url: SecondFeedUri);
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { first, second } };

			var mappings = await UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None);

			Assert.AreEqual(2, mappings.Count);
			Assert.AreEqual(0, first.Downloads);
			Assert.AreEqual(1, second.Downloads);
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_DownloadsOnlyFromTheFeedThatListedTheVersion()
		{
			// Both feeds list the version; the first one is chosen and can't serve it. The second one is not
			// tried: the manifest is only trusted from the feed the version came from.
			var chosen = new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } }, url: FirstFeedUri, missingDownload: true);
			var other = new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } }, url: SecondFeedUri);
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { chosen, other } };

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual(0, mappings.Count);
			Assert.AreEqual(1, chosen.Downloads);
			Assert.AreEqual(0, other.Downloads);
			StringAssert.Contains(log, $"Warning: Uno.Sdk property mappings unavailable: could not download Uno.Sdk.Private 7.1.0-dev.200 from {FirstFeedUri}");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_OneFeedFailingToList_DoesNotHideTheOthers()
		{
			var failing = new SdkPackageFeed(new Dictionary<string, string>(), url: FirstFeedUri, failListing: true);
			var working = new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } }, url: SecondFeedUri);
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { failing, working } };

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual(2, mappings.Count);
			StringAssert.Contains(log, $"Warning: Uno.Sdk property mappings: could not list Uno.Sdk.Private on {FirstFeedUri} (Feed unavailable.)");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_VersionsListedButNoneMatching_SaysSo()
		{
			// Not "no Uno.Sdk.Private found": the feeds list it, but the target versions or the range leave nothing.
			var feed = new SdkPackageFeed(new Dictionary<string, string>
			{
				{ "7.0.29", OldSdkManifest },
				{ "7.1.0-dev.200", SdkManifest },
			});
			var parameters = new UpdaterParameters { TargetVersions = { "dev", "stable" }, Feeds = { feed } };
			parameters.VersionOverrides["Uno.Sdk.Private"] = (false, UpgradePolicy.Major, VersionRange.Parse("[1.0.0,1.0.1)"));

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual(0, mappings.Count);
			StringAssert.Contains(log, "unavailable: none of the 2 Uno.Sdk.Private versions on the configured feeds matches the target versions (dev, stable) and the version range [1.0.0, 1.0.1)");
			Assert.IsFalse(log.Contains("no Uno.Sdk.Private found"), log);

			parameters = new UpdaterParameters { TargetVersions = { "stable" }, Feeds = { new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } }) } };
			(mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual(0, mappings.Count);
			StringAssert.Contains(log, "unavailable: none of the 1 Uno.Sdk.Private versions on the configured feeds matches the target versions (stable).");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_NoFeedCouldList_SaysSo()
		{
			var failing = new SdkPackageFeed(new Dictionary<string, string>(), url: FirstFeedUri, failListing: true);
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { failing } };

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual(0, mappings.Count);
			StringAssert.Contains(log, $"unavailable: no Uno.Sdk.Private found on the configured feeds; could not list it on {FirstFeedUri}.");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_EveryUnoGroupMalformed_SaysSo()
		{
			var manifest = """[ { "group": "Bad", "packages": [ "Uno.Bad" ], "versionProperty": "Not a property!" } ]""";
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", manifest } }) } };

			var (mappings, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(parameters, CancellationToken.None));

			Assert.AreEqual(0, mappings.Count);
			StringAssert.Contains(log, "Uno.Sdk property mappings: 0 from Uno.Sdk.Private 7.1.0-dev.200 (1 Uno group(s) skipped for a malformed property name or package ID).");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_FeedErrorText_CannotRunAPipelineCommand()
		{
			var previous = Environment.GetEnvironmentVariable("TF_BUILD");

			try
			{
				Environment.SetEnvironmentVariable("TF_BUILD", "True");

				// The agent runs ##vso[...] found anywhere in a line, and an exception's message can come from a feed.
				var feed = new SdkPackageFeed(new Dictionary<string, string>(), url: FirstFeedUri, failListing: true, failureMessage: "boom ##vso[task.setvariable variable=Injected]yes");
				var parameters = new UpdaterParameters { SolutionRoot = "MySolution.sln", TargetVersions = { "dev" }, Feeds = { feed } };

				var (_, log) = await CaptureLog(() => parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.new.thing", "1.0.0")));

				Assert.IsFalse(log.Contains("##vso[task.setvariable"), log);
				StringAssert.Contains(log, "boom #vso[task.setvariable variable=Injected]yes");
				StringAssert.Contains(log, "##vso[task.logissue type=warning]Uno.Sdk property mappings unavailable:");
				Assert.IsFalse(string.Join("\n", parameters.GetSummary()).Contains("##vso["), "The summary file is committed by the task.");
			}
			finally
			{
				Environment.SetEnvironmentVariable("TF_BUILD", previous);
			}
		}

		[DataTestMethod]
		[DataRow("boom ##vso[task.setvariable variable=x]y", "boom #vso[task.setvariable variable=x]y")]
		[DataRow("###vso[task.complete]", "#vso[task.complete]")]
		[DataRow("##VSO[task.prependpath]c:", "#VSO[task.prependpath]c:")]
		[DataRow("##[group]x", "#[group]x")]
		[DataRow("## heading, C# and #1", "## heading, C# and #1")]
		[DataRow("", "")]
		public void NeutralizeLoggingCommands_BreaksOnlyCommandPrefixes(string text, string expected)
		{
			Assert.AreEqual(expected, UpdaterParametersExtension.NeutralizeLoggingCommands(text));
		}

		[TestMethod]
		public async Task GetLatestVersion_LoadsTheSdkMappingsFromTheFeeds_WhenNotSet()
		{
			var feed = new SdkPackageFeed(
				new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } },
				otherPackages: new Dictionary<string, string[]> { { "Uno.New.Thing", new[] { "1.1.0-dev.3" } } });
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { feed } };

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.new.thing", "1.0.0"));

			Assert.AreEqual(NuGetVersion.Parse("1.1.0-dev.3"), version?.Version);
			Assert.AreEqual(1, feed.Downloads, "The Uno.Sdk is downloaded once per run.");

			await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.new.thing", "1.0.0"));
			Assert.AreEqual(1, feed.Downloads, "The Uno.Sdk is downloaded once per run.");
		}

		[TestMethod]
		public async Task GivenTheFirstCallerIsCancelled_TheSdkMappingsStillServeTheRun()
		{
			// The load is shared by the whole run: the token of the reference that starts it must not end up in
			// the cached result.
			var feed = new SdkPackageFeed(
				new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } },
				otherPackages: new Dictionary<string, string[]> { { "Uno.New.Thing", new[] { "1.1.0-dev.3" } } },
				observeCancellation: true);
			var parameters = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { feed } };

			using var cancelled = new CancellationTokenSource();
			cancelled.Cancel();

			try
			{
				await parameters.GetLatestVersion(cancelled.Token, new PackageReference("uno.new.thing", "1.0.0"));
			}
			catch(OperationCanceledException)
			{
				// Either outcome is fine for the cancelled caller.
			}

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.new.thing", "1.0.0"));

			Assert.AreEqual(NuGetVersion.Parse("1.1.0-dev.3"), version?.Version);
			Assert.AreEqual(1, feed.SdkListings, "The Uno.Sdk is looked up once per run.");
		}

		[TestMethod]
		public void GetSummary_WhenNoReferenceNeededTheUnoSdk_HasNoMappingsLine()
		{
			var parameters = new UpdaterParameters { SolutionRoot = "MySolution.sln", TargetVersions = { "dev" } };

			Assert.IsFalse(parameters.GetSummary().Any(line => line.Contains("Uno.Sdk property mappings")));
		}

		[TestMethod]
		public async Task GetSummary_NamesTheUnoSdkTheMappingsCameFrom()
		{
			var feed = new SdkPackageFeed(
				new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } },
				otherPackages: new Dictionary<string, string[]> { { "Uno.New.Thing", new[] { "1.1.0-dev.3" } } });
			var parameters = new UpdaterParameters { SolutionRoot = "MySolution.sln", TargetVersions = { "dev" }, Feeds = { feed } };

			await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.new.thing", "1.0.0"));

			CollectionAssert.Contains(parameters.GetSummary().ToList(), "- Uno.Sdk property mappings: 2 from Uno.Sdk.Private 7.1.0-dev.200.");
		}

		[TestMethod]
		public async Task GetSummary_SaysWhyTheMappingsAreUnavailable()
		{
			// A run without the mappings looks clean otherwise: the Uno.Sdk properties are only skipped.
			var feed = new SdkPackageFeed(new Dictionary<string, string>());
			var parameters = new UpdaterParameters { SolutionRoot = "MySolution.sln", TargetVersions = { "dev" }, Feeds = { feed } };

			await CaptureLog(() => parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.new.thing", "1.0.0")));

			CollectionAssert.Contains(
				parameters.GetSummary().ToList(),
				"- Uno.Sdk property mappings unavailable: no Uno.Sdk.Private found on the configured feeds. Using the built-in list only.");
		}

		[TestMethod]
		public async Task LoadUnoSdkMappings_UnderAzurePipelines_RaisesThePipelineWarning()
		{
			var previous = Environment.GetEnvironmentVariable("TF_BUILD");

			try
			{
				Environment.SetEnvironmentVariable("TF_BUILD", "True");

				var unavailable = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { new SdkPackageFeed(new Dictionary<string, string>()) } };
				var (_, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(unavailable, CancellationToken.None));
				StringAssert.Contains(log, "##vso[task.logissue type=warning]Uno.Sdk property mappings unavailable: no Uno.Sdk.Private found on the configured feeds.");

				var available = new UpdaterParameters { TargetVersions = { "dev" }, Feeds = { new SdkPackageFeed(new Dictionary<string, string> { { "7.1.0-dev.200", SdkManifest } }) } };
				(_, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(available, CancellationToken.None));
				Assert.IsFalse(log.Contains("##vso"), "A run with the mappings raises nothing.");

				Environment.SetEnvironmentVariable("TF_BUILD", null);

				(_, log) = await CaptureLog(() => UpdaterParametersExtension.LoadUnoSdkMappings(unavailable, CancellationToken.None));
				Assert.IsFalse(log.Contains("##vso"), "Outside Azure Pipelines, only the Warning: line.");
			}
			finally
			{
				Environment.SetEnvironmentVariable("TF_BUILD", previous);
			}
		}

		/// <summary>
		/// A table read from an Uno.Sdk (source "Uno.Sdk.Private test") with one group, whose first package is the property's.
		/// </summary>
		internal static UnoSdkPropertyMappings CreateMappings(string group, string property, params string[] packages)
			=> UnoSdkPropertyMappings.Parse(
				JsonSerializer.Serialize(new[] { new { group, packages, versionProperty = property } }),
				"Uno.Sdk.Private test");

		private static async Task<(T Result, string Log)> CaptureLog<T>(Func<Task<T>> action)
		{
			var previous = PackageFeed.Logger;
			var writer = new StringWriter();
			PackageFeed.Logger = new UpdaterLogger(writer);

			try
			{
				return (await action(), writer.ToString());
			}
			finally
			{
				PackageFeed.Logger = previous;
			}
		}

		/// <summary>
		/// Serves Uno.Sdk.Private versions as real .nupkg files holding the given packages.json.
		/// </summary>
		private sealed class SdkPackageFeed : IPackageFeed
		{
			private readonly Dictionary<string, string> _manifests;
			private readonly Dictionary<string, string[]> _otherPackages;
			private readonly bool _failDownload;
			private readonly bool _missingDownload;
			private readonly bool _failListing;
			private readonly bool _withoutManifest;
			private readonly bool _observeCancellation;
			private readonly string _author;
			private readonly string _failureMessage;

			public SdkPackageFeed(
				Dictionary<string, string> manifestsByVersion,
				bool failDownload = false,
				Dictionary<string, string[]> otherPackages = null,
				Uri url = null,
				bool missingDownload = false,
				bool failListing = false,
				bool withoutManifest = false,
				bool observeCancellation = false,
				string author = null,
				string failureMessage = "Feed unavailable.")
			{
				_manifests = manifestsByVersion;
				_failDownload = failDownload;
				_otherPackages = otherPackages ?? new Dictionary<string, string[]>();
				Url = url ?? Constants.TestFeedUri;
				_missingDownload = missingDownload;
				_failListing = failListing;
				_withoutManifest = withoutManifest;
				_observeCancellation = observeCancellation;
				_author = author;
				_failureMessage = failureMessage;
			}

			/// <summary>Number of Uno.Sdk.Private lookups (the first step of a load).</summary>
			public int SdkListings { get; private set; }

			public int Downloads { get; private set; }

			public Uri Url { get; }

			// With an author, the feed filters by author like nuget.org does.
			public bool IsPrivate => _author == null;

			public Task<FeedVersion[]> GetPackageVersions(CancellationToken ct, PackageReference reference, string author = null)
			{
				var isSdk = reference.Identity.Id == UnoSdkPropertyMappings.SdkPackageId;
				if(isSdk)
				{
					SdkListings++;

					if(_observeCancellation)
					{
						ct.ThrowIfCancellationRequested();
					}

					if(_failListing)
					{
						throw new InvalidOperationException(_failureMessage);
					}
				}

				if(!IsPrivate && author != null && author != _author)
				{
					return Task.FromResult(Array.Empty<FeedVersion>());
				}

				var versions = isSdk
					? _manifests.Keys.ToArray()
					: _otherPackages.GetValueOrDefault(reference.Identity.Id) ?? Array.Empty<string>();

				return Task.FromResult(versions.Select(v => new FeedVersion(v, Url)).ToArray());
			}

			public Task<LocalPackage> DownloadPackage(CancellationToken ct, PackageIdentity packageIdentity, string location)
			{
				Downloads++;

				if(_observeCancellation)
				{
					ct.ThrowIfCancellationRequested();
				}

				if(_failDownload)
				{
					throw new InvalidOperationException(_failureMessage);
				}

				if(_missingDownload || !_manifests.TryGetValue(packageIdentity.Version.ToNormalizedString(), out var manifest))
				{
					return Task.FromResult<LocalPackage>(null);
				}

				var path = Path.Join(location, $"{packageIdentity}.nupkg");
				using(var archive = ZipFile.Open(path, ZipArchiveMode.Create))
				{
					var entry = archive.CreateEntry(_withoutManifest ? "Uno.Sdk.Private.nuspec" : UnoSdkPropertyMappings.ManifestEntryPath);
					using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
					writer.Write(manifest);
				}

				return Task.FromResult(new LocalPackage(packageIdentity, path));
			}

			public Task<Dictionary<NuGetFramework, PackageDependency[]>> GetDependencies(CancellationToken ct, PackageIdentity packageIdentity)
				=> Task.FromResult(new Dictionary<NuGetFramework, PackageDependency[]>());

			public Task<bool> PushPackage(CancellationToken ct, LocalPackage package) => throw new NotSupportedException();
		}
	}
}
