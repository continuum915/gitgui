using GitGui.Domain.App;

namespace GitGui.Application.Abstractions;

public interface IAppStateStore
{
    Task<AppState> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(AppState state, CancellationToken cancellationToken = default);
}
