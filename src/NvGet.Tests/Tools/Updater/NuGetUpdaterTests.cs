using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NvGet.Contracts;
using NvGet.Tools.Tests.Entities;
using NvGet.Tools.Updater;
using NvGet.Tools.Updater.Entities;
using NvGet.Tools.Updater.Log;
using Uno.Extensions;

namespace NvGet.Tests.Tools
{
	[TestClass]
	public class NuGetUpdaterTests
	{
		private static readonly Dictionary<string, string[]> TestPackages = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
		{
			{"Uno.UI", new[] { "1.0", "1.1-dev.1" } },
			{"Uno.Core", new[] { "1.0", "1.0-beta.1" } },
			{"unoplatform.NuGet.Updater", new[] { "1.0-beta.1" } },
		};

		private static readonly TestPackageFeed TestFeed = new TestPackageFeed(new Uri("http://localhost"), TestPackages);

		[TestMethod]
		public async Task GivenUnspecifiedTarget_NoUpdateIsMade()
		{
			var parameters = new UpdaterParameters
			{
				SolutionRoot = "MySolution.sln",
				UpdateTarget = FileType.Unspecified,
				TargetVersions = { "stable" },
				Feeds = { TestFeed },
			};

			var logger = new UpdaterLogger(Console.Out);

			var updater = new NuGetUpdater(parameters, logger);

			await updater.UpdatePackages(CancellationToken.None);

			Assert.IsTrue(logger.GetUpdates().None());
		}

		[TestMethod]
		[DataRow("stable", "uno.ui", "1.0")]
		[DataRow("dev", "uno.ui", "1.1-dev.1")]
		public async Task Given_VersionPropertyUpdate(string targetVersion, string package, string version)
		{
			var testTempPath = CreateTempWorkspace(".\\Scenarios\\Given_VersionPropertyUpdate");

			var parameters = new UpdaterParameters
			{
				SolutionRoot = testTempPath,
				UpdateTarget = FileType.All,
				TargetVersions = { targetVersion },
				Feeds = { TestFeed },
			};

			var logger = new UpdaterLogger(Console.Out);

			var updater = new NuGetUpdater(parameters, logger);

			await updater.UpdatePackages(CancellationToken.None);

			var updates = logger.GetUpdates();
			Assert.AreEqual(1, updates.Count());
			Assert.AreEqual(package, updates.First().PackageId.ToLowerInvariant());
			Assert.AreEqual(version, updates.First().UpdatedVersion.OriginalVersion);
		}

		[TestMethod]
		public async Task Given_InvalidGlobalJson()
		{
			var testTempPath = CreateTempWorkspace(".\\Scenarios\\Given_InvalidGlobalJson");

			var parameters = new UpdaterParameters
			{
				SolutionRoot = testTempPath,
				UpdateTarget = FileType.All,
				TargetVersions = { "stable" },
				Feeds = { TestFeed },
				ExcludedPaths = { "ignore_me" },
			};

			var logger = new UpdaterLogger(Console.Out);

			var updater = new NuGetUpdater(parameters, logger);

			await updater.UpdatePackages(CancellationToken.None);

			var updates = logger.GetUpdates();
			Assert.AreEqual(0, updates.Count());
		}

		[TestMethod]
		public async Task Given_PropertyListedInUpdateProperties_OnlyTheListedPackageUpdatesIt()
		{
			// UnoLoggingVersion is also scanned by name (uno.logging), which the Uno.Sdk table resolves through
			// Uno.Extensions.Logging.OSLog. The --updateProperties= pair names another package: it must be the
			// only one writing the property.
			var testTempPath = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
			Directory.CreateDirectory(testTempPath);
			var propsPath = Path.Join(testTempPath, "Directory.Build.props");
			File.WriteAllText(propsPath, "<Project>\r\n\t<PropertyGroup>\r\n\t\t<UnoLoggingVersion>1.6.0</UnoLoggingVersion>\r\n\t</PropertyGroup>\r\n</Project>\r\n");

			var feed = new TestPackageFeed(new Uri("http://localhost"), new Dictionary<string, string[]>
			{
				{ "Uno.Extensions.Logging.WebAssembly.Console", new[] { "1.7.0" } },
				{ "Uno.Extensions.Logging.OSLog", new[] { "1.7.0", "1.9.0-dev.2" } },
			});
			var parameters = new UpdaterParameters
			{
				SolutionRoot = testTempPath,
				UpdateTarget = FileType.All,
				TargetVersions = { "dev", "stable" },
				Feeds = { feed },
				UpdateProperties = { ("UnoLoggingVersion", "Uno.Extensions.Logging.WebAssembly.Console") },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(
					"""[ { "group": "OSLogging", "packages": [ "Uno.Extensions.Logging.OSLog", "Uno.Extensions.Logging.WebAssembly.Console" ], "versionProperty": "UnoLoggingVersion" } ]""",
					"Uno.Sdk.Private test"),
			};

			var logger = new UpdaterLogger(Console.Out);
			await new NuGetUpdater(parameters, logger).UpdatePackages(CancellationToken.None);

			StringAssert.Contains(File.ReadAllText(propsPath), "<UnoLoggingVersion>1.7.0</UnoLoggingVersion>");
			Assert.IsFalse(logger.GetUpdates().Any(u => u.PackageId == "uno.logging"), "The name-derived reference must not be updated as well.");
		}

		[TestMethod]
		public async Task Given_PropertyOnlyListedInUpdateProperties_ItIsUpdatedThroughTheListedPackage()
		{
			// UnoMaterialVersion is not an Uno.Sdk property, and its name-derived ID (uno.material) is a stale
			// UWP-era package. Since 2.0 the --updateProperties= pair is what maps it (1.3.x had it built in).
			var testTempPath = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
			Directory.CreateDirectory(testTempPath);
			var propsPath = Path.Join(testTempPath, "Directory.Build.props");
			File.WriteAllText(propsPath, "<Project>\r\n\t<PropertyGroup>\r\n\t\t<UnoMaterialVersion>7.0.0-dev.28</UnoMaterialVersion>\r\n\t</PropertyGroup>\r\n</Project>\r\n");

			var feed = new TestPackageFeed(new Uri("http://localhost"), new Dictionary<string, string[]>
			{
				{ "uno.material", new[] { "5.8.0-dev.2" } },
				{ "Uno.Material.WinUI", new[] { "7.0.0-dev.28", "7.0.0-dev.33" } },
			});
			var parameters = new UpdaterParameters
			{
				SolutionRoot = testTempPath,
				UpdateTarget = FileType.All,
				TargetVersions = { "dev" },
				Feeds = { feed },
				UpdateProperties = { ("UnoMaterialVersion", "Uno.Material.WinUI") },
				// The pair is enough: the Uno.Sdk table, which doesn't map UnoMaterialVersion, is not needed.
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};

			var logger = new UpdaterLogger(Console.Out);
			await new NuGetUpdater(parameters, logger).UpdatePackages(CancellationToken.None);

			StringAssert.Contains(File.ReadAllText(propsPath), "<UnoMaterialVersion>7.0.0-dev.33</UnoMaterialVersion>");
			Assert.IsTrue(logger.GetUpdates().Any(u => u.PackageId == "Uno.Material.WinUI"));
		}

		[TestMethod]
		public async Task Given_UnoSdkProperty_ItIsWrittenThroughTheUnoSdkTable()
		{
			// The #45 case end to end: uno.csharp.markup is no package, the Uno.Sdk maps the property to
			// Uno.WinUI.Markup, and the summary file says which Uno.Sdk the mapping came from.
			var testTempPath = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
			Directory.CreateDirectory(testTempPath);
			var propsPath = Path.Join(testTempPath, "Directory.Build.props");
			File.WriteAllText(propsPath, "<Project>\r\n\t<PropertyGroup>\r\n\t\t<UnoCSharpMarkupVersion>7.0.0-dev.33</UnoCSharpMarkupVersion>\r\n\t</PropertyGroup>\r\n</Project>\r\n");

			var feed = new TestPackageFeed(new Uri("http://localhost"), new Dictionary<string, string[]>
			{
				{ "Uno.WinUI.Markup", new[] { "7.0.0-dev.33", "7.1.0-dev.5" } },
			});
			var parameters = new UpdaterParameters
			{
				SolutionRoot = testTempPath,
				UpdateTarget = FileType.All,
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Parse(
					"""[ { "group": "CSharpMarkup", "packages": [ "Uno.WinUI.Markup", "Uno.Extensions.Markup.Generators" ], "versionProperty": "UnoCSharpMarkupVersion" } ]""",
					"Uno.Sdk.Private 7.2.0-dev.140"),
			};

			var summary = new StringWriter();
			await new NuGetUpdater(parameters, new UpdaterLogger(Console.Out, summary)).UpdatePackages(CancellationToken.None);

			StringAssert.Contains(File.ReadAllText(propsPath), "<UnoCSharpMarkupVersion>7.1.0-dev.5</UnoCSharpMarkupVersion>");
			StringAssert.Contains(summary.ToString(), "- Uno.Sdk property mappings: 1 from Uno.Sdk.Private 7.2.0-dev.140.");
		}

		private static string CreateTempWorkspace(string sourceFolder)
		{
			var tempFolder = Path.GetTempPath();
			var testTempPath = Path.Combine(tempFolder, Guid.NewGuid().ToString());
			Directory.CreateDirectory(testTempPath);

			foreach(var file in Directory.GetFiles(sourceFolder, "*", SearchOption.AllDirectories))
			{
				var relativePath = Path.GetRelativePath(sourceFolder, file);
				var targetPath = Path.Combine(testTempPath, relativePath);
				Directory.CreateDirectory(Path.GetDirectoryName(targetPath));

				File.Copy(file, targetPath);
			}

			return testTempPath;
		}
	}
}
