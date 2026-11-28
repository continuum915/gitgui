# GitGui

A graphical Git client for Windows, written in C# with [Avalonia](https://avaloniaui.net/).

It covers the everyday work: reviewing and staging changes (down to single lines), committing and amending, history with a
commit graph, branches, remotes (fetch, pull, push, force push with a lease), stashes, worktrees, merge, rebase
(including editing a branch's commits), cherry-pick, revert and reset, a built-in conflict editor, compare, file history
with blame, a menu bar (File, Edit, View, Repository, Help), a command palette (Ctrl+K), a keyboard shortcuts list (F1), opening the repository folder in Explorer (Ctrl+Shift+E) or a terminal (Ctrl+Shift+T), and per-repository identities (which author and which SSH key or login a
repository uses). Every write shows the Git command it runs, and destructive actions ask first.

The app runs Git itself and never stores passwords: sign-in goes through Git Credential Manager or an SSH agent.

## Build and run

You need the .NET 10 SDK and Git on `PATH`.

```powershell
dotnet build src/GitGui.App/GitGui.App.csproj
dotnet run --project src/GitGui.App/GitGui.App.csproj
dotnet test GitGui.sln
```

The integration tests create temporary repositories and run real Git. The UI tests run the window headlessly over fake
data and write PNG snapshots to `artifacts/ui-snapshots/`.

Settings live in `%LOCALAPPDATA%\GitGui`; set `GITGUI_STATE_DIR` to use another folder.

## License

[MIT](LICENSE)
