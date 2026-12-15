using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NuGet.Versioning;
using NvGet.Entities;
using NvGet.Helpers;
using NvGet.Tools.Tests.Entities;
using NvGet.Tools.Updater.Entities;
using NvGet.Tools.Updater.Extensions;
using NvGet.Tools.Updater.Log;

namespace NvGet.Tests.Tools.Updater
{
	/// <summary>
	/// Covers <see cref="PropertyReaderMappings"/>, the last property mapping source: the package the repository's
	/// own reference reads a version property for.
	/// </summary>
	/// <remarks>
	/// The case it was added for is the Uno.Themes repository: <c>_Uno_XamlMerge_Task_Version</c> derives to
	/// <c>_.uno_.xaml.merge_.task_</c>, which is no package, and neither the Uno.Sdk table nor the built-in list maps
	/// it, so the property was skipped on every run.
	/// </remarks>
	[TestClass]
	public class PropertyReaderMappingsTests
	{
		private const string XamlMergeProperty = "_Uno_XamlMerge_Task_Version";
		private const string XamlMergePackage = "Uno.XamlMerge.Task";

		[TestMethod]
		public void GivenAPropertyDerivedId_TheReaderOfThatPropertyIsFound()
		{
			var mappings = PropertyReaderMappings.Create(new[] { (XamlMergeProperty, XamlMergePackage) });
			var derivedId = VersionPropertyNames.ToPackageId(XamlMergeProperty);

			Assert.AreEqual("_.uno_.xaml.merge_.task_", derivedId);
			Assert.IsTrue(mappings.TryGetReaders(derivedId, out var propertyName, out var packageIds));
			Assert.AreEqual(XamlMergeProperty, propertyName);
			CollectionAssert.AreEqual(new[] { XamlMergePackage }, packageIds.ToArray());
		}

		[TestMethod]
		public void GivenTheSamePropertyInSeveralCasings_ItIsOneProperty()
		{
			// MSBuild property names and package IDs are case-insensitive.
			var mappings = PropertyReaderMappings.Create(new[]
			{
				("UnoThemesVersion", "Uno.Themes.WinUI"),
				("unothemesversion", "uno.themes.winui"),
			});

			Assert.AreEqual(1, mappings.Count);
			Assert.IsTrue(mappings.TryGetReaders("uno.themes", out _, out var packageIds));
			Assert.AreEqual(1, packageIds.Count);
		}

		[TestMethod]
		public void GivenSeveralReaders_TheyAreAllKeptInTheSameOrder()
		{
			var forward = PropertyReaderMappings.Create(new[] { ("UnoVersion", "Uno.WinUI.Lottie"), ("UnoVersion", "Uno.WinUI") });
			var backward = PropertyReaderMappings.Create(new[] { ("UnoVersion", "Uno.WinUI"), ("UnoVersion", "Uno.WinUI.Lottie") });

			Assert.IsTrue(forward.TryGetReaders("uno", out _, out var forwardIds));
			Assert.IsTrue(backward.TryGetReaders("uno", out _, out var backwardIds));
			CollectionAssert.AreEqual(new[] { "Uno.WinUI", "Uno.WinUI.Lottie" }, forwardIds.ToArray());
			CollectionAssert.AreEqual(forwardIds.ToArray(), backwardIds.ToArray());
		}

		[TestMethod]
		public void GivenAPropertyThatIsNoVersionProperty_ItIsNotKept()
		{
			// Only *Version properties become references, so only they can need a mapping.
			var mappings = PropertyReaderMappings.Create(new[] { ("UnoPackageId", "Uno.Something"), (null, "Uno.Other"), ("UnoOtherVersion", null) });

			Assert.AreEqual(0, mappings.Count);
			Assert.IsFalse(mappings.TryGetReaders("uno.package.id", out var propertyName, out var packageIds));
			Assert.IsNull(propertyName);
			Assert.AreEqual(0, packageIds.Count);
		}

		[TestMethod]
		public async Task GivenAPropertyOnlyItsReaderNames_ItResolvesThroughThatPackage()
		{
			var parameters = CreateParameters(
				new Dictionary<string, string[]> { { XamlMergePackage, new[] { "1.32.0-dev.61", "1.33.1", "1.34.0-dev.3" } } },
				(XamlMergeProperty, XamlMergePackage));

			var (version, log) = await CaptureLog(() => parameters.GetLatestVersion(CancellationToken.None, new PackageReference("_.uno_.xaml.merge_.task_", "1.32.0-dev.61")));

			Assert.AreEqual(NuGetVersion.Parse("1.34.0-dev.3"), version?.Version);
			StringAssert.Contains(log, "_.uno_.xaml.merge_.task_ -> Uno.XamlMerge.Task");
			StringAssert.Contains(log, "Source: the repository's references.");
		}

		[TestMethod]
		public async Task GivenABuiltInMapping_ItWinsOverTheReader()
		{
			// A property the built-in list maps keeps its package, whatever the repository reads it for.
			var parameters = CreateParameters(
				new Dictionary<string, string[]>
				{
					{ "uno.material", new[] { "5.8.0-dev.2" } },
					{ "Uno.Material.WinUI", new[] { "7.0.0-dev.33" } },
					{ "Uno.Material.Other", new[] { "9.0.0-dev.1" } },
				},
				("UnoMaterialVersion", "Uno.Material.Other"));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.material", "7.0.0-dev.28"));

			Assert.AreEqual(NuGetVersion.Parse("7.0.0-dev.33"), version?.Version);
		}

		[TestMethod]
		public async Task GivenAnUnoSdkMapping_ItWinsOverTheReader()
		{
			var parameters = CreateParameters(
				new Dictionary<string, string[]>
				{
					{ "Uno.WinUI.Markup", new[] { "7.1.0-dev.5" } },
					{ "Uno.CSharp.Other", new[] { "9.0.0-dev.1" } },
				},
				("UnoCSharpMarkupVersion", "Uno.CSharp.Other"));
			parameters.UnoSdkMappings = UnoSdkPropertyMappingsTests.CreateMappings("CSharpMarkup", "UnoCSharpMarkupVersion", "Uno.WinUI.Markup");

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("uno.csharp.markup", "7.0.0-dev.33"));

			Assert.AreEqual(NuGetVersion.Parse("7.1.0-dev.5"), version?.Version);
		}

		[TestMethod]
		public async Task GivenANameDerivedPackageThatResolves_TheReaderIsNotUsed()
		{
			// The mappings only run when the name-derived lookup finds nothing or something older: a property
			// that resolves today keeps resolving the same way.
			var parameters = CreateParameters(
				new Dictionary<string, string[]>
				{
					{ "my.lib", new[] { "1.0.0", "2.0.0" } },
					{ "MyLib.Core", new[] { "3.0.0" } },
				},
				("MyLibVersion", "MyLib.Core"));
			parameters.TargetVersions.Clear();
			parameters.TargetVersions.Add("stable");

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("my.lib", "1.0.0"));

			Assert.AreEqual(NuGetVersion.Parse("2.0.0"), version?.Version);
		}

		[TestMethod]
		public async Task GivenSeveralReaders_NoMappingIsMade()
		{
			// Two packages read the property: neither says alone which version it holds, so it stays skipped.
			var parameters = CreateParameters(
				new Dictionary<string, string[]>
				{
					{ "MyLib.Core", new[] { "1.1.0-dev.1" } },
					{ "MyLib.Extras", new[] { "1.2.0-dev.1" } },
				},
				("MyLibVersion", "MyLib.Extras"),
				("MyLibVersion", "MyLib.Core"));

			var (version, log) = await CaptureLog(() => parameters.GetLatestVersion(CancellationToken.None, new PackageReference("my.lib", "1.0.0-dev.1")));

			Assert.IsNull(version);
			StringAssert.Contains(log, "MyLibVersion is the version of several references (MyLib.Core, MyLib.Extras)");
		}

		[TestMethod]
		public async Task GivenAPinOnTheReadPackage_ThePinApplies()
		{
			var parameters = CreateParameters(
				new Dictionary<string, string[]> { { XamlMergePackage, new[] { "1.33.1", "1.34.0-dev.3" } } },
				(XamlMergeProperty, XamlMergePackage));
			var pinned = NuGetVersion.Parse("1.33.1");
			parameters.VersionOverrides[XamlMergePackage] = (true, UpgradePolicy.Major, new VersionRange(pinned, true, pinned, true));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("_.uno_.xaml.merge_.task_", "1.32.0-dev.61"));

			Assert.AreEqual(pinned, version?.Version);
		}

		[TestMethod]
		public async Task GivenAPackageReference_TheReaderIsNotUsed()
		{
			// A package reference keeps the casing it is declared with; only a property's ID, all lowercase, maps.
			var parameters = CreateParameters(
				new Dictionary<string, string[]> { { "Uno.ShowMeTheXAML.Other", new[] { "9.0.0-dev.1" } } },
				("UnoShowMeTheXAMLVersion", "Uno.ShowMeTheXAML.Other"));

			var version = await parameters.GetLatestVersion(CancellationToken.None, new PackageReference("Uno.ShowMeTheXAML", "3.0.0-dev.8"));

			Assert.IsNull(version);
		}

		private static UpdaterParameters CreateParameters(Dictionary<string, string[]> packages, params (string PropertyName, string PackageId)[] readers)
			=> new UpdaterParameters
			{
				TargetVersions = { "dev" },
				Feeds = { new TestPackageFeed(Constants.TestFeedUri, new Dictionary<string, string[]>(packages, StringComparer.OrdinalIgnoreCase)) },
				UnoSdkMappings = UnoSdkPropertyMappings.Empty,
				PropertyReaders = PropertyReaderMappings.Create(readers),
			};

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
	}
}
