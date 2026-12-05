// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using MistModules.Quests.Services;

namespace MistApp.Shell;

public sealed class QuestAction(Action<object?> execute) : ICommand
{
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute(parameter);
    public event EventHandler? CanExecuteChanged { add { } remove { } }
}
public sealed class QuestGraphPort : INotifyPropertyChanged
{
    private Point _anchor;
    public required QuestGraphNode Node { get; init; }
    public required bool Input { get; init; }
    public string Title => Node.Scope == "chain" ? Input ? UiText.Get("Quests.GraphPortRequires") : UiText.Get("Quests.GraphPortCompleted") : Input ? UiText.Get("Quests.GraphPortOwnerStage") : UiText.Get("Quests.GraphPortContainsNext");
    public bool CanConnect => Node.Scope == "chain";
    public Point Anchor { get => _anchor; set { _anchor = value; PropertyChanged?.Invoke(this, new(nameof(Anchor))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}
public sealed class QuestGraphNode : INotifyPropertyChanged
{
    private Point _location;
    private bool _selected;
    private string _title = "", _subtitle = "", _tags = "";
    public required string Key { get; init; }
    public required string Title { get => _title; set { _title = value; PropertyChanged?.Invoke(this, new(nameof(Title))); } }
    public required string Subtitle { get => _subtitle; set { _subtitle = value; PropertyChanged?.Invoke(this, new(nameof(Subtitle))); } }
    public string Tags { get => _tags; set { _tags = value; PropertyChanged?.Invoke(this, new(nameof(Tags))); } }
    public string Scope { get; init; } = "detail";
    public long QuestId { get; init; }
    public string? RecordKey { get; init; }
    public Action<QuestGraphNode>? Select { get; set; }
    public Action<QuestGraphNode>? Move { get; set; }
    public ObservableCollection<QuestGraphPort> Inputs { get; } = [];
    public ObservableCollection<QuestGraphPort> Outputs { get; } = [];
    public Point Location { get => _location; set { _location = value; PropertyChanged?.Invoke(this, new(nameof(Location))); Move?.Invoke(this); } }
    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); if (value) Select?.Invoke(this); }
    }
    public void AddPorts() { Inputs.Add(new() { Node = this, Input = true }); Outputs.Add(new() { Node = this, Input = false }); }
    public event PropertyChangedEventHandler? PropertyChanged;
}
public sealed record QuestGraphConnection(QuestGraphPort Source, QuestGraphPort Target, string Label,
    QuestGraphLink? Link = null, ICommand? Disconnect = null, ICommand? Reconnect = null, bool IsEvent = false)
{
    public bool Disabled => Link is { Enabled: false };
}
public sealed class QuestGraphPresentation
{
    public ObservableCollection<QuestGraphNode> Nodes { get; } = [];
    public ObservableCollection<QuestGraphConnection> Connections { get; } = [];
    public ICommand? Started { get; init; }
    public ICommand? Completed { get; init; }
    public ICommand? MoveStarted { get; init; }
    public ICommand? MoveCompleted { get; init; }
}
