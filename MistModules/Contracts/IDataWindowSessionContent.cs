// Author: AAmistAI
namespace MistModules.Contracts;

/// <summary>Optional module-owned state stored alongside the shell's layout.</summary>
public interface IDataWindowSessionContent
{
    bool IsBusy => false;
    string CaptureState();
    void RestoreState(string state);
    bool CanClose();
}
