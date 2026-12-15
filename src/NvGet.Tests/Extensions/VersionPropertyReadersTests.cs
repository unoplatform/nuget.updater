using System.Linq;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NvGet.Extensions;

namespace NvGet.Tests.Extensions
{
	/// <summary>
	/// Covers <see cref="XmlDocumentExtensions.GetVersionPropertyReaders(XmlDocument)"/>: which package references say
	/// which version property they read.
	/// </summary>
	[TestClass]
	public class VersionPropertyReadersTests
	{
		[TestMethod]
		public void GivenReferencesReadingAWholeProperty_EachReaderIsFound()
		{
			var readers = GetReaders("""
				<Project>
					<ItemGroup>
						<PackageVersion Include="Uno.XamlMerge.Task" Version="$(_Uno_XamlMerge_Task_Version)" />
						<PackageReference Include=" Uno.Themes.WinUI " Version=" $(UnoThemesVersion) " />
						<PackageReference Update="Uno.Toolkit.WinUI" Version="$(UnoToolkitVersion)" />
						<DotNetCliToolReference Include="Some.Tool" Version="$(SomeToolVersion)" />
						<PackageReference Include="Uno.Material.WinUI">
							<Version>$(UnoMaterialVersion)</Version>
						</PackageReference>
					</ItemGroup>
				</Project>
				""");

			CollectionAssert.AreEquivalent(
				new[]
				{
					"_Uno_XamlMerge_Task_Version=Uno.XamlMerge.Task",
					"UnoThemesVersion=Uno.Themes.WinUI",
					"UnoToolkitVersion=Uno.Toolkit.WinUI",
					"SomeToolVersion=Some.Tool",
					"UnoMaterialVersion=Uno.Material.WinUI",
				},
				readers);
		}

		[TestMethod]
		public void GivenALegacyProjectWithTheMSBuildNamespace_TheReaderIsFound()
		{
			var readers = GetReaders("""
				<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
					<ItemGroup>
						<PackageReference Include="Uno.ShowMeTheXAML">
							<Version>$(ShowMeTheXamlVersion)</Version>
						</PackageReference>
					</ItemGroup>
				</Project>
				""");

			CollectionAssert.AreEqual(new[] { "ShowMeTheXamlVersion=Uno.ShowMeTheXAML" }, readers);
		}

		[TestMethod]
		public void GivenVersionsThatAreNotOneWholeProperty_NoReaderIsFound()
		{
			// None of these says which version the property holds, or which single package reads it.
			var readers = GetReaders("""
				<Project>
					<ItemGroup>
						<PackageReference Include="Uno.Literal" Version="1.2.3" />
						<PackageReference Include="Uno.Range" Version="[$(UnoRangeVersion)]" />
						<PackageReference Include="Uno.Suffixed" Version="$(UnoSuffixedVersion)-dev" />
						<PackageReference Include="Uno.Composed" Version="$(Major).$(Minor)" />
						<PackageReference Include="Uno.Empty" Version="" />
						<PackageReference Include="Uno.NoVersion" />
						<PackageReference Remove="Uno.Removed" Version="$(UnoRemovedVersion)" />
						<PackageReference Include="Uno.First;Uno.Second" Version="$(UnoListVersion)" />
						<PackageReference Include="@(SomeItems)" Version="$(UnoItemsVersion)" />
						<PackageReference Include="$(SomePackageId)" Version="$(UnoIdVersion)" />
						<Reference Include="Uno.Assembly" Version="$(UnoAssemblyVersion)" />
					</ItemGroup>
				</Project>
				""");

			Assert.AreEqual(0, readers.Length, string.Join(", ", readers));
		}

		private static string[] GetReaders(string xml)
		{
			var document = new XmlDocument();
			document.LoadXml(xml);

			return document
				.GetVersionPropertyReaders()
				.Select(r => $"{r.PropertyName}={r.PackageId}")
				.ToArray();
		}
	}
}
