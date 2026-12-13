using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public interface IPromptWorkspaceDataSource
{
    IReadOnlyList<IPromptItem> Items { get; }
    Task<IReadOnlyCollection<string>> SearchTextAsync(string query, CancellationToken cancellationToken);
    Task SaveAsync(IReadOnlyCollection<IPromptItem> items, CancellationToken cancellationToken);
    Task MoveToSectionAsync(string logicalKey, string sectionLogicalKey, CancellationToken cancellationToken);
}
