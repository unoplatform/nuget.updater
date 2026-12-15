using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NvGet.Contracts;
using NvGet.Tests.Tools.Updater;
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
			// UnoLoggingVersion is also scanned by name (uno.logging), which the property mappings resolve
			// through Uno.Extensions.Logging.OSLog. The --updateProperties= pair names another package: it must
			// be the only one writing the property.
			var propsPath = CreatePropsWorkspace("UnoLoggingVersion", "1.6.0");

			var feed = new TestPackageFeed(new Uri("http://localhost"), new Dictionary<string, string[]>
			{
				{ "Uno.Extensions.Logging.WebAssembly.Console", new[] { "1.7.0" } },
				{ "Uno.Extensions.Logging.OSLog", new[] { "1.7.0", "1.9.0-dev.2" } },
			});
			var parameters = new UpdaterParameters
			{
				SolutionRoot = Path.GetDirectoryName(propsPath),
				UpdateTarget = FileType.All,
				TargetVersions = { "dev", "stable" },
				Feeds = { feed },
				UpdateProperties = { ("UnoLoggingVersion", "Uno.Extensions.Logging.WebAssembly.Console") },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};

			var logger = new UpdaterLogger(Console.Out);
			await new NuGetUpdater(parameters, logger).UpdatePackages(CancellationToken.None);

			StringAssert.Contains(File.ReadAllText(propsPath), "<UnoLoggingVersion>1.7.0</UnoLoggingVersion>");
			Assert.IsFalse(logger.GetUpdates().Any(u => u.PackageId == "uno.logging"), "The name-derived reference must not be updated as well.");
		}

		[TestMethod]
		public async Task Given_UnoSdkProperty_ItIsWrittenThroughTheUnoSdkTable()
		{
			// The #45 case end to end: uno.csharp.markup is no package, the Uno.Sdk maps the property to
			// Uno.WinUI.Markup, and the summary file says which Uno.Sdk the mapping came from.
			var propsPath = CreatePropsWorkspace("UnoCSharpMarkupVersion", "7.0.0-dev.33");

			var feed = new TestPackageFeed(new Uri("http://localhost"), new Dictionary<string, string[]>
			{
				{ "Uno.WinUI.Markup", new[] { "7.0.0-dev.33", "7.1.0-dev.5" } },
			});
			var parameters = new UpdaterParameters
			{
				SolutionRoot = Path.GetDirectoryName(propsPath),
				UpdateTarget = FileType.All,
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappingsTests.CreateMappings("CSharpMarkup", "UnoCSharpMarkupVersion", "Uno.WinUI.Markup", "Uno.Extensions.Markup.Generators"),
			};

			var summary = new StringWriter();
			await new NuGetUpdater(parameters, new UpdaterLogger(Console.Out, summary)).UpdatePackages(CancellationToken.None);

			StringAssert.Contains(File.ReadAllText(propsPath), "<UnoCSharpMarkupVersion>7.1.0-dev.5</UnoCSharpMarkupVersion>");
			StringAssert.Contains(summary.ToString(), "- Uno.Sdk property mappings: 1 from Uno.Sdk.Private test.");
		}

		[TestMethod]
		public async Task Given_PropertyReadByOnePackageInAnotherFile_ItIsWrittenThroughThatPackage()
		{
			// The Uno.Themes case: Directory.Build.props sets the property, Directory.Packages.props reads it for
			// Uno.XamlMerge.Task. The name-derived ID (_.uno_.xaml.merge_.task_) is no package, so the property was
			// skipped; the reference that reads it says which package to look up.
			var propsPath = CreatePropsWorkspace("_Uno_XamlMerge_Task_Version", "1.32.0-dev.61");
			var packagesPath = CreatePackagesProps(propsPath, "Uno.XamlMerge.Task", "_Uno_XamlMerge_Task_Version");

			var feed = new TestPackageFeed(new Uri("http://localhost"), new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
			{
				{ "Uno.XamlMerge.Task", new[] { "1.32.0-dev.61", "1.34.0-dev.3" } },
			});
			var parameters = new UpdaterParameters
			{
				SolutionRoot = Path.GetDirectoryName(propsPath),
				UpdateTarget = FileType.All,
				TargetVersions = { "dev" },
				Feeds = { feed },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};

			var logger = new UpdaterLogger(Console.Out);
			await new NuGetUpdater(parameters, logger).UpdatePackages(CancellationToken.None);

			StringAssert.Contains(File.ReadAllText(propsPath), "<_Uno_XamlMerge_Task_Version>1.34.0-dev.3</_Uno_XamlMerge_Task_Version>");
			StringAssert.Contains(File.ReadAllText(packagesPath), "Version=\"$(_Uno_XamlMerge_Task_Version)\"", "The reference keeps reading the property.");
			CollectionAssert.AreEqual(
				new[] { "_.uno_.xaml.merge_.task_" },
				logger.GetUpdates().Where(u => !u.IsIgnored).Select(u => u.PackageId).Distinct().ToArray(),
				"Only the property is updated, not the reference that reads it.");
		}

		[TestMethod]
		public async Task Given_PropertyListedInUpdateProperties_TheReaderDoesNotWriteItAgain()
		{
			// The --updateProperties= pair names the package the property follows; the reference that reads it must
			// not add a second write.
			var propsPath = CreatePropsWorkspace("_Uno_XamlMerge_Task_Version", "1.32.0-dev.61");
			CreatePackagesProps(propsPath, "Uno.XamlMerge.Task", "_Uno_XamlMerge_Task_Version");

			var feed = new TestPackageFeed(new Uri("http://localhost"), new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
			{
				{ "Uno.XamlMerge.Task", new[] { "1.34.0-dev.3" } },
				{ "Uno.XamlMerge.Listed", new[] { "1.33.0-dev.2" } },
			});
			var parameters = new UpdaterParameters
			{
				SolutionRoot = Path.GetDirectoryName(propsPath),
				UpdateTarget = FileType.All,
				TargetVersions = { "dev" },
				Feeds = { feed },
				UpdateProperties = { ("_Uno_XamlMerge_Task_Version", "Uno.XamlMerge.Listed") },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
			};

			var logger = new UpdaterLogger(Console.Out);
			await new NuGetUpdater(parameters, logger).UpdatePackages(CancellationToken.None);

			StringAssert.Contains(File.ReadAllText(propsPath), "<_Uno_XamlMerge_Task_Version>1.33.0-dev.2</_Uno_XamlMerge_Task_Version>");
			Assert.IsFalse(logger.GetUpdates().Any(u => u.PackageId == "_.uno_.xaml.merge_.task_"), "The name-derived reference must not be updated as well.");
		}

		/// <summary>
		/// Adds a Directory.Packages.props next to <paramref name="propsPath"/> whose <paramref name="packageId"/>
		/// reads its version from <paramref name="property"/>, and returns that file's path.
		/// </summary>
		private static string CreatePackagesProps(string propsPath, string packageId, string property)
		{
			var packagesPath = Path.Join(Path.GetDirectoryName(propsPath), "Directory.Packages.props");
			File.WriteAllText(packagesPath, $"""
				<Project>
					<ItemGroup>
						<PackageVersion Include="{packageId}" Version="$({property})" />
					</ItemGroup>
				</Project>
				""");
			return packagesPath;
		}

		/// <summary>
		/// Creates a workspace whose Directory.Build.props sets <paramref name="property"/>, and returns that file's path.
		/// </summary>
		private static string CreatePropsWorkspace(string property, string version)
		{
			var root = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
			Directory.CreateDirectory(root);
			var propsPath = Path.Join(root, "Directory.Build.props");
			File.WriteAllText(propsPath, $"""
				<Project>
					<PropertyGroup>
						<{property}>{version}</{property}>
					</PropertyGroup>
				</Project>
				""");
			return propsPath;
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
