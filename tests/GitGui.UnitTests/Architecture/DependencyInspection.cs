using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GitGui.UnitTests.Architecture;

internal static class DependencyInspection
{
    internal static IReadOnlyCollection<string> Violations(IEnumerable<(string Path, SyntaxTree Tree)> sources)
    {
        var files = sources.ToArray();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        // Source symbols resolve cross-layer dependencies without requiring the Avalonia build output.
        // This inspection is not a replacement for compiling each real project.
        var compilation = CSharpCompilation.Create("ArchitectureInspection", files.Select(file => file.Tree), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = new HashSet<string>();
        foreach (var (path, tree) in files)
        {
            var project = path.Split('/')[0];
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<NameSyntax>())
            {
                if (node.Parent is NameSyntax || node.Ancestors().Any(parent =>
                        parent is BaseNamespaceDeclarationSyntax declaration && declaration.Name.Span.Contains(node.Span))) continue;
                var symbol = model.GetSymbolInfo(node).Symbol;
                if (symbol is IAliasSymbol alias) symbol = alias.Target;
                var ns = symbol is INamespaceSymbol space ? space.ToDisplayString() : symbol?.ContainingNamespace?.ToDisplayString();
                if (ns is not null && ArchitecturePolicy.ForbiddenNamespace(project, path, ns))
                    errors.Add($"{path}: forbidden dependency on {ns} at line {node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}.");
            }
            if (ArchitecturePolicy.IsPresentation(path))
            {
                foreach (var creation in tree.GetRoot().DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
                    if (model.GetTypeInfo(creation).Type is INamedTypeSymbol type && ArchitecturePolicy.IsForbiddenConstruction(type))
                        errors.Add($"{path}: presentation must not construct {type.ToDisplayString()} (line {creation.GetLocation().GetLineSpan().StartLinePosition.Line + 1}); construct it in CompositionRoot.");
            }
            foreach (var import in tree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>())
            {
                var ns = import.Name?.ToString().Replace("global::", "") ?? "";
                if (ArchitecturePolicy.ForbiddenNamespace(project, path, ns)) errors.Add($"{path}: forbidden import {ns}.");
            }
        }
        return errors;
    }
}
