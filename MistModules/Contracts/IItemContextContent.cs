// Author: AAmistAI
namespace MistModules.Contracts;

/// <summary>Item context supplied by the host to another module.</summary>
public interface IItemContextContent : IDataWindowSessionContent
{
    long? SelectedItemId { get; }
    event Action<long?>? SelectedItemChanged;
    event Action<long>? ItemActivated { add { } remove { } }
    bool DetailsVisible { get; }
    event Action<bool>? DetailsVisibilityChanged;
}
