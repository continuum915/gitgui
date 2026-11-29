using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GitGui.UnitTests.Architecture;

internal static class ArchitecturePolicy
{
    internal static readonly IReadOnlyDictionary<string, string[]> AllowedReferences =
        new Dictionary<string, string[]>
        {
            ["GitGui.Domain"] = [],
            ["GitGui.Application"] = ["GitGui.Domain"],
            ["GitGui.Infrastructure.Git"] = ["GitGui.Domain", "GitGui.Application"],
            ["GitGui.Infrastructure.Platform"] = ["GitGui.Domain", "GitGui.Application"],
            // Hosting services' web APIs (GitHub; Azure DevOps next), added 2026-11-29 for browsing remote repositories:
            // network code stays out of the Git and platform adapters.
            ["GitGui.Infrastructure.Hosting"] = ["GitGui.Domain", "GitGui.Application"],
            ["GitGui.App"] = ["GitGui.Domain", "GitGui.Application", "GitGui.Infrastructure.Git", "GitGui.Infrastructure.Platform", "GitGui.Infrastructure.Hosting"]
        };

    // Packages are reviewed per project. App gained CommunityToolkit.Mvvm (source-generated observable
    // properties/commands for UI-state view models) and Avalonia.Fonts.Inter (the design's UI font) on
    // 2026-11-12 for the Layout A redesign; see docs/ARCHITECTURE_RULES.md.
    internal static readonly IReadOnlyDictionary<string, string[]> AllowedPackages =
        new Dictionary<string, string[]>
        {
            ["GitGui.App"] = ["Avalonia", "Avalonia.Desktop", "Avalonia.Themes.Fluent", "Avalonia.Fonts.Inter", "CommunityToolkit.Mvvm"]
        };

    internal static bool PackageAllowed(string project, string package) =>
        AllowedPackages.TryGetValue(project, out var allowed) && allowed.Contains(package, StringComparer.Ordinal);

    internal static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GitGui.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Architecture tests require a source checkout containing GitGui.sln.");
    }

    internal static SyntaxTree[] ReadSources(string root) =>
        Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part =>
                part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase)))
            .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path),
                new CSharpParseOptions(LanguageVersion.Preview), path))
            .ToArray();

    // Normalized syntax removes comments/blank lines and prevents minification from hiding size.
    internal static int CodeLines(SyntaxNode node) => node.WithoutTrivia().NormalizeWhitespace()
        .ToFullString().Split('\n').Count(line => !string.IsNullOrWhiteSpace(line));

    internal static string TypeKey(TypeDeclarationSyntax type) =>
        string.Join(".", type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(ns => ns.Name.ToString()))
        + "." + string.Join("+", type.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Reverse()
            .Select(item => $"{item.Identifier.ValueText}`{item.TypeParameterList?.Parameters.Count ?? 0}"));

    internal static IEnumerable<string> SizeViolations(IEnumerable<TypeDeclarationSyntax> declarations)
    {
        foreach (var group in declarations.GroupBy(TypeKey))
        {
            var parts = group.ToArray();
            var members = parts.SelectMany(type => type.Members).ToArray();
            var fields = members.OfType<FieldDeclarationSyntax>().Sum(field => field.Declaration.Variables.Count);
            var methods = members.OfType<MethodDeclarationSyntax>().Count();
            var lines = parts.Sum(CodeLines);
            var tokens = parts.Sum(type => type.DescendantTokens().Count());
            if (lines > 250) yield return $"{group.Key}: {lines} normalized code lines exceeds 250.";
            if (tokens > 2500) yield return $"{group.Key}: {tokens} tokens exceeds 2500.";
            if (members.Length > 50) yield return $"{group.Key}: {members.Length} members exceeds 50.";
            if (fields > 20) yield return $"{group.Key}: {fields} fields exceeds 20.";
            if (methods > 15) yield return $"{group.Key}: {methods} methods exceeds 15.";
            foreach (var type in parts)
            {
                if ((type.ParameterList?.Parameters.Count ?? 0) > 5)
                    yield return $"{group.Key}: primary constructor exceeds 5 parameters.";
            }
            foreach (var constructor in members.OfType<ConstructorDeclarationSyntax>())
                if (constructor.ParameterList.Parameters.Count > 5)
                    yield return $"{group.Key}: constructor exceeds 5 parameters.";
            foreach (var callable in members.SelectMany(member => member.DescendantNodesAndSelf())
                         .Where(node => node is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax))
            {
                if (CodeLines(callable) > 60)
                    yield return $"{group.Key}: {callable.Kind()} at {callable.GetLocation().GetLineSpan().StartLinePosition.Line + 1} exceeds 60 code lines.";
                if (callable.DescendantTokens().Count() > 500)
                    yield return $"{group.Key}: callable exceeds 500 tokens.";
                var decisions = callable.DescendantNodes().Count(IsDecision);
                if (decisions > 10)
                    yield return $"{group.Key}: callable has {decisions} decision points; maximum is 10.";
            }
        }
    }

    private static bool IsDecision(SyntaxNode node) => node is
        IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or
        DoStatementSyntax or CatchClauseSyntax or ConditionalExpressionSyntax or SwitchExpressionArmSyntax or CaseSwitchLabelSyntax
        || node.IsKind(SyntaxKind.LogicalAndExpression) || node.IsKind(SyntaxKind.LogicalOrExpression)
        || node.IsKind(SyntaxKind.CoalesceExpression);

    internal static bool NamespaceMatches(string value, string prefix) =>
        value == prefix || value.StartsWith(prefix + ".", StringComparison.Ordinal);

    internal static bool ForbiddenNamespace(string project, string relativePath, string ns)
    {
        var allowed = AllowedReferences[project].Append(project);
        if (ns.StartsWith("GitGui.", StringComparison.Ordinal) && !allowed.Any(item => NamespaceMatches(ns, item)))
            return true;
        if (project == "GitGui.App" && relativePath != "GitGui.App/CompositionRoot.cs" && NamespaceMatches(ns, "GitGui.Infrastructure"))
            return true;
        if (project != "GitGui.App" && NamespaceMatches(ns, "Avalonia")) return true;
        // Presentation talks to application workflows, never to the adapter interfaces behind them.
        if (IsPresentation(relativePath) && NamespaceMatches(ns, "GitGui.Application.Abstractions")) return true;
        // Binding mechanics (collections/commands) stay in App; application state is plain data.
        if (project is "GitGui.Domain" or "GitGui.Application"
            && new[] { "System.Collections.ObjectModel", "System.Windows.Input" }.Any(prefix => NamespaceMatches(ns, prefix)))
            return true;
        if (project is "GitGui.Domain" or "GitGui.Application" or "GitGui.App")
            return new[] { "System.IO", "System.Diagnostics", "System.Net", "Microsoft.Win32" }
                .Any(prefix => NamespaceMatches(ns, prefix));
        return false;
    }

    /// <summary>View models, commands, and views: everything in App that is not the composition root.</summary>
    internal static bool IsPresentation(string relativePath) =>
        relativePath.StartsWith("GitGui.App/ViewModels/", StringComparison.Ordinal)
        || relativePath.StartsWith("GitGui.App/Commands/", StringComparison.Ordinal)
        || relativePath.StartsWith("GitGui.App/Views/", StringComparison.Ordinal);

    /// <summary>
    /// A view model constructing a service/adapter/coordinator is hiding orchestration in presentation.
    /// Records (requests, results, presentation values) and App-local helpers remain legitimate.
    /// </summary>
    internal static bool IsForbiddenConstruction(INamedTypeSymbol type)
    {
        var ns = type.ContainingNamespace?.ToDisplayString() ?? "";
        var isLayerType = NamespaceMatches(ns, "GitGui.Application") || NamespaceMatches(ns, "GitGui.Infrastructure");
        return isLayerType && type.TypeKind == TypeKind.Class && !type.IsRecord;
    }

    // View models are intentionally tighter than the general budget: they hold presentation state only.
    internal const int ViewModelLines = 200;
    internal const int ShellLines = 80;
    internal const int ViewLines = 100;

    internal static IEnumerable<string> PresentationViolations(IEnumerable<TypeDeclarationSyntax> declarations)
    {
        foreach (var group in declarations.GroupBy(TypeKey))
        {
            var name = group.First().Identifier.ValueText;
            var lines = group.Sum(CodeLines);
            var limit = name == "MainWindowViewModel" ? ShellLines
                : name.EndsWith("ViewModel", StringComparison.Ordinal) ? ViewModelLines
                : group.Key.Contains(".Views.", StringComparison.Ordinal) ? ViewLines
                : int.MaxValue;
            if (lines > limit) yield return $"{group.Key}: presentation type has {lines} normalized code lines; maximum is {limit}.";
        }
    }
}
