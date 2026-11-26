using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GitGui.UnitTests.Architecture;

public sealed class ArchitectureTests
{
    [Fact]
    public void Production_projects_have_only_allowed_dependencies()
    {
        var root = ArchitecturePolicy.FindRepositoryRoot();
        var projects = Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories);
        Assert.Equal(ArchitecturePolicy.AllowedReferences.Keys.Order(), projects.Select(Path.GetFileNameWithoutExtension).Order());
        var errors = new List<string>();
        foreach (var path in projects)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var xml = XDocument.Load(path);
            foreach (var reference in xml.Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")?.Value ?? "";
                var resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, include.Replace('\\', Path.DirectorySeparatorChar)));
                var target = Path.GetFileNameWithoutExtension(resolved);
                if (!projects.Contains(resolved, StringComparer.OrdinalIgnoreCase)
                    || !ArchitecturePolicy.AllowedReferences[name].Contains(target))
                    errors.Add($"{name}: forbidden project reference {include}.");
            }
            if (xml.Descendants("Reference").Any()) errors.Add($"{name}: raw assembly references are forbidden; use reviewed project/package dependencies.");
            foreach (var package in xml.Descendants("PackageReference"))
            {
                var id = package.Attribute("Include")?.Value ?? "";
                if (!ArchitecturePolicy.PackageAllowed(name, id))
                    errors.Add($"{name}: forbidden package {id}.");
            }
            if (xml.Descendants().Any(element => element.Name.LocalName is "Compile" or "Import"))
                errors.Add($"{name}: custom source/imports require an architecture policy review.");
        }
        // Imported build configuration must not quietly inject dependencies or alternate source.
        foreach (var path in Directory.GetFiles(root, "Directory.Build.*", SearchOption.AllDirectories)
                     .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")))
        {
            var xml = XDocument.Load(path);
            if (xml.Descendants().Any(element => element.Name.LocalName is "ProjectReference" or "Reference" or "PackageReference" or "Compile" or "Import"))
                errors.Add($"{path}: dependency/source injection belongs in reviewed project files.");
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void Production_types_stay_within_growth_budgets_including_partial_types()
    {
        var trees = ArchitecturePolicy.ReadSources(ArchitecturePolicy.FindRepositoryRoot());
        Assert.NotEmpty(trees);
        Assert.DoesNotContain(trees.SelectMany(tree => tree.GetDiagnostics()), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var errors = ArchitecturePolicy.SizeViolations(trees.SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void View_models_and_views_stay_within_presentation_budgets()
    {
        var trees = ArchitecturePolicy.ReadSources(ArchitecturePolicy.FindRepositoryRoot());
        var errors = ArchitecturePolicy.PresentationViolations(trees.SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void Source_dependencies_respect_layers_and_composition_boundary()
    {
        var root = ArchitecturePolicy.FindRepositoryRoot();
        var trees = ArchitecturePolicy.ReadSources(root);
        var errors = DependencyInspection.Violations(trees.Select(tree => (
            Path.GetRelativePath(Path.Combine(root, "src"), tree.FilePath).Replace(Path.DirectorySeparatorChar, '/'), tree)));
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }
}
