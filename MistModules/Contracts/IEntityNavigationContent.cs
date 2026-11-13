// Author: AAmistAI
namespace MistModules.Contracts;

public interface IEntityNavigationContent
{
    Task NavigateToAsync(long id);
}

public sealed record OpenEntityEditorRequest(string ModuleId, long Id);
