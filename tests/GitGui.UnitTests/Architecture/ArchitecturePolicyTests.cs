using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GitGui.UnitTests.Architecture;

public sealed class ArchitecturePolicyTests
{
    [Theory]
    [InlineData("using P = System.Diagnostics.Process; namespace GitGui.App.ViewModels; class Model { void Run() { P.Start(\"git\"); } }")]
    [InlineData("namespace GitGui.App.ViewModels; class Model { void Run() { global::System.IO.File.ReadAllText(\"x\"); } }")]
    [InlineData("using I = GitGui.Infrastructure.Git.Runner; namespace GitGui.App.ViewModels; class Model { I runner; }")]
    public void Dependency_inspection_catches_aliases_and_qualified_references(string source)
    {
        var files = new[]
        {
            ("GitGui.App/ViewModels/Model.cs", CSharpSyntaxTree.ParseText(source)),
            ("GitGui.Infrastructure.Git/Runner.cs", CSharpSyntaxTree.ParseText("namespace GitGui.Infrastructure.Git; public class Runner {}"))
        };
        Assert.Contains(DependencyInspection.Violations(files), error => error.StartsWith("GitGui.App/ViewModels/Model.cs"));
    }

    [Theory]
    [InlineData("members", "members exceeds 50")]
    [InlineData("methods", "methods exceeds 15")]
    [InlineData("lines", "normalized code lines exceeds 250")]
    [InlineData("tokens", "tokens exceeds 2500")]
    [InlineData("primary", "primary constructor exceeds 5")]
    public void Each_growth_budget_is_enforced(string rule, string expected)
    {
        var members = rule switch
        {
            "members" => string.Join(" ", Enumerable.Range(0, 51).Select(i => $"int P{i} {{get;set;}}")),
            "methods" => string.Join(" ", Enumerable.Range(0, 16).Select(i => $"void M{i}() {{}}")),
            "lines" => string.Join(" ", Enumerable.Range(0, 6).Select(i => $"void M{i}() {{{string.Join(" ", Enumerable.Repeat("Work();", 45))}}}")),
            "tokens" => $"void M() {{ var x = {string.Join("+", Enumerable.Repeat("1", 1300))}; }}",
            _ => ""
        };
        var source = rule == "primary" ? "class Huge(int a,int b,int c,int d,int e,int f) {}" : $"class Huge {{ {members} }}";
        Assert.Contains(ArchitecturePolicy.SizeViolations(Types(source)), error => error.Contains(expected));
    }

    [Fact]
    public void Partial_files_cannot_hide_an_oversized_type()
    {
        var fields = string.Join(" ", Enumerable.Range(0, 11).Select(i => $"int f{i};"));
        var parts = Types($"partial class Huge {{ {fields} }} partial class Huge {{ {fields.Replace("f", "g")} }}");
        Assert.Contains(ArchitecturePolicy.SizeViolations(parts), error => error.Contains("22 fields"));
    }

    [Fact]
    public void Large_methods_and_constructor_fan_in_are_rejected()
    {
        var statements = string.Join(" ", Enumerable.Repeat("Work();", 70));
        var errors = ArchitecturePolicy.SizeViolations(Types($"class Huge {{ Huge(int a,int b,int c,int d,int e,int f) {{ }} void Run() {{ {statements} }} }}")).ToArray();
        Assert.Contains(errors, error => error.Contains("constructor exceeds 5"));
        Assert.Contains(errors, error => error.Contains("exceeds 60 code lines"));
    }

    [Fact]
    public void Branch_heavy_methods_are_rejected()
    {
        var body = string.Join(" ", Enumerable.Repeat("if (ready) Work();", 11));
        Assert.Contains(ArchitecturePolicy.SizeViolations(Types($"class Huge {{ void Run() {{ {body} }} }}")), error => error.Contains("decision points"));
    }

    [Theory]
    [InlineData("GitGui.App", "Avalonia", true)]
    [InlineData("GitGui.App", "CommunityToolkit.Mvvm", true)]
    [InlineData("GitGui.App", "Avalonia.Fonts.Inter", true)]
    [InlineData("GitGui.App", "Avalonia.Headless", false)]
    [InlineData("GitGui.App", "communitytoolkit.mvvm", false)]
    [InlineData("GitGui.App", "Newtonsoft.Json", false)]
    [InlineData("GitGui.Application", "CommunityToolkit.Mvvm", false)]
    [InlineData("GitGui.Domain", "Avalonia", false)]
    [InlineData("GitGui.Infrastructure.Git", "CommunityToolkit.Mvvm", false)]
    public void Package_policy_allows_only_reviewed_packages_per_project(string project, string package, bool allowed) =>
        Assert.Equal(allowed, ArchitecturePolicy.PackageAllowed(project, package));

    [Theory]
    [InlineData("GitGui.Domain", "GitGui.Domain/Model.cs", "GitGui.Application", true)]
    [InlineData("GitGui.Application", "GitGui.Application/Service.cs", "GitGui.Infrastructure.Git", true)]
    [InlineData("GitGui.Infrastructure.Git", "GitGui.Infrastructure.Git/Service.cs", "GitGui.Infrastructure.Platform", true)]
    [InlineData("GitGui.App", "GitGui.App/ViewModels/Model.cs", "GitGui.Infrastructure.Git", true)]
    [InlineData("GitGui.App", "GitGui.App/CompositionRoot.cs", "GitGui.Infrastructure.Git", false)]
    [InlineData("GitGui.App", "GitGui.App/ViewModels/Model.cs", "System.IO", true)]
    [InlineData("GitGui.Application", "GitGui.Application/Service.cs", "GitGui.Domain.Git", false)]
    public void Layer_policy_rejects_forbidden_dependencies(string project, string path, string ns, bool forbidden) =>
        Assert.Equal(forbidden, ArchitecturePolicy.ForbiddenNamespace(project, path, ns));

    [Theory]
    [InlineData("GitGui.App/ViewModels/Model.cs", "using GitGui.Application.Abstractions; namespace GitGui.App.ViewModels; class Model { IAdapter adapter; }")]
    [InlineData("GitGui.App/ViewModels/Model.cs", "using A = GitGui.Application.Abstractions.IAdapter; namespace GitGui.App.ViewModels; class Model { A adapter; }")]
    [InlineData("GitGui.App/Commands/Model.cs", "namespace GitGui.App.Commands; class Model { GitGui.Application.Abstractions.IAdapter adapter; }")]
    [InlineData("GitGui.App/Views/Model.cs", "namespace GitGui.App.Views; class Model { global::GitGui.Application.Abstractions.IAdapter adapter; }")]
    public void Presentation_cannot_depend_on_application_to_adapter_abstractions(string path, string source)
    {
        var files = new[]
        {
            (path, CSharpSyntaxTree.ParseText(source)),
            ("GitGui.Application/Abstractions/IAdapter.cs", CSharpSyntaxTree.ParseText("namespace GitGui.Application.Abstractions; public interface IAdapter {}"))
        };
        Assert.Contains(DependencyInspection.Violations(files), error => error.StartsWith(path));
    }

    [Fact]
    public void Presentation_may_use_application_workflows_and_infrastructure_may_use_abstractions()
    {
        var files = new[]
        {
            ("GitGui.App/ViewModels/Model.cs", CSharpSyntaxTree.ParseText("using GitGui.Application.Sessions; namespace GitGui.App.ViewModels; class Model { IWorkflow workflow; }")),
            ("GitGui.Application/Sessions/IWorkflow.cs", CSharpSyntaxTree.ParseText("namespace GitGui.Application.Sessions; public interface IWorkflow {}")),
            ("GitGui.Application/Abstractions/IAdapter.cs", CSharpSyntaxTree.ParseText("namespace GitGui.Application.Abstractions; public interface IAdapter {}")),
            ("GitGui.Infrastructure.Git/Adapter.cs", CSharpSyntaxTree.ParseText("using GitGui.Application.Abstractions; namespace GitGui.Infrastructure.Git; class Adapter : IAdapter {}"))
        };
        Assert.Empty(DependencyInspection.Violations(files));
    }

    [Theory]
    [InlineData("var s = new GitGui.Application.Sessions.SessionService();")]
    [InlineData("var s = new SessionService();")]
    [InlineData("GitGui.Application.Sessions.SessionService s = new();")]
    [InlineData("var s = new GitGui.Infrastructure.Git.GitAdapter();")]
    public void View_models_cannot_construct_services_or_adapters(string statement)
    {
        var files = new[]
        {
            ("GitGui.App/ViewModels/Model.cs", CSharpSyntaxTree.ParseText($"using GitGui.Application.Sessions; namespace GitGui.App.ViewModels; class Model {{ void Run() {{ {statement} }} }}")),
            ("GitGui.Application/Sessions/SessionService.cs", CSharpSyntaxTree.ParseText("namespace GitGui.Application.Sessions; public class SessionService {}")),
            ("GitGui.Infrastructure.Git/GitAdapter.cs", CSharpSyntaxTree.ParseText("namespace GitGui.Infrastructure.Git; public class GitAdapter {}"))
        };
        Assert.Contains(DependencyInspection.Violations(files), error => error.Contains("must not construct"));
    }

    [Fact]
    public void View_models_may_construct_records_and_app_local_helpers_and_composition_root_may_construct_services()
    {
        var files = new[]
        {
            ("GitGui.App/ViewModels/Model.cs", CSharpSyntaxTree.ParseText("using GitGui.Application.Sessions; namespace GitGui.App.ViewModels; class Helper {} class Model { void Run() { var r = new Request(1); var h = new Helper(); } }")),
            ("GitGui.App/CompositionRoot.cs", CSharpSyntaxTree.ParseText("using GitGui.Application.Sessions; namespace GitGui.App; class Root { void Run() { var s = new SessionService(); } }")),
            ("GitGui.Application/Sessions/Types.cs", CSharpSyntaxTree.ParseText("namespace GitGui.Application.Sessions; public record Request(int Id); public class SessionService {}"))
        };
        Assert.Empty(DependencyInspection.Violations(files));
    }

    [Theory]
    [InlineData("using System.Collections.ObjectModel; namespace GitGui.Application.Sessions; class State { ObservableCollection<int> Items; }")]
    [InlineData("namespace GitGui.Application.Sessions; class State { System.Windows.Input.ICommand Command; }")]
    [InlineData("using C = System.Collections.ObjectModel.ObservableCollection<int>; namespace GitGui.Application.Sessions; class State { C Items; }")]
    [InlineData("namespace GitGui.Application.Sessions; class State { Avalonia.Controls.Button Button; }")]
    public void Application_state_cannot_expose_binding_types(string source)
    {
        var files = new[]
        {
            ("GitGui.Application/Sessions/State.cs", CSharpSyntaxTree.ParseText(source)),
            ("GitGui.App/Stub.cs", CSharpSyntaxTree.ParseText("namespace Avalonia.Controls { public class Button {} }"))
        };
        Assert.Contains(DependencyInspection.Violations(files), error => error.StartsWith("GitGui.Application/Sessions/State.cs"));
    }

    [Theory]
    [InlineData("MainWindowViewModel", 81, "maximum is 80")]
    [InlineData("ChangesViewModel", 201, "maximum is 200")]
    public void View_model_line_budgets_are_enforced(string name, int lines, string expected)
    {
        var members = string.Join(" ", Enumerable.Repeat("void Work() { Step(); }", 1));
        var padding = string.Join(" ", Enumerable.Range(0, lines).Select(i => $"int f{i};"));
        var source = $"namespace GitGui.App.ViewModels; class {name} {{ {members} {padding} }}";
        Assert.Contains(ArchitecturePolicy.PresentationViolations(Types(source)), error => error.Contains(expected));
    }

    [Fact]
    public void Code_behind_line_budget_is_enforced_and_small_view_models_pass()
    {
        var padding = string.Join(" ", Enumerable.Range(0, 110).Select(i => $"int f{i};"));
        Assert.Contains(ArchitecturePolicy.PresentationViolations(Types($"namespace GitGui.App.Views; class MainWindow {{ {padding} }}")), error => error.Contains("maximum is 100"));
        Assert.Empty(ArchitecturePolicy.PresentationViolations(Types("namespace GitGui.App.ViewModels; class SmallViewModel { int a; }")));
    }

    private static IEnumerable<TypeDeclarationSyntax> Types(string source) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>();
}
